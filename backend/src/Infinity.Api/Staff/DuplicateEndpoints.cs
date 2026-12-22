using System.Security.Claims;
using Infinity.Application;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Api.Staff;

internal record DuplicateSearch(string? Phone, Guid? VehicleId, string? Intent, DateTimeOffset? From, DateTimeOffset? Until);
internal record RestoreDuplicate(int Version, bool IdentityConfirmed, bool ConsentConfirmed, string? Reason);

internal static class DuplicateEndpoints
{
    internal static void MapDuplicates(this RouteGroupBuilder staff)
    {
        staff.MapPost("/customers/candidates", Search).RequireAuthorization(p => p.RequireRole(StaffSecurity.Manager));
        staff.MapPost("/requests/{id:long}/restore", Restore)
            .RequireAuthorization(p => p.RequireRole(StaffSecurity.Director));
    }

    private static async Task<IResult> Search(DuplicateSearch input, ClaimsPrincipal actor, StudioDb db,
        AccessLog log, CancellationToken ct)
    {
        var groupCode = actor.FindFirstValue("group");
        var manager = actor.EmployeeId();
        var phone = PhoneNumber.Normalize(input.Phone);
        if (input.Phone != null && phone == null || input.From >= input.Until ||
            phone == null && input.VehicleId == null && (input.Intent == null || input.From == null ||
                input.Until == null || input.Until - input.From > TimeSpan.FromDays(31)))
            return Results.UnprocessableEntity(new Failure("INVALID_SEARCH"));
        var from = input.From?.ToUniversalTime();
        var until = input.Until?.ToUniversalTime();
        var result = await db.Requests.Where(r => r.GroupCode == groupCode && r.ConsentWithdrawnAt == null &&
            (r.AssignedManagerId == manager || r.AssignedManagerId == null && r.Status == "new") &&
            (input.Intent == null || r.Intent == input.Intent) && (input.VehicleId == null || r.VehicleId == input.VehicleId) &&
            (from == null || r.AcceptedAt >= from) && (until == null || r.AcceptedAt < until) &&
            (phone == null || r.Contacts.Any(c => c.EndedAt == null && c.Phone == phone)))
            .OrderByDescending(r => r.AcceptedAt).Take(20)
            .Select(r => new { r.Id, r.Status, r.Version, r.Intent, r.AcceptedAt,
                suffix = r.Contacts.Where(c => c.EndedAt == null && c.UnreachableAt == null)
                    .Select(c => c.Phone.Substring(c.Phone.Length - 2)).FirstOrDefault() }).ToListAsync(ct);
        log.Add(actor, "duplicate_search", true);
        await db.SaveChangesAsync(ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> Restore(long id, RestoreDuplicate input, StudioDb db, TimeProvider clock,
        ClaimsPrincipal actor, IntakeOptions options, IRequestStore store, AccessLog log, CancellationToken ct)
    {
        if (!input.IdentityConfirmed || !input.ConsentConfirmed || input.Reason != "wrong_duplicate" ||
            options.Schedule == null || string.IsNullOrWhiteSpace(options.ConsentRevision))
            return Results.UnprocessableEntity(new Failure("RESTORE_PROOF_REQUIRED"));
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var old = await db.Requests.FromSql($"""SELECT * FROM "Requests" WHERE "Id" = {id} FOR UPDATE""")
            .Include(r => r.Customer).SingleOrDefaultAsync(ct);
        if (old == null) return Results.NotFound(new Failure("NOT_FOUND"));
        var restored = await db.Requests.SingleOrDefaultAsync(r => r.RestoresId == id, ct);
        if (restored != null) return Results.Ok(new { requestId = restored.Id, restored.Version });
        if (old.Version != input.Version || old.CloseOutcome != "duplicate" || old.Customer.RetiredAt != null ||
            old.ConsentWithdrawnAt != null) return Results.Conflict(new Failure("RESTORE_CONFLICT"));
        var contact = await db.CustomerContacts.SingleOrDefaultAsync(c => c.RequestId == id &&
            c.EndedAt == null && c.UnreachableAt == null, ct);
        if (contact == null) return Results.Conflict(new Failure("CONTACT_UNAVAILABLE"));
        var now = clock.GetUtcNow();
        var key = Guid.NewGuid().ToString("N");
        var restoredRequest = new StudioRequest
        {
            RestoresId = id, GroupCode = old.GroupCode, CustomerId = old.CustomerId, Customer = old.Customer,
            Phone = contact.Phone, Intent = old.Intent, Source = old.Source, IsTest = old.IsTest, AcceptedAt = now,
            ConsentRevision = options.ConsentRevision, ServiceId = old.ServiceId, VariantIds = old.VariantIds,
            Submission = new Submission { AcceptedAt = now, AttemptHash = key, PayloadHash = key },
            Contacts = [new CustomerContact { Phone = contact.Phone, CustomerId = old.CustomerId,
                StartedAt = now, VerifiedAt = now }],
            Tasks = [new ContactTask { DueAt = await store.Deadline(options.Schedule, now, ct), CreatedAt = now }],
            Events = [new RequestEvent { Kind = "restored", Version = 1, OccurredAt = now,
                ActorId = actor.EmployeeId(), Reason = input.Reason }]
        };
        db.Requests.Add(restoredRequest);
        old.Version++;
        db.Events.Add(new RequestEvent { RequestId = id, Version = old.Version, Kind = "duplicate_corrected",
            OccurredAt = now, Reason = input.Reason, ActorId = actor.EmployeeId() });
        log.Add(actor, "duplicate_corrected", true, id.ToString(), input.Reason);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { requestId = restoredRequest.Id, restoredRequest.Version });
    }
}
