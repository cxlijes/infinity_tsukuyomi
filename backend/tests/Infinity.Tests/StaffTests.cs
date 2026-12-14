using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Infinity.Tests;

public class StaffTests : ApiTest
{
    private const string Staff = "/api/v1/staff";
    private const string Auth = Staff + "/auth";
    private const string Employees = Staff + "/employees";
    private const string Password = "Only-In-Tests!123";

    private async Task<Guid> Seed(string login, StaffRole role, string group = "main")
    {
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<StaffUser>>();
        var user = new StaffUser { UserName = login, Role = role, GroupCode = group };
        Assert.True((await users.CreateAsync(user, Password)).Succeeded);
        return user.Id;
    }

    private static async Task Csrf(HttpClient http)
    {
        var csrf = await http.GetFromJsonAsync<JsonElement>(Auth + "/csrf");
        http.DefaultRequestHeaders.Remove("X-CSRF-Token");
        http.DefaultRequestHeaders.Add("X-CSRF-Token", csrf.GetProperty("token").GetString());
    }

    private static Task<HttpResponseMessage> Login(HttpClient http, string userName, string password = Password) =>
        http.PostAsJsonAsync(Auth + "/login", new { userName, password });

    private async Task<HttpClient> SignedIn(string name)
    {
        var http = app.CreateClient();
        await Csrf(http);
        var response = await Login(http, name);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("password", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        await Csrf(http);
        return http;
    }

    [Fact]
    public async Task PublicSessionCannotAccessStaffAndCsrfIsBoundToLogin()
    {
        await Seed("manager", StaffRole.Manager);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Auth + "/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Login(client, "manager")).StatusCode);
        await Csrf(client);
        var login = await Login(client, "manager");
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var cookie = login.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("staff_session="));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync(Auth + "/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Auth + "/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Employees)).StatusCode);
        await Csrf(client);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync(Auth + "/logout", null)).StatusCode);
        using var replay = app.CreateClient();
        replay.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.GetAsync(Auth + "/me")).StatusCode);
        Assert.Empty(await db.StaffSessions.ToListAsync());
    }

    [Fact]
    public async Task DirectorManagesEmployeesAndRevokesSessions()
    {
        var own = await Seed("director", StaffRole.Director);
        using var admin = await SignedIn("director");
        var employee = new { userName = "test", password = Password, role = "Manager", groupCode = "main" };
        var created = await admin.PostAsJsonAsync(Employees, employee);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(Employees, employee)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await admin.PostAsJsonAsync(Employees, employee with { userName = "invalid", role = "0" })).StatusCode);
        Assert.DoesNotContain("password", await admin.GetStringAsync(Employees), StringComparison.OrdinalIgnoreCase);
        using var manager = await SignedIn("test");
        var changed = new { role = "Master", groupCode = "second", enabled = true };
        Assert.Equal(HttpStatusCode.Forbidden,
            (await manager.PutAsJsonAsync($"{Employees}/{own}/access", changed)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await admin.PutAsJsonAsync($"{Employees}/{own}/access", changed)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await admin.PutAsJsonAsync($"{Employees}/{id}/access", changed)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await manager.GetAsync(Auth + "/me")).StatusCode);
        using var master = await SignedIn("test");
        Assert.Contains("Master", await master.GetStringAsync(Auth + "/me"));
        Assert.Equal(HttpStatusCode.OK,
            (await admin.PutAsJsonAsync($"{Employees}/{id}/access", changed with { enabled = false })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await master.GetAsync(Auth + "/me")).StatusCode);
        await Csrf(client);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(client, "test")).StatusCode);
        Assert.Equal(2, await db.AccessEvents.CountAsync(e => e.Action == "employee_access" && e.Allowed));
    }

    [Fact]
    public async Task PhoneVisibilityFollowsAssignmentAndGroup()
    {
        var managerId = await Seed("manager", StaffRole.Manager);
        var another = await Seed("another", StaffRole.Manager);
        await Seed("outside", StaffRole.Manager, "other");
        await Seed("master", StaffRole.Master);
        await Seed("director", StaffRole.Director);
        const string phone = "+79000000042";
        var request = new { intent = "consultation", phone, consent = new { accepted = true, revision = "test-v1" } };
        (await client.PostAsJsonAsync("/api/v1/web/requests", request)).EnsureSuccessStatusCode();
        var id = (await db.Requests.AsNoTracking().SingleAsync()).Id;
        var path = $"{Staff}/requests/{id}/contact";
        using var manager = await SignedIn("manager");
        using var outside = await SignedIn("outside");
        using var master = await SignedIn("master");
        using var director = await SignedIn("director");
        var masked = await manager.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal("••••42", masked.GetProperty("phone").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await outside.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await director.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await director.PostAsJsonAsync(path, new { reason = "" })).StatusCode);
        var reviewed = await director.PostAsJsonAsync(path, new { reason = "complaint" });
        Assert.Equal(phone, (await reviewed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("phone").GetString());
        await db.Requests.ExecuteUpdateAsync(q => q.SetProperty(r => r.AssignedManagerId, managerId));
        Assert.Equal(phone, (await manager.GetFromJsonAsync<JsonElement>(path)).GetProperty("phone").GetString());
        await db.Requests.ExecuteUpdateAsync(q => q.SetProperty(r => r.AssignedManagerId, another));
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(path)).StatusCode);
        var audit = await db.AccessEvents.ToListAsync();
        Assert.Contains(audit, e => e.ActorRole == "Master" && !e.Allowed);
        Assert.Contains(audit, e => e.Reason == "complaint" && e.Allowed);
        Assert.DoesNotContain(phone, JsonSerializer.Serialize(audit));
        Assert.DoesNotContain(Password, JsonSerializer.Serialize(audit));
    }

    [Fact]
    public async Task PasswordChangeEndsAllSessions()
    {
        await Seed("master", StaffRole.Master);
        using var first = await SignedIn("master");
        using var second = await SignedIn("master");
        var change = new { currentPassword = Password, newPassword = "Changed-Only-In-Tests!123" };
        var response = await first.PostAsJsonAsync(Auth + "/password", change);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await second.GetAsync(Auth + "/me")).StatusCode);
        await Csrf(client);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(client, "master")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(client, "master", change.newPassword)).StatusCode);
    }

    [Fact]
    public async Task ExpiredServerSessionRejectsAnOtherwiseValidCookie()
    {
        var id = await Seed("master", StaffRole.Master);
        using var master = await SignedIn("master");
        await db.StaffSessions.Where(s => s.UserId == id)
            .ExecuteUpdateAsync(q => q.SetProperty(s => s.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await master.GetAsync(Auth + "/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await master.GetAsync("/api/v1/catalog")).StatusCode);
    }

    [Fact]
    public async Task DirectorsCannotSimultaneouslyRemoveAllDirectors()
    {
        var a = await Seed("first", StaffRole.Director);
        var b = await Seed("second", StaffRole.Director);
        using var first = await SignedIn("first");
        using var second = await SignedIn("second");
        var inactive = new { role = "Director", groupCode = "main", enabled = false };
        var responses = await Task.WhenAll(
            first.PutAsJsonAsync($"{Employees}/{b}/access", inactive),
            second.PutAsJsonAsync($"{Employees}/{a}/access", inactive));
        Assert.Single(responses, r => r.IsSuccessStatusCode);
        Assert.Single(responses, r => r.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized);
        Assert.Equal(1, await db.Users.CountAsync(u => u.Enabled && u.Role == StaffRole.Director));
    }

    [Fact]
    public async Task FailedLoginsTriggerLockout()
    {
        await Seed("manager", StaffRole.Manager);
        await Csrf(client);
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await Login(client, "manager", "incorrect")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(client, "manager")).StatusCode);
        Assert.True((await db.Users.SingleAsync()).LockoutEnd > DateTimeOffset.UtcNow);
        Assert.Empty(await db.StaffSessions.ToListAsync());
    }
}
