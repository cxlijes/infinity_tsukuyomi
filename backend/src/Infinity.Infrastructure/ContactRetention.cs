using Infinity.Domain;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Infrastructure;

public static class ContactRetention
{
    // One bounded batch. Do not remove operational records or the contact of a different request.
    public static async Task RedactExpired(this StudioDb db, DateTimeOffset now, int? days, CancellationToken ct)
    {
        if (days is not (>= 1 and <= 36500)) return;
        var cutoff = now.AddDays(-days.Value);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockCalendar(ct);
        var expired = await db.Requests.Where(r => r.RedactedAt == null && r.ClosedAt <= cutoff &&
                !db.Plans.Any(p => p.RequestId == r.Id && (p.Status == "arrived" || p.Status == "confirmed")))
            .OrderBy(r => r.ClosedAt).ThenBy(r => r.Id).Take(50)
            .Select(r => new { r.Id, r.CustomerId }).ToArrayAsync(ct);
        if (expired.Length == 0) return;
        var ids = expired.Select(x => x.Id).ToArray();
        var customers = expired.Select(x => x.CustomerId).Distinct().ToArray();
        var updated = await db.Requests.Where(r => ids.Contains(r.Id) && r.ClosedAt <= cutoff && r.RedactedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Name, (string?)null)
                .SetProperty(r => r.Comment, (string?)null).SetProperty(r => r.VehicleText, (string?)null)
                .SetProperty(r => r.Phone, "").SetProperty(r => r.RedactedAt, now)
                .SetProperty(r => r.ConsentWithdrawnAt, r => r.ConsentWithdrawnAt ?? now)
                .SetProperty(r => r.Version, r => r.Version + 1), ct);
        if (updated != ids.Length) return;
        await db.CustomerContacts.Where(c => ids.Contains(c.RequestId)).ExecuteUpdateAsync(s =>
            s.SetProperty(c => c.Phone, "").SetProperty(c => c.EndedAt, c => c.EndedAt ?? now), ct);
        await db.Set<RequestNote>().Where(n => db.Events.Any(e => e.Id == n.EventId && ids.Contains(e.RequestId)))
            .ExecuteDeleteAsync(ct);
        await db.Photos.Where(f => db.Plans.Any(p => p.Id == f.PlanId && ids.Contains(p.RequestId)))
            .ExecuteDeleteAsync(ct);
        await db.Customers.Where(c => customers.Contains(c.Id) &&
            !db.Requests.Any(r => r.CustomerId == c.Id && r.RedactedAt == null))
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Name, (string?)null)
                .SetProperty(c => c.Version, c => c.Version + 1), ct);
        await tx.CommitAsync(ct);
    }
}
