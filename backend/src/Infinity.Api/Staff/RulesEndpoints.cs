using System.Security.Claims;
using Infinity.Application;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Api.Staff;

internal record ServicePolicy(int Revision, string? Mode, string[]? ExcludedModels, string? EffectiveAt, bool Preview);
internal record DayPolicy(int Revision, int[]? Intervals, bool Preview);

internal static class RulesEndpoints
{
    internal static void MapPolicies(this RouteGroupBuilder director)
    {
        director.MapGet("/policies", async (StudioDb db, CancellationToken ct) => Results.Ok(new
        {
            services = await db.ServiceRules.AsNoTracking().OrderBy(r => r.ServiceId).ThenBy(r => r.Revision).ToListAsync(ct),
            days = await db.StudioDays.AsNoTracking().OrderBy(d => d.Date).ThenBy(d => d.Revision).ToListAsync(ct)
        }));
        director.MapPut("/services/{serviceId}/policy", Service);
        director.MapPut("/calendar/days/{date}", Day);
    }

    private static async Task<IResult> Service(string serviceId, ServicePolicy input, TimeProvider clock,
        StudioDb db, ClaimsPrincipal actor, AccessLog log, CancellationToken ct)
    {
        if (input.Mode is not ("bookable" or "estimate" or "hidden") ||
            StudioTime.Parse(input.EffectiveAt) is not { } at ||
            input.ExcludedModels is { Length: > 200 } || input.ExcludedModels?.Any(m => !QuoteValidation.Text(m, 120)) == true)
            return Results.UnprocessableEntity(new Failure("INVALID_POLICY"));
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockCalendar(ct);
        if (!await db.Services.AnyAsync(s => s.Id == serviceId, ct)) return Results.NotFound(new Failure("NOT_FOUND"));
        var prior = await db.ServiceRules.Where(r => r.ServiceId == serviceId).OrderByDescending(r => r.Revision)
            .FirstOrDefaultAsync(ct);
        if ((prior?.Revision ?? 0) != input.Revision || prior?.EffectiveAt >= at || at < clock.GetUtcNow())
            return Results.Conflict(new Failure("POLICY_CONFLICT"));
        var rule = new ServiceRule { ServiceId = serviceId, Revision = input.Revision + 1,
            Mode = input.Mode, EffectiveAt = at, ActorId = actor.EmployeeId(),
            ExcludedModels = (input.ExcludedModels ?? []).Select(m => m.Trim().ToUpperInvariant()).Distinct().ToArray() };
        var now = clock.GetUtcNow();
        var rows = await (from r in db.Requests where r.ServiceId == serviceId
                          from p in db.Plans.Where(p => p.RequestId == r.Id && p.BusyUntil > at &&
                              (p.Status == "confirmed" || p.Status == "arrived" || p.Status == "held" && p.ExpiresAt > now))
                          select new { r.Id, p.VisitId, model = db.Vehicles.Where(v => v.Id == r.VehicleId)
                              .Select(v => v.Model).FirstOrDefault() }).ToListAsync(ct);
        var conflicts = rows.Where(x => !rule.Allows(x.model)).Select(x => new { x.Id, x.VisitId }).ToArray();
        if (input.Preview) return Results.Ok(new { conflicts });
        if (conflicts.Length > 0) return Results.Conflict(new Failure("ACTIVE_OBLIGATIONS"));
        db.ServiceRules.Add(rule);
        log.Add(actor, "policy_publish", true, serviceId, rule.Mode);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(rule);
    }

    private static async Task<IResult> Day(DateOnly date, DayPolicy input, StudioTime zone, StudioDb db,
        TimeProvider clock, ClaimsPrincipal actor, AccessLog log, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (zone.Zone == null || date < DateOnly.FromDateTime(zone.Local(now).DateTime) || date.Year >= 9999 ||
            input.Intervals is not { Length: <= 48 } points || points.Length % 2 != 0 ||
            points.Any(t => t < 0 || t > 1440) || points.Zip(points.Skip(1)).Any(x => x.First >= x.Second))
            return Results.UnprocessableEntity(new Failure("INVALID_DAY"));
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockCalendar(ct);
        var previous = await db.StudioDays.Where(d => d.Date == date).MaxAsync(d => (int?)d.Revision, ct) ?? 0;
        if (previous != input.Revision) return Results.Conflict(new Failure("VERSION_CONFLICT"));
        var day = new StudioDay { Date = date, Intervals = points, Revision = previous + 1,
            ActorId = actor.EmployeeId(), PublishedAt = now };
        var midnight = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var rows = await db.Plans.AsNoTracking().Include(p => p.Shift)
            .Where(p => p.BusyUntil > midnight.AddDays(-1) && p.BusyFrom < midnight.AddDays(2) &&
            (p.Status == "confirmed" || p.Status == "arrived" || p.Status == "held" && p.ExpiresAt > now))
            .ToListAsync(ct);
        var conflicts = rows.Where(p => p.Shift.Use(p.StartedAt ?? p.StartsAt, p.BusyFrom, p.BusyUntil, p.StageStarts)
                .Any(a => a.Kind == "master" && !day.Covers(zone.Local(a.From), zone.Local(a.Until.AddTicks(-1)))))
            .Select(p => new { p.RequestId, p.VisitId }).ToArray();
        if (input.Preview) return Results.Ok(new { conflicts });
        if (conflicts.Length > 0) return Results.Conflict(new Failure("ACTIVE_OBLIGATIONS"));
        db.StudioDays.Add(day);
        log.Add(actor, "day_publish", true, date.ToString("yyyy-MM-dd"));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(day);
    }
}
