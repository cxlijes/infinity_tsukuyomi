using System.Security.Claims;
using Infinity.Application;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Api.Staff;

internal sealed class CalendarQueries(StudioDb db, TimeProvider clock, StudioTime studio, AccessLog log,
    QuoteOperations quotes, IConfiguration config)
{
    internal bool CallAllowed(DateTimeOffset at)
    {
        if (studio.Zone == null) return false;
        var opens = config["Calls:Opens"];
        var closes = config["Calls:Closes"];
        // Without an automatic calling window the manager must verify the time manually.
        if (opens == null && closes == null) return true;
        var local = TimeOnly.FromDateTime(studio.Local(at).DateTime);
        return TimeOnly.TryParse(opens, out var from) && TimeOnly.TryParse(closes, out var until) &&
            local >= from && local < until;
    }
    internal IQueryable<InspectionShift> EnabledShifts() =>
        from shift in db.Shifts
        join employee in db.Users on shift.MasterId equals employee.Id
        where shift.RetiredAt == null && employee.Enabled && employee.Role == StaffRole.Master && employee.GroupCode == shift.GroupCode
        select shift;

    internal async Task<Func<InspectionSlot, bool>> Allowed(StudioRequest request, DateTimeOffset now,
        DateTimeOffset lower, DateTimeOffset upper, CancellationToken ct)
    {
        var profile = await db.CheckProfile(request, now, ct);
        var days = await Days(lower, upper, ct);
        return slot => profile(slot.Start) && WithinHours(slot.Shift.Steps(), slot.Start,
            slot.Shift.Use(slot.Start, slot.BusyFrom, slot.BusyUntil), days);
    }

    internal async Task<List<StudioDay>> Days(DateTimeOffset lower, DateTimeOffset upper, CancellationToken ct)
    {
        var start = DateOnly.FromDateTime(studio.Local(lower).DateTime);
        var end = DateOnly.FromDateTime(studio.Local(upper).DateTime);
        return await db.StudioDays.Where(d => d.Date >= start && d.Date <= end)
            .GroupBy(d => d.Date).Select(g => g.OrderByDescending(d => d.Revision).First()).ToListAsync(ct);
    }

    internal bool WithinHours(IEnumerable<WorkStage> steps, DateTimeOffset cursor,
        IEnumerable<Allocation> windows, List<StudioDay> days)
    {
        foreach (var step in steps)
        {
            var until = cursor.AddMinutes(step.Minutes);
            if (step.Kind == "dry" && studio.Local(cursor).Date != studio.Local(until.AddTicks(-1)).Date)
                return false;
            cursor = until;
        }
        return windows.Where(a => a.Kind == "master").All(a => days.All(d =>
            d.Covers(studio.Local(a.From), studio.Local(a.Until.AddTicks(-1)))));
    }

    internal async Task<Capacity> Load(DateTimeOffset lower, DateTimeOffset until, DateTimeOffset now, CancellationToken ct)
    {
        var plans = await db.Plans.AsNoTracking().Include(p => p.Shift)
            .Where(p => p.BusyFrom < until && ((p.BusyUntil > lower &&
                (p.Status == "confirmed" || p.Status == "completed" || p.Status == "arrived" ||
                 (p.Status == "held" && p.ExpiresAt > now))) ||
                p.Status == "arrived"))
            .ToArrayAsync(ct);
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
        if (request.Status != "in_progress" || request.row.ConsentWithdrawnAt != null || !request.available)
            return Results.Conflict(new Failure("INSPECTION_UNAVAILABLE"));

        var now = clock.GetUtcNow();
        var original = await db.Plans.AsNoTracking().SingleOrDefaultAsync(p => p.RequestId == id &&
            (p.Status == "confirmed" || p.Status == "arrived"), ct);
        if (original != null && !original.CanChange(now))
            return Results.Conflict(new Failure("VISIT_STARTED"));
        var approved = purpose == "work" ? await db.Quotes.AsNoTracking().SingleOrDefaultAsync(q =>
            q.RequestId == id && q.Status == "accepted", ct) : null;
        if (purpose == "work" && (approved == null || (quoteNumber == null || quoteNumber == approved.Number) &&
            !await quotes.Applicable(request.row, approved, ct)))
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
        var capacity = await Load(lower.AddDays(-1), until.AddDays(1), now, ct);
        var allowed = await Allowed(request.row, now, lower.AddDays(-1), until.AddDays(1), ct);
        var slots = shifts.SelectMany(s => s.Slots())
            .Where(s => DateOnly.FromDateTime(studio.Local(s.Start).DateTime) == date &&
                (approved == null || (s.End <= approved.FinishBy && s.Shift.DurationMinutes >= approved.DurationMinutes)) &&
                !(s.Shift.Id == original?.ShiftId && s.Start == original.StartsAt) &&
                allowed(s) && capacity.CanBook(s, now, original?.Id))
            .OrderBy(s => s.Start).ThenBy(s => s.Shift.Id)
            .Select(s => new
            {
                shiftId = s.Shift.Id, s.Shift.MasterId, s.Shift.Bay, s.Shift.Equipment,
                stages = s.Shift.Steps(), s.Shift.ResumeShiftId,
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
                               select new { reminder.PlanId, reminder.HoursBefore, reminder.DueAt, reminder.RescheduledAt }).ToListAsync(ct);
        log.Add(actor, "booking_read", true, id.ToString());
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { zone = studio.Zone, request.Version, reminders,
            plans = rows.Select(p => Describe(p, now)) });
    }

    internal IQueryable<VisitReminder> DueCalls(DateTimeOffset now) =>
        from reminder in db.VisitReminders
        join plan in db.Plans on reminder.PlanId equals plan.Id
        join contact in db.CustomerContacts on plan.ConfirmedContactId equals contact.Id
        where !reminder.Cancelled && reminder.CompletedAt == null && (reminder.RescheduledAt ?? reminder.DueAt) <= now &&
            plan.Status == "confirmed" && plan.StartsAt > now && !plan.AtRisk &&
            contact.EndedAt == null && contact.UnreachableAt == null &&
            (reminder.HoursBefore == 3 || plan.StartsAt > now.AddHours(3))
        select reminder;

    internal async Task<IResult> Tasks(ClaimsPrincipal actor, CancellationToken ct)
    {
        if (studio.Zone == null) return NotConfigured();
        var now = clock.GetUtcNow();
        await StudioMaintenance.Review(db, now, ct);
        var employee = actor.EmployeeId();
        var groupCode = actor.FindFirstValue("group");
        var own = from plan in db.Plans
                  join r in db.Requests on plan.RequestId equals r.Id
                  where r.GroupCode == groupCode && r.AssignedManagerId == employee &&
                      (plan.Status == "confirmed" || plan.Status == "arrived" && plan.AtRisk)
                  select new { planId = plan.Id, plan.RequestId, r.Version, plan.VisitId, plan.VisitVersion,
                      plan.StartsAt, plan.NextCheckAt, plan.Status, plan.AtRisk, plan.ReviewReason };
        var calls = await (from reminder in DueCalls(now)
                           join plan in own on reminder.PlanId equals plan.planId
                           orderby reminder.RescheduledAt ?? reminder.DueAt
                           select new { reminder.PlanId, plan.RequestId, plan.Version, plan.StartsAt,
                               reminder.HoursBefore, dueAt = reminder.RescheduledAt ?? reminder.DueAt }).ToListAsync(ct);
        var future = await (from reminder in db.VisitReminders
                            join plan in own on reminder.PlanId equals plan.planId
                            where !plan.AtRisk && !reminder.Cancelled && reminder.CompletedAt == null && plan.StartsAt > now &&
                                db.Plans.Any(p => p.Id == plan.planId && db.CustomerContacts.Any(c =>
                                    c.Id == p.ConfirmedContactId && c.EndedAt == null && c.UnreachableAt == null)) &&
                                (reminder.HoursBefore == 3 || plan.StartsAt > now.AddHours(3))
                            select new { reminder.PlanId, plan.RequestId, plan.Version, plan.StartsAt,
                                reminder.HoursBefore, dueAt = reminder.RescheduledAt ?? reminder.DueAt }).ToArrayAsync(ct);
        var attention = await own.Where(p => p.NextCheckAt <= now || p.AtRisk)
            .OrderBy(p => p.StartsAt).ThenBy(p => p.planId).ToListAsync(ct);
        // A vehicle can already be in the studio when admission or quality control fails.
        var checks = attention.Where(p => p.Status == "confirmed" && p.NextCheckAt <= now);
        var reviews = attention.Where(p => p.AtRisk);
        log.Add(actor, "calendar_tasks", true);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { zone = studio.Zone, calls = calls.Where(c => CallAllowed(c.dueAt) && CallAllowed(now)),
            arrange = future.Where(c => !CallAllowed(c.dueAt) || c.dueAt <= now && !CallAllowed(now)), checks, reviews });
    }

    internal async Task<IResult> Calendar(DateOnly date, bool week, ClaimsPrincipal actor, CancellationToken ct)
    {
        if (studio.Zone == null) return NotConfigured();
        if (date.Year is < 2000 or >= 9999) return Results.BadRequest(new Failure("INVALID_DATE"));
        var days = week ? 7 : 1;
        var lower = studio.StartOfDay(date);
        var until = studio.StartOfDay(date.AddDays(days));
        var master = actor.IsInRole(nameof(StaffRole.Master));
        var director = actor.IsInRole(StaffSecurity.Director);
        var employee = actor.EmployeeId();
        var groupCode = actor.FindFirstValue("group");
        var now = clock.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var shifts = await EnabledShifts().AsNoTracking().Where(s => s.StartsAt < until && s.EndsAt > lower &&
            (director || (s.GroupCode == groupCode && (!master || s.MasterId == employee)))).ToListAsync(ct);
        var rows = await (from p in db.Plans.AsNoTracking().Include(p => p.Shift)
                          join r in db.Requests on p.RequestId equals r.Id
                          where p.StartsAt < until && p.EndsAt > lower &&
                              (p.Status == "confirmed" || p.Status == "arrived" || p.Status == "completed" ||
                               (!master && p.Status == "held" && p.ExpiresAt > now)) &&
                              (director || (r.GroupCode == groupCode &&
                                (master ? p.Shift.MasterId == employee : r.AssignedManagerId == employee)))
                          orderby p.StartsAt, p.Id
                          select new
                          {
                              plan = p, r.Version,
                              serviceId = director ? null : r.ServiceId,
                              model = director || r.ConsentWithdrawnAt != null || p.Status == "completed" ? null :
                                  db.Vehicles.Where(v => v.Id == r.VehicleId).Select(v => v.Model).FirstOrDefault()
                          }).ToListAsync(ct);
        var blocks = await db.ResourceBlocks.AsNoTracking()
            .Where(b => b.StartsAt < until && b.EndsAt > lower).ToListAsync(ct);
        log.Add(actor, week ? "calendar_week_read" : "calendar_day", true, date.ToString("yyyy-MM-dd"));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        object Day(DateOnly day)
        {
            var start = studio.StartOfDay(day);
            var end = studio.StartOfDay(day.AddDays(1));
            var daily = shifts.Where(s => s.StartsAt < end && s.EndsAt > start).ToArray();
            return new
            {
                date = day, zone = studio.Zone,
                shifts = daily.Select(s => new
                {
                    s.Id, s.GroupCode, s.MasterId, s.Bay, s.Equipment, s.Purpose, stages = s.Steps(), s.ReplacesShiftId, s.ResumeShiftId,
                    startsAt = studio.Local(s.StartsAt),
                    endsAt = studio.Local(s.EndsAt), s.DurationMinutes, s.StepMinutes, s.SetupMinutes, s.CleanupMinutes
                }),
                blocks = blocks.Where(b => b.StartsAt < end && b.EndsAt > start &&
                    (director || daily.Any(s => b.Overlaps(s, s.StartsAt, s.EndsAt)))),
                entries = rows.Where(x => x.plan.StartsAt < end && x.plan.EndsAt > start)
                    .Select(x => new { x.Version, x.serviceId, x.model, plan = Describe(x.plan, now) })
            };
        }
        return week ? Results.Ok(Enumerable.Range(0, days).Select(i => Day(date.AddDays(i)))) : Results.Ok(Day(date));
    }

    private object Describe(InspectionPlan p, DateTimeOffset now) => new
    {
        planId = p.Id, p.RequestId, p.VisitId, p.VisitVersion, p.ReplacesId, p.ShiftId,
        p.Shift.Purpose, p.QuoteNumber, p.AbortReason, p.AdmittedAt, p.StopRequestedAt, p.ReviewReason, p.StageIndex,
        stages = p.Shift.Steps(), p.StageStarts, p.Shift.ResumeShiftId,
        p.Shift.MasterId, p.Shift.Bay, p.Shift.Equipment, p.AtRisk, p.ExpiresAt,
        startsAt = studio.Local(p.StartsAt), endsAt = studio.Local(p.EndsAt),
        p.ArrivedAt, p.FinishedAt, p.NextCheckAt, p.AwaitingResolution, p.BusyUntil,
        needsCall = p.Status == "confirmed" && p.NextCheckAt <= now,
        status = p.Status == "held" && p.ExpiresAt <= now ? "expired" : p.Status
    };
}
