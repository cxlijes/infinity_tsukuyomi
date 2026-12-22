using System.Security.Claims;
using Infinity.Application;
using Infinity.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Api.Staff;

internal sealed class VisitQueries(StudioDb db, TimeProvider clock, AccessLog log, QuoteOperations quotes)
{
    internal async Task<IResult> Technical(long id, Guid visitId, ClaimsPrincipal actor, CancellationToken ct)
    {
        var employee = actor.EmployeeId();
        var groupCode = actor.FindFirstValue("group");
        var plan = await (from p in db.Plans.AsNoTracking()
                          join r in db.Requests on p.RequestId equals r.Id
                          where r.Id == id && r.GroupCode == groupCode && p.VisitId == visitId &&
                              p.Shift.MasterId == employee &&
                              (p.Status == "confirmed" || p.Status == "arrived" || p.Status == "completed")
                          select new { planId = p.Id, r.Version, r.VehicleId, p.Status, p.VisitVersion,
                              p.Shift.Purpose, p.QuoteNumber, p.AtRisk, p.AbortReason, p.StageIndex,
                              p.ReviewReason, p.StopRequestedAt, p.Shift.StageData }).SingleOrDefaultAsync(ct);
        log.Add(actor, "technical_read", plan != null, id.ToString());
        await db.SaveChangesAsync(ct);
        if (plan == null) return Results.NotFound(new Failure("NOT_FOUND"));
        var vehicle = plan.Status == "completed" ? null : await db.Vehicles.Where(v => v.Id == plan.VehicleId)
            .Select(v => new { v.Id, v.Model, v.Year, v.Version, v.DistinguishingFeatures }).SingleOrDefaultAsync(ct);
        var inspection = await db.Inspections.AsNoTracking().Include(i => i.Reports.OrderBy(r => r.Revision))
            .SingleOrDefaultAsync(i => i.PlanId == plan.planId, ct);
        var work = await db.WorkRecords.AsNoTracking().Where(w => w.PlanId == plan.planId)
            .OrderBy(w => w.Sequence).ToListAsync(ct);
        // Never project prices, contact details, evidence or pending offers into a master's response.
        var scope = await db.Quotes.Where(q => q.RequestId == id && q.Number == plan.QuoteNumber &&
                (q.Status == "accepted" || q.Status == "fulfilled"))
            .Select(q => new { q.Number, q.DurationMinutes, q.FinishBy,
                lines = q.Lines.OrderBy(l => l.Position).Select(l => new { l.Work, l.Materials, l.Quantity }) })
            .SingleOrDefaultAsync(ct);
        return Results.Ok(new { plan, vehicle, inspection, work, scope });
    }

    internal async Task<IResult> History(long id, ClaimsPrincipal actor, string? reason, CancellationToken ct)
    {
        var director = actor.IsInRole(StaffSecurity.Director);
        if (director && reason is not ("quality_review" or "complaint" or "reassignment"))
        {
            log.Add(actor, "quotes_read", false, id.ToString(), "REASON_REQUIRED");
            await db.SaveChangesAsync(ct);
            return Results.UnprocessableEntity(new Failure("REASON_REQUIRED"));
        }
        var employee = actor.EmployeeId();
        var groupCode = actor.FindFirstValue("group");
        var request = await db.Requests.AsNoTracking().SingleOrDefaultAsync(r =>
            r.Id == id && (director || r.GroupCode == groupCode && r.AssignedManagerId == employee), ct);
        log.Add(actor, "quotes_read", request != null, id.ToString(), reason);
        await db.SaveChangesAsync(ct);
        if (request == null) return Results.NotFound(new Failure("NOT_FOUND"));
        var inspections = await (from i in db.Inspections.AsNoTracking().Include(i => i.Reports.OrderBy(r => r.Revision))
                                 join p in db.Plans on i.PlanId equals p.Id
                                 where p.RequestId == id orderby i.StartedAt descending
                                 select new { p.VisitId, p.FinishedAt, p.AbortReason, inspection = i }).ToListAsync(ct);
        var history = await db.Quotes.AsNoTracking().Include(q => q.Lines.OrderBy(l => l.Position))
            .Where(q => q.RequestId == id).OrderByDescending(q => q.Number).ToListAsync(ct);
        var current = await quotes.CurrentReport(request, ct);
        var now = clock.GetUtcNow();
        foreach (var q in history) q.Status = q.StateAt(now);
        var work = await db.WorkRecords.AsNoTracking().Where(w => w.RequestId == id)
            .OrderBy(w => w.At).ThenBy(w => w.Sequence).ToListAsync(ct);
        return Results.Ok(new { request.Version, currentReportId = current, inspections, quotes = history, work });
    }
}
