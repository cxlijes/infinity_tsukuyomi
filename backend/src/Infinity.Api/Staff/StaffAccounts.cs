using System.Security.Claims;
using System.Text.RegularExpressions;
using Infinity.Application;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Api.Staff;

internal record Login(string? UserName, string? Password);
internal record NewEmployee(string? UserName, string? Password, string? Role, string? GroupCode);
internal record AccessChange(string? Role, string? GroupCode, bool? Enabled);
internal record PasswordChange(string? CurrentPassword, string? NewPassword);
internal record Profile(Guid Id, string UserName, string Role, string GroupCode, bool Enabled)
{
    internal static Profile From(StaffUser user) =>
        new(user.Id, user.UserName!, user.Role.ToString(), user.GroupCode, user.Enabled);
}

internal sealed partial class StaffAccounts(StudioDb db, UserManager<StaffUser> users,
    SignInManager<StaffUser> signIn, AccessLog log, TimeProvider clock)
{
    public async Task<IResult> Authenticate(Login login, HttpContext http, CancellationToken ct)
    {
        if (http.User.Identity?.IsAuthenticated == true) return Conflict("ALREADY_SIGNED_IN");
        if (login.UserName is not { Length: > 0 and <= 100 } || login.Password is not { Length: > 0 and <= 256 })
            return Invalid("INVALID_CREDENTIALS");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var name = users.NormalizeName(login.UserName.Trim());
        var user = await db.Users.FromSql($"""SELECT * FROM "AspNetUsers" WHERE "NormalizedUserName" = {name} FOR UPDATE""")
            .SingleOrDefaultAsync(ct);
        // Avoid a fast password-free path for unknown and disabled accounts.
        if (user == null || !user.Enabled || await users.IsLockedOutAsync(user))
            _ = users.PasswordHasher.HashPassword(new StaffUser { Role = StaffRole.Master, GroupCode = "" }, login.Password);
        if (user == null || !user.Enabled ||
            !(await signIn.CheckPasswordSignInAsync(user, login.Password, lockoutOnFailure: true)).Succeeded)
        {
            log.Add(null, "login", false, user?.Id.ToString());
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Json(new Failure("INVALID_CREDENTIALS"), statusCode: 401);
        }

        var now = clock.GetUtcNow();
        await db.StaffSessions.Where(s => s.UserId == user.Id && s.ExpiresAt <= now).ExecuteDeleteAsync(ct);
        var session = new StaffSession { UserId = user.Id, ExpiresAt = now + StaffSecurity.Lifetime };
        db.StaffSessions.Add(session);
        var principal = StaffSecurity.Principal(user, session.Id);
        log.Add(principal, "login", true);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await http.SignInAsync(StaffSecurity.Scheme, principal, new AuthenticationProperties { ExpiresUtc = session.ExpiresAt });
        return Results.Ok(Profile.From(user));
    }

    public async Task<IResult> Logout(HttpContext http, CancellationToken ct)
    {
        var session = Guid.Parse(http.User.FindFirstValue(StaffSecurity.SessionId)!);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.StaffSessions.Where(s => s.Id == session).ExecuteDeleteAsync(ct);
        log.Add(http.User, "logout", true);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await http.SignOutAsync(StaffSecurity.Scheme);
        return Results.NoContent();
    }

    public async Task<IResult> ChangePassword(PasswordChange input, HttpContext http, CancellationToken ct)
    {
        if (input.CurrentPassword is not { Length: > 0 and <= 256 } || input.NewPassword is not { Length: >= 12 and <= 256 })
            return Invalid("INVALID_PASSWORD");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var user = await LockUser(http.User.EmployeeId(), ct);
        if (user is not { Enabled: true }) return Results.Unauthorized();
        var result = await users.ChangePasswordAsync(user, input.CurrentPassword, input.NewPassword);
        log.Add(http.User, "password_change", result.Succeeded);
        if (result.Succeeded) await Revoke(user.Id, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (!result.Succeeded) return IdentityFailure(result);
        await http.SignOutAsync(StaffSecurity.Scheme);
        return Results.NoContent();
    }

    public async Task<IResult> Create(NewEmployee input, ClaimsPrincipal actor, CancellationToken ct)
    {
        if (!ValidAccess(input.Role, input.GroupCode, out var role) ||
            input.UserName is not { Length: > 0 and <= 100 } || input.Password is not { Length: >= 12 and <= 256 })
            return Invalid("INVALID_EMPLOYEE");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await CanAdminister(actor, ct)) return Results.Forbid();
        var user = new StaffUser { UserName = input.UserName.Trim(), Role = role, GroupCode = input.GroupCode! };
        var result = await users.CreateAsync(user, input.Password);
        if (!result.Succeeded) return IdentityFailure(result);
        log.Add(actor, "employee_create", true, user.Id.ToString(), after: State(user));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Json(Profile.From(user), statusCode: 201);
    }

    public async Task<IResult> Update(Guid id, AccessChange input, ClaimsPrincipal actor, CancellationToken ct)
    {
        if (!ValidAccess(input.Role, input.GroupCode, out var role) || input.Enabled == null)
            return Invalid("INVALID_ACCESS");
        if (actor.EmployeeId() == id)
        {
            log.Add(actor, "employee_access", false, id.ToString(), "self_change");
            await db.SaveChangesAsync(ct);
            return Conflict("SELF_CHANGE_FORBIDDEN");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await CanAdminister(actor, ct)) return Results.Forbid();
        await db.LockCalendar(ct);
        var user = await LockUser(id, ct);
        if (user == null) return Results.NotFound(new Failure("NOT_FOUND"));
        var before = State(user);
        var wasMaster = user.Role == StaffRole.Master;
        if ((!input.Enabled.Value || user.Role != role || user.GroupCode != input.GroupCode) &&
            (await db.ContactTasks.AnyAsync(t => t.AssignedManagerId == id && t.Status == "open", ct) ||
             await db.Plans.AnyAsync(p => p.Shift.MasterId == id && p.Status == "arrived", ct)))
        {
            log.Add(actor, "employee_access", false, id.ToString(), "ACTIVE_ASSIGNMENTS");
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Conflict("ACTIVE_ASSIGNMENTS");
        }
        user.Role = role;
        user.GroupCode = input.GroupCode!;
        user.Enabled = input.Enabled.Value;
        if (before != State(user))
        {
            var result = await users.UpdateAsync(user);
            if (!result.Succeeded) return IdentityFailure(result);
            await Revoke(id, ct);
            if (wasMaster)
            {
                var appointments = db.Plans.Where(p => p.Shift.MasterId == id);
                await appointments.Where(p => p.Status == "held")
                    .ExecuteUpdateAsync(q => q.SetProperty(p => p.Status, "released"), ct);
                await appointments.Where(p => p.Status == "confirmed" || p.Status == "arrived")
                    .ExecuteUpdateAsync(q => q.SetProperty(p => p.AtRisk, true), ct);
            }
            log.Add(actor, "employee_access", true, id.ToString(), before: before, after: State(user));
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return Results.Ok(Profile.From(user));
    }

    public async Task<bool> Bootstrap(string userName, string password)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await LockAdministration(default);
        if (await db.Users.AnyAsync() || password.Length > 256 || userName.Length is 0 or > 100) return false;
        var user = new StaffUser { UserName = userName, Role = StaffRole.Director, GroupCode = "main" };
        var result = await users.CreateAsync(user, password);
        if (!result.Succeeded) return false;
        log.Add(null, "bootstrap", true, user.Id.ToString(), after: State(user));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return true;
    }

    // Serialize administrative changes so two directors cannot disable each other simultaneously.
    private Task LockAdministration(CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(81102, 1)", ct);

    private async Task<bool> CanAdminister(ClaimsPrincipal actor, CancellationToken ct)
    {
        await LockAdministration(ct);
        var session = Guid.Parse(actor.FindFirstValue(StaffSecurity.SessionId)!);
        var id = actor.EmployeeId();
        return await db.Users.AnyAsync(u => u.Id == id && u.Enabled && u.Role == StaffRole.Director &&
            db.StaffSessions.Any(s => s.Id == session && s.UserId == u.Id), ct);
    }

    private Task<StaffUser?> LockUser(Guid id, CancellationToken ct) =>
        db.Users.FromSql($"""SELECT * FROM "AspNetUsers" WHERE "Id" = {id} FOR UPDATE""").SingleOrDefaultAsync(ct);

    private Task Revoke(Guid id, CancellationToken ct) =>
        db.StaffSessions.Where(s => s.UserId == id).ExecuteDeleteAsync(ct);

    private static bool ValidAccess(string? value, string? group, out StaffRole role) =>
        Enum.TryParse(value, ignoreCase: true, out role) && Enum.IsDefined(role) &&
        string.Equals(value, role.ToString(), StringComparison.OrdinalIgnoreCase) &&
        group != null && GroupPattern().IsMatch(group);

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9_-]{0,31}\z")]
    private static partial Regex GroupPattern();

    private static string State(StaffUser u) => $"{u.Role}/{u.GroupCode}/{u.Enabled}";
    private static IResult Invalid(string code) => Results.UnprocessableEntity(new Failure(code));
    private static IResult Conflict(string code) => Results.Conflict(new Failure(code));
    private static IResult IdentityFailure(IdentityResult result) =>
        result.Errors.Any(e => e.Code == "DuplicateUserName") ? Conflict("LOGIN_TAKEN") :
            Results.UnprocessableEntity(new Failure("VALIDATION_FAILED",
                new() { ["account"] = result.Errors.Select(e => e.Code).ToArray() }));
}
