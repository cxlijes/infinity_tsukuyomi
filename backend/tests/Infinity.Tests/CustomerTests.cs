using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Infinity.Domain;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Tests;

public class CustomerTests : StaffApiTest
{
    private const string Phone = "+79000000042";
    private const string Search = Staff + "/customers/search";

    private async Task<long> Intake()
    {
        client.DefaultRequestHeaders.Remove("Idempotency-Key");
        client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var body = new { intent = "consultation", phone = Phone, vehicleText = "GLE",
            consent = new { accepted = true, revision = "test-v1" } };
        (await client.PostAsJsonAsync("/api/v1/web/requests", body)).EnsureSuccessStatusCode();
        return await db.Requests.MaxAsync(r => r.Id);
    }

    private static string Path(long id) => $"{Staff}/requests/{id}";
    private static Task<HttpResponseMessage> Send(HttpClient http, long id, string action, object body,
        string? key = null)
    {
        var method = action is "customer" or "vehicle" or "vehicles/edit" ? HttpMethod.Put : HttpMethod.Post;
        var path = action == "vehicles/edit" ? "vehicles" : action;
        var message = new HttpRequestMessage(method, $"{Path(id)}/{path}") { Content = JsonContent.Create(body) };
        message.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        return http.SendAsync(message);
    }

    private async Task<HttpClient> Manager(string login = "manager", string group = "main")
    {
        await Seed(login, StaffRole.Manager, group);
        return await SignedIn(login);
    }

    private async Task<long> Take(HttpClient manager)
    {
        var id = await Intake();
        (await Send(manager, id, "assignment", new { version = 1 })).EnsureSuccessStatusCode();
        return id;
    }

    [Fact]
    public async Task ExistingRequestsWithSamePhoneMigrateSeparately()
    {
        await db.Database.MigrateAsync("20261214110012_StaffAccess");
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO "Requests" ("Version","Status","Source","ReplyVia","AcceptedAt","Intent","Phone",
                                    "ConsentRevision","VehicleText","VariantIds")
            SELECT 1,'new','web','phone',now(),'consultation','+79000000042','test-v1','GLE',ARRAY[]::text[]
            FROM generate_series(1,2)
            """);
        await db.Database.MigrateAsync();
        Assert.Equal(2, await db.Requests.Select(r => r.CustomerId).Distinct().CountAsync());
        Assert.Equal(2, await db.CustomerContacts.CountAsync(c => c.Phone == Phone && c.VerifiedAt == null));
        Assert.Empty(await db.Vehicles.ToListAsync());
    }

    [Fact]
    public async Task SearchReturnsMasksAndAssignmentIsExclusive()
    {
        var first = await Intake();
        await Intake();
        var due = (await db.ContactTasks.AsNoTracking().SingleAsync(t => t.RequestId == first)).DueAt;
        using var a = await Manager();
        using var b = await Manager("second");
        using var outside = await Manager("outside", "other");
        await Seed("master", StaffRole.Master);
        using var master = await SignedIn("master");
        var query = new { phone = "8 (900) 000-00-42" };
        var results = await (await a.PostAsJsonAsync(Search, query)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, results.GetProperty("requests").GetArrayLength());
        Assert.DoesNotContain(Phone, results.ToString());
        Assert.DoesNotContain("GLE", results.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await master.PostAsJsonAsync(Search, query)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.GetAsync(Path(first) + "/customer")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(outside, first, "assignment", new { version = 1 })).StatusCode);
        var responses = await Task.WhenAll(Send(a, first, "assignment", new { version = 1 }),
            Send(b, first, "assignment", new { version = 1 }));
        Assert.Single(responses, r => r.IsSuccessStatusCode);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        var loser = responses[0].IsSuccessStatusCode ? b : a;
        Assert.Equal(HttpStatusCode.NotFound, (await loser.GetAsync(Path(first) + "/customer")).StatusCode);
        var assigned = await db.Requests.SingleAsync(r => r.Id == first);
        var task = await db.ContactTasks.SingleAsync(t => t.RequestId == first);
        Assert.NotNull(assigned.AssignedManagerId);
        Assert.Equal(assigned.AssignedManagerId, task.AssignedManagerId);
        Assert.Equal(due, task.DueAt);
    }

    [Fact]
    public async Task ReplacingPhoneEndsOnlyThisContactAndDoesNotMutateWebSubmission()
    {
        using var manager = await Manager();
        var id = await Take(manager);
        var other = await Take(manager);
        var edit = new { version = 2, customerVersion = 1, name = "Пётр", phone = "8 (900) 000-00-43",
            contactConfirmed = true, reason = "customer_request" };
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Send(manager, id, "customer", edit with { contactConfirmed = false })).StatusCode);
        (await Send(manager, id, "customer", edit, "replace")).EnsureSuccessStatusCode();
        (await Send(manager, id, "customer", edit, "replace")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await Send(manager, id, "customer", edit)).StatusCode);
        var card = await manager.GetFromJsonAsync<JsonElement>(Path(id) + "/customer");
        Assert.Equal("Пётр", card.GetProperty("customer").GetProperty("name").GetString());
        Assert.Equal("+79000000043", card.GetProperty("contact").GetProperty("phone").GetString());
        Assert.Contains("+79000000043", await manager.GetStringAsync(Path(id) + "/contact"));
        Assert.Contains(Phone, await manager.GetStringAsync(Path(other) + "/contact"));
        Assert.Equal(Phone, (await db.Requests.SingleAsync(r => r.Id == id)).Phone);
        Assert.Equal(1, await db.CustomerContacts.CountAsync(c => c.EndedAt != null));
        Assert.Equal(1, await db.CustomerContacts.CountAsync(c => c.VerifiedAt != null));
        Assert.Equal(2, await db.Customers.CountAsync());
        Assert.DoesNotContain("7900000", JsonSerializer.Serialize(await db.AccessEvents.ToListAsync()));
    }

    [Fact]
    public async Task VehiclesRequireExplicitLinksAndSupportSafeRetries()
    {
        using var manager = await Manager();
        var id = await Take(manager);
        var other = await Take(manager);
        var add = new { version = 2, model = "GLE", year = 2021, authorityConfirmed = true };
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Send(manager, id, "vehicles", add with { year = 1700 })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Send(manager, id, "vehicles", add with { authorityConfirmed = false })).StatusCode);
        var attempts = await Task.WhenAll(Send(manager, id, "vehicles", add, "add"),
            Send(manager, id, "vehicles", add, "add"));
        Assert.All(attempts, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(await attempts[0].Content.ReadAsStringAsync(), await attempts[1].Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict,
            (await Send(manager, id, "vehicles", add with { year = 2022 }, "add")).StatusCode);
        var car = (await db.Vehicles.AsNoTracking().SingleAsync()).Id;
        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(manager, other, "vehicle", new { version = 2, vehicleId = car })).StatusCode);
        var edit = new { version = 3, vehicleId = car, vehicleVersion = 1, model = "GLE 450", year = 2021,
            distinguishingFeatures = "Синий", reason = "correction" };
        (await Send(manager, id, "vehicles/edit", edit)).EnsureSuccessStatusCode();
        Assert.Contains("GLE 450", await manager.GetStringAsync(Path(id) + "/customer"));
        Assert.DoesNotContain("GLE 450", await manager.GetStringAsync(Path(other) + "/customer"));
        var share = new { version = 2, sourceRequestId = id, vehicleId = car, authorityConfirmed = true };
        (await Send(manager, other, "vehicles/link", share)).EnsureSuccessStatusCode();
        var end = new { version = 4, vehicleId = car, reason = "sold" };
        (await Send(manager, id, "vehicles/end", end)).EnsureSuccessStatusCode();
        Assert.Equal(1, await db.CustomerVehicles.CountAsync(l => l.EndedAt != null));
        Assert.DoesNotContain("GLE 450", await manager.GetStringAsync(Path(id) + "/customer"));
        Assert.Contains("GLE 450", await manager.GetStringAsync(Path(other) + "/customer"));
        Assert.Null((await db.Requests.SingleAsync(r => r.Id == id)).VehicleId);
    }

    [Fact]
    public async Task ReassignmentRevokesCardAccessAndCommandReplay()
    {
        using var first = await Manager();
        using var second = await Manager("second");
        var id = await Take(first);
        var other = await Take(second);
        var add = new { version = 2, model = "GLE", authorityConfirmed = true };
        (await Send(first, id, "vehicles", add, "owned")).EnsureSuccessStatusCode();
        var vehicleId = (await db.Vehicles.SingleAsync()).Id;
        var link = new { version = 2, sourceRequestId = id, vehicleId, authorityConfirmed = true };
        Assert.Equal(HttpStatusCode.NotFound, (await Send(second, other, "vehicles/link", link)).StatusCode);
        var newOwner = (await db.Users.SingleAsync(u => u.UserName == "second")).Id;
        await db.Requests.Where(r => r.Id == id).ExecuteUpdateAsync(q => q.SetProperty(r => r.AssignedManagerId, newOwner));
        Assert.Equal(HttpStatusCode.NotFound, (await first.GetAsync(Path(id) + "/customer")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(first, id, "vehicles", add, "owned")).StatusCode);
        Assert.Single(await db.CustomerVehicles.ToListAsync());
        Assert.Single(await db.CustomerCommands.Where(c => c.VehicleId == vehicleId).ToListAsync());
    }

    [Fact]
    public async Task ConfirmedReturningCustomerCanSelectAmongMultipleCars()
    {
        using var manager = await Manager();
        var first = await Take(manager);
        var second = await Take(manager);
        var customer = (await db.Requests.AsNoTracking().SingleAsync(r => r.Id == first)).CustomerId;
        var link = new { version = 2, sourceRequestId = first, customerId = customer, identityConfirmed = true };
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Send(manager, second, "customer/link", link with { identityConfirmed = false })).StatusCode);
        (await Send(manager, second, "customer/link", link)).EnsureSuccessStatusCode();
        var add = new { version = 2, model = "GLE", authorityConfirmed = true };
        (await Send(manager, first, "vehicles", add)).EnsureSuccessStatusCode();
        var car = (await db.Vehicles.SingleAsync()).Id;
        (await Send(manager, second, "vehicles", add with { version = 3 })).EnsureSuccessStatusCode();
        var card = await manager.GetFromJsonAsync<JsonElement>(Path(second) + "/customer");
        Assert.Equal(2, card.GetProperty("vehicles").GetArrayLength());
        (await Send(manager, second, "vehicle", new { version = 4, vehicleId = car })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await Send(manager, first, "vehicles/end",
            new { version = 3, vehicleId = car, reason = "sold" })).StatusCode);
        Assert.Equal(1, await db.Requests.Select(r => r.CustomerId).Distinct().CountAsync());
        Assert.Equal(2, await db.CustomerContacts.CountAsync(c => c.CustomerId == customer && c.EndedAt == null));
        var edit = new { version = 3, customerVersion = 2, name = "Пётр", phone = Phone,
            contactConfirmed = false, reason = "correction" };
        (await Send(manager, first, "customer", edit)).EnsureSuccessStatusCode();
        var stale = edit with { version = 5, name = "Иван" };
        Assert.Equal(HttpStatusCode.Conflict, (await Send(manager, second, "customer", stale)).StatusCode);
        Assert.Equal("Пётр", (await db.Customers.SingleAsync(c => c.Id == customer)).Name);
    }
}
