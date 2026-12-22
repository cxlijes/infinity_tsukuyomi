using System.Security.Claims;
using Infinity.Application;
using Infinity.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Api.Staff;

internal static class StudioReport
{
    internal static async Task<IResult> Read(DateOnly from, DateOnly until, int? depthDays, ClaimsPrincipal actor,
        StudioTime studio, TimeProvider clock, StudioDb db, AccessLog log, CancellationToken ct)
    {
        if (studio.Zone == null) return Results.Json(new Failure("CALENDAR_NOT_CONFIGURED"), statusCode: 503);
        if (from.Year < 2000 || until.Year >= 9998 || until <= from || until.DayNumber - from.DayNumber > 31 ||
            depthDays is < 1 or > 365)
            return Results.BadRequest(new Failure("INVALID_PERIOD"));
        var zone = TimeZoneInfo.FindSystemTimeZoneById(studio.Zone);
        DateTimeOffset Boundary(DateOnly date)
        {
            var time = date.ToDateTime(TimeOnly.MinValue);
            while (zone.IsInvalidTime(time)) time = time.AddMinutes(1);
            var offset = zone.IsAmbiguousTime(time) ? zone.GetAmbiguousTimeOffsets(time).Max() : zone.GetUtcOffset(time);
            return new DateTimeOffset(time, offset).ToUniversalTime();
        }
        var start = Boundary(from);
        var end = Boundary(until);
        var now = clock.GetUtcNow();
        var days = depthDays ?? 0;
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var cohort = await db.Requests.Where(r => r.AcceptedAt >= start && r.AcceptedAt < end &&
            !r.IsTest && r.DuplicateOfId == null)
            .Select(r => new
            {
                r.Source, r.AcceptedAt, r.ClosedAt, r.CloseOutcome,
                deadline = r.Tasks.Where(t => t.Kind == "first_contact").Select(t => (DateTimeOffset?)t.DueAt).FirstOrDefault(),
                answered = r.Tasks.Where(t => t.Kind == "first_contact" && t.Status == "completed")
                    .Select(t => t.FinishedAt).FirstOrDefault(),
                booked = db.Plans.Any(p => p.RequestId == r.Id && p.ConfirmedAt != null &&
                    (days == 0 || p.ConfirmedAt <= r.AcceptedAt.AddDays(days))),
                delivered = db.WorkRecords.Any(w => w.RequestId == r.Id && w.Kind == "delivered" &&
                    (days == 0 || w.At <= r.AcceptedAt.AddDays(days)))
            }).ToArrayAsync(ct);
        var due = cohort.Where(r => r.deadline <= now &&
            !(r.CloseOutcome == "withdrawn" && r.ClosedAt < r.deadline && r.answered == null)).ToArray();
        object Sla(int hours)
        {
            var group = due.Where(r => r.deadline - r.AcceptedAt == TimeSpan.FromHours(hours)).ToArray();
            return Ratio(group.Count(r => r.answered <= r.deadline), group.Length);
        }
        var times = cohort.Where(r => r.answered.HasValue)
            .Select(r => (r.answered!.Value - r.AcceptedAt).TotalMinutes).Order().ToArray();
        var genuine = db.Plans.Where(p => db.Requests.Any(r => r.Id == p.RequestId && !r.IsTest));
        var outcomes = await genuine.Where(p => p.StartsAt >= start && p.StartsAt < end &&
                (p.Status == "no_show" || p.Status == "completed" && p.AbortReason == null))
            .Select(p => p.Status).ToArrayAsync(ct);
        var cutoff = now < end ? now : end;
        var overdue = await (from t in db.ContactTasks
                             join r in db.Requests on t.RequestId equals r.Id
                             where !r.IsTest && (t.CreatedAt ?? r.AcceptedAt) < cutoff && t.DueAt < cutoff &&
                                 (t.FinishedAt == null || t.FinishedAt >= cutoff)
                             select t.Id).CountAsync(ct);
        var shifts = await db.Shifts.AsNoTracking().Where(s => s.RetiredAt == null &&
            s.StartsAt < end && s.EndsAt > start).ToArrayAsync(ct);
        var blocks = await db.ResourceBlocks.AsNoTracking().Where(b => b.StartsAt < end && b.EndsAt > start).ToArrayAsync(ct);
        var plans = await genuine.AsNoTracking().Include(p => p.Shift)
            .Where(p => p.BusyFrom < end && (p.Status == "confirmed" || p.Status == "arrived" || p.Status == "completed")
                && (p.BusyUntil > start || p.EndsAt >= start.AddDays(-1) || p.Status == "arrived")).ToArrayAsync(ct);
        log.Add(actor, "studio_report", true);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new
        {
            from, until, studio.Zone, asOf = now, overdueAsOf = cutoff, depthDays,
            provisional = end.AddDays(Math.Max(1, days)) > now,
            requests = cohort.Length, unanswered = cohort.Length - times.Length, overdue,
            medianResponseMinutes = times.Length == 0 ? (double?)null :
                (times[(times.Length - 1) / 2] + times[times.Length / 2]) / 2,
            oneHour = Sla(1), day = Sla(24),
            sources = cohort.GroupBy(r => r.Source).Select(g => new
            {
                source = g.Key, requests = g.Count(), bookings = Ratio(g.Count(r => r.booked), g.Count()),
                works = Ratio(g.Count(r => r.delivered), g.Count())
            }),
            noShows = Ratio(outcomes.Count(s => s == "no_show"), outcomes.Length),
            usage = ResourceUsage.Calculate(shifts, plans, blocks, start, end, now)
        });
    }

    private static object Ratio(int count, int total) =>
        new { count, total, share = total == 0 ? (double?)null : (double)count / total };
}
