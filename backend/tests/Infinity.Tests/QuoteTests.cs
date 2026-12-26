using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Infinity.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Tests;

public class QuoteTests : CalendarApiTest
{
    private long id;
    private Guid vehicleId, visitId, reportId;
    private HttpClient technician = null!;
    private string Root => Path(id);

    protected override void Configure(IWebHostBuilder builder)
    {
        base.Configure(builder);
        builder.UseSetting("Quotes:Currency", "RUB");
        builder.UseSetting("Quotes:MaxTotal", "50000");
    }

    private async Task Arrive()
    {
        await Setup();
        technician = await SignedIn("master");
        id = await Request();
        var start = clock.Now.AddHours(1);
        var visit = await Success(Book(id, await Shift(start), start));
        visitId = visit.GetProperty("visitId").GetGuid();
        var car = await Success(Post(manager, Root + "/vehicles",
            new { version = 3, model = "A4", authorityConfirmed = true }));
        vehicleId = car.GetProperty("vehicleId").GetGuid();
        clock.Now = start;
        await Success(Post(technician, Root + "/visits/facts",
            new { version = 4, visitId, visitVersion = 1, fact = "arrival", confirmed = true }));
    }

    private Task<HttpResponseMessage> Start(int version, int? quoteNumber = null, bool safe = true) =>
        Post(technician, Root + "/visits/start", new { version, visitId, visitVersion = 2,
            vehicleId, vehicleVersion = 1, vehicleChecked = true, authorityChecked = true,
            safe, quoteNumber, materialsReady = true });

    private Task<HttpResponseMessage> Report(int version, int visitVersion, Guid? corrects = null) =>
        Post(technician, Root + "/inspections", new { version, visitId, visitVersion, findings = "Сколы",
            recommendation = "Подготовить капот", feasible = true, corrects,
            reason = corrects == null ? null : "Повторная проверка" });

    private Task<HttpResponseMessage> Release(int version, int visitVersion, bool recipientChecked = true) =>
        Post(technician, Root + "/visits/facts", new { version, visitId, visitVersion, fact = "released",
            confirmed = true, recipientChecked });

    private async Task Inspect()
    {
        await Arrive();
        await Success(Start(5));
        clock.Now = clock.Now.AddMinutes(25);
        reportId = (await Success(Report(6, 3))).GetProperty("reportId").GetGuid();
        await Success(Release(7, 4));
    }

    private Task<HttpResponseMessage> Issue(int version, int? baseNumber = null, decimal price = 100.25m) =>
        Post(manager, Root + "/quotes", new { version, reportId, baseNumber,
            changes = baseNumber == null ? null : "Новая цена", applicability = "Для осмотренного капота",
            currency = "RUB", lines = new[] { new { work = "Полировка", materials = "Паста",
                quantity = 2, unitPrice = price } }, durationMinutes = 30,
            finishBy = clock.Now.AddDays(2), validUntil = clock.Now.AddHours(1) });

    private Task<HttpResponseMessage> Decide(int version, int number, string decision = "accept",
        string? key = null, bool verified = true) => Post(manager, Root + "/quotes/decisions",
            new { version, number, decision, channel = "phone", identityConfirmed = verified,
                termsConfirmed = true, evidence = "call-0123", applicabilityChecked = true, planConfirmed = true }, key);

    [Fact]
    public async Task OnlyAssignedMasterCanStartAndOnlyVerifiedReportAllowsRelease()
    {
        await Arrive();
        await Seed("other", StaffRole.Master);
        using var other = await SignedIn("other");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(Root + "/visits/" + visitId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await technician.GetAsync(Root + "/quotes")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Issue(5)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Report(5, 2)).StatusCode);
        await Success(Start(5));
        Assert.Equal(HttpStatusCode.Conflict, (await Release(6, 3)).StatusCode);
        reportId = (await Success(Report(6, 3))).GetProperty("reportId").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await Report(7, 4)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Release(7, 4, false)).StatusCode);
        await Success(Release(7, 4));
        await Success(Issue(8));
        await Success(Report(9, 5, reportId));
        Assert.Equal(HttpStatusCode.Conflict, (await Decide(10, 1)).StatusCode);
        var history = await manager.GetFromJsonAsync<JsonElement>(Root + "/quotes");
        var reports = history.GetProperty("inspections")[0].GetProperty("inspection").GetProperty("reports");
        Assert.Equal(2, reports.GetArrayLength());
        Assert.Equal(reportId, reports[0].GetProperty("id").GetGuid());
        Assert.Equal(200.50m, history.GetProperty("quotes")[0].GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task PriceLimitsExpirationWithdrawalAndClosingAreEnforced()
    {
        await Inspect();
        Assert.Equal(HttpStatusCode.Forbidden, (await Issue(8, price: 26000)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Issue(8, price: 0.001m)).StatusCode);
        await Success(Issue(8));
        Assert.Equal(HttpStatusCode.Conflict, (await Issue(9)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(manager, Root + "/close",
            new { version = 9, outcome = "withdrawn", confirmed = true })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Decide(9, 1, verified: false)).StatusCode);
        clock.Now = clock.Now.AddHours(1);
        Assert.Equal(HttpStatusCode.Gone, (await Decide(9, 1)).StatusCode);
        await Success(Issue(9));
        await Success(Post(manager, Root + "/quotes/withdraw", new { version = 10, number = 2, reason = "Пересчёт" }));
        Assert.Equal(HttpStatusCode.Conflict, (await Decide(11, 2)).StatusCode);
        await Success(Post(manager, Root + "/close", new { version = 11, outcome = "withdrawn", confirmed = true }));
        Assert.Equal("expired", (await db.Quotes.SingleAsync(q => q.Number == 1)).Status);
    }

    [Fact]
    public async Task AcceptanceIsAtomicAndDeclinedChangePreservesBase()
    {
        await Inspect();
        await Success(Issue(8));
        var responses = await Task.WhenAll(Decide(9, 1, key: "once"), Decide(9, 1, key: "once"));
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Single(await db.Events.Where(e => e.Kind == "DecideQuote").ToArrayAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await Decide(9, 1, "decline", "once")).StatusCode);
        Assert.Single(await db.Plans.ToListAsync());
        await Success(Issue(10, 1, 200));
        await Success(Decide(11, 2, "decline"));
        Assert.Equal(1, (await db.Quotes.AsNoTracking().SingleAsync(q => q.Status == "accepted")).Number);
        await Success(Issue(12, 1, 250));
        await Success(Decide(13, 3));
        Assert.Equal(3, (await db.Quotes.AsNoTracking().SingleAsync(q => q.Status == "accepted")).Number);
        Assert.Equal("replaced", (await db.Quotes.SingleAsync(q => q.Number == 1)).Status);
        await Success(Post(manager, Root + "/quotes/terminate", new
            { version = 14, number = 3, reason = "Согласовано", settled = true, clientAgreed = true }));
        Assert.False(await db.Quotes.AnyAsync(q => q.Status == "accepted"));
    }

    [Fact]
    public async Task AmendmentExchangesBookingAndQuoteTogetherOrReleasesOnlyTheDifference()
    {
        await Inspect();
        await Success(Issue(8));
        await Success(Decide(9, 1));
        var start = clock.Now.AddHours(5);
        var shiftId = await Shift(start, purpose: "work");
        var booked = await Success(Post(manager, Root + "/visits", new
        {
            version = 10, shiftId, startsAt = start, phone = Phone, clientConfirmed = true,
            resourcesChecked = true, quoteNumber = 1
        }));
        visitId = booked.GetProperty("visitId").GetGuid();
        await Success(Issue(11, 1, 200));
        var move = new { version = 12, visitId, visitVersion = 1, quoteNumber = 2,
            shiftId, startsAt = start.AddMinutes(15), resourcesChecked = true };
        await Success(Post(manager, Root + "/holds", move));
        await Success(Decide(13, 2, "decline"));
        Assert.False(await db.Plans.AnyAsync(p => p.Status == "held"));
        Assert.True(await db.Plans.AnyAsync(p => p.VisitId == visitId && p.Status == "confirmed" && p.QuoteNumber == 1));
        await Success(Issue(14, 1, 300));
        var hold = await Success(Post(manager, Root + "/holds", move with { version = 15, quoteNumber = 3 }));
        var holdId = hold.GetProperty("holdId").GetGuid();
        var decision = new { version = 16, number = 3, decision = "accept", channel = "phone",
            identityConfirmed = true, termsConfirmed = true, evidence = "call-0124", applicabilityChecked = true,
            planConfirmed = true, phone = Phone, holdId };
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Post(manager, Root + "/quotes/decisions", decision with { phone = "x" })).StatusCode);
        await Success(Post(manager, Root + "/quotes/decisions", decision));
        Assert.Equal(3, (await db.Quotes.SingleAsync(q => q.Status == "accepted")).Number);
        var current = await db.Plans.SingleAsync(p => p.Status == "confirmed");
        Assert.Equal(holdId, current.Id);
        Assert.Equal(visitId, current.VisitId);
        Assert.Equal(3, current.QuoteNumber);
        Assert.Equal(2, current.VisitVersion);
        Assert.Equal(holdId, (await db.VisitReminders.SingleAsync(r => !r.Cancelled)).PlanId);
    }

    [Fact]
    public async Task SharedVehicleCannotChangeThroughAnotherRequestDuringAnOffer()
    {
        await Inspect();
        await Success(Issue(8));
        var second = await Request();
        await Success(Post(manager, Path(second) + "/vehicles/link",
            new { version = 2, sourceRequestId = id, vehicleId, authorityConfirmed = true }));
        using var edit = new HttpRequestMessage(HttpMethod.Put, Path(second) + "/vehicles")
        {
            Content = JsonContent.Create(new
                { version = 3, vehicleId, vehicleVersion = 1, model = "A6", reason = "correction" })
        };
        edit.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var response = await manager.SendAsync(edit);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("VEHICLE_IN_USE", await response.Content.ReadAsStringAsync());
        Assert.Equal("A4", (await db.Vehicles.SingleAsync()).Model);
    }

    [Fact]
    public async Task UnsafeStartDoesNotCreateInspectionAndRequiresManagerReview()
    {
        await Arrive();
        Assert.Equal(HttpStatusCode.Conflict, (await Start(5, safe: false)).StatusCode);
        Assert.Empty(await db.Inspections.ToListAsync());
        var tasks = await manager.GetFromJsonAsync<JsonElement>(Calendar + "/tasks");
        Assert.Empty(tasks.GetProperty("checks").EnumerateArray());
        var reviewTask = Assert.Single(tasks.GetProperty("reviews").EnumerateArray());
        Assert.Equal("admission", reviewTask.GetProperty("reviewReason").GetString());
        Assert.Equal("arrived", reviewTask.GetProperty("status").GetString());
        var review = Root + "/quotes/review";
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await director.PostAsJsonAsync(review, new { reason = "none" })).StatusCode);
        (await director.PostAsJsonAsync(review, new { reason = "quality_review" })).EnsureSuccessStatusCode();
        await Seed("other", StaffRole.Manager);
        using var other = await SignedIn("other");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(Root + "/quotes")).StatusCode);
    }

    [Fact]
    public async Task DirectorManagesAvailabilityAndReportUnionsOverlappingShifts()
    {
        await Setup();
        var start = clock.Now.AddHours(1);
        var shift = await Shift(start);
        await Shift(start, purpose: "work");
        var request = new { intent = "visit", phone = Phone, serviceId = "ppf",
            variantIds = new[] { "front" }, consent = new { accepted = true, revision = "test-v1" } };
        (await client.PostAsJsonAsync("/api/v1/web/requests", request)).EnsureSuccessStatusCode();
        id = await db.Requests.MaxAsync(r => r.Id);
        await Success(Post(manager, Root + "/assignment", new { version = 1 }));
        await Success(Book(id, shift, start));
        var catalog = await client.GetFromJsonAsync<JsonElement>("/api/v1/catalog");
        var path = Staff + "/services/ppf/availability";
        var input = new { revision = catalog.GetProperty("revision").GetString(),
            variantId = "front", available = false, reason = "materials" };
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutAsJsonAsync(path, input)).StatusCode);
        await Success(director.PutAsJsonAsync(path, input));
        Assert.Equal(HttpStatusCode.Conflict, (await director.PutAsJsonAsync(path, input)).StatusCode);
        Assert.True((await db.Plans.SingleAsync()).AtRisk);
        Assert.Equal(HttpStatusCode.Conflict, (await manager.GetAsync($"{Root}/slots?date={Day(start)}")).StatusCode);
        var report = await director.GetFromJsonAsync<JsonElement>(
            $"{Staff}/reports?from={Day(clock.Now.AddDays(-1))}&until={Day(start.AddDays(2))}");
        Assert.Equal(1, report.GetProperty("requests").GetInt32());
        var bay = report.GetProperty("usage")[0];
        Assert.Equal(180, bay.GetProperty("availableMinutes").GetDouble());
        Assert.Equal(30, bay.GetProperty("plannedMinutes").GetDouble());
    }

    [Fact]
    public async Task CrmListsRespectAssignmentsAndRestrictAudit()
    {
        await Inspect();
        await Success(Issue(8));
        await Seed("other", StaffRole.Manager);
        using var other = await SignedIn("other");
        var quotes = await Success(manager.GetAsync(Staff + "/quotes?status=offered"));
        Assert.Equal("A4", quotes.GetProperty("items")[0].GetProperty("vehicle").GetString());
        Assert.Equal(id, quotes.GetProperty("items")[0].GetProperty("requestId").GetInt64());
        Assert.Empty((await Success(other.GetAsync(Staff + "/quotes"))).GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await technician.GetAsync(Staff + "/quotes")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await director.GetAsync(Staff + "/handovers")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync(Staff + "/audit")).StatusCode);
        var audit = await Success(director.GetAsync(Staff + "/audit?filter=denied"));
        Assert.NotEmpty(audit.GetProperty("items").EnumerateArray());
        Assert.DoesNotContain(Phone, audit.GetRawText());
        Assert.DoesNotContain("before", audit.GetRawText());
        Assert.DoesNotContain("after", audit.GetRawText());
        await Success(director.GetAsync(Staff + "/audit?filter=read"));
        await Success(director.GetAsync(Staff + "/audit?filter=change"));
        clock.Now = clock.Now.AddHours(1);
        var pending = await Success(manager.GetAsync(Staff + "/quotes?status=offered"));
        Assert.Empty(pending.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task WorkUsesApprovedScopeAndNeedsPassedControlAndActualDelivery()
    {
        await Inspect();
        var time = clock.Now.AddHours(1);
        var shift = await Shift(time, purpose: "work");
        var booking = new { version = 8, shiftId = shift, startsAt = time, phone = Phone, clientConfirmed = true,
            resourcesChecked = true, quoteNumber = 1 };
        Assert.Equal(HttpStatusCode.Conflict, (await Post(manager, Root + "/visits", booking)).StatusCode);
        await Success(Issue(8));
        await Success(Decide(9, 1));
        var slots = await manager.GetFromJsonAsync<JsonElement>($"{Root}/slots?purpose=work&date={Day(time)}");
        Assert.Equal(1, slots.GetProperty("quoteNumber").GetInt32());
        var booked = await Success(Post(manager, Root + "/visits", booking with { version = 10 }));
        visitId = booked.GetProperty("visitId").GetGuid();
        var json = await technician.GetStringAsync(Root + "/visits/" + visitId);
        Assert.Contains("materials", json);
        Assert.DoesNotContain("unitPrice", json);
        Assert.DoesNotContain(Phone, json);
        clock.Now = time;
        await Success(Post(technician, Root + "/visits/facts",
            new { version = 11, visitId, visitVersion = 1, fact = "arrival", confirmed = true }));
        await Success(Start(12, 1));
        clock.Now = time.AddMinutes(25);
        var control = new { version = 13, visitId, visitVersion = 3, quoteNumber = 1, result = "Дефект", passed = false };
        await Success(Post(technician, Root + "/visits/control", control));
        var defects = await Success(manager.GetAsync(Staff + "/handovers?status=pending"));
        Assert.Equal("defect", defects.GetProperty("items")[0].GetProperty("control").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Release(14, 4)).StatusCode);
        await Success(Post(technician, Root + "/visits/control", control with
            { version = 14, visitVersion = 4, passed = true, result = "Устранено, проверено" }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Release(15, 5, false)).StatusCode);
        var ready = await Success(manager.GetAsync(Staff + "/handovers"));
        Assert.Equal("A4", ready.GetProperty("items")[0].GetProperty("vehicle").GetString());
        Assert.Equal("passed", ready.GetProperty("items")[0].GetProperty("control").GetString());
        Assert.Equal("ready", ready.GetProperty("items")[0].GetProperty("state").GetString());
        Assert.Empty((await Success(manager.GetAsync(Staff + "/handovers?status=pending"))).GetProperty("items").EnumerateArray());
        await Success(Release(15, 5));
        var issued = await Success(manager.GetAsync(Staff + "/handovers?status=delivered"));
        Assert.Equal("delivered", issued.GetProperty("items")[0].GetProperty("state").GetString());
        Assert.Empty((await Success(manager.GetAsync(Staff + "/handovers?status=returned"))).GetProperty("items").EnumerateArray());
        await Success(Post(manager, Root + "/close", new { version = 16, confirmed = true, outcome = "completed" }));
        var today = await Success(manager.GetAsync(Staff + "/handovers?status=today"));
        Assert.Single(today.GetProperty("items").EnumerateArray());
        var report = await Success(director.GetAsync(
            $"{Staff}/reports?from={Day(clock.Now.AddDays(-1))}&until={Day(clock.Now.AddDays(1))}"));
        Assert.Equal(1, report.GetProperty("works").GetProperty("count").GetInt32());
        Assert.Equal(1, report.GetProperty("bookings").GetProperty("count").GetInt32());
        Assert.Equal(2, report.GetProperty("completedVisits").GetInt32());
        Assert.Equal("fulfilled", (await db.Quotes.SingleAsync()).Status);
        Assert.Equal(4, await db.WorkRecords.CountAsync());
    }
}
