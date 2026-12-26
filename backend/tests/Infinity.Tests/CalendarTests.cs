using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Infinity.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Infinity.Tests;

public abstract class CalendarApiTest : StaffApiTest
{
    protected sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } =
            DateTimeOffset.FromUnixTimeSeconds((DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 3600 + 1) * 3600);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    protected readonly Clock clock = new();
    protected const string Phone = "+79000000042";
    protected const string Calendar = Staff + "/calendar";
    protected static string Path(long id) => $"{Staff}/requests/{id}";
    protected static string Day(DateTimeOffset date) => date.ToString("yyyy-MM-dd");
    protected HttpClient manager = null!;
    protected HttpClient director = null!;
    protected Guid master;

    protected override void Configure(IWebHostBuilder builder) =>
        builder.ConfigureServices(s => s.AddSingleton<TimeProvider>(clock));

    protected async Task Setup()
    {
        await Seed("manager", StaffRole.Manager);
        await Seed("director", StaffRole.Director);
        master = await Seed("master", StaffRole.Master);
        director = await SignedIn("director");
        manager = await SignedIn("manager");
    }

    protected static async Task<HttpResponseMessage> Post(HttpClient http, string path, object input, string? key = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(input) };
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        return await http.SendAsync(request);
    }

    protected static async Task<JsonElement> Success(Task<HttpResponseMessage> pending)
    {
        using var response = await pending;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode} {text}");
        return JsonSerializer.Deserialize<JsonElement>(text);
    }

    protected async Task<long> Request()
    {
        client.DefaultRequestHeaders.Remove("Idempotency-Key");
        client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var draft = new { intent = "visit", phone = Phone, consent = new { accepted = true, revision = "test-v1" } };
        (await client.PostAsJsonAsync("/api/v1/web/requests", draft)).EnsureSuccessStatusCode();
        var id = await db.Requests.MaxAsync(r => r.Id);
        await Success(Post(manager, Path(id) + "/assignment", new { version = 1 }));
        return id;
    }

    protected async Task<Guid> Shift(DateTimeOffset start, string bay = "P1", Guid? employee = null,
        string? equipment = null, int setup = 0, int cleanup = 0, string purpose = "inspection")
    {
        var shift = await Success(Post(director, Calendar + "/shifts", new
        {
            masterId = employee ?? master, bay, equipment, startsAt = start, endsAt = start.AddHours(3),
            purpose, durationMinutes = 30, stepMinutes = 15, setupMinutes = setup, cleanupMinutes = cleanup
        }));
        return shift.GetProperty("shiftId").GetGuid();
    }

    protected Task<HttpResponseMessage> Book(long id, Guid shift, DateTimeOffset start, string? key = null) =>
        Post(manager, Path(id) + "/visits", new
        {
            version = 2, shiftId = shift, startsAt = start, phone = Phone, clientConfirmed = true
        }, key);
}

public class CalendarTests : CalendarApiTest
{
    [Fact]
    public async Task CapacityChecksEveryResourceAndBuffersUnderConcurrency()
    {
        await Setup();
        var start = clock.Now.AddHours(2);
        var second = await Seed("second", StaffRole.Master);
        var a = await Shift(start, equipment: "scanner", setup: 15, cleanup: 15);
        var b = await Shift(start, "p1", second, setup: 15, cleanup: 15);
        var r1 = await Request();
        var r2 = await Request();
        var slots = await manager.GetFromJsonAsync<JsonElement>($"{Path(r1)}/slots?date={Day(start)}");
        Assert.Equal(start.AddMinutes(15), slots.GetProperty("slots")[0].GetProperty("startsAt").GetDateTimeOffset());
        Assert.Empty(await db.Plans.ToListAsync());
        var race = await Task.WhenAll(Book(r1, a, start.AddMinutes(15)), Book(r2, b, start.AddMinutes(15)));
        Assert.Single(race, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Single(race, r => r.StatusCode == HttpStatusCode.Conflict);
        var winner = await db.Plans.Include(p => p.Shift).SingleAsync();
        var loser = winner.RequestId == r1 ? r2 : r1;
        var other = winner.ShiftId == a ? b : a;
        Assert.Equal(HttpStatusCode.Conflict, (await Book(loser, other, start.AddMinutes(60))).StatusCode);
        var sameMaster = await Shift(start, "P2", winner.Shift.MasterId);
        Assert.Equal(HttpStatusCode.Conflict, (await Book(loser, sameMaster, start.AddMinutes(15))).StatusCode);
        (await Book(loser, other, start.AddMinutes(75))).EnsureSuccessStatusCode();
        Assert.Equal(2, await db.Plans.CountAsync());
    }

    [Fact]
    public async Task HoldExpiresExactlyAtTenMinutesAndDoesNotNeedCleanup()
    {
        await Setup();
        var start = clock.Now.AddHours(1);
        var shift = await Shift(start);
        var first = await Request();
        var second = await Request();
        var pick = new { version = 2, shiftId = shift, startsAt = start };
        var hold = await Success(Post(manager, Path(first) + "/holds", pick));
        var holdId = hold.GetProperty("holdId").GetGuid();
        Assert.Equal(clock.Now.AddMinutes(10), hold.GetProperty("expiresAt").GetDateTimeOffset());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(manager, Path(first) + "/holds",
            pick with { version = 3, startsAt = start.AddHours(1) })).StatusCode);
        clock.Now = clock.Now.AddSeconds(599);
        Assert.Equal(HttpStatusCode.Conflict, (await Book(second, shift, start, "conflict")).StatusCode);
        clock.Now = clock.Now.AddSeconds(1);
        Assert.Equal(HttpStatusCode.Conflict, (await Book(second, shift, start, "conflict")).StatusCode);
        await Success(Book(second, shift, start));
        var late = await Post(manager, Path(first) + "/visits",
            new { version = 3, holdId, phone = Phone, clientConfirmed = true });
        Assert.Equal(HttpStatusCode.Gone, late.StatusCode);
        Assert.Equal(1, await db.Plans.CountAsync(p => p.Status == "confirmed"));
    }

    [Fact]
    public async Task ConfirmationChecksContactConsentRolesAndRetry()
    {
        await Setup();
        var start = clock.Now.AddDays(2);
        var shift = await Shift(start);
        var id = await Request();
        var pick = new { version = 2, shiftId = shift, startsAt = start };
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(director, Path(id) + "/holds", pick)).StatusCode);
        await Seed("other", StaffRole.Manager);
        using var other = await SignedIn("other");
        Assert.Equal(HttpStatusCode.NotFound, (await Post(other, Path(id) + "/holds", pick)).StatusCode);
        var hold = await Success(Post(manager, Path(id) + "/holds", pick));
        var confirm = new { version = 3, holdId = hold.GetProperty("holdId").GetGuid(), phone = Phone, clientConfirmed = true };
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Post(manager, Path(id) + "/visits", confirm with { clientConfirmed = false })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Post(manager, Path(id) + "/visits", confirm with { phone = "+79000000043" })).StatusCode);
        var close = new { version = 3, outcome = "withdrawn", confirmed = true };
        Assert.Equal(HttpStatusCode.Conflict, (await Post(manager, Path(id) + "/close", close)).StatusCode);
        clock.Now = clock.Now.AddSeconds(599);
        var booked = await Success(Post(manager, Path(id) + "/visits", confirm, "confirm"));
        var replay = await Success(Post(manager, Path(id) + "/visits", confirm, "confirm"));
        Assert.Equal(booked.GetRawText(), replay.GetRawText());
        Assert.Equal(2, await db.VisitReminders.CountAsync());
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(manager, Path(id) + "/close", close with { version = 4 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(manager, Path(id) + "/contacts",
            new { version = 4, result = "answered", identityConfirmed = true, closeAs = "consultation" })).StatusCode);
    }

    [Fact]
    public async Task MoveMaintainsOldPlanUntilConfirmationAndCancellationClearsReminders()
    {
        await Setup();
        var start = clock.Now.AddDays(2);
        var shift = await Shift(start);
        var id = await Request();
        var other = await Request();
        var booked = await Success(Book(id, shift, start));
        var visitId = booked.GetProperty("visitId").GetGuid();
        var move = new { version = 3, visitId, visitVersion = 1, shiftId = shift, startsAt = start.AddMinutes(15) };
        var pending = await Success(Post(manager, Path(id) + "/holds", move));
        Assert.Equal(2, await db.VisitReminders.CountAsync(r => !r.Cancelled));
        Assert.Equal(HttpStatusCode.Conflict, (await Book(other, shift, start.AddMinutes(30))).StatusCode);
        clock.Now = clock.Now.AddMinutes(10);
        var confirm = new { version = 4, visitId, visitVersion = 1, holdId = pending.GetProperty("holdId").GetGuid(),
            phone = Phone, clientConfirmed = true };
        Assert.Equal(HttpStatusCode.Gone, (await Post(manager, Path(id) + "/visits", confirm)).StatusCode);
        Assert.Equal(start, (await db.Plans.AsNoTracking().SingleAsync(p => p.Status == "confirmed")).StartsAt);
        var retry = await Success(Post(manager, Path(id) + "/holds", move with { version = 4 }));
        var moved = await Success(Post(manager, Path(id) + "/visits",
            confirm with { version = 5, holdId = retry.GetProperty("holdId").GetGuid() }));
        Assert.Equal(visitId, moved.GetProperty("visitId").GetGuid());
        Assert.Equal(2, moved.GetProperty("visitVersion").GetInt32());
        Assert.Equal(2, await db.VisitReminders.CountAsync(r => r.Cancelled));
        Assert.Equal(2, await db.VisitReminders.CountAsync(r => !r.Cancelled));
        var booking = await manager.GetFromJsonAsync<JsonElement>(Path(id) + "/booking");
        Assert.Equal(2, booking.GetProperty("reminders").GetArrayLength());
        await Success(Post(manager, Path(id) + "/visits/cancel",
            new { version = 6, visitId, visitVersion = 2, reason = "client_request", confirmed = true }));
        Assert.False(await db.VisitReminders.AnyAsync(r => !r.Cancelled));
        Assert.Equal("in_progress", (await db.Requests.SingleAsync(r => r.Id == id)).Status);
        Assert.Equal("open", (await db.ContactTasks.SingleAsync(t => t.RequestId == id)).Status);
        await Success(Book(other, shift, start));
    }

    [Fact]
    public async Task ResourceBlockReleasesHoldAndFlagsConfirmedVisit()
    {
        await Setup();
        var start = clock.Now.AddHours(4);
        var shift = await Shift(start);
        var first = await Request();
        var second = await Request();
        await Success(Book(first, shift, start));
        await Success(Post(manager, Path(second) + "/holds", new { version = 2, shiftId = shift, startsAt = start.AddHours(1) }));
        var block = await Success(Post(director, Calendar + "/blocks",
            new { kind = "bay", resource = "p1", startsAt = start, endsAt = start.AddHours(3), reason = "failure" }));
        Assert.Equal(1, block.GetProperty("released").GetInt32());
        Assert.Equal(1, block.GetProperty("atRiskVisits").GetArrayLength());
        Assert.True((await db.Plans.SingleAsync(p => p.Status == "confirmed")).AtRisk);
        var tasks = await Success(manager.GetAsync(Calendar + "/tasks"));
        Assert.Empty(tasks.GetProperty("checks").EnumerateArray());
        var problem = Assert.Single(tasks.GetProperty("reviews").EnumerateArray());
        Assert.Equal("failure", problem.GetProperty("reviewReason").GetString());
        Assert.Equal(1, await db.VisitReminders.CountAsync(r => !r.Cancelled));
        var slots = await manager.GetFromJsonAsync<JsonElement>($"{Path(second)}/slots?date={Day(start)}");
        Assert.Empty(slots.GetProperty("slots").EnumerateArray());
    }

    [Fact]
    public async Task SharedEquipmentIsHeldUntilReleaseAndReminderIsActionableOnlyOnce()
    {
        await Setup();
        var start = clock.Now.AddHours(4);
        var shift = await Shift(start, equipment: "scanner");
        var other = await Shift(start, "P2", await Seed("second", StaffRole.Master), "SCANNER");
        var first = await Request();
        var second = await Request();
        var hold = await Success(Post(manager, Path(first) + "/holds",
            new { version = 2, shiftId = shift, startsAt = start }));
        Assert.Equal(HttpStatusCode.Conflict, (await Book(second, other, start)).StatusCode);
        await Success(Post(manager, Path(first) + "/holds/release",
            new { version = 3, holdId = hold.GetProperty("holdId").GetGuid() }));
        await Success(Book(second, other, start));
        async Task<JsonElement> Calls() =>
            (await manager.GetFromJsonAsync<JsonElement>(Calendar + "/tasks")).GetProperty("calls");
        clock.Now = start.AddHours(-3).AddSeconds(-1);
        Assert.Empty((await Calls()).EnumerateArray());
        clock.Now = start.AddHours(-3);
        var call = Assert.Single((await Calls()).EnumerateArray());
        Assert.Equal(second, call.GetProperty("requestId").GetInt64());
        var input = new { version = 3, planId = call.GetProperty("planId").GetGuid(), hoursBefore = 3,
            callResult = "answered" };
        var path = Path(second) + "/visits/reminders";
        await Success(Post(manager, path, input));
        Assert.Empty((await Calls()).EnumerateArray());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(manager, path, input with { version = 4 })).StatusCode);
        var third = await Request();
        await Success(Book(third, await Shift(start, "P3"), start));
        Assert.Equal(1, await db.VisitReminders.CountAsync());
    }

    [Fact]
    public async Task AssignedMasterSeesNoPhoneAndOverrunBlocksCapacityUntilCleanupEnds()
    {
        await Setup();
        await Seed("second", StaffRole.Master);
        using var assigned = await SignedIn("master");
        using var other = await SignedIn("second");
        var start = clock.Now.AddHours(1);
        var shift = await Shift(start, cleanup: 15);
        var id = await Request();
        var next = await Request();
        var visitId = (await Success(Book(id, shift, start))).GetProperty("visitId").GetGuid();
        var url = $"{Calendar}?date={Day(start)}";
        var day = await assigned.GetFromJsonAsync<JsonElement>(url);
        Assert.DoesNotContain(Phone, day.GetRawText());
        Assert.Single(day.GetProperty("entries").EnumerateArray());
        Assert.Empty((await other.GetFromJsonAsync<JsonElement>(url)).GetProperty("entries").EnumerateArray());
        var facts = Path(id) + "/visits/facts";
        var arrival = new { version = 3, visitId, visitVersion = 1, fact = "arrival", confirmed = true };
        clock.Now = start;
        Assert.Equal(HttpStatusCode.NotFound, (await Post(other, facts, arrival)).StatusCode);
        await Success(Post(assigned, facts, arrival));
        clock.Now = start.AddMinutes(60);
        var check = new { version = 4, visitId, visitVersion = 2, decision = "no_show",
            absenceChecked = true, callResult = "no_answer" };
        Assert.Equal(HttpStatusCode.Conflict, (await Post(manager, Path(id) + "/visits/attendance", check)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Book(next, shift, start.AddMinutes(75))).StatusCode);
        await Success(Post(assigned, facts, new { version = 4, visitId, visitVersion = 2, fact = "released",
            confirmed = true, recipientChecked = true, abortReason = "no_authority" }));
        await Success(Book(next, shift, start.AddMinutes(75)));
    }

    [Fact]
    public async Task LateArrivalCannotTakeTimeFromNextVisitOrBeWrittenOffAsNoShow()
    {
        await Setup();
        using var assigned = await SignedIn("master");
        var start = clock.Now.AddHours(1);
        var shift = await Shift(start);
        var id = await Request();
        var next = await Request();
        var visitId = (await Success(Book(id, shift, start))).GetProperty("visitId").GetGuid();
        await Success(Book(next, shift, start.AddMinutes(30)));
        clock.Now = start.AddMinutes(15);
        var result = await Success(Post(assigned, Path(id) + "/visits/facts",
            new { version = 3, visitId, visitVersion = 1, fact = "arrival", confirmed = true }));
        Assert.True(result.GetProperty("awaitingResolution").GetBoolean());
        Assert.True(result.GetProperty("atRisk").GetBoolean());
        var check = new { version = 4, visitId, visitVersion = 2, decision = "no_show",
            absenceChecked = true, callResult = "no_answer" };
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(manager, Path(id) + "/visits/attendance", check)).StatusCode);
        await Success(Post(manager, Path(id) + "/visits", new
        {
            version = 4, visitId, visitVersion = 2, shiftId = shift, startsAt = start.AddMinutes(60),
            phone = Phone, clientConfirmed = true
        }));
        Assert.Equal(start.AddMinutes(30), (await db.Plans.SingleAsync(p => p.RequestId == next)).StartsAt);
    }

    [Fact]
    public async Task NoShowNeedsCallAndDoesNotReleaseAutomatically()
    {
        await Setup();
        var start = clock.Now.AddHours(1);
        var shift = await Shift(start);
        var id = await Request();
        var visitId = (await Success(Book(id, shift, start))).GetProperty("visitId").GetGuid();
        var check = new { version = 3, visitId, visitVersion = 1, decision = "no_show",
            absenceChecked = true, callResult = "no_answer" };
        var path = Path(id) + "/visits/attendance";
        clock.Now = start.AddSeconds(899);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(manager, path, check)).StatusCode);
        clock.Now = start.AddMinutes(15);
        var day = await manager.GetFromJsonAsync<JsonElement>($"{Calendar}?date={Day(start)}");
        Assert.True(day.GetProperty("entries")[0].GetProperty("plan").GetProperty("needsCall").GetBoolean());
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Post(manager, path, check with { absenceChecked = false })).StatusCode);
        var wait = new { check.version, visitId, check.visitVersion, decision = "wait",
            check.absenceChecked, check.callResult, nextCheckAt = start.AddMinutes(20) };
        await Success(Post(manager, path, wait));
        async Task<JsonElement> Checks() =>
            (await manager.GetFromJsonAsync<JsonElement>(Calendar + "/tasks")).GetProperty("checks");
        Assert.Empty((await Checks()).EnumerateArray());
        clock.Now = start.AddMinutes(20);
        Assert.Single((await Checks()).EnumerateArray());
        await Success(Post(manager, path, check with { version = 4, visitVersion = 2 }));
        Assert.Empty((await Checks()).EnumerateArray());
        Assert.Equal("no_show", (await db.Plans.SingleAsync()).Status);
    }
}
