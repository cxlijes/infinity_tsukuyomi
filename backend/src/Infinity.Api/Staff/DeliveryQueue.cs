using System.Security.Claims;
using Infinity.Application;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Api.Staff;

internal record DeliveryUpdate(int Version, string? Action, Guid? AttemptId, string? RetryAt,
    bool ContactChecked, bool Reconciled);

internal static class DeliveryQueue
{
    internal static async Task Enqueue(StudioDb db, long id, string topic, DateTimeOffset now,
        InspectionPlan? plan, CancellationToken ct)
    {
        var request = await db.Requests.SingleAsync(r => r.Id == id, ct);
        if (request.ConsentWithdrawnAt != null) return;
        var contact = await db.CustomerContacts.SingleOrDefaultAsync(c => c.RequestId == id &&
            c.EndedAt == null && c.UnreachableAt == null, ct);
        var key = $"{id}/{request.Version}/{topic}/{plan?.Id}/{plan?.VisitVersion}";
        if (await db.Deliveries.AnyAsync(d => d.Key == key, ct)) return;
        DateTimeOffset? expires = null;
        if (topic == nameof(IssueQuote))
            expires = await db.Quotes.Where(q => q.RequestId == id && q.Status == "offered")
                .Select(q => (DateTimeOffset?)q.ValidUntil).SingleOrDefaultAsync(ct);
        db.Deliveries.Add(new Delivery
        {
            RequestId = id, ContactId = contact?.Id, PlanId = plan?.Id, DueAt = now, Key = key,
            Topic = topic, ExpiresAt = expires ?? (plan?.Status == "confirmed" && topic == nameof(ConfirmSlot)
                ? plan.StartsAt : null)
        });
    }

    internal static void MapDelivery(this RouteGroupBuilder staff)
    {
        var routes = staff.MapGroup("/deliveries").RequireAuthorization(p => p.RequireRole(StaffSecurity.Manager));
        routes.MapGet("/", List);
        routes.MapPost("/{deliveryId:guid}", Change);
    }

    private static IQueryable<Delivery> Own(StudioDb db, ClaimsPrincipal actor)
    {
        var manager = actor.EmployeeId();
        var groupCode = actor.FindFirstValue("group");
        return db.Deliveries.Where(d => db.Requests.Any(r => r.Id == d.RequestId && r.GroupCode == groupCode &&
            r.AssignedManagerId == manager && r.ConsentWithdrawnAt == null));
    }

    private static async Task<IResult> List(StudioDb db, ClaimsPrincipal actor, TimeProvider clock,
        IConfiguration config, AccessLog log, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var employee = actor.EmployeeId();
        var max = config.GetValue<int?>("Calls:MaxAttempts") ?? 0;
        var rows = await Own(db, actor).Where(d => d.Status == "unknown" || d.Status == "attempting" ||
            (d.Status == "pending" || d.Status == "retry") && (d.ExpiresAt == null || d.ExpiresAt > now))
            .OrderBy(d => d.DueAt).ThenBy(d => d.Id).Select(d => new { d.Id, d.Version, d.RequestId, d.PlanId, d.Topic,
                d.Status, d.AttemptId, d.Attempts, d.DueAt, d.ExpiresAt,
                needsReconciliation = d.Status == "unknown" || d.Status == "attempting" && d.OperatorId != employee,
                canRetry = d.Attempts < max && (d.ExpiresAt == null || d.ExpiresAt > now),
                due = d.DueAt <= now,
                contactCurrent = db.CustomerContacts.Any(c => c.Id == d.ContactId && c.EndedAt == null &&
                    c.UnreachableAt == null) }).ToArrayAsync(ct);
        log.Add(actor, "deliveries_read", true);
        await db.SaveChangesAsync(ct);
        return Results.Ok(rows);
    }

    private static async Task<IResult> Change(Guid deliveryId, DeliveryUpdate input, StudioDb db,
        ClaimsPrincipal actor, TimeProvider clock, AccessLog log, IConfiguration config, CalendarQueries calendar,
        CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockCalendar(ct);
        var d = await Own(db, actor).SingleOrDefaultAsync(x => x.Id == deliveryId, ct);
        if (d == null) return Results.NotFound(new Failure("NOT_FOUND"));
        var employee = actor.EmployeeId();
        var now = clock.GetUtcNow();
        if (d.Version != input.Version) return Results.Conflict(new Failure("VERSION_CONFLICT"));
        if (input.Action == "begin")
        {
            if (!calendar.CallAllowed(now)) return Results.Conflict(new Failure("CALL_WINDOW_CLOSED"));
            if (d.Status is not ("pending" or "retry") || d.DueAt > now || d.ExpiresAt <= now ||
                !input.ContactChecked || !await db.CustomerContacts.AnyAsync(c => c.Id == d.ContactId &&
                    c.EndedAt == null && c.UnreachableAt == null, ct))
                return Results.Conflict(new Failure("CONTACT_REVIEW_REQUIRED"));
            if (d.PlanId != null && !await db.Plans.AnyAsync(p => p.Id == d.PlanId && p.Status != "replaced" &&
                (d.Topic != nameof(ConfirmSlot) || p.Status == "confirmed" && !p.AtRisk) &&
                (d.Topic != "overrun" && d.Topic != "blocked" ||
                    (p.Status == "arrived" || p.Status == "confirmed") && p.AtRisk), ct))
                return Results.Conflict(new Failure("DELIVERY_OBSOLETE"));
            var attempt = new MessageAttempt { DeliveryId = d.Id, StartedAt = now, EmployeeId = employee };
            db.Attempts.Add(attempt);
            d.AttemptId = attempt.Id;
            d.AttemptedAt = now;
            d.Attempts++;
            d.OperatorId = employee;
            d.Status = "attempting";
        }
        else if (input.Action == "skip" && d.Status is "pending" or "retry") d.Status = "skipped";
        else
        {
            if (d.Status is not ("attempting" or "unknown") || d.AttemptId != input.AttemptId ||
                (d.Status == "unknown" || d.OperatorId != employee) && !input.Reconciled)
                return Results.Conflict(new Failure("RECONCILE_FIRST"));
            if (input.Action is not ("delivered" or "unknown" or "failed" or "retry"))
                return Results.UnprocessableEntity(new Failure("INVALID_RESULT"));
            if (input.Action == "retry")
            {
                var max = config.GetValue<int?>("Calls:MaxAttempts");
                if (max == null || d.Attempts >= max || StudioTime.Parse(input.RetryAt) is not { } retry ||
                    retry <= now || retry >= d.ExpiresAt || !calendar.CallAllowed(retry))
                    return Results.Conflict(new Failure("RETRY_NOT_ALLOWED"));
                d.DueAt = retry;
            }
            var attempt = await db.Attempts.SingleAsync(a => a.Id == d.AttemptId, ct);
            attempt.FinishedAt = now;
            attempt.Outcome = d.Status = input.Action;
        }
        d.Version++;
        log.Add(actor, "delivery", true, d.Id.ToString(), d.Status);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { d.Id, d.Status, d.AttemptId, d.Version });
    }
}
