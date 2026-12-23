using System.Security.Claims;
using Infinity.Application;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Api.Staff;

internal record QueueFilter(string? Status, int? Offset, int? Limit, bool? OverdueOnly);

internal sealed class RequestQueries(StudioDb db, AccessLog log, TimeProvider clock, IConfiguration config,
    IntakeOptions options)
{
    internal static DateTimeOffset WarningUntil(IConfiguration config, DateTimeOffset now) =>
        config.GetValue<int?>("Intake:WarningMinutes") is int minutes and >= 1 and <= 1440
            ? now.AddMinutes(minutes) : now.AddTicks(-1);

    // The longest first-response SLA is 24 hours. Walk real minutes so repeated/skipped
    // local times and dated breaks have exactly the same meaning as at intake.
    internal static async Task<DateTimeOffset> NextOpening(StudioDb db, ReplySchedule? schedule,
        DateTimeOffset now, CancellationToken ct)
    {
        var limit = now.AddDays(1);
        if (schedule == null || !TimeZoneInfo.TryFindSystemTimeZoneById(schedule.TimeZone, out var zone))
            return limit.AddTicks(10);
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var days = await db.StudioDays.AsNoTracking().Where(d => d.Date >= date && d.Date <= date.AddDays(2))
            .GroupBy(d => d.Date).Select(g => g.OrderByDescending(d => d.Revision).First())
            .ToDictionaryAsync(d => d.Date, ct);
        var minute = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMinute));
        for (; minute <= limit; minute = minute.AddMinutes(1))
        {
            var local = TimeZoneInfo.ConvertTime(minute, zone);
            var time = TimeOnly.FromDateTime(local.DateTime);
            if (days.TryGetValue(DateOnly.FromDateTime(local.DateTime), out var day)
                    ? day.Covers(local, local)
                    : schedule.Days.Contains(local.DayOfWeek) && time >= schedule.Opens && time < schedule.Closes)
                return minute < now ? now : minute;
        }
        return limit.AddTicks(10);
    }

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
        var now = clock.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        if (filter.OverdueOnly == true)
            query = query.Where(r => r.Tasks.Any(t => t.Status == "open" && t.DueAt < now));
        var totals = await query.GroupBy(r => r.Status)
            .Select(g => new { status = g.Key, count = g.Count() }).ToDictionaryAsync(x => x.status, x => x.count, ct);
        var fresh = totals.GetValueOrDefault("new");
        var inProgress = totals.GetValueOrDefault("in_progress");
        query = filter.Status == null ? query.Where(r => r.Status != "closed") :
            query.Where(r => r.Status == filter.Status);
        var warn = WarningUntil(config, now);
        var opening = await NextOpening(db, options.Schedule, now, ct);
        var rows = from r in query
                   join t in db.ContactTasks.Where(t => t.Status == "open") on r.Id equals t.RequestId into tasks
                   from t in tasks.DefaultIfEmpty()
                   select new
                   {
                       requestId = r.Id, r.Version, r.Status, r.GroupCode, r.AssignedManagerId, r.AcceptedAt,
                       r.ServiceId, r.Intent, closedAt = r.ClosedAt, closeOutcome = r.CloseOutcome,
                       phoneSuffix = r.Contacts.Where(c => r.ConsentWithdrawnAt == null && c.EndedAt == null && c.UnreachableAt == null)
                           .Select(c => c.Phone.Substring(c.Phone.Length - 2)).FirstOrDefault(),
                       dueAt = (DateTimeOffset?)t.DueAt, nextAttemptAt = t.NextAttemptAt,
                       beforeNextShift = t != null && t.Kind == "first_contact" && t.DueAt >= now && t.DueAt < opening,
                       overdue = (DateTimeOffset?)t.DueAt < now
                   };
        var limit = filter.Limit ?? 30;
        var page = await rows.OrderByDescending(r => r.overdue).ThenBy(r => r.dueAt)
            .ThenByDescending(r => r.closedAt).ThenBy(r => r.AcceptedAt).ThenBy(r => r.requestId)
            .Skip(filter.Offset ?? 0).Take(limit + 1).ToListAsync(ct);
        log.Add(actor, "queue_read", true, reason: reason);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new
        {
            counts = new { active = fresh + inProgress, @new = fresh, in_progress = inProgress, closed = totals.GetValueOrDefault("closed") },
            hasMore = page.Count > limit,
            items = page.Take(limit).Select(r => new
            {
                r.requestId, number = $"IT-{r.requestId:D4}", r.Version, r.Status, r.GroupCode,
                r.AssignedManagerId, r.AcceptedAt, r.ServiceId, r.Intent, r.dueAt, r.nextAttemptAt,
                r.overdue, r.beforeNextShift, dueSoon = r.dueAt >= now && r.dueAt <= warn, r.closedAt, r.closeOutcome,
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
                r.RestoresId, r.IsTest, r.ConsentWithdrawnAt,
                r.Intent, r.ReplyVia, r.ServiceId, r.VariantIds, r.ProjectId,
                Comment = r.ConsentWithdrawnAt == null ? r.Comment : null,
                VehicleText = r.ConsentWithdrawnAt == null ? r.VehicleText : null, r.VehicleId,
                r.CloseOutcome, r.ClosedAt, r.DuplicateOfId,
                first = r.Tasks.Where(t => t.Kind == "first_contact")
                    .Select(t => new { t.DueAt, t.FinishedAt, t.Status }).Single(),
                current = r.Tasks.Where(t => t.Status == "open")
                    .Select(t => new { t.Id, t.Kind, t.AssignedManagerId, t.DueAt, t.NextAttemptAt }).FirstOrDefault(),
                history = r.Events.Where(e => beforeEventId == null || e.Id < beforeEventId)
                    .OrderByDescending(e => e.Id).Take(51)
                    .Select(e => new { e.Id, e.Kind, e.OccurredAt, e.ActorId, e.Version, e.ResultStatus,
                         e.Outcome, e.Reason, e.QuoteNumber, e.NextContactAt, e.RecipientId,
                         note = e.Note == null || r.ConsentWithdrawnAt != null ? null : e.Note.Text })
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
            row.RestoresId, row.IsTest, row.ConsentWithdrawnAt,
            row.VariantIds, row.ProjectId, row.Comment, row.VehicleText, row.VehicleId, row.ClosedAt,
            row.CloseOutcome, row.DuplicateOfId, firstReplyDueAt = row.first.DueAt,
            firstReplyAt = row.first.Status == "completed" ? row.first.FinishedAt : null,
            firstReplyLate = RequestWorkflow.IsLate(row.first.DueAt, row.first.FinishedAt, now),
            task = row.current, overdue = row.current?.DueAt < now,
            dueSoon = row.current?.DueAt >= now && row.current.DueAt <= WarningUntil(config, now),
            history = row.history.Take(50), hasMoreHistory = row.history.Count > 50
        });
    }

    internal async Task<IResult> Summary(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var warn = WarningUntil(config, now);
        var opening = await NextOpening(db, options.Schedule, now, ct);
        return Results.Ok(await db.Requests.Where(r => r.Status != "closed").GroupBy(r => r.GroupCode)
            .Select(g => new
            {
                groupCode = g.Key, active = g.Count(), unassigned = g.Count(r => r.AssignedManagerId == null),
                overdue = g.Count(r => r.Tasks.Any(t => t.Status == "open" && t.DueAt < now)),
                beforeNextShift = g.Count(r => r.Tasks.Any(t => t.Status == "open" && t.Kind == "first_contact" &&
                    t.DueAt >= now && t.DueAt < opening)),
                dueSoon = g.Count(r => r.Tasks.Any(t => t.Status == "open" && t.DueAt >= now && t.DueAt <= warn))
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
