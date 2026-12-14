using Infinity.Application;
using Infinity.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Infinity.Infrastructure;

public sealed class RequestStore(StudioDb db) : IRequestStore
{
    public Task<Service[]> Catalog(CancellationToken ct) =>
        db.Services.AsNoTracking().Include(s => s.Variants.OrderBy(v => v.Position))
            .OrderBy(s => s.Position).ToArrayAsync(ct);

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
