using System.Security.Claims;
using Infinity.Application;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Api.Staff;

internal sealed class CalendarQueries(StudioDb db, TimeProvider clock, StudioTime studio, AccessLog log, QuoteOperations quotes)
{
    internal IQueryable<InspectionShift> EnabledShifts() =>
        from shift in db.Shifts
        join employee in db.Users on shift.MasterId equals employee.Id
        where employee.Enabled && employee.Role == StaffRole.Master && employee.GroupCode == shift.GroupCode
        select shift;

    internal async Task<Capacity> Load(DateTimeOffset lower, DateTimeOffset until, DateTimeOffset now, CancellationToken ct)
    {
        var plans = await db.Plans.AsNoTracking().Include(p => p.Shift)
            .Where(p => p.BusyFrom < until && ((p.BusyUntil > lower &&
                (p.Status == "confirmed" || p.Status == "completed" || p.Status == "arrived" ||
                 (p.Status == "held" && p.ExpiresAt > now))) ||
                (p.Status == "arrived" && p.BusyUntil <= now)))
            .ToArrayAsync(ct);
        // An actual overrun blocks further use until the assigned master records release.
        foreach (var overrun in plans.Where(p => p.Status == "arrived" && p.BusyUntil <= now))
            overrun.BusyUntil = DateTimeOffset.MaxValue;
        var blocks = await db.ResourceBlocks.AsNoTracking()
            .Where(b => b.StartsAt < until && b.EndsAt > lower).ToArrayAsync(ct);
        return new(plans, blocks);
    }

    private IQueryable<StudioRequest> Own(long id, ClaimsPrincipal actor)
    {
        var groupCode = actor.FindFirstValue("group");
        var employee = actor.EmployeeId();
        return db.Requests.Where(r => r.Id == id && r.GroupCode == groupCode && r.AssignedManagerId == employee);
    }

    private async Task<IResult> Missing(long id, ClaimsPrincipal actor, CancellationToken ct)
    {
        log.Add(actor, "calendar_read", false, id.ToString());
        await db.SaveChangesAsync(ct);
        return Results.NotFound(new Failure("NOT_FOUND"));
    }

    private static IResult NotConfigured() =>
        Results.Json(new Failure("CALENDAR_NOT_CONFIGURED"), statusCode: 503);

    private static (DateTimeOffset From, DateTimeOffset Until) Bounds(DateOnly date)
    {
        // A broad UTC range covers local dates with both DST offsets. Filter by local date below.
        var midnight = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        return (midnight.AddDays(-1), midnight.AddDays(2));
    }

    internal async Task<IResult> Slots(long id, DateOnly date, string purpose, int? quoteNumber,
        ClaimsPrincipal actor, CancellationToken ct)
    {
        if (studio.Zone == null) return NotConfigured();
        if (date.Year is < 2000 or >= 9999) return Results.BadRequest(new Failure("INVALID_DATE"));
        if (purpose is not ("work" or "inspection") || purpose == "inspection" && quoteNumber != null)
            return Results.BadRequest(new Failure("INVALID_PURPOSE"));
        var request = await Own(id, actor).Select(r => new
        {
            row = r, r.GroupCode, r.Status, r.Version,
            available = r.ServiceId == null || db.Services.Any(s => s.Id == r.ServiceId && s.Available &&
                !s.Variants.Any(v => r.VariantIds.Contains(v.Id) && !v.Available))
        }).SingleOrDefaultAsync(ct);
        if (request == null) return await Missing(id, actor, ct);
        if (request.Status != "in_progress" || !request.available)
            return Results.Conflict(new Failure("INSPECTION_UNAVAILABLE"));

        var now = clock.GetUtcNow();
        var original = await db.Plans.AsNoTracking().SingleOrDefaultAsync(p => p.RequestId == id &&
            (p.Status == "confirmed" || p.Status == "arrived"), ct);
        if (original != null && !original.CanChange(now))
            return Results.Conflict(new Failure("VISIT_STARTED"));
        var approved = purpose == "work" ? await db.Quotes.AsNoTracking().SingleOrDefaultAsync(q =>
            q.RequestId == id && q.Status == "accepted", ct) : null;
        if (purpose == "work" && (approved == null || approved.ReportId != await quotes.CurrentReport(request.row, ct)))
            return Results.Conflict(new Failure("WORK_NOT_AUTHORIZED"));
        if (original != null && original.QuoteNumber != approved?.Number)
            return Results.Conflict(new Failure("PURPOSE_CONFLICT"));
        if (quoteNumber != null && quoteNumber != approved?.Number)
        {
            if (original?.QuoteNumber == null) return Results.Conflict(new Failure("NO_WORK_VISIT"));
            approved = await db.Quotes.AsNoTracking().SingleOrDefaultAsync(q => q.RequestId == id &&
                q.Number == quoteNumber && q.Status == "offered" && q.BaseNumber == original.QuoteNumber &&
                q.ValidUntil > now, ct);
            if (approved == null || approved.ReportId != await quotes.CurrentReport(request.row, ct))
                return Results.Conflict(new Failure("NOT_OFFERED"));
        }
        var (lower, until) = Bounds(date);
        var shifts = await EnabledShifts().AsNoTracking()
            .Where(s => s.GroupCode == request.GroupCode && s.Purpose == purpose && s.EndsAt > lower && s.StartsAt < until)
            .ToArrayAsync(ct);
        var capacity = await Load(lower, until, now, ct);
        var slots = shifts.SelectMany(s => s.Slots())
            .Where(s => DateOnly.FromDateTime(studio.Local(s.Start).DateTime) == date &&
                (approved == null || (s.End <= approved.FinishBy && s.Shift.DurationMinutes >= approved.DurationMinutes)) &&
                !(s.Shift.Id == original?.ShiftId && s.Start == original.StartsAt) &&
                capacity.CanBook(s, now, original?.Id))
            .OrderBy(s => s.Start).ThenBy(s => s.Shift.Id)
            .Select(s => new
            {
                shiftId = s.Shift.Id, s.Shift.MasterId, s.Shift.Bay, s.Shift.Equipment,
                startsAt = studio.Local(s.Start), endsAt = studio.Local(s.End)
            }).ToArray();
        return Results.Ok(new { zone = studio.Zone, purpose, quoteNumber = approved?.Number, request.Version,
            visitId = original?.VisitId, visitVersion = original?.VisitVersion, slots });
    }

    internal async Task<IResult> Booking(long id, ClaimsPrincipal actor, CancellationToken ct)
    {
        if (studio.Zone == null) return NotConfigured();
        var request = await Own(id, actor).Select(r => new { r.Version }).SingleOrDefaultAsync(ct);
        if (request == null) return await Missing(id, actor, ct);
        var now = clock.GetUtcNow();
        var rows = await db.Plans.AsNoTracking().Include(p => p.Shift).Where(p => p.RequestId == id)
            .OrderByDescending(p => p.StartsAt).ToListAsync(ct);
        var reminders = await (from reminder in db.VisitReminders
                               join plan in db.Plans on reminder.PlanId equals plan.Id
                               where plan.RequestId == id && !reminder.Cancelled && reminder.CompletedAt == null &&
                                   plan.Status == "confirmed" && plan.StartsAt > now &&
                                   (reminder.HoursBefore == 3 || plan.StartsAt > now.AddHours(3))
                               orderby reminder.DueAt
                               select new { reminder.PlanId, reminder.HoursBefore, reminder.DueAt }).ToListAsync(ct);
        log.Add(actor, "booking_read", true, id.ToString());
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { zone = studio.Zone, request.Version, reminders,
            plans = rows.Select(p => Describe(p, now)) });
    }

    internal IQueryable<VisitReminder> DueCalls(DateTimeOffset now) =>
        from reminder in db.VisitReminders
        join plan in db.Plans on reminder.PlanId equals plan.Id
        join contact in db.CustomerContacts on plan.ConfirmedContactId equals contact.Id
        where !reminder.Cancelled && reminder.CompletedAt == null && reminder.DueAt <= now &&
            plan.Status == "confirmed" && plan.StartsAt > now && !plan.AtRisk &&
            contact.EndedAt == null && contact.UnreachableAt == null &&
            (reminder.HoursBefore == 3 || plan.StartsAt > now.AddHours(3))
        select reminder;

    internal async Task<IResult> Tasks(ClaimsPrincipal actor, CancellationToken ct)
    {
        if (studio.Zone == null) return NotConfigured();
        var now = clock.GetUtcNow();
        var employee = actor.EmployeeId();
        var groupCode = actor.FindFirstValue("group");
        var own = from plan in db.Plans
                  join r in db.Requests on plan.RequestId equals r.Id
                  where r.GroupCode == groupCode && r.AssignedManagerId == employee &&
                      (plan.Status == "confirmed" || plan.Status == "arrived" && plan.AtRisk)
                  select new { planId = plan.Id, plan.RequestId, r.Version, plan.VisitId, plan.VisitVersion,
                      plan.StartsAt, plan.NextCheckAt, plan.AtRisk };
        var calls = await (from reminder in DueCalls(now)
                           join plan in own on reminder.PlanId equals plan.planId
                           orderby reminder.DueAt
                           select new { reminder.PlanId, plan.RequestId, plan.Version, plan.StartsAt,
                               reminder.HoursBefore, reminder.DueAt }).ToListAsync(ct);
        var checks = await own.Where(p => p.NextCheckAt <= now || p.AtRisk)
            .OrderBy(p => p.StartsAt).ToListAsync(ct);
        log.Add(actor, "calendar_tasks", true);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { zone = studio.Zone, calls, checks });
    }

    internal async Task<IResult> Day(DateOnly date, ClaimsPrincipal actor, CancellationToken ct)
    {
        if (studio.Zone == null) return NotConfigured();
        if (date.Year is < 2000 or >= 9999) return Results.BadRequest(new Failure("INVALID_DATE"));
        var (lower, until) = Bounds(date);
        var master = actor.IsInRole(nameof(StaffRole.Master));
        var director = actor.IsInRole(StaffSecurity.Director);
        var employee = actor.EmployeeId();
        var groupCode = actor.FindFirstValue("group");
        var now = clock.GetUtcNow();
        bool OnDate(DateTimeOffset start, DateTimeOffset end) =>
            DateOnly.FromDateTime(studio.Local(start).DateTime) <= date &&
            DateOnly.FromDateTime(studio.Local(end.AddTicks(-1)).DateTime) >= date;
        var shifts = await EnabledShifts().AsNoTracking().Where(s => s.StartsAt < until && s.EndsAt > lower &&
            (director || (s.GroupCode == groupCode && (!master || s.MasterId == employee)))).ToListAsync(ct);
        var rows = await (from p in db.Plans.AsNoTracking().Include(p => p.Shift)
                          join r in db.Requests on p.RequestId equals r.Id
                          where p.StartsAt < until && p.EndsAt > lower &&
                              (p.Status == "confirmed" || p.Status == "arrived" || p.Status == "completed" ||
                               (!master && p.Status == "held" && p.ExpiresAt > now)) &&
                              (director || (r.GroupCode == groupCode &&
                                (master ? p.Shift.MasterId == employee : r.AssignedManagerId == employee)))
                          select new { plan = p, r.Version }).ToListAsync(ct);
        var blocks = await db.ResourceBlocks.AsNoTracking()
            .Where(b => b.StartsAt < until && b.EndsAt > lower).ToListAsync(ct);
        log.Add(actor, "calendar_day", true, date.ToString("yyyy-MM-dd"));
        await db.SaveChangesAsync(ct);
        return Results.Ok(new
        {
            zone = studio.Zone,
            shifts = shifts.Where(s => OnDate(s.StartsAt, s.EndsAt)).Select(s => new
            {
                s.Id, s.GroupCode, s.MasterId, s.Bay, s.Equipment, s.Purpose, startsAt = studio.Local(s.StartsAt),
                endsAt = studio.Local(s.EndsAt), s.DurationMinutes, s.StepMinutes, s.SetupMinutes, s.CleanupMinutes
            }),
            blocks = blocks.Where(b => OnDate(b.StartsAt, b.EndsAt) &&
                (director || shifts.Any(s => b.Overlaps(s, s.StartsAt, s.EndsAt)))),
            entries = rows.Where(x => OnDate(x.plan.StartsAt, x.plan.EndsAt)).OrderBy(x => x.plan.StartsAt)
                .Select(x => new { x.Version, plan = Describe(x.plan, now) })
        });
    }

    private object Describe(InspectionPlan p, DateTimeOffset now) => new
    {
        planId = p.Id, p.RequestId, p.VisitId, p.VisitVersion, p.ReplacesId, p.ShiftId,
        p.Shift.Purpose, p.QuoteNumber, p.AbortReason, p.AdmittedAt,
        p.Shift.MasterId, p.Shift.Bay, p.Shift.Equipment, p.AtRisk, p.ExpiresAt,
        startsAt = studio.Local(p.StartsAt), endsAt = studio.Local(p.EndsAt),
        p.ArrivedAt, p.FinishedAt, p.NextCheckAt, p.AwaitingResolution, p.BusyUntil,
        needsCall = p.Status == "confirmed" && p.NextCheckAt <= now,
        status = p.Status == "held" && p.ExpiresAt <= now ? "expired" : p.Status
    };
}
