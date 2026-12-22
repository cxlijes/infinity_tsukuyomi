using Infinity.Domain;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Infrastructure;

public static class StudioRules
{
    public static async Task<Service[]> CatalogAt(this StudioDb db, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await db.Services.AsNoTracking().Include(s => s.Variants.OrderBy(v => v.Position))
            .OrderBy(s => s.Position).ToArrayAsync(ct);
        var rules = await db.ServiceRules.Where(x => x.EffectiveAt <= now)
            .GroupBy(x => x.ServiceId).Select(g => g.OrderByDescending(x => x.EffectiveAt).First()).ToListAsync(ct);
        foreach (var s in rows)
            s.Mode = rules.SingleOrDefault(r => r.ServiceId == s.Id)?.Mode ?? "bookable";
        return rows.Where(s => s.Mode != "hidden").ToArray();
    }

    public static bool Allows(this ServiceRule? rule, string? model) =>
        rule == null || rule.Mode == "bookable" && (rule.ExcludedModels.Length == 0 || model != null &&
            !rule.ExcludedModels.Contains(model.Trim().ToUpperInvariant()));

    public static async Task<Func<DateTimeOffset, bool>> CheckProfile(this StudioDb db, StudioRequest request,
        DateTimeOffset now, CancellationToken ct)
    {
        if (request.ServiceId == null) return _ => true;
        var rules = await db.ServiceRules.Where(r => r.ServiceId == request.ServiceId)
            .OrderByDescending(r => r.EffectiveAt).ToArrayAsync(ct);
        if (rules.Length == 0) return _ => true;
        var model = await db.Vehicles.Where(v => v.Id == request.VehicleId).Select(v => v.Model).SingleOrDefaultAsync(ct);
        var current = rules.FirstOrDefault(r => r.EffectiveAt <= now);
        return date => current.Allows(model) && rules.FirstOrDefault(r => r.EffectiveAt <= date).Allows(model);
    }
}
