using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Infinity.Application;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Api.Staff;

internal record Availability(string? Revision, bool? Available, string? VariantId, string? Reason);

internal static class StudioEndpoints
{
    internal static void MapStudio(this RouteGroupBuilder staff)
    {
        var director = staff.MapGroup("").RequireAuthorization(p => p.RequireRole(StaffSecurity.Director));
        director.MapPut("/services/{serviceId}/availability", SetAvailability);
        director.MapGet("/reports", StudioReport.Read);
        director.MapPolicies();
    }

    public static object[] Services(IEnumerable<Service> rows) => rows.Select(s => new
    {
        s.Id, s.Name, s.Available, s.Mode,
        variants = s.Variants.OrderBy(v => v.Position).Select(v => new { v.Id, v.Name, v.Available })
    }).ToArray();

    public static string Revision(object[] services) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(services)));

    private static async Task<IResult> SetAvailability(string serviceId, Availability input, ClaimsPrincipal actor,
        StudioDb db, TimeProvider clock, AccessLog log, CancellationToken ct)
    {
        if (input.Available == null || input.Reason is not ("capacity" or "materials" or "correction" or "catalog"))
            return Results.UnprocessableEntity(new Failure("INVALID_AVAILABILITY"));
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockCalendar(ct);
        var rows = await db.Services.Include(s => s.Variants).OrderBy(s => s.Position).ToListAsync(ct);
        var service = rows.SingleOrDefault(s => s.Id == serviceId);
        var variant = service?.Variants.SingleOrDefault(v => v.Id == input.VariantId);
        if (service == null || input.VariantId != null && variant == null)
            return Results.NotFound(new Failure("NOT_FOUND"));
        var visible = await db.CatalogAt(clock.GetUtcNow(), ct);
        var revision = Revision(Services(visible));
        if (input.Revision != revision) return Results.Conflict(new Failure("CATALOG_CHANGED"));
        if (variant == null) service.Available = input.Available.Value;
        else variant.Available = input.Available.Value;
        var visibleService = visible.SingleOrDefault(x => x.Id == serviceId);
        if (visibleService == null) return Results.Conflict(new Failure("SERVICE_HIDDEN"));
        if (variant == null) visibleService.Available = service.Available;
        else visibleService.Variants.Single(v => v.Id == variant.Id).Available = variant.Available;
        var updated = Revision(Services(visible));
        var now = clock.GetUtcNow();
        var affected = from plan in db.Plans
                       join r in db.Requests on plan.RequestId equals r.Id
                       where r.ServiceId == serviceId &&
                           (input.VariantId == null || r.VariantIds.Contains(input.VariantId))
                       select plan;
        if (updated != revision && !input.Available.Value)
        {
            await affected.Where(p => p.Status == "held" && p.ExpiresAt > now)
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.Status, "released"), ct);
            await affected.Where(p => p.Status == "confirmed")
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.AtRisk, true), ct);
        }
        log.Add(actor, "service_availability", true, serviceId + "/" + input.VariantId, input.Reason,
            revision, updated);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { revision = updated, serviceId, input.VariantId, input.Available });
    }
}
