using System.Security.Claims;
using Infinity.Application;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Api.Staff;

internal record ContactReason(string? Reason);

internal static class StaffEndpoints
{
    public static void MapStaff(this WebApplication app)
    {
        var staff = app.MapGroup(StaffSecurity.Prefix).RequireAuthorization()
            .AddEndpointFilter(StaffSecurity.ValidateCsrf);
        var auth = staff.MapGroup("/auth");
        staff.MapCustomers();
        staff.MapCrmLists();
        staff.MapRequests();
        staff.MapCalendar();
        staff.MapStudio();
        staff.MapDelivery();
        staff.MapDuplicates();
        staff.MapPhotos();
        staff.MapGet("/changes", (string? cursor, ClaimsPrincipal actor, Changes feed, StudioDb db,
            TimeProvider clock, AccessLog log, CancellationToken ct) => feed.Read(cursor, actor, db, clock, log, ct));
        auth.MapGet("/csrf", (HttpContext http, IAntiforgery csrf) =>
            Results.Ok(new { token = csrf.GetAndStoreTokens(http).RequestToken })).AllowAnonymous();
        auth.MapPost("/login", (Login input, StaffAccounts accounts, HttpContext http, CancellationToken ct) =>
            accounts.Authenticate(input, http, ct)).AllowAnonymous().RequireRateLimiting("staff-login");
        auth.MapGet("/me", (ClaimsPrincipal actor) => new Profile(actor.EmployeeId(), actor.Identity!.Name!,
            actor.FindFirstValue(ClaimTypes.Role)!, actor.FindFirstValue("group")!, true));
        auth.MapPost("/logout", (StaffAccounts accounts, HttpContext http, CancellationToken ct) =>
            accounts.Logout(http, ct));
        auth.MapPost("/password", (PasswordChange input, StaffAccounts accounts, HttpContext http, CancellationToken ct) =>
            accounts.ChangePassword(input, http, ct)).RequireRateLimiting("staff-login");

        var employees = staff.MapGroup("/employees")
            .RequireAuthorization(policy => policy.RequireRole(StaffSecurity.Director));
        employees.MapGet("/", async (StudioDb db, ClaimsPrincipal actor, AccessLog log, CancellationToken ct) =>
        {
            var list = await db.Users.AsNoTracking().OrderBy(u => u.UserName)
                .Select(u => new Profile(u.Id, u.UserName!, u.Role.ToString(), u.GroupCode, u.Enabled))
                .ToListAsync(ct);
            log.Add(actor, "employees_read", true);
            await db.SaveChangesAsync(ct);
            return Results.Ok(list);
        });
        employees.MapPost("/", (NewEmployee input, StaffAccounts accounts, ClaimsPrincipal actor, CancellationToken ct) =>
            accounts.Create(input, actor, ct));
        employees.MapPut("/{id:guid}/access", (Guid id, AccessChange input, StaffAccounts accounts,
            ClaimsPrincipal actor, CancellationToken ct) => accounts.Update(id, input, actor, ct));

        staff.MapGet("/requests/{id:long}/contact", (long id, ClaimsPrincipal actor, StudioDb db,
            AccessLog log, CancellationToken ct) => Contact(id, null, actor, db, log, ct))
            .RequireAuthorization(policy => policy.RequireRole(StaffSecurity.Manager));
        staff.MapPost("/requests/{id:long}/contact", (long id, ContactReason input, ClaimsPrincipal actor,
            StudioDb db, AccessLog log, CancellationToken ct) => Contact(id, input, actor, db, log, ct))
            .RequireAuthorization(policy => policy.RequireRole(StaffSecurity.Director));
    }

    private static async Task<IResult> Contact(long id, ContactReason? exception, ClaimsPrincipal actor,
        StudioDb db, AccessLog log, CancellationToken ct)
    {
        if (actor.IsInRole(StaffSecurity.Director) && exception?.Reason is not ("complaint" or "reassignment" or "quality_review"))
        {
            log.Add(actor, "contact_read", false, id.ToString(), "reason_required");
            await db.SaveChangesAsync(ct);
            return Results.UnprocessableEntity(new Failure("REASON_REQUIRED"));
        }

        var request = await db.Requests.Where(r => r.Id == id && r.ConsentWithdrawnAt == null && r.Contacts.Any(c =>
                c.EndedAt == null && c.UnreachableAt == null))
            .Select(r => new { r.GroupCode, r.AssignedManagerId,
                Phone = r.Contacts.Single(c => c.EndedAt == null).Phone }).SingleOrDefaultAsync(ct);
        var access = request == null ? PhoneAccess.Denied :
            actor.IsInRole(StaffSecurity.Director) ? PhoneAccess.Full :
            actor.IsInRole(StaffSecurity.Manager) ? RequestAccess.ForManager(actor.EmployeeId(),
                actor.FindFirstValue("group")!, request.GroupCode, request.AssignedManagerId) : PhoneAccess.Denied;
        log.Add(actor, "contact_read", access != PhoneAccess.Denied, id.ToString(),
            exception?.Reason ?? access.ToString());
        await db.SaveChangesAsync(ct);
        if (access == PhoneAccess.Denied) return Results.NotFound(new Failure("NOT_FOUND"));
        var masked = access == PhoneAccess.Masked;
        return Results.Ok(new { masked, phone = masked ? "••••" + request!.Phone[^2..] : request!.Phone });
    }
}
