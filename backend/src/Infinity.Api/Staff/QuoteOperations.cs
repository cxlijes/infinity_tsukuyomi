using System.Globalization;
using Infinity.Application;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static Infinity.Application.QuoteValidation;

namespace Infinity.Api.Staff;

internal sealed record QuoteResult(Quote? Quote, string? Error = null, int Status = 409);

internal sealed class QuoteOperations(StudioDb db, IConfiguration config)
{
    // Use the last completed inspection and its last correction, never a manager-supplied vehicle.
    public async Task<Guid?> CurrentReport(StudioRequest request, CancellationToken ct)
    {
        if (request.VehicleId == null) return null;
        return await (from inspection in db.Inspections
                      join plan in db.Plans on inspection.PlanId equals plan.Id
                      join vehicle in db.Vehicles on inspection.VehicleId equals vehicle.Id
                      from report in inspection.Reports
                      where plan.RequestId == request.Id && plan.Status == "completed" &&
                          inspection.VehicleId == request.VehicleId && inspection.VehicleVersion == vehicle.Version
                      orderby inspection.StartedAt descending, report.Revision descending
                      select report.Feasible ? (Guid?)report.Id : null).FirstOrDefaultAsync(ct);
    }

    public async Task<bool> Applicable(StudioRequest request, Quote quote, CancellationToken ct)
    {
        var current = await CurrentReport(request, ct);
        if (current == null) return false;
        if (current == quote.ReportId) return true;
        return quote.Status == "accepted" && await db.InspectionReports.AnyAsync(r =>
            r.Id == current && r.PreservesQuoteNumber == quote.Number && r.Feasible, ct);
    }

    private bool Authorized(string? currency, decimal total) =>
        currency is { Length: 3 } && currency.All(c => c is >= 'A' and <= 'Z') &&
        currency == config["Quotes:Currency"] &&
        decimal.TryParse(config["Quotes:MaxTotal"], NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var max) && max > 0 && total <= max;

    public async Task<QuoteResult> Apply(StudioRequest request, IQuoteChange input, Guid actor,
        DateTimeOffset now, CalendarOperations calendar, CancellationToken ct)
    {
        var all = db.Quotes.Where(q => q.RequestId == request.Id);
        var active = await all.SingleOrDefaultAsync(q => q.Status == "accepted", ct);
        var offered = await all.SingleOrDefaultAsync(q => q.Status == "offered", ct);
        var expired = offered?.ValidUntil <= now;
        var booked = await db.Plans.Where(p => p.RequestId == request.Id && p.QuoteNumber != null &&
            (p.Status == "confirmed" || p.Status == "arrived" || p.Status == "held" && p.ExpiresAt > now))
            .Include(p => p.Shift).ToListAsync(ct);
        var held = booked.SingleOrDefault(p => p.Status == "held");
        var visit = booked.SingleOrDefault(p => p.Status != "held");
        if (visit?.StopRequestedAt != null) return new(null, "RETURN_REQUIRED");
        switch (input)
        {
            case IssueQuote issue:
                if (offered != null && !expired) return new(null, "OFFER_EXISTS");
                if (issue.BaseNumber != active?.Number) return new(null, "BASE_CHANGED");
                if (issue.ReportId != await CurrentReport(request, ct)) return new(null, "INSPECTION_REQUIRED");
                if (issue.Lines is not { Length: > 0 and <= 50 } || !issue.Lines.All(Valid) ||
                    !Text(issue.Applicability, 1000) || issue.DurationMinutes is < 1 or > 1440 ||
                    (active != null && !Text(issue.Changes, 1000)) || (active == null && issue.Changes != null) ||
                    StudioTime.Parse(issue.ValidUntil) is not { } until || until <= now ||
                    StudioTime.Parse(issue.FinishBy) is not { } finish || finish <= until)
                    return new(null, "INVALID_TERMS", 422);
                var lines = issue.Lines.Select((l, i) => new QuoteLine
                {
                    Position = i + 1, Work = l!.Work!.Trim(), Materials = l.Materials!.Trim(),
                    Quantity = l.Quantity, UnitPrice = l.UnitPrice!.Value
                }).ToList();
                var total = lines.Sum(l => l.Amount);
                if (total <= 0) return new(null, "INVALID_TOTAL", 422);
                if (!Authorized(issue.Currency, total)) return new(null, "PRICE_NOT_AUTHORIZED", 403);
                if (expired)
                {
                    offered!.Status = "expired";
                    offered.EndedAt = offered.ValidUntil;
                    await db.SaveChangesAsync(ct);
                }
                var quote = new Quote
                {
                    RequestId = request.Id, Number = (await all.MaxAsync(q => (int?)q.Number, ct) ?? 0) + 1,
                    ReportId = issue.ReportId, IssuedAt = now, IssuedBy = actor, BaseNumber = active?.Number,
                    ValidUntil = until, FinishBy = finish, Applicability = issue.Applicability!.Trim(),
                    Lines = lines, DurationMinutes = issue.DurationMinutes, Changes = issue.Changes?.Trim(),
                    Currency = issue.Currency!, Total = total
                };
                db.Quotes.Add(quote);
                return new(quote);

            case DecideQuote decision:
                if (offered == null || offered.Number != decision.Number) return new(null, "NOT_OFFERED");
                if (expired) return new(null, "QUOTE_EXPIRED", 410);
                if (!decision.IdentityConfirmed || !decision.TermsConfirmed ||
                    decision.Decision is not ("accept" or "decline") ||
                    decision.Channel is not ("phone" or "in_person" or "chat") || !Text(decision.Evidence, 500))
                    return new(null, "DECISION_EVIDENCE_REQUIRED", 422);
                if (decision.Channel == "phone" && !await db.CustomerContacts.AnyAsync(c =>
                    c.RequestId == request.Id && c.EndedAt == null && c.UnreachableAt == null && c.VerifiedAt != null, ct))
                    return new(null, "CONTACT_UNAVAILABLE");
                if (decision.Decision == "accept")
                {
                    if (!decision.ApplicabilityChecked || offered.ReportId != await CurrentReport(request, ct))
                        return new(null, "RECHECK_INSPECTION");
                    if (!Authorized(offered.Currency, offered.Total)) return new(null, "PRICE_NOT_AUTHORIZED", 403);
                    if (offered.BaseNumber != active?.Number) return new(null, "BASE_CHANGED");
                    if (decision.HoldId != null)
                    {
                        if (!decision.PlanConfirmed || held == null || held.Id != decision.HoldId ||
                            held.QuoteNumber != offered.Number || visit == null || held.ReplacesId != visit.Id)
                            return new(null, "REPLAN_REQUIRED");
                        var contact = await db.CustomerContacts.SingleOrDefaultAsync(c => c.RequestId == request.Id &&
                            c.EndedAt == null && c.UnreachableAt == null, ct);
                        if (contact == null || contact.Phone != PhoneNumber.Normalize(decision.Phone))
                            return new(null, "PHONE_CONFIRMATION_REQUIRED", 422);
                        var move = await calendar.Reserve(request, visit, held, null, null, visit.VisitId,
                            visit.VisitVersion, contact, offered.Number, true, ct, acceptingChange: true);
                        if (move.Body is Failure failure) return new(null, failure.Code, move.Status);
                    }
                    else
                    {
                        if (held != null) return new(null, "REPLAN_REQUIRED");
                        if (visit != null)
                        {
                            // An amendment on site can use only the already reserved working interval.
                            var workEnd = visit.BusyUntil.AddMinutes(-visit.Shift.CleanupMinutes);
                            if (!decision.PlanConfirmed || visit.AtRisk || workEnd > offered.FinishBy ||
                                visit.Shift.DurationMinutes < offered.DurationMinutes ||
                                (visit.Status == "confirmed" ? visit.StartsAt <= now : workEnd <= now))
                                return new(null, "REPLAN_REQUIRED");
                        }
                    }
                    if (active != null)
                    {
                        End(active, "replaced", "new_version", actor, now);
                        // Release the partial unique index inside this same transaction.
                        await db.SaveChangesAsync(ct);
                    }
                    if (visit != null && held == null)
                    {
                        visit.QuoteNumber = offered.Number;
                        visit.VisitVersion++;
                    }
                    offered.Status = "accepted";
                }
                else
                {
                    if (held?.QuoteNumber == offered.Number) held.Status = "released";
                    offered.Status = "declined";
                }
                offered.DecisionBy = actor;
                offered.DecidedAt = now;
                offered.Channel = decision.Channel;
                offered.Decision = decision.Decision;
                offered.Evidence = decision.Evidence!.Trim();
                return new(offered);

            case WithdrawQuote withdraw:
                if (offered == null || offered.Number != withdraw.Number) return new(null, "NOT_OFFERED");
                if (expired) return new(null, "QUOTE_EXPIRED", 410);
                if (!Text(withdraw.Reason, 500)) return new(null, "REASON_REQUIRED", 422);
                if (held?.QuoteNumber == offered.Number) held.Status = "released";
                End(offered, "withdrawn", withdraw.Reason!, actor, now);
                return new(offered);

            case TerminateQuote stop:
                if (active == null || active.Number != stop.Number) return new(null, "NOT_ACCEPTED");
                if (!stop.Settled || !stop.ClientAgreed || !Text(stop.Reason, 500))
                    return new(null, "SETTLEMENT_REQUIRED", 422);
                if (booked.Count > 0 || offered != null && !expired) return new(null, "OPEN_OBLIGATIONS");
                End(active, "terminated", stop.Reason!, actor, now);
                return new(active);

            default: return new(null, "UNKNOWN_COMMAND", 422);
        }
    }

    private static void End(Quote quote, string state, string reason, Guid actor, DateTimeOffset at)
    {
        quote.Status = state;
        quote.EndReason = reason.Trim();
        quote.EndedBy = actor;
        quote.EndedAt = at;
    }
}
