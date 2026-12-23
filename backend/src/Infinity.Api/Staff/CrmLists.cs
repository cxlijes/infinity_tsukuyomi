using System.Security.Claims;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Api.Staff;

internal static class CrmLists
{
    internal static void MapCrmLists(this RouteGroupBuilder staff)
    {
        staff.MapGet("/audit", Audit).RequireAuthorization(p => p.RequireRole(StaffSecurity.Director));
        var managers = staff.MapGroup("").RequireAuthorization(p => p.RequireRole(StaffSecurity.Manager));
        managers.MapGet("/quotes", Quotes);
        managers.MapGet("/handovers", Handovers);
    }

    private static IQueryable<StudioRequest> Own(StudioDb db, ClaimsPrincipal actor)
    {
        var employee = actor.EmployeeId();
        var group = actor.FindFirstValue("group");
        return db.Requests.Where(r => r.AssignedManagerId == employee && r.GroupCode == group);
    }

    private static async Task<IResult> Quotes(ClaimsPrincipal actor, StudioDb db, AccessLog log,
        TimeProvider clock, int? offset, string? status, CancellationToken ct)
    {
        if (offset < 0 || status is not (null or "offered" or "accepted" or "withdrawn"))
            return Results.BadRequest();
        var now = clock.GetUtcNow();
        var rows = await (from q in db.Quotes
                          join r in Own(db, actor) on q.RequestId equals r.Id
                          where status == null || q.Status == status && (status != "offered" || q.ValidUntil > now)
                          orderby q.IssuedAt descending, q.RequestId descending, q.Number descending
                          select new
                          {
                              q.RequestId, r.ServiceId, q.Number, q.Total, q.Currency, q.FinishBy,
                              vehicle = r.ConsentWithdrawnAt == null ? r.VehicleText : null,
                              status = q.Status == "offered" && q.ValidUntil <= now ? "expired" : q.Status
                          }).Skip(offset ?? 0).Take(31).ToListAsync(ct);
        log.Add(actor, "quotes_list", true);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { items = rows.Take(30), hasMore = rows.Count > 30 });
    }

    private static async Task<IResult> Handovers(ClaimsPrincipal actor, StudioDb db, AccessLog log,
        int? offset, CancellationToken ct)
    {
        if (offset < 0) return Results.BadRequest();
        var rows = await (from p in db.Plans
                          join r in Own(db, actor) on p.RequestId equals r.Id
                          join user in db.Users on p.Shift.MasterId equals user.Id
                          where p.QuoteNumber != null && (p.Status == "arrived" || p.Status == "completed")
                          orderby p.FinishedAt == null descending, p.StartsAt descending, p.Id
                          select new
                          {
                              p.RequestId, p.Shift.Bay, master = user.UserName, p.FinishedAt,
                              vehicle = r.ConsentWithdrawnAt == null ? r.VehicleText : null,
                              closed = r.Status == "closed", p.AbortReason, p.StopRequestedAt,
                              control = db.WorkRecords.Where(w => w.PlanId == p.Id && w.QuoteNumber == p.QuoteNumber)
                                  .OrderByDescending(w => w.Sequence).Select(w => w.Kind).FirstOrDefault()
                          }).Skip(offset ?? 0).Take(31).ToListAsync(ct);
        log.Add(actor, "handovers_read", true);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { items = rows.Take(30), hasMore = rows.Count > 30 });
    }

    private static async Task<IResult> Audit(ClaimsPrincipal actor, StudioDb db, AccessLog log,
        long? before, string? filter, CancellationToken ct)
    {
        if (before < 1 || filter is not (null or "denied" or "read" or "change"))
            return Results.BadRequest();
        var events = db.AccessEvents.Where(e => before == null || e.Id < before);
        if (filter == "denied") events = events.Where(e => !e.Allowed);
        if (filter is "read" or "change")
        {
            var reading = filter == "read";
            events = events.Where(e => e.Allowed && (e.Action.EndsWith("_read") || e.Action.EndsWith("_list") ||
                e.Action.EndsWith("_search") || e.Action == "studio_report" || e.Action == "calendar_day" ||
                e.Action == "calendar_tasks") == reading);
        }
        // Keep snapshots and free-form reasons out of the list. Opening a request still requires /review.
        var rows = await (from e in events
                          join u in db.Users on e.ActorId equals u.Id into employees
                          from u in employees.DefaultIfEmpty()
                          orderby e.Id descending
                          select new
                          {
                              e.Id, e.At, u.UserName, e.Action, e.Allowed,
                              reason = e.Reason == "quality_review" || e.Reason == "complaint" ||
                                  e.Reason == "reassignment" ? e.Reason : null,
                              e.Target
                          }).Take(31).ToListAsync(ct);
        log.Add(actor, "audit_read", true);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new
        {
            items = rows.Take(30).Select(e => new
            {
                e.Id, e.At, e.UserName, e.Action, e.Allowed, e.reason,
                requestId = long.TryParse(e.Target, out var id) && id > 0 ? (long?)id : null
            }),
            hasMore = rows.Count > 30
        });
    }
}

