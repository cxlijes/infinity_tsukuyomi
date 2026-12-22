using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Api.Staff;

internal sealed class StudioMaintenance(IServiceScopeFactory scopes, TimeProvider clock, IConfiguration config,
    ILogger<StudioMaintenance> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<StudioDb>();
                var now = clock.GetUtcNow();
                await Review(db, now, stoppingToken);
                await db.RedactExpired(now, config.GetValue<int?>("Privacy:ClosedContactDays"), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError("Studio maintenance failed: {Type}", ex.GetType().Name); }
        }
    }

    internal static async Task Review(StudioDb db, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockCalendar(ct);
        var occupied = await db.Plans.Include(p => p.Shift)
            .Where(p => p.Status == "arrived").ToListAsync(ct);
        var overruns = new List<Allocation>();
        foreach (var active in occupied)
        {
            var late = active.Use(now).Where(a => a.Until == DateTimeOffset.MaxValue).ToArray();
            if (late.Length == 0) continue;
            // Even immediate handover cannot free the bay before the cleanup buffer.
            var earliest = now.AddMinutes(active.Shift.CleanupMinutes).AddTicks(1);
            overruns.AddRange(late.Select(a => a with { Until = earliest }));
            if (active.AtRisk) continue;
            active.AtRisk = true;
            active.ReviewReason = "overrun";
            await DeliveryQueue.Enqueue(db, active.RequestId, "overrun", now, active, ct);
        }
        if (overruns.Count > 0)
        {
            var horizon = overruns.Max(a => a.Until);
            var upcoming = await db.Plans.Include(p => p.Shift).Where(p =>
                (p.Status == "confirmed" || p.Status == "held" && p.ExpiresAt > now) &&
                p.BusyUntil > now && p.BusyFrom <= horizon).ToArrayAsync(ct);
            foreach (var p in upcoming.Where(p => p.Use(now).Any(a =>
                a.Until > now && overruns.Any(a.Intersects))))
            {
                if (p.Status == "held") p.Status = "released";
                else if (!p.AtRisk)
                {
                    p.AtRisk = true;
                    p.ReviewReason = "overrun";
                    await DeliveryQueue.Enqueue(db, p.RequestId, "overrun", now, p, ct);
                }
            }
        }
        await db.Photos.Where(p => p.DeleteAt <= now).ExecuteDeleteAsync(ct);
        await db.Deliveries.Where(d => (d.Status == "pending" || d.Status == "retry") && d.ExpiresAt <= now)
            .ExecuteUpdateAsync(set => set.SetProperty(d => d.Status, "expired")
                .SetProperty(d => d.Version, d => d.Version + 1), ct);
        await db.VisitReminders.Where(r => !r.Cancelled && r.CompletedAt == null &&
            db.Plans.Any(p => p.Id == r.PlanId && (p.StartsAt <= now || r.HoursBefore == 24 &&
                p.StartsAt <= now.AddHours(3))))
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Outcome, "missed").SetProperty(r => r.Cancelled, true), ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
