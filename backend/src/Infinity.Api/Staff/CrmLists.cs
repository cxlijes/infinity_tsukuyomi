using System.Security.Claims;
using Infinity.Application;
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
        managers.MapGet("/tasks/contacts", ContactTasks);
    }

    private static IQueryable<StudioRequest> Own(StudioDb db, ClaimsPrincipal actor)
    {
        var employee = actor.EmployeeId();
        var group = actor.FindFirstValue("group");
        return db.Requests.Where(r => r.AssignedManagerId == employee && r.GroupCode == group);
    }

    private static async Task<IResult> ContactTasks(ClaimsPrincipal actor, StudioDb db, AccessLog log,
        TimeProvider clock, StudioTime studio, string? status, int? offset, CancellationToken ct)
    {
        if (status is not (null or "open" or "overdue" or "completed") || offset < 0)
            return Results.BadRequest(new Failure("INVALID_FILTER"));
        if (studio.Zone == null) return Results.Json(new Failure("CALENDAR_NOT_CONFIGURED"), statusCode: 503);
        var now = clock.GetUtcNow();
        var date = DateOnly.FromDateTime(studio.Local(now).DateTime);
        var start = studio.StartOfDay(date);
        var end = studio.StartOfDay(date.AddDays(1));
        // A retry can move the next call, never the deadline for the first answer.
        var tasks = from t in db.ContactTasks
                    join r in Own(db, actor) on t.RequestId equals r.Id
                    where r.ConsentWithdrawnAt == null &&
                        (t.Status == "open" && r.Status != "closed" && (t.DueAt < end || t.NextAttemptAt < end) ||
                         t.Status == "completed" && t.FinishedAt >= start && t.FinishedAt < end)
                    select new
                    {
                        t.Id, t.RequestId, r.Version, t.Kind, t.Status, r.ReplyVia, t.DueAt, t.NextAttemptAt,
                        t.FinishedAt, overdue = t.Status == "open" && t.DueAt < now,
                        contactAvailable = r.Contacts.Any(c => c.EndedAt == null && c.UnreachableAt == null)
                    };
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var totals = await tasks.GroupBy(t => 1).Select(g => new
        {
            open = g.Count(t => t.Status == "open"), overdue = g.Count(t => t.overdue),
            completed = g.Count(t => t.Status == "completed")
        }).SingleOrDefaultAsync(ct);
        var page = status == "completed"
            ? tasks.Where(t => t.Status == "completed").OrderByDescending(t => t.FinishedAt).ThenByDescending(t => t.Id)
            : tasks.Where(t => t.Status == "open" && (status != "overdue" || t.overdue))
                .OrderByDescending(t => t.overdue).ThenBy(t => t.NextAttemptAt ?? t.DueAt).ThenBy(t => t.Id);
        var rows = await page.Skip(offset ?? 0).Take(31).ToArrayAsync(ct);
        log.Add(actor, "contact_tasks_read", true);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { date, studio.Zone, asOf = now, items = rows.Take(30), hasMore = rows.Length > 30,
            counts = totals ?? new { open = 0, overdue = 0, completed = 0 } });
    }

    private static async Task<IResult> Quotes(ClaimsPrincipal actor, StudioDb db, AccessLog log,
        TimeProvider clock, int? offset, string? status, CancellationToken ct)
    {
        if (offset < 0 || status is not (null or "offered" or "accepted" or "withdrawn"))
            return Results.BadRequest();
        var now = clock.GetUtcNow();
        var rows = await (from q in db.Quotes
                          join r in Own(db, actor) on q.RequestId equals r.Id
                          join report in db.InspectionReports on q.ReportId equals report.Id
                          join inspection in db.Inspections on report.PlanId equals inspection.PlanId
                          where status == null || q.Status == status && (status != "offered" || q.ValidUntil > now)
                          orderby q.IssuedAt descending, q.RequestId descending, q.Number descending
                          select new
                          {
                              q.RequestId, r.ServiceId, q.Number, q.Total, q.Currency, q.FinishBy,
                              vehicle = r.ConsentWithdrawnAt == null ? inspection.Model : null,
                              status = q.Status == "offered" && q.ValidUntil <= now ? "expired" : q.Status
                          }).Skip(offset ?? 0).Take(31).ToListAsync(ct);
        log.Add(actor, "quotes_list", true);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { items = rows.Take(30), hasMore = rows.Count > 30 });
    }

    private static async Task<IResult> Handovers(ClaimsPrincipal actor, StudioDb db, AccessLog log,
        StudioTime studio, TimeProvider clock, int? offset, string? status, CancellationToken ct)
    {
        if (offset < 0 || status is not (null or "today" or "pending" or "ready" or "delivered" or "returned"))
            return Results.BadRequest(new Failure("INVALID_FILTER"));
        var now = clock.GetUtcNow();
        var plans = db.Plans.Where(p => p.QuoteNumber != null && (p.Status == "arrived" || p.Status == "completed"));
        if (status == "today")
        {
            if (studio.Zone == null) return Results.Json(new Failure("CALENDAR_NOT_CONFIGURED"), statusCode: 503);
            var day = DateOnly.FromDateTime(studio.Local(now).DateTime);
            var start = studio.StartOfDay(day);
            var end = studio.StartOfDay(day.AddDays(1));
            plans = plans.Where(p => p.Status == "arrived" || p.FinishedAt >= start && p.FinishedAt < end);
        }
        var entries = from p in plans
                      join r in Own(db, actor) on p.RequestId equals r.Id
                      join user in db.Users on p.Shift.MasterId equals user.Id
                      join quote in db.Quotes on new { p.RequestId, Number = p.QuoteNumber!.Value }
                          equals new { quote.RequestId, quote.Number }
                      join report in db.InspectionReports on quote.ReportId equals report.Id
                      join inspection in db.Inspections on report.PlanId equals inspection.PlanId
                      let control = db.WorkRecords.Where(w => w.PlanId == p.Id && w.QuoteNumber == p.QuoteNumber)
                          .OrderByDescending(w => w.Sequence).Select(w => w.Kind).FirstOrDefault()
                      let ready = control == "passed" && p.StopRequestedAt == null && quote.Status == "accepted" &&
                          !db.Quotes.Any(q => q.RequestId == p.RequestId && q.Status == "offered" && q.ValidUntil > now)
                      select new
                      {
                          p.RequestId, p.Shift.Bay, master = user.UserName, p.FinishedAt, p.StartsAt, planId = p.Id,
                          vehicle = r.ConsentWithdrawnAt == null ? inspection.Model : null,
                          closed = r.Status == "closed", p.AbortReason, p.StopRequestedAt,
                          control, state = p.Status == "completed" ? (p.AbortReason == null ? "delivered" : "returned")
                              : ready ? "ready" : "pending"
                      };
        if (status is not (null or "today")) entries = entries.Where(x => x.state == status);
        var rows = await entries.OrderByDescending(x => x.FinishedAt == null).ThenByDescending(x => x.StartsAt)
            .ThenBy(x => x.planId).Skip(offset ?? 0).Take(31).ToListAsync(ct);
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

