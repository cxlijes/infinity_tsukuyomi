using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Infinity.Application;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Infinity.Api.Staff;

// Cursors contain no data. Expiry, restart, permission change or a different instance forces a full refresh.
internal sealed class Changes(IConfiguration config, IntakeOptions options, StudioTime studio) : IDisposable
{
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 200000 });
    private record Snapshot(string Session, Dictionary<long, string> Rows, string Calendar, string Catalog);
    private static string Digest(object data) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(data)));

    internal async Task<IResult> Read(string? cursor, ClaimsPrincipal actor, StudioDb db, TimeProvider clock,
        AccessLog log, CancellationToken ct)
    {
        var employee = actor.EmployeeId();
        var groupCode = actor.FindFirstValue("group");
        var master = actor.IsInRole(nameof(StaffRole.Master));
        var director = actor.IsInRole(StaffSecurity.Director);
        var session = $"{employee}/{actor.FindFirstValue(StaffSecurity.SessionId)}/{groupCode}/{master}/{director}";
        var old = cursor is { Length: 32 } ? cache.Get<Snapshot>(cursor) : null;
        if (old?.Session != session) old = null;
        var now = clock.GetUtcNow();
        var warn = RequestQueries.WarningUntil(config, now);
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var opening = await RequestQueries.NextOpening(db, options.Schedule, now, ct);
        var own = db.Requests.AsNoTracking().Where(r => r.GroupCode == groupCode &&
            (master ? db.Plans.Any(p => p.RequestId == r.Id && p.Shift.MasterId == employee &&
                (p.Status == "arrived" || p.Status == "confirmed" || p.Status == "completed")) :
                !director && (r.AssignedManagerId == employee || r.AssignedManagerId == null && r.Status == "new")));
        var rows = await own.AsSplitQuery().OrderBy(r => r.Id).Select(r => new
        {
            r.Id, r.Version, r.Status, customerVersion = r.Customer.Version,
            car = db.Vehicles.Where(v => v.Id == r.VehicleId).Select(v => (int?)v.Version).FirstOrDefault(),
            overdue = r.Tasks.Any(t => t.Status == "open" && t.DueAt < now),
            dueSoon = r.Tasks.Any(t => t.Status == "open" && t.DueAt >= now && t.DueAt <= warn),
            beforeNextShift = r.Tasks.Any(t => t.Status == "open" && t.Kind == "first_contact" &&
                t.DueAt >= now && t.DueAt < opening),
            offer = db.Quotes.Any(q => q.RequestId == r.Id && q.Status == "offered" && q.ValidUntil > now),
            plans = db.Plans.Where(p => p.RequestId == r.Id && (!master || p.Shift.MasterId == employee))
                .OrderBy(p => p.Id).Select(p => new { p.Id, p.Status, p.AtRisk, p.ReviewReason,
                    expired = p.ExpiresAt <= now, attention = p.NextCheckAt <= now,
                    due = db.VisitReminders.Count(a => a.PlanId == p.Id && a.CompletedAt == null &&
                        !a.Cancelled && (a.RescheduledAt ?? a.DueAt) <= now),
                    photos = db.Photos.Count(f => f.PlanId == p.Id && f.DeleteAt > now) }).ToArray(),
            calls = db.Deliveries.Where(d => d.RequestId == r.Id).OrderBy(d => d.Id)
                .Select(d => new { d.Id, d.Version, d.Status, due = d.DueAt <= now, expired = d.ExpiresAt <= now }).ToArray()
        }).ToArrayAsync(ct);
        var versions = rows.ToDictionary(r => r.Id, r => Digest(r));
        var calendar = Digest(new
        {
            date = (studio.Zone == null ? now : studio.Local(now)).Date,
            shifts = await db.Shifts.Where(s => s.RetiredAt == null && (director ||
                s.GroupCode == groupCode && (!master || s.MasterId == employee))).OrderBy(s => s.Id)
                .Select(s => s.Id).ToArrayAsync(ct),
            blocks = await db.ResourceBlocks.CountAsync(ct),
            days = await db.StudioDays.CountAsync(ct),
            reservations = await db.Plans.Where(p => director || p.Shift.GroupCode == groupCode)
                .OrderBy(p => p.Id).Select(p => new { p.Id, p.VisitVersion, p.Status, p.AtRisk,
                    expired = p.ExpiresAt <= now }).ToArrayAsync(ct),
            staff = await db.Users.Where(u => director || u.GroupCode == groupCode).OrderBy(u => u.Id)
                .Select(u => new { u.Id, u.Enabled, u.Role }).ToArrayAsync(ct),
            summary = director ? await db.Requests.SumAsync(r => (long)r.Version, ct) : 0L,
            overdue = director ? await db.ContactTasks.CountAsync(t => t.Status == "open" && t.DueAt < now, ct) : 0,
            beforeShift = director ? await db.ContactTasks.CountAsync(t => t.Status == "open" &&
                t.Kind == "first_contact" && t.DueAt >= now && t.DueAt < opening, ct) : 0,
            soon = director ? await db.ContactTasks.CountAsync(t => t.Status == "open" && t.DueAt >= now && t.DueAt <= warn, ct) : 0
        });
        var catalog = Digest(new { current = await db.CatalogAt(now, ct), count = await db.ServiceRules.CountAsync(ct) });
        log.Add(actor, "changes_read", true);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        var changed = versions.Where(x => old?.Rows.GetValueOrDefault(x.Key) != x.Value).Select(x => x.Key).ToArray();
        var removed = old?.Rows.Keys.Except(versions.Keys).ToArray() ?? [];
        var calendarChanged = calendar != old?.Calendar;
        var catalogChanged = catalog != old?.Catalog;
        // Idle tabs should not fill the cache with identical copies of the entire queue.
        if (old == null || calendarChanged || catalogChanged || changed.Length != 0 || removed.Length != 0)
        {
            cursor = Guid.NewGuid().ToString("N");
            cache.Set(cursor, new Snapshot(session, versions, calendar, catalog), new MemoryCacheEntryOptions
                { Size = versions.Count + 1, SlidingExpiration = TimeSpan.FromMinutes(10) });
        }
        return Results.Ok(new { employeeId = employee, cursor, reset = old == null, calendarChanged, catalogChanged,
            changed, removed, asOf = now });
    }

    public void Dispose() => cache.Dispose();
}
