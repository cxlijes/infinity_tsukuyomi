using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Infinity.Application;
using Infinity.Domain;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Tests;

public class RequestWorkflowTests : StaffApiTest
{
    private const string Queue = Staff + "/requests";
    private const string Phone = "+79000000042";

    private async Task<HttpClient> Employee(string name, StaffRole role = StaffRole.Manager, string group = "main")
    {
        await Seed(name, role, group);
        return await SignedIn(name);
    }

    private async Task<long> Intake(HttpClient? owner = null)
    {
        client.DefaultRequestHeaders.Remove("Idempotency-Key");
        client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var draft = new { intent = "estimate", phone = Phone, name = "Client", serviceId = "ppf",
            variantIds = new[] { "front" }, comment = "Private comment",
            consent = new { accepted = true, revision = "test-v1" } };
        (await client.PostAsJsonAsync("/api/v1/web/requests", draft)).EnsureSuccessStatusCode();
        var id = await db.Requests.MaxAsync(r => r.Id);
        if (owner != null) (await Send(owner, id, "assignment", new { version = 1 })).EnsureSuccessStatusCode();
        return id;
    }

    private static Task<HttpResponseMessage> Send(HttpClient http, long id, string action, object data, string? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"{Queue}/{id}/{action}") { Content = JsonContent.Create(data) };
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        return http.SendAsync(request);
    }

    [Fact]
    public void DeadlineIsInclusive()
    {
        var due = DateTimeOffset.UtcNow;
        Assert.False(RequestWorkflow.IsLate(due, due, due.AddHours(2)));
        Assert.True(RequestWorkflow.IsLate(due, due.AddTicks(1), due.AddHours(2)));
        Assert.True(RequestWorkflow.IsLate(due, null, due.AddSeconds(1)));
    }

    [Fact]
    public async Task QueueIsScopedMaskedAndSortedByDeadline()
    {
        using var a = await Employee("first");
        using var b = await Employee("second");
        using var outside = await Employee("outside", group: "other");
        using var master = await Employee("master", StaffRole.Master);
        var pending = await Intake();
        var late = await Intake(a);
        await Intake(b);
        await db.ContactTasks.Where(t => t.RequestId == late)
            .ExecuteUpdateAsync(q => q.SetProperty(t => t.DueAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        var page = await a.GetFromJsonAsync<JsonElement>(Queue + "?limit=1");
        var counts = page.GetProperty("counts");
        Assert.Equal(2, counts.GetProperty("active").GetInt32());
        Assert.Equal(1, counts.GetProperty("new").GetInt32());
        Assert.Equal(1, counts.GetProperty("in_progress").GetInt32());
        var filtered = await a.GetFromJsonAsync<JsonElement>(Queue + "?overdueOnly=true&status=new");
        Assert.Equal(1, filtered.GetProperty("counts").GetProperty("active").GetInt32());
        Assert.Empty(filtered.GetProperty("items").EnumerateArray());
        Assert.True(page.GetProperty("hasMore").GetBoolean());
        var row = page.GetProperty("items")[0];
        Assert.Equal(late, row.GetProperty("requestId").GetInt64());
        Assert.True(row.GetProperty("overdue").GetBoolean());
        Assert.Equal("••••42", row.GetProperty("maskedPhone").GetString());
        Assert.DoesNotContain("Private comment", page.ToString());
        Assert.DoesNotContain(Phone, page.ToString());
        var rest = await a.GetFromJsonAsync<JsonElement>(Queue + "?offset=1");
        Assert.Equal(1, rest.GetProperty("items").GetArrayLength());
        Assert.Equal(pending, rest.GetProperty("items")[0].GetProperty("requestId").GetInt64());
        Assert.Equal(0, (await outside.GetFromJsonAsync<JsonElement>(Queue)).GetProperty("items").GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync(Queue)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"{Queue}/{late}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.GetAsync($"{Queue}/{pending}")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await a.GetAsync(Queue + "?limit=500")).StatusCode);
        var detail = await a.GetFromJsonAsync<JsonElement>($"{Queue}/{late}");
        Assert.True(detail.GetProperty("firstReplyLate").GetBoolean());
        Assert.Equal("front", detail.GetProperty("variantIds")[0].GetString());
    }

    [Fact]
    public async Task TransferKeepsDeadlineAndImmediatelyChangesAccess()
    {
        using var a = await Employee("a");
        using var b = await Employee("b");
        var other = await Seed("other", StaffRole.Manager, "other");
        var target = await db.Users.Where(u => u.UserName == "b").Select(u => u.Id).SingleAsync();
        var id = await Intake(a);
        var original = await db.ContactTasks.AsNoTracking().SingleAsync();
        var change = new { version = 2, managerId = target, reason = "shift" };
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Send(a, id, "transfer", change with { managerId = other })).StatusCode);
        var response = await Send(a, id, "transfer", change, "transfer");
        response.EnsureSuccessStatusCode();
        Assert.Equal(await response.Content.ReadAsStringAsync(),
            await (await Send(a, id, "transfer", change, "transfer")).Content.ReadAsStringAsync());
        var current = await db.ContactTasks.SingleAsync();
        Assert.Equal(original.Id, current.Id);
        Assert.Equal(original.DueAt, current.DueAt);
        Assert.Equal(target, current.AssignedManagerId);
        Assert.Equal(target, (await db.Requests.SingleAsync()).AssignedManagerId);
        Assert.Equal(HttpStatusCode.NotFound, (await a.GetAsync($"{Queue}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.GetAsync($"{Queue}/{id}/customer")).StatusCode);
        Assert.Contains("TransferRequest", await b.GetStringAsync($"{Queue}/{id}"));
    }

    [Fact]
    public async Task MissedCallThenConsultationCompletesOneTaskOnlyOnce()
    {
        using var manager = await Employee("a");
        var id = await Intake(manager);
        var missed = new { version = 2, result = "no_answer", nextContactAt = DateTimeOffset.UtcNow.AddHours(1) };
        var task = await db.ContactTasks.AsNoTracking().SingleAsync();
        (await Send(manager, id, "contacts", missed)).EnsureSuccessStatusCode();
        var open = await db.ContactTasks.AsNoTracking().SingleAsync();
        Assert.Equal(task.Id, open.Id);
        Assert.Equal("open", open.Status);
        Assert.Equal(task.DueAt, open.DueAt);
        Assert.NotNull(open.NextAttemptAt);
        var finish = new { version = 3, result = "answered", identityConfirmed = true, closeAs = "consultation" };
        var results = await Task.WhenAll(Send(manager, id, "contacts", finish, "same"),
            Send(manager, id, "contacts", finish, "same"));
        Assert.All(results, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(1, await db.Events.CountAsync(e => e.Outcome == "answered"));
        Assert.Equal("completed", (await db.ContactTasks.SingleAsync()).Status);
        Assert.Equal("consultation", (await db.Requests.SingleAsync()).CloseOutcome);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Send(manager, id, "notes", new { version = 4, text = "late" })).StatusCode);
        var closed = await manager.GetFromJsonAsync<JsonElement>(Queue + "?status=closed");
        Assert.Equal(1, closed.GetProperty("items").GetArrayLength());
        Assert.False(closed.GetProperty("items")[0].GetProperty("overdue").GetBoolean());
        var detail = await manager.GetFromJsonAsync<JsonElement>($"{Queue}/{id}");
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("task").ValueKind);
        Assert.Equal(JsonValueKind.String, detail.GetProperty("firstReplyAt").ValueKind);
    }

    [Fact]
    public async Task AnswerSchedulesFollowUpAndCloseCancelsOnlyOpenTask()
    {
        using var manager = await Employee("a");
        var id = await Intake(manager);
        var call = new { version = 2, result = "answered", identityConfirmed = true,
            nextContactAt = DateTimeOffset.UtcNow.AddDays(1) };
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Send(manager, id, "contacts", call with { identityConfirmed = false })).StatusCode);
        (await Send(manager, id, "contacts", call)).EnsureSuccessStatusCode();
        Assert.Equal(2, await db.ContactTasks.CountAsync());
        Assert.Equal("follow_up", (await db.ContactTasks.SingleAsync(t => t.Status == "open")).Kind);
        var close = new { version = 3, outcome = "declined", confirmed = true };
        (await Send(manager, id, "close", close)).EnsureSuccessStatusCode();
        Assert.Equal(1, await db.ContactTasks.CountAsync(t => t.Status == "completed"));
        Assert.Equal(1, await db.ContactTasks.CountAsync(t => t.Status == "cancelled"));
        Assert.Equal(0, await db.ContactTasks.CountAsync(t => t.Status == "open"));
    }

    [Fact]
    public async Task NotesDoNotLeakAndOnlyOneConcurrentChangeSucceeds()
    {
        using var manager = await Employee("a");
        using var director = await Employee("director", StaffRole.Director);
        var id = await Intake(manager);
        var note = new { version = 2, text = "Internal only" };
        var responses = await Task.WhenAll(Send(manager, id, "notes", note), Send(manager, id, "notes", note));
        Assert.Single(responses, r => r.IsSuccessStatusCode);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Contains(note.text, await manager.GetStringAsync($"{Queue}/{id}"));
        Assert.DoesNotContain(note.text, await client.GetStringAsync("/api/v1/web/submission"));
        Assert.DoesNotContain(note.text, JsonSerializer.Serialize(await db.AccessEvents.ToListAsync()));
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Send(director, id, "review", new { reason = "" })).StatusCode);
        var review = await Send(director, id, "review", new { reason = "complaint" });
        Assert.Contains(note.text, await review.Content.ReadAsStringAsync());
        Assert.DoesNotContain(Phone, await director.GetStringAsync(Queue + "/summary"));
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(director, id, "notes", note)).StatusCode);
    }

    [Fact]
    public async Task WrongNumberStopsCallsAndRequiresManualClosure()
    {
        using var manager = await Employee("a");
        using var director = await Employee("director", StaffRole.Director);
        var id = await Intake(manager);
        var close = new { version = 2, outcome = "no_contact", confirmed = true };
        Assert.Equal(HttpStatusCode.Conflict, (await Send(director, id, "close", close)).StatusCode);
        var bad = new { version = 2, result = "wrong_number", nextContactAt = DateTimeOffset.UtcNow.AddHours(1) };
        (await Send(manager, id, "contacts", bad)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync($"{Queue}/{id}/contact")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(manager, id, "contacts", bad with { version = 3 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(manager, id, "close", close with { version = 3 })).StatusCode);
        (await Send(director, id, "close", close with { version = 3 })).EnsureSuccessStatusCode();
        Assert.Equal("cancelled", (await db.ContactTasks.SingleAsync()).Status);
    }

    [Fact]
    public async Task ReplacingWrongNumberRequiresTryingNewContactBeforeNoContactClosure()
    {
        using var manager = await Employee("a");
        using var director = await Employee("director", StaffRole.Director);
        var id = await Intake(manager);
        var failed = new { version = 2, result = "wrong_number", nextContactAt = DateTimeOffset.UtcNow.AddHours(1) };
        (await Send(manager, id, "contacts", failed)).EnsureSuccessStatusCode();
        manager.DefaultRequestHeaders.Add("Idempotency-Key", "repair");
        var replacement = new { version = 3, customerVersion = 1, phone = "+79000000043",
            contactConfirmed = true, name = "Client", reason = "correction" };
        (await manager.PutAsJsonAsync($"{Queue}/{id}/customer", replacement)).EnsureSuccessStatusCode();
        var close = new { version = 4, outcome = "no_contact", confirmed = true };
        Assert.Equal(HttpStatusCode.Conflict, (await Send(director, id, "close", close)).StatusCode);
        Assert.Contains(replacement.phone, await manager.GetStringAsync($"{Queue}/{id}/contact"));
        Assert.Null((await db.ContactTasks.SingleAsync()).NextAttemptAt);
    }

    [Fact]
    public async Task DirectorCanMarkVerifiedDuplicateWithoutMergingCustomers()
    {
        using var director = await Employee("director", StaffRole.Director);
        var primary = await Intake();
        var duplicate = await Intake();
        var close = new { version = 1, outcome = "duplicate", duplicateOfId = primary, confirmed = true };
        Assert.Equal(HttpStatusCode.Conflict,
            (await Send(director, duplicate, "close", close with { duplicateOfId = duplicate })).StatusCode);
        (await Send(director, duplicate, "close", close)).EnsureSuccessStatusCode();
        Assert.Equal(primary, (await db.Requests.SingleAsync(r => r.Id == duplicate)).DuplicateOfId);
        Assert.Equal(2, await db.Customers.CountAsync());
        Assert.Equal(primary, (await db.ContactTasks.SingleAsync(t => t.Status == "open")).RequestId);
    }
}
