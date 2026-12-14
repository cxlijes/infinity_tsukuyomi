using System.Security.Claims;
using System.Threading.RateLimiting;
using Infinity.Application;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Api.Staff;

internal static class StaffSecurity
{
    public const string Scheme = "Staff";
    public const string Prefix = "/api/v1/staff";
    public const string Director = nameof(StaffRole.Director);
    public const string Manager = nameof(StaffRole.Manager);
    public const string SessionId = "staff_session_id";
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(8);

    public static void AddStaffSecurity(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        services.AddIdentityCore<StaffUser>(options =>
        {
            options.Password.RequiredLength = 12;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        }).AddEntityFrameworkStores<StudioDb>().AddSignInManager();
        services.AddScoped<StaffAccounts>();
        services.AddScoped<StaffCookieEvents>();
        services.AddScoped<AccessLog>();
        services.AddAuthorization();
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("staff-login", http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "local",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
        });

        var secure = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        services.AddAuthentication(Scheme).AddCookie(Scheme, options =>
        {
            options.Cookie.Name = "staff_session";
            options.Cookie.Path = Prefix;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = secure;
            options.ExpireTimeSpan = Lifetime;
            options.SlidingExpiration = false;
            options.EventsType = typeof(StaffCookieEvents);
        });
        services.AddAntiforgery(options =>
        {
            options.Cookie.Name = "staff_csrf";
            options.Cookie.Path = Prefix;
            options.Cookie.SecurePolicy = secure;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.HeaderName = "X-CSRF-Token";
            options.SuppressReadingTokenFromFormBody = true;
        });
    }

    public static ClaimsPrincipal Principal(StaffUser user, Guid sessionId) =>
        new(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.UserName!),
            new Claim(ClaimTypes.Role, user.Role.ToString()),
            new Claim("group", user.GroupCode),
            new Claim(SessionId, sessionId.ToString())
        ], Scheme));

    public static Guid EmployeeId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public static async ValueTask<object?> ValidateCsrf(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (!HttpMethods.IsGet(http.Request.Method))
        {
            var csrf = http.RequestServices.GetRequiredService<IAntiforgery>();
            if (!await csrf.IsRequestValidAsync(http))
            {
                await http.RequestServices.GetRequiredService<AccessLog>().Denied(http, "csrf");
                return Results.Json(new Failure("INVALID_CSRF"), statusCode: 403);
            }
        }
        return await next(context);
    }
}

internal sealed class StaffCookieEvents(StudioDb db, TimeProvider clock, AccessLog log) : CookieAuthenticationEvents
{
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var id = context.Principal?.FindFirstValue(StaffSecurity.SessionId);
        if (Guid.TryParse(id, out var sessionId))
        {
            var now = clock.GetUtcNow();
            var employee = await (from session in db.StaffSessions.AsNoTracking()
                                  join user in db.Users.AsNoTracking() on session.UserId equals user.Id
                                  where session.Id == sessionId && session.ExpiresAt > now && user.Enabled
                                  select user).SingleOrDefaultAsync(context.HttpContext.RequestAborted);
            if (employee != null)
            {
                context.ReplacePrincipal(StaffSecurity.Principal(employee, sessionId));
                return;
            }
        }
        context.RejectPrincipal();
    }

    public override Task RedirectToLogin(Microsoft.AspNetCore.Authentication.RedirectContext<CookieAuthenticationOptions> context)
        => Reject(context.HttpContext, 401, "LOGIN_REQUIRED");

    public override Task RedirectToAccessDenied(Microsoft.AspNetCore.Authentication.RedirectContext<CookieAuthenticationOptions> context)
        => Reject(context.HttpContext, 403, "ACCESS_DENIED");

    private async Task Reject(HttpContext http, int status, string code)
    {
        await log.Denied(http, code);
        http.Response.StatusCode = status;
        await http.Response.WriteAsJsonAsync(new Failure(code));
    }
}

internal sealed class AccessLog(StudioDb db, TimeProvider clock)
{
    public void Add(ClaimsPrincipal? actor, string action, bool allowed, string? target = null,
        string? reason = null, string? before = null, string? after = null)
    {
        db.AccessEvents.Add(new AccessEvent
        {
            At = clock.GetUtcNow(), ActorId = actor?.Identity?.IsAuthenticated == true ? actor.EmployeeId() : null,
            ActorRole = actor?.FindFirstValue(ClaimTypes.Role), Action = action, Allowed = allowed,
            Target = target, Reason = reason, Before = before, After = after
        });
    }

    public async Task Denied(HttpContext http, string reason)
    {
        var route = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "staff";
        Add(http.User, route, false, http.Request.RouteValues["id"]?.ToString(), reason);
        await db.SaveChangesAsync(http.RequestAborted);
    }
}
