using Infinity.Application;
using Infinity.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Infinity.Infrastructure;

public sealed class RequestStore(StudioDb db, TimeProvider clock) : IRequestStore
{
    public Task<Service[]> Catalog(CancellationToken ct) => db.CatalogAt(clock.GetUtcNow(), ct);

    public async Task<DateTimeOffset> Deadline(ReplySchedule schedule, DateTimeOffset accepted, CancellationToken ct)
    {
        var local = TimeZoneInfo.ConvertTime(accepted, TimeZoneInfo.FindSystemTimeZoneById(schedule.TimeZone));
        var date = DateOnly.FromDateTime(local.DateTime);
        var day = await db.StudioDays.Where(d => d.Date == date).OrderByDescending(d => d.Revision).FirstOrDefaultAsync(ct);
        return day == null ? schedule.Deadline(accepted) : accepted.AddHours(day.Covers(local, local) ? 1 : 24);
    }

    public Task<Submission?> Find(string attempt, CancellationToken ct) =>
        db.Submissions.AsNoTracking().SingleOrDefaultAsync(s => s.AttemptHash == attempt, ct);

    public async Task<Submission?> Save(StudioRequest request, CancellationToken ct)
    {
        db.Requests.Add(request);
        try
        {
            // EF commits the entire graph, including the unique attempt, in one transaction.
            await db.SaveChangesAsync(ct);
            return null;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "IX_Submissions_AttemptHash" })
        {
            db.ChangeTracker.Clear();
            return await Find(request.Submission.AttemptHash, ct)
                ?? throw new InvalidOperationException("The committed submission is unavailable.");
        }
    }
}
