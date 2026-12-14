namespace IIPL.Web.Infrastructure;

/// <summary>Adds security headers (SEC-004). Geolocation is allowed only for this site.</summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    private const string Cdn = "https://cdn.jsdelivr.net";

    private static readonly string Csp = string.Join("; ",
        "default-src 'self'",
        $"script-src 'self' {Cdn}",
        $"style-src 'self' 'unsafe-inline' {Cdn} https://fonts.googleapis.com",
        "font-src 'self' https://fonts.gstatic.com data:",
        $"img-src 'self' data: {Cdn} https://*.tile.openstreetmap.org https://tile.openstreetmap.org",
        $"connect-src 'self' ws: wss: {Cdn}",
        "frame-ancestors 'none'",
        "base-uri 'self'",
        "form-action 'self'",
        "object-src 'none'");

    public Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;
        headers["Content-Security-Policy"] = Csp;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers["Permissions-Policy"] = "geolocation=(self), camera=(), microphone=(), payment=()";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        return next(context);
    }
}
