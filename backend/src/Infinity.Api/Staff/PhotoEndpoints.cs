using System.Security.Claims;
using Infinity.Application;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Api.Staff;

internal record PhotoPermission(string? Channel, string? Until, string? Evidence, bool Authorized, bool Deidentified);
internal record PrivacyAction(int Version, string? Reason, bool Confirmed);

internal static class PhotoEndpoints
{
    internal const int Limit = 5 * 1024 * 1024;

    internal static void MapPhotos(this RouteGroupBuilder staff)
    {
        var photos = staff.MapGroup("/photos");
        photos.MapPost("/upload/{planId:guid}", Upload)
            .RequireAuthorization(p => p.RequireRole(nameof(StaffRole.Master)));
        photos.MapPost("/list/{planId:guid}", List);
        photos.MapPost("/{photoId:guid}/read", Read);
        var director = photos.MapGroup("").RequireAuthorization(p => p.RequireRole(StaffSecurity.Director));
        director.MapPost("/{photoId:guid}/permissions", Grant);
        director.MapPost("/permissions/{grantId:guid}/revoke", Revoke);
        director.MapPost("/permissions/{grantId:guid}/publication/{channel}", Publication);
        staff.MapPost("/requests/{id:long}/privacy", Privacy)
            .RequireAuthorization(p => p.RequireRole(StaffSecurity.Director));
    }

    private static IQueryable<InspectionPlan> Allowed(StudioDb db, ClaimsPrincipal actor, string? reason)
    {
        var employee = actor.EmployeeId();
        var groupCode = actor.FindFirstValue("group");
        var director = actor.IsInRole(StaffSecurity.Director) && reason is "complaint" or "quality_review";
        var master = actor.IsInRole(nameof(StaffRole.Master));
        var manager = actor.IsInRole(StaffSecurity.Manager);
        return from plan in db.Plans join request in db.Requests on plan.RequestId equals request.Id
               where request.ConsentWithdrawnAt == null && (director ||
                   request.GroupCode == groupCode && (manager && request.AssignedManagerId == employee ||
                   master && plan.Shift.MasterId == employee && request.Status != "closed"))
               select plan;
    }

    private static async Task<IResult> Upload(Guid planId, HttpContext http, StudioDb db, IConfiguration settings,
        TimeProvider clock, AccessLog log, CancellationToken ct)
    {
        var req = http.Request;
        var basis = settings["Privacy:PhotoBasis"];
        var days = settings.GetValue<int?>("Privacy:PhotoDays");
        if (string.IsNullOrWhiteSpace(basis) || days is not (>= 1 and <= 3650))
            return Results.Json(new Failure("PHOTOS_NOT_CONFIGURED"), statusCode: 503);
        if (req.ContentLength is not (>= 12 and <= Limit) || req.ContentType is not ("image/jpeg" or "image/png") ||
            !Guid.TryParse(req.Headers["Idempotency-Key"], out var key) || key == Guid.Empty ||
            req.Headers["X-Photo-Basis"] != basis ||
            req.Headers["X-Photo-Purpose"].ToString() is not ("inspection" or "control" or "defect"))
            return Results.UnprocessableEntity(new Failure("INVALID_PHOTO"));
        var data = new byte[req.ContentLength.Value];
        await req.Body.ReadExactlyAsync(data, ct);
        if (!ImageEnvelope(data, req.ContentType)) return Results.UnprocessableEntity(new Failure("INVALID_IMAGE"));
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockCalendar(ct);
        var user = http.User;
        var plan = await Allowed(db, user, null).SingleOrDefaultAsync(p => p.Id == planId, ct);
        if (plan == null)
        {
            log.Add(user, "photo_upload", false, planId.ToString());
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.NotFound(new Failure("NOT_FOUND"));
        }
        var old = await db.Photos.FindAsync([key], ct);
        if (old != null)
            return old.PlanId == planId && old.UploadedBy == user.EmployeeId() &&
                old.Purpose == req.Headers["X-Photo-Purpose"] && data.AsSpan().SequenceEqual(old.Data)
                ? Results.Ok(new { old.Id, old.DeleteAt }) : Results.Conflict(new Failure("IDEMPOTENCY_CONFLICT"));
        if (plan.Status != "arrived" || plan.StartedAt == null || plan.StopRequestedAt != null)
            return Results.Conflict(new Failure("VISIT_NOT_STARTED"));
        var now = clock.GetUtcNow();
        var photo = new JobPhoto { Id = key, PlanId = planId, UploadedBy = user.EmployeeId(), CreatedAt = now,
            DeleteAt = now.AddDays(days.Value), Basis = basis, Purpose = req.Headers["X-Photo-Purpose"].ToString(),
            MediaType = req.ContentType, Data = data };
        db.Photos.Add(photo);
        log.Add(user, "photo_upload", true, key.ToString(), photo.Purpose);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { photo.Id, photo.DeleteAt });
    }

    // Only private binary downloads. The server never renders or executes these bytes.
    private static bool ImageEnvelope(ReadOnlySpan<byte> bytes, string type) => type == "image/jpeg"
        ? bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255 && bytes[^2] == 255 && bytes[^1] == 217
        : bytes.Length >= 45 && bytes.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) &&
            bytes.Slice(12, 4).SequenceEqual("IHDR"u8) && bytes.Slice(bytes.Length-8, 4).SequenceEqual("IEND"u8);

    private static async Task<IResult> List(Guid planId, ContactReason input, StudioDb db, ClaimsPrincipal actor,
        TimeProvider clock, AccessLog log, CancellationToken ct)
    {
        var ok = await Allowed(db, actor, input.Reason).AnyAsync(p => p.Id == planId, ct);
        log.Add(actor, "photo_list", ok, planId.ToString(), ok && actor.IsInRole(StaffSecurity.Director) ? input.Reason : null);
        await db.SaveChangesAsync(ct);
        if (!ok) return Results.NotFound(new Failure("NOT_FOUND"));
        var now = clock.GetUtcNow();
        var photos = db.Photos.Where(p => p.PlanId == planId && p.DeleteAt > now);
        if (actor.IsInRole(StaffSecurity.Director))
            return Results.Ok(await photos.Select(p => new
            {
                p.Id, p.Purpose, p.CreatedAt, p.DeleteAt, p.MediaType,
                grants = db.PhotoGrants.Where(g => g.PhotoId == p.Id && g.RevokedAt == null && g.Until > now)
                    .Select(g => new { g.Id, g.Channel, g.Until }).ToList()
            }).ToListAsync(ct));
        return Results.Ok(await photos.Select(p => new { p.Id, p.Purpose, p.CreatedAt, p.DeleteAt, p.MediaType })
            .ToListAsync(ct));
    }

    private static async Task<IResult> Read(Guid photoId, ContactReason input, StudioDb db, ClaimsPrincipal actor,
        TimeProvider clock, AccessLog log, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var allowed = Allowed(db, actor, input.Reason);
        var photo = await db.Photos.SingleOrDefaultAsync(p => p.Id == photoId && p.DeleteAt > now &&
            allowed.Any(a => a.Id == p.PlanId), ct);
        log.Add(actor, "photo_read", photo != null, photoId.ToString(),
            photo != null && actor.IsInRole(StaffSecurity.Director) ? input.Reason : null);
        await db.SaveChangesAsync(ct);
        return photo == null ? Results.NotFound(new Failure("NOT_FOUND")) :
            Results.File(photo.Data, "application/octet-stream", photo.Id + (photo.MediaType == "image/png" ? ".png" : ".jpg"));
    }

    private static async Task<IResult> Grant(Guid photoId, PhotoPermission input, ClaimsPrincipal actor,
        TimeProvider clock, StudioDb db, AccessLog log, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (!input.Authorized || !input.Deidentified || !QuoteValidation.Text(input.Evidence, 500) ||
            input.Channel is not ("website" or "portfolio" or "social") ||
            StudioTime.Parse(input.Until) is not { } until || until <= now)
            return Results.UnprocessableEntity(new Failure("PERMISSION_REQUIRED"));
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockCalendar(ct);
        var allowed = Allowed(db, actor, "quality_review");
        if (!await db.Photos.AnyAsync(p => p.Id == photoId && p.DeleteAt >= until &&
            allowed.Any(a => a.Id == p.PlanId), ct)) return Results.NotFound(new Failure("NOT_FOUND"));
        if (await db.PhotoGrants.AnyAsync(g => g.PhotoId == photoId && g.Channel == input.Channel &&
            g.RevokedAt == null && g.Until > now, ct)) return Results.Conflict(new Failure("ALREADY_GRANTED"));
        var grant = new PhotoGrant { PhotoId = photoId, ActorId = actor.EmployeeId(), Channel = input.Channel,
            GrantedAt = now, Until = until, Evidence = input.Evidence!.Trim() };
        db.PhotoGrants.Add(grant);
        log.Add(actor, "photo_grant", true, grant.Id.ToString(), grant.Channel);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { grant.Id, grant.PhotoId, grant.Channel, grant.Until });
    }

    private static async Task<IResult> Revoke(Guid grantId, ClaimsPrincipal actor, StudioDb db,
        AccessLog log, TimeProvider clock, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockCalendar(ct);
        var grant = await db.PhotoGrants.FindAsync([grantId], ct);
        if (grant == null) return Results.NotFound(new Failure("NOT_FOUND"));
        grant.RevokedAt ??= clock.GetUtcNow();
        log.Add(actor, "photo_revoke", true, grantId.ToString());
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { grant.RevokedAt });
    }

    private static async Task<IResult> Publication(Guid grantId, string channel, ClaimsPrincipal actor,
        StudioDb db, AccessLog log, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var photo = await (from g in db.PhotoGrants join p in db.Photos on g.PhotoId equals p.Id
                           join a in db.Plans on p.PlanId equals a.Id join r in db.Requests on a.RequestId equals r.Id
                           where g.Id == grantId && g.Channel == channel && g.Until > now && g.RevokedAt == null &&
                               p.DeleteAt > now && r.ConsentWithdrawnAt == null select p).SingleOrDefaultAsync(ct);
        log.Add(actor, "publication_check", photo != null, grantId.ToString());
        await db.SaveChangesAsync(ct);
        return photo == null ? Results.NotFound(new Failure("NOT_FOUND")) :
            Results.File(photo.Data, "application/octet-stream", photo.Id + (photo.MediaType == "image/png" ? ".png" : ".jpg"));
    }

    private static async Task<IResult> Privacy(long id, PrivacyAction input, ClaimsPrincipal actor,
        StudioDb db, TimeProvider clock, AccessLog log, CancellationToken ct)
    {
        if (!input.Confirmed || input.Reason is not ("withdrawn" or "mark_test" or "unmark_test"))
            return Results.UnprocessableEntity(new Failure("CONFIRMATION_REQUIRED"));
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockCalendar(ct);
        var r = await db.Requests.FromSql($"""SELECT * FROM "Requests" WHERE "Id" = {id} FOR UPDATE""")
            .SingleOrDefaultAsync(ct);
        if (r == null) return Results.NotFound(new Failure("NOT_FOUND"));
        if (r.Version != input.Version) return Results.Conflict(new Failure("VERSION_CONFLICT"));
        var now = clock.GetUtcNow();
        if (input.Reason == "withdrawn")
        {
            r.ConsentWithdrawnAt ??= now;
            var plans = db.Plans.Where(p => p.RequestId == id);
            await plans.Where(p => p.Status == "held").ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, "released"), ct);
            await plans.Where(p => p.Status == "confirmed" || p.Status == "arrived").ExecuteUpdateAsync(s =>
                s.SetProperty(p => p.AtRisk, true).SetProperty(p => p.ReviewReason, "consent"), ct);
            await db.VisitReminders.Where(t => plans.Any(p => p.Id == t.PlanId) && t.CompletedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.Cancelled, true), ct);
            await db.Deliveries.Where(d => d.RequestId == id && d.Status != "delivered")
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, "cancelled"), ct);
            await db.Photos.Where(p => plans.Any(a => a.Id == p.PlanId)).ExecuteDeleteAsync(ct);
        }
        else r.IsTest = input.Reason == "mark_test";
        r.Version++;
        db.Events.Add(new RequestEvent { RequestId = id, ActorId = actor.EmployeeId(), Kind = "privacy",
            Reason = input.Reason, OccurredAt = now, Version = r.Version, ResultStatus = r.Status });
        log.Add(actor, "privacy", true, id.ToString(), input.Reason);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { r.Version, r.IsTest, r.ConsentWithdrawnAt });
    }
}
