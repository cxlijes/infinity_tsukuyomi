using Infinity.Application;
using Infinity.Domain;
using Microsoft.EntityFrameworkCore;
using static Infinity.Application.CalendarResult;

namespace Infinity.Api.Staff;

internal sealed partial class CalendarOperations
{
    internal async Task<CalendarResult> Reserve(StudioRequest request, InspectionPlan? visit, InspectionPlan? hold,
        Guid? shiftId, string? startsAt, Guid? visitId, int? visitVersion, CustomerContact? contact,
        int? quoteNumber, bool resourcesChecked, CancellationToken ct, bool acceptingChange = false)
    {
        if (visit != null && (visit.Status != "confirmed" || visit.VisitId != visitId || visit.VisitVersion != visitVersion))
            return Error("VISIT_CONFLICT", 409);
        if (visit == null && (visitId != null || visitVersion != null)) return Error("VISIT_CONFLICT", 409);
        if (hold != null && hold.ReplacesId != visit?.Id) return Error("VISIT_CONFLICT", 409);

        var start = hold?.StartsAt ?? StudioTime.Parse(startsAt);
        var selected = hold?.ShiftId ?? shiftId;
        if (start == null || selected == null) return Error("PLAN_REQUIRED");

        var shift = await queries.EnabledShifts().SingleOrDefaultAsync(s =>
            s.Id == selected && s.GroupCode == request.GroupCode, ct);
        var slot = shift?.Slots().SingleOrDefault(s => s.Start == start);
        if (slot == null || shift == null ||
            !await ServiceAvailable(request, ct) ||
            !(await queries.Allowed(request, Now(), slot.BusyFrom, slot.BusyUntil, ct))(slot))
        {
            if (hold != null) hold.Status = "released";
            return Error("INSPECTION_UNAVAILABLE", 409);
        }
        if (visit?.ShiftId == shift.Id && visit.StartsAt == start) return Error("SAME_PLAN", 409);
        var amendment = visit?.QuoteNumber != null && quoteNumber != null && visit.QuoteNumber != quoteNumber;
        if ((visit != null && visit.QuoteNumber != quoteNumber && !amendment) ||
            (hold != null && hold.QuoteNumber != quoteNumber) ||
            (shift.Purpose == "work") != quoteNumber.HasValue) return Error("PURPOSE_CONFLICT", 409);
        DateTimeOffset? offerDeadline = null;
        if (shift.Purpose == "work")
        {
            var approved = await db.Quotes.SingleOrDefaultAsync(q => q.RequestId == request.Id &&
                q.Number == quoteNumber, ct);
            if (amendment)
            {
                if (approved?.Status != "offered" || approved.BaseNumber != visit!.QuoteNumber ||
                    (contact != null && !acceptingChange)) return Error("DECISION_REQUIRED", 409);
                offerDeadline = approved.ValidUntil;
            }
            else if (approved?.Status != "accepted") return Error("WORK_NOT_AUTHORIZED", 409);
            if (!resourcesChecked || approved == null || approved.FinishBy < slot.End ||
                approved.DurationMinutes > shift.DurationMinutes || !await quotes.Applicable(request, approved, ct))
                return Error("WORK_NOT_AUTHORIZED", 409);
        }

        // A replacement may overlap its own original only. Against every other request
        // the union of both intervals remains occupied until commit or expiry.
        var capacity = await queries.Load(slot.BusyFrom, slot.BusyUntil, Now(), ct);
        var now = Now();
        if (offerDeadline <= now) return Error("QUOTE_EXPIRED", 410);
        if (hold?.ExpiresAt <= now)
        {
            hold.Status = "expired";
            return Error("HOLD_INACTIVE", 410);
        }
        if (visit != null && !visit.CanChange(now)) return Error("VISIT_STARTED", 409);
        if (!capacity.CanBook(slot, now, visit?.Id, hold?.Id))
        {
            if (hold != null) hold.Status = "released";
            return Error("SLOT_TAKEN", 409);
        }

        if (contact == null)
        {
            // Reserve only plans that can still be confirmed throughout the full ten minutes.
            var expiry = now.AddMinutes(10);
            if (offerDeadline < expiry || slot.BusyFrom < expiry ||
                (visit is { AwaitingResolution: false } && visit.StartsAt < expiry))
                return Error("HOLD_TOO_LATE", 409);
            var pending = NewPlan(request.Id, slot, visit?.Id, expiry);
            pending.QuoteNumber = quoteNumber;
            db.Plans.Add(pending);
            return Created(new
            {
                version = request.Version + 1, holdId = pending.Id, pending.ExpiresAt, pending.ReplacesId,
                startsAt = studio.Local(pending.StartsAt), endsAt = studio.Local(pending.EndsAt), zone = studio.Zone
            });
        }

        if (visit != null)
        {
            visit.Status = "replaced";
            visit.NextCheckAt = null;
            await CancelReminders(visit.Id, ct);
            // Free the partial unique index inside the current transaction.
            await db.SaveChangesAsync(ct);
        }
        var plan = hold ?? NewPlan(request.Id, slot, visit?.Id, null);
        if (hold == null) db.Plans.Add(plan);
        plan.Status = "confirmed";
        plan.QuoteNumber = quoteNumber;
        plan.VisitId = visit?.VisitId ?? Guid.NewGuid();
        plan.VisitVersion = (visit?.VisitVersion ?? 0) + 1;
        plan.ConfirmedAt = now;
        plan.ConfirmedContactId = contact.Id;
        plan.NextCheckAt = plan.StartsAt.AddMinutes(15);
        contact.VerifiedAt ??= now;
        foreach (var hours in new[] { 24, 3 })
        {
            var due = plan.StartsAt.AddHours(-hours);
            if (due > now)
                db.VisitReminders.Add(new VisitReminder { PlanId = plan.Id, DueAt = due, HoursBefore = hours });
        }
        return VisitResult(request, plan, visit == null);
    }

    private async Task<bool> ServiceAvailable(StudioRequest request, CancellationToken ct) =>
        request.ServiceId == null || await db.Services.AnyAsync(s => s.Id == request.ServiceId && s.Available &&
            !s.Variants.Any(v => request.VariantIds.Contains(v.Id) && !v.Available), ct);

    private static InspectionPlan NewPlan(long id, InspectionSlot slot, Guid? replaces, DateTimeOffset? expires) =>
        new()
        {
            RequestId = id, Shift = slot.Shift, ShiftId = slot.Shift.Id, ReplacesId = replaces,
            StartsAt = slot.Start, EndsAt = slot.End, BusyFrom = slot.BusyFrom, BusyUntil = slot.BusyUntil,
            Status = expires == null ? "confirmed" : "held", ExpiresAt = expires
        };

    private async Task<CalendarResult> Cancel(StudioRequest request, InspectionPlan visit, InspectionPlan? hold,
        string status, CancellationToken ct)
    {
        if (hold != null) hold.Status = "released";
        visit.Status = status;
        visit.VisitVersion++;
        visit.NextCheckAt = null;
        await CancelReminders(visit.Id, ct);
        return VisitResult(request, visit);
    }

    private Task CancelReminders(Guid planId, CancellationToken ct) =>
        db.VisitReminders.Where(r => r.PlanId == planId && !r.Cancelled && r.CompletedAt == null)
            .ExecuteUpdateAsync(q => q.SetProperty(r => r.Cancelled, true), ct);

    private CalendarResult VisitResult(StudioRequest request, InspectionPlan plan, bool created = false) =>
        new(created ? 201 : 200, new
        {
            version = request.Version + 1, plan.VisitId, plan.VisitVersion, plan.Status, plan.NextCheckAt,
            plan.AwaitingResolution, plan.BusyUntil, plan.AtRisk, plan.ReviewReason, plan.StopRequestedAt,
            purpose = plan.Shift.Purpose, plan.QuoteNumber, zone = studio.Zone,
            startsAt = studio.Local(plan.StartsAt), endsAt = studio.Local(plan.EndsAt)
        });
}
