using System.Security.Claims;
using Infinity.Application;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Api.Staff;

internal record QueueFilter(string? Status, int? Offset, int? Limit, bool? OverdueOnly);

internal sealed class RequestQueries(StudioDb db, AccessLog log, TimeProvider clock)
{
    internal async Task<IResult> Queue(QueueFilter filter, ClaimsPrincipal actor, string? reason, CancellationToken ct)
    {
        var director = actor.IsInRole(StaffSecurity.Director);
        if (director && !ValidReason(reason)) return await Deny(actor, "queue_read", null, 422, "REASON_REQUIRED", ct);
        if (filter.Status is not (null or "new" or "in_progress" or "closed") ||
            filter.Offset < 0 || filter.Limit is < 1 or > 100)
            return Results.UnprocessableEntity(new Failure("INVALID_FILTER"));

        var query = db.Requests.AsNoTracking().AsQueryable();
        if (!director)
        {
            var group = actor.FindFirstValue("group");
            var manager = actor.EmployeeId();
            query = query.Where(r => r.GroupCode == group &&
                (r.AssignedManagerId == manager || (r.AssignedManagerId == null && r.Status == "new")));
        }
        query = filter.Status == null ? query.Where(r => r.Status != "closed") :
            query.Where(r => r.Status == filter.Status);
        var now = clock.GetUtcNow();
        var rows = from r in query
                   join t in db.ContactTasks.Where(t => t.Status == "open") on r.Id equals t.RequestId into tasks
                   from t in tasks.DefaultIfEmpty()
                   select new
                   {
                       requestId = r.Id, r.Version, r.Status, r.GroupCode, r.AssignedManagerId, r.AcceptedAt,
                       r.ServiceId, r.Intent, closedAt = r.ClosedAt, closeOutcome = r.CloseOutcome,
                       phoneSuffix = r.Contacts.Where(c => c.EndedAt == null && c.UnreachableAt == null)
                           .Select(c => c.Phone.Substring(c.Phone.Length - 2)).FirstOrDefault(),
                       dueAt = (DateTimeOffset?)t.DueAt, nextAttemptAt = t.NextAttemptAt,
                       overdue = (DateTimeOffset?)t.DueAt < now
                   };
        if (filter.OverdueOnly == true) rows = rows.Where(r => r.overdue);
        var limit = filter.Limit ?? 30;
        var page = await rows.OrderByDescending(r => r.overdue).ThenBy(r => r.dueAt)
            .ThenByDescending(r => r.closedAt).ThenBy(r => r.AcceptedAt).ThenBy(r => r.requestId)
            .Skip(filter.Offset ?? 0).Take(limit + 1).ToListAsync(ct);
        log.Add(actor, "queue_read", true, reason: reason);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new
        {
            hasMore = page.Count > limit,
            items = page.Take(limit).Select(r => new
            {
                r.requestId, number = $"IT-{r.requestId:D4}", r.Version, r.Status, r.GroupCode,
                r.AssignedManagerId, r.AcceptedAt, r.ServiceId, r.Intent, r.dueAt, r.nextAttemptAt,
                r.overdue, r.closedAt, r.closeOutcome,
                maskedPhone = r.phoneSuffix == null ? null : "••••" + r.phoneSuffix
            })
        });
    }

    internal async Task<IResult> Detail(long id, long? beforeEventId, ClaimsPrincipal actor,
        string? reason, CancellationToken ct)
    {
        var director = actor.IsInRole(StaffSecurity.Director);
        if (director && !ValidReason(reason))
            return await Deny(actor, "request_read", id, 422, "REASON_REQUIRED", ct);
        var group = actor.FindFirstValue("group");
        var manager = actor.EmployeeId();
        var row = await db.Requests.AsNoTracking()
            .Where(r => r.Id == id && (director || (r.GroupCode == group && r.AssignedManagerId == manager)))
            .Select(r => new
            {
                r.Id, r.GroupCode, r.Status, r.Version, r.AssignedManagerId, r.AcceptedAt, r.Source,
                r.Intent, r.ReplyVia, r.ServiceId, r.VariantIds, r.ProjectId, r.Comment, r.VehicleText, r.VehicleId,
                r.CloseOutcome, r.ClosedAt, r.DuplicateOfId,
                first = r.Tasks.Where(t => t.Kind == "first_contact")
                    .Select(t => new { t.DueAt, t.FinishedAt, t.Status }).Single(),
                current = r.Tasks.Where(t => t.Status == "open")
                    .Select(t => new { t.Id, t.Kind, t.AssignedManagerId, t.DueAt, t.NextAttemptAt }).FirstOrDefault(),
                history = r.Events.Where(e => beforeEventId == null || e.Id < beforeEventId)
                    .OrderByDescending(e => e.Id).Take(51)
                    .Select(e => new { e.Id, e.Kind, e.OccurredAt, e.ActorId, e.Version, e.ResultStatus,
                         e.Outcome, e.Reason, e.QuoteNumber, e.NextContactAt, e.RecipientId, note = e.Note == null ? null : e.Note.Text })
                    .ToList()
            }).SingleOrDefaultAsync(ct);
        if (row == null) return await Deny(actor, "request_read", id, 404, "NOT_FOUND", ct);
        log.Add(actor, "request_read", true, id.ToString(), reason);
        await db.SaveChangesAsync(ct);
        var now = clock.GetUtcNow();
        return Results.Ok(new
        {
            requestId = row.Id, number = $"IT-{row.Id:D4}", row.Version, row.Status, row.GroupCode,
            row.AssignedManagerId, row.AcceptedAt, row.Source, row.Intent, row.ReplyVia, row.ServiceId,
            row.VariantIds, row.ProjectId, row.Comment, row.VehicleText, row.VehicleId, row.ClosedAt,
            row.CloseOutcome, row.DuplicateOfId, firstReplyDueAt = row.first.DueAt,
            firstReplyAt = row.first.Status == "completed" ? row.first.FinishedAt : null,
            firstReplyLate = RequestWorkflow.IsLate(row.first.DueAt, row.first.FinishedAt, now),
            task = row.current, overdue = row.current?.DueAt < now,
            history = row.history.Take(50), hasMoreHistory = row.history.Count > 50
        });
    }

    internal async Task<IResult> Summary(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return Results.Ok(await db.Requests.Where(r => r.Status != "closed").GroupBy(r => r.GroupCode)
            .Select(g => new
            {
                groupCode = g.Key, active = g.Count(), unassigned = g.Count(r => r.AssignedManagerId == null),
                overdue = g.Count(r => r.Tasks.Any(t => t.Status == "open" && t.DueAt < now))
            }).OrderBy(r => r.groupCode).ToListAsync(ct));
    }

    private static bool ValidReason(string? reason) => reason is "complaint" or "reassignment" or "quality_review";

    private async Task<IResult> Deny(ClaimsPrincipal actor, string action, long? id, int status,
        string code, CancellationToken ct)
    {
        log.Add(actor, action, false, id?.ToString(), code);
        await db.SaveChangesAsync(ct);
        return Results.Json(new Failure(code), statusCode: status);
    }
}
