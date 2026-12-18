using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Infinity.Tests;

public abstract class StaffApiTest : ApiTest
{
    protected const string Staff = "/api/v1/staff";
    protected const string Auth = Staff + "/auth";
    protected const string Employees = Staff + "/employees";
    protected const string Password = "Only-In-Tests!123";

    protected async Task<Guid> Seed(string login, StaffRole role, string group = "main")
    {
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<StaffUser>>();
        var user = new StaffUser { UserName = login, Role = role, GroupCode = group };
        Assert.True((await users.CreateAsync(user, Password)).Succeeded);
        return user.Id;
    }

    protected static async Task Csrf(HttpClient http)
    {
        var csrf = await http.GetFromJsonAsync<JsonElement>(Auth + "/csrf");
        http.DefaultRequestHeaders.Remove("X-CSRF-Token");
        http.DefaultRequestHeaders.Add("X-CSRF-Token", csrf.GetProperty("token").GetString());
    }

    protected static Task<HttpResponseMessage> Login(HttpClient http, string userName, string password = Password) =>
        http.PostAsJsonAsync(Auth + "/login", new { userName, password });

    protected async Task<HttpClient> SignedIn(string name)
    {
        var http = app.CreateClient();
        await Csrf(http);
        var response = await Login(http, name);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("password", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        await Csrf(http);
        return http;
    }
}
