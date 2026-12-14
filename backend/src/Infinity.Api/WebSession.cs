using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace Infinity.Api;

public sealed class WebSession(IDataProtectionProvider provider, IWebHostEnvironment environment)
{
    private const string Cookie = "web_session";
    private readonly ITimeLimitedDataProtector protector = provider
        .CreateProtector("Infinity.WebSession.v1").ToTimeLimitedDataProtector();

    public string? Read(HttpRequest request)
    {
        if (!request.Cookies.TryGetValue(Cookie, out var value)) return null;
        try { return protector.Unprotect(value); }
        catch (CryptographicException) { return null; }
    }

    public void Ensure(HttpContext context)
    {
        if (Read(context.Request) != null) return;
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        context.Response.Cookies.Append(Cookie, protector.Protect(id, TimeSpan.FromHours(24)),
            new CookieOptions
            {
                Path = "/api/v1", HttpOnly = true, SameSite = SameSiteMode.Strict,
                Secure = !environment.IsDevelopment() || context.Request.IsHttps
            });
    }

    public static string Attempt(string session, string key) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"web:{session}:{key}")));
}
