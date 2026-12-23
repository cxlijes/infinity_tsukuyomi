using System.Net;
using System.Text.RegularExpressions;
using Infinity.Application;
using Infinity.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Infinity.Tests;

public class CrmTests : CalendarApiTest
{
    private const string Tasks = Staff + "/tasks/contacts";

    [Fact]
    public void EveryCrmRouteMatchesTheTypeScriptContract()
    {
        var routes = app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.StartsWith(Staff + "/") == true)
            .SelectMany(e => e.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods.Select(method =>
                method + " " + Regex.Replace(e.RoutePattern.RawText![Staff.Length..].TrimEnd('/'), @":\w+}", "}")));
        var contract = File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "contract.ts"));
        var clientRoutes = Regex.Matches(contract, @"'((?:GET|POST|PUT|PATCH|DELETE) /[^']+)'\s*:")
            .Select(m => m.Groups[1].Value).ToArray();
        Assert.NotEmpty(clientRoutes);
        Assert.Equal(clientRoutes.Order(), routes.Order());
    }

    [Fact]
    public async Task ContactsKeepOriginalDeadlineAndExcludeOtherManagersAndTomorrow()
    {
        await Setup();
        await Seed("other", StaffRole.Manager);
        using var other = await SignedIn("other");
        using var technician = await SignedIn("master");
        var id = await Request();
        var future = await Request();
        var tomorrow = new DateTimeOffset(clock.Now.UtcDateTime.Date.AddDays(1), TimeSpan.Zero);
        await db.ContactTasks.Where(t => t.RequestId == future)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.DueAt, tomorrow));
        var late = clock.Now.AddHours(-1);
        await db.ContactTasks.Where(t => t.RequestId == id)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.DueAt, late));
        await Success(Post(manager, Path(id) + "/contacts",
            new { version = 2, result = "no_answer", nextContactAt = tomorrow.AddHours(1) }));
        var open = await Success(manager.GetAsync(Tasks + "?status=overdue"));
        var row = Assert.Single(open.GetProperty("items").EnumerateArray());
        Assert.Equal(id, row.GetProperty("requestId").GetInt64());
        Assert.Equal(late, row.GetProperty("dueAt").GetDateTimeOffset());
        Assert.True(row.GetProperty("overdue").GetBoolean());
        Assert.Equal(1, open.GetProperty("counts").GetProperty("open").GetInt32());
        Assert.DoesNotContain(Phone, open.GetRawText());
        Assert.Empty((await Success(other.GetAsync(Tasks))).GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await technician.GetAsync(Tasks)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await director.GetAsync(Tasks)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.GetAsync(Tasks + "?status=other")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.GetAsync(Tasks + "?offset=-1")).StatusCode);
        await Success(Post(manager, Path(id) + "/contacts",
            new { version = 3, result = "answered", identityConfirmed = true, closeAs = "consultation" }));
        var done = await Success(manager.GetAsync(Tasks + "?status=completed"));
        Assert.Single(done.GetProperty("items").EnumerateArray());
        Assert.Equal(0, done.GetProperty("counts").GetProperty("open").GetInt32());
    }

    [Fact]
    public async Task WeekMatchesDayAndDoesNotDiscloseOtherAssignments()
    {
        await Setup();
        var id = await Request();
        var start = clock.Now.AddHours(2);
        await Success(Book(id, await Shift(start), start));
        var url = Calendar + "/week?date=" + Day(start);
        var days = await Success(manager.GetAsync(url));
        Assert.Equal(7, days.GetArrayLength());
        Assert.Equal(Day(start.AddDays(6)), days[6].GetProperty("date").GetString());
        var single = await Success(manager.GetAsync(Calendar + "?date=" + Day(start)));
        Assert.Equal(single.GetProperty("entries").GetRawText(), days[0].GetProperty("entries").GetRawText());
        using var technician = await SignedIn("master");
        var assigned = await Success(technician.GetAsync(url));
        Assert.Single(assigned[0].GetProperty("entries").EnumerateArray());
        Assert.DoesNotContain(Phone, assigned.GetRawText());
        await Seed("second", StaffRole.Master);
        using var other = await SignedIn("second");
        var hidden = await Success(other.GetAsync(url));
        Assert.All(hidden.EnumerateArray(), day => Assert.Empty(day.GetProperty("entries").EnumerateArray()));
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.GetAsync(Calendar + "/week?date=9999-12-31")).StatusCode);
    }

    [Fact]
    public void StudioDayUsesLocalBoundariesAcrossClockChanges()
    {
        var studio = new StudioTime("Europe/Berlin");
        Assert.Equal(TimeSpan.FromHours(23), studio.StartOfDay(new(2026, 3, 30)) - studio.StartOfDay(new(2026, 3, 29)));
        Assert.Equal(TimeSpan.FromHours(25), studio.StartOfDay(new(2026, 10, 26)) - studio.StartOfDay(new(2026, 10, 25)));
    }
}
