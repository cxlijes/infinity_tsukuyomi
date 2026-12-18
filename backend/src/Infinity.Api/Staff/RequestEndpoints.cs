using System.Security.Claims;
using Infinity.Application;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Api.Staff;

internal static class RequestEndpoints
{
    internal static void MapRequests(this RouteGroupBuilder staff)
    {
        var requests = staff.MapGroup("/requests");
        var managers = requests.MapGroup("").RequireAuthorization(p => p.RequireRole(StaffSecurity.Manager));
        var directors = requests.MapGroup("").RequireAuthorization(p => p.RequireRole(StaffSecurity.Director));
        var supervisors = requests.MapGroup("").RequireAuthorization(p =>
            p.RequireRole(StaffSecurity.Manager, StaffSecurity.Director));

        managers.MapGet("/", ([AsParameters] QueueFilter filter, ClaimsPrincipal actor,
            RequestQueries queries, CancellationToken ct) => queries.Queue(filter, actor, null, ct));
        managers.MapGet("/{id:long}", (long id, long? beforeEventId, ClaimsPrincipal actor,
            RequestQueries queries, CancellationToken ct) => queries.Detail(id, beforeEventId, actor, null, ct));
        managers.MapGet("/managers", async (ClaimsPrincipal actor, StudioDb db, CancellationToken ct) =>
        {
            var group = actor.FindFirstValue("group");
            return await db.Users.Where(u => u.GroupCode == group && u.Enabled && u.Role == StaffRole.Manager)
                .OrderBy(u => u.UserName).Select(u => new { u.Id, u.UserName }).ToListAsync(ct);
        });
        directors.MapGet("/summary", (RequestQueries queries, CancellationToken ct) => queries.Summary(ct));
        directors.MapPost("/review", (ContactReason input, [AsParameters] QueueFilter filter,
            ClaimsPrincipal actor, RequestQueries queries, CancellationToken ct) =>
            queries.Queue(filter, actor, input.Reason, ct));
        directors.MapPost("/{id:long}/review", (long id, long? beforeEventId, ContactReason input,
            ClaimsPrincipal actor, RequestQueries queries, CancellationToken ct) =>
            queries.Detail(id, beforeEventId, actor, input.Reason, ct));

        managers.Change<RecordCall>("contacts");
        managers.Change<IssueQuote>("quotes");
        managers.Change<DecideQuote>("quotes/decisions");
        managers.Change<WithdrawQuote>("quotes/withdraw");
        managers.Change<TerminateQuote>("quotes/terminate");
        managers.MapGet("/{id:long}/quotes", (long id, ClaimsPrincipal actor, VisitQueries queries,
            CancellationToken ct) => queries.History(id, actor, null, ct));
        directors.MapPost("/{id:long}/quotes/review", (long id, ContactReason input, ClaimsPrincipal actor,
            VisitQueries queries, CancellationToken ct) => queries.History(id, actor, input.Reason, ct));
        managers.Change<AddNote>("notes");
        supervisors.Change<TransferRequest>("transfer");
        supervisors.Change<CloseRequest>("close");
    }

    private static void Change<T>(this RouteGroupBuilder group, string action) where T : class, IRequestChange =>
        group.MapPost("/{id:long}/" + action, (long id, [FromBody] T input, HttpContext http,
            RequestOperations operations, CancellationToken ct) => operations.Execute(id, input, http, ct));
}
