using Infinity.Application;
using Infinity.Domain;
using Microsoft.EntityFrameworkCore;
using static Infinity.Application.CalendarResult;
using static Infinity.Application.QuoteValidation;

namespace Infinity.Api.Staff;

internal sealed partial class CalendarOperations
{
    private async Task<CalendarResult> Technical(StudioRequest request, IMasterCommand input,
        Guid employee, DateTimeOffset now, CancellationToken ct)
    {
        if (input.Version != request.Version) return Error("VERSION_CONFLICT", 409);
        if (request.Status != "in_progress") return Error("REQUEST_NOT_ACTIVE", 409);
        var plan = await db.Plans.Include(p => p.Shift).SingleOrDefaultAsync(p => p.RequestId == request.Id &&
            p.VisitId == input.VisitId && p.Status != "replaced" && p.Shift.MasterId == employee, ct);
        if (plan == null || plan.VisitVersion != input.VisitVersion) return Error("VISIT_CONFLICT", 409);
        var inspection = await db.Inspections.Include(i => i.Reports).SingleOrDefaultAsync(i => i.PlanId == plan.Id, ct);
        Guid? reportId = null;
        if (plan.StopRequestedAt != null && input is not ReturnStopped) return Error("RETURN_REQUIRED", 409);
        switch (input)
        {
            case ReturnStopped handover:
                if (plan.StopRequestedAt == null || plan.Status != "arrived" || plan.QuoteNumber == null)
                    return Error("STOP_REQUIRED", 409);
                if (!handover.Safe || !handover.RecipientChecked || !Text(handover.Performed, 2000))
                    return Error("SAFE_TRANSFER_REQUIRED");
                var terms = await db.Quotes.SingleAsync(q => q.RequestId == request.Id && q.Number == plan.QuoteNumber, ct);
                if (terms.Status != "accepted") return Error("QUOTE_CONFLICT", 409);
                terms.Status = "terminated";
                terms.EndReason = plan.StopReason;
                terms.EndedAt = now;
                terms.EndedBy = employee;
                var seq = await db.WorkRecords.CountAsync(w => w.PlanId == plan.Id, ct);
                db.WorkRecords.Add(Record(plan, employee, now, seq + 1, "returned", handover.Performed!.Trim()));
                plan.AbortReason = "stopped";
                plan.Status = "completed";
                plan.FinishedAt = now;
                plan.BusyUntil = now.AddMinutes(plan.Shift.CleanupMinutes);
                plan.AtRisk = false;
                plan.ReviewReason = null;
                break;
            case StartVisit start:
                if (plan.Status != "arrived" || inspection != null || !await ServiceAvailable(request, ct) ||
                    await db.WorkRecords.AnyAsync(w => w.PlanId == plan.Id, ct))
                    return Error("START_UNAVAILABLE", 409);
                var vehicle = await db.Vehicles.SingleOrDefaultAsync(v => v.Id == request.VehicleId, ct);
                if (vehicle == null || vehicle.Id != start.VehicleId || vehicle.Version != start.VehicleVersion ||
                    !start.VehicleChecked || !start.AuthorityChecked || !start.Safe)
                {
                    plan.AtRisk = true;
                    plan.ReviewReason = "admission";
                    return Error("ADMISSION_CHECK_REQUIRED", 409);
                }
                var end = now.AddMinutes(plan.Shift.DurationMinutes);
                var slot = new InspectionSlot(plan.Shift, now, end, now, end.AddMinutes(plan.Shift.CleanupMinutes));
                var capacity = await queries.Load(now, slot.BusyUntil, now, ct);
                if (now < plan.StartsAt || !(await queries.Allowed(request, now, now, slot.BusyUntil, ct))(slot) ||
                    !slot.Fits(now, capacity.Plans, capacity.Blocks, plan.Id, null))
                    return Error("REPLAN_REQUIRED", 409);
                if (plan.QuoteNumber != start.QuoteNumber) return Error("QUOTE_CONFLICT", 409);
                if (plan.QuoteNumber == null)
                {
                    db.Inspections.Add(new Inspection
                    {
                        PlanId = plan.Id, MasterId = employee, VehicleId = vehicle.Id, VehicleVersion = vehicle.Version,
                        Model = vehicle.Model, StartedAt = now
                    });
                }
                else
                {
                    var quote = await db.Quotes.SingleOrDefaultAsync(q => q.RequestId == request.Id &&
                        q.Number == plan.QuoteNumber && q.Status == "accepted", ct);
                    if (quote == null || !start.MaterialsReady || quote.FinishBy < end ||
                        !await quotes.Applicable(request, quote, ct) ||
                        await db.Quotes.AnyAsync(q => q.RequestId == request.Id && q.Status == "offered" && q.ValidUntil > now, ct))
                        return Error("WORK_NOT_AUTHORIZED", 409);
                    db.WorkRecords.Add(Record(plan, employee, now, 1, "started"));
                }
                plan.AtRisk = false;
                plan.AdmittedAt = plan.StartedAt = now;
                plan.StageStarts = [now];
                plan.ReviewReason = null;
                plan.BusyUntil = slot.BusyUntil;
                break;

            case RecordInspection report:
                if (plan.QuoteNumber != null || inspection == null || plan.Status is not ("arrived" or "completed"))
                    return Error("INSPECTION_NOT_STARTED", 409);
                var prior = inspection.Reports.MaxBy(r => r.Revision);
                if (prior?.Id != report.Corrects || (prior == null && plan.Status != "arrived"))
                    return Error("REPORT_CONFLICT", 409);
                if (!Text(report.Findings, 2000) || !Text(report.Recommendation, 2000) || report.Feasible == null ||
                    (prior != null ? !Text(report.Reason, 500) : report.Reason != null))
                    return Error("INVALID_REPORT");
                if (report.PreservesQuoteNumber != null && (prior == null || !report.Feasible.Value ||
                    !await db.Quotes.AnyAsync(q => q.RequestId == request.Id &&
                        q.Number == report.PreservesQuoteNumber && q.Status == "accepted" &&
                        db.InspectionReports.Any(r => r.Id == q.ReportId && r.PlanId == plan.Id), ct)))
                    return Error("INVALID_BASE");
                var entry = new InspectionReport
                {
                    PreservesQuoteNumber = report.PreservesQuoteNumber,
                    AuthorId = employee, PlanId = plan.Id, Revision = (prior?.Revision ?? 0) + 1,
                    RecordedAt = now, Findings = report.Findings!.Trim(), Recommendation = report.Recommendation!.Trim(),
                    Feasible = report.Feasible.Value, CorrectionReason = report.Reason?.Trim()
                };
                db.InspectionReports.Add(entry);
                reportId = entry.Id;
                break;

            case AdvanceStage move:
                var stages = plan.Shift.Steps();
                if (!move.Confirmed || plan.Status != "arrived" || plan.StartedAt == null ||
                    move.StageIndex != plan.StageIndex + 1 || move.StageIndex >= stages.Length)
                    return Error("STAGE_CONFLICT", 409);
                var previous = plan.StageStarts ?? [plan.StartedAt.Value];
                var boundary = previous[^1].AddMinutes(stages[plan.StageIndex].Minutes);
                if (now < boundary) return Error("STAGE_NOT_DUE", 409);
                var next = stages[move.StageIndex];
                var finish = now.AddMinutes(stages.Skip(move.StageIndex).Sum(s => s.Minutes));
                var until = finish.AddMinutes(plan.Shift.CleanupMinutes);
                DateTimeOffset[] timeline = [.. previous, now];
                var occupied = await queries.Load(now, until, now, ct);
                var need = plan.Shift.Use(plan.StartedAt.Value, plan.BusyFrom, until, timeline)
                    .Where(a => a.From >= now).ToArray();
                if (until > plan.Shift.EndsAt ||
                    !queries.WithinHours(stages.Skip(move.StageIndex), now, need, await queries.Days(now, until, ct)) ||
                    !await db.Quotes.AnyAsync(q => q.RequestId == request.Id &&
                    q.Number == plan.QuoteNumber && q.Status == "accepted" && q.FinishBy >= finish, ct) ||
                    need.Any(a => occupied.Blocks.Any(a.Blocked) ||
                    occupied.Plans.Any(p => p.Id != plan.Id && p.Use(now).Any(a.Intersects))))
                    return Error("STAGE_UNAVAILABLE", 409);
                plan.StageStarts = timeline;
                plan.BusyUntil = until;
                plan.StageIndex = move.StageIndex;
                var sequence = await db.WorkRecords.CountAsync(w => w.PlanId == plan.Id, ct);
                db.WorkRecords.Add(Record(plan, employee, now, sequence + 1, next.Kind, next.Bay));
                break;
            case WorkControl control:
                var steps = plan.Shift.Steps();
                if (plan.StageIndex + 1 != steps.Length || steps[^1].Kind == "dry" &&
                    plan.StageStarts![^1].AddMinutes(steps[^1].Minutes) > now)
                    return Error("STAGES_INCOMPLETE", 409);
                if (plan.Status != "arrived" || plan.QuoteNumber != control.QuoteNumber)
                    return Error("QUOTE_CONFLICT", 409);
                if (!Text(control.Result, 2000) || control.Passed == null) return Error("CONTROL_REQUIRED");
                var count = await db.WorkRecords.CountAsync(w => w.PlanId == plan.Id, ct);
                if (count == 0) return Error("WORK_NOT_STARTED", 409);
                db.WorkRecords.Add(Record(plan, employee, now, count + 1,
                    control.Passed.Value ? "passed" : "defect", control.Result!.Trim()));
                plan.AtRisk = !control.Passed.Value;
                plan.ReviewReason = plan.AtRisk ? "defect" : null;
                break;

            default: return Error("INVALID_COMMAND");
        }
        plan.VisitVersion++;
        return Ok(new { version = request.Version + 1, plan.VisitId, plan.VisitVersion, reportId, plan.AtRisk });
    }

    private async Task<CalendarResult?> CheckRelease(InspectionPlan plan, VisitFact fact, DateTimeOffset now,
        CancellationToken ct)
    {
        if (!fact.RecipientChecked)
        {
            plan.AtRisk = true;
            plan.ReviewReason = "recipient";
            return Error("RECIPIENT_REQUIRED");
        }
        var last = await db.WorkRecords.Where(w => w.PlanId == plan.Id).OrderByDescending(w => w.Sequence)
            .FirstOrDefaultAsync(ct);
        var reported = await db.InspectionReports.AnyAsync(r => r.PlanId == plan.Id, ct);
        if (fact.AbortReason != null)
        {
            if (fact.AbortReason is not ("wrong_vehicle" or "no_authority" or "unsafe" or "resource_failure") ||
                last != null || reported) return Error("INVALID_ABORT", 409);
            plan.AbortReason = fact.AbortReason;
            return null;
        }
        if (plan.QuoteNumber == null) return reported ? null : Error("REPORT_REQUIRED", 409);
        if (last?.Kind != "passed" || last.QuoteNumber != plan.QuoteNumber) return Error("CONTROL_REQUIRED", 409);
        var approved = await db.Quotes.SingleAsync(q => q.RequestId == plan.RequestId && q.Number == plan.QuoteNumber, ct);
        if (approved.Status != "accepted" || await db.Quotes.AnyAsync(q =>
            q.RequestId == plan.RequestId && q.Status == "offered" && q.ValidUntil > now, ct))
            return Error("QUOTE_CONFLICT", 409);
        db.WorkRecords.Add(Record(plan, plan.Shift.MasterId, now, last.Sequence + 1, "delivered"));
        approved.Status = "fulfilled";
        approved.EndedBy = plan.Shift.MasterId;
        approved.EndedAt = now;
        return null;
    }

    private static WorkRecord Record(InspectionPlan plan, Guid employee, DateTimeOffset now,
        int sequence, string kind, string? result = null) => new()
    {
        PlanId = plan.Id, MasterId = employee, RequestId = plan.RequestId, At = now, Sequence = sequence,
        Kind = kind, Result = result, QuoteNumber = plan.QuoteNumber!.Value
    };
}
