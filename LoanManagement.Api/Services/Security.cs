using LoanManagement.Api.Models;

namespace LoanManagement.Api.Services;

// ---- 10.13 Web security: response headers, CORS checks and the bot-check hook ----

public static class SecurityPolicy
{
    // The API returns data, never pages, so nothing may load, frame or be submitted from an API response.
    public const string ApiCsp = "default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";

    // The Angular app: its own scripts and styles (Angular writes component styles inline), images from itself, and calls to
    // its own API only. It may never be framed. Send this from whatever serves the built files.
    public static string SpaCsp(string? apiOrigin) =>
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self'; " +
        $"connect-src 'self'{(string.IsNullOrWhiteSpace(apiOrigin) ? "" : " " + apiOrigin.TrimEnd('/'))}; frame-ancestors 'none'; base-uri 'self'; form-action 'self'; object-src 'none'";

    public const string PermissionsPolicy = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
    public const string Hsts = "max-age=31536000; includeSubDomains";

    // A wildcard origin would let any site call the API from a visitor's browser. Only exact origins are allowed.
    public static string? CheckCorsOrigins(IEnumerable<string> origins)
    {
        foreach (var origin in origins)
        {
            if (origin.Contains('*')) return $"Cors:Origins must list exact origins; '{origin}' is a wildcard.";
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
                return $"Cors:Origins entry '{origin}' is not an origin.";
        }
        return null;
    }
}

public static class RateLimitKeys
{
    // A signed-in caller is counted by token, so people sharing one address (a proxy, a mobile network) do not use up each
    // other's allowance. A caller with no token is counted by address.
    public static string Submit(string? authorization, string? ipAddress) =>
        string.IsNullOrWhiteSpace(authorization)
            ? $"ip:{ipAddress ?? "unknown"}"
            : "tok:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(authorization)))[..16];
}

public class SecurityHeadersMiddleware(RequestDelegate next, IHostEnvironment environment)
{
    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            Apply(context, environment.IsDevelopment());
            return Task.CompletedTask;
        });
        return next(context);
    }

    public static void Apply(HttpContext context, bool development)
    {
        var headers = context.Response.Headers;
        var isApi = context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/openapi");

        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Permissions-Policy"] = SecurityPolicy.PermissionsPolicy;
        headers["Content-Security-Policy"] = isApi ? SecurityPolicy.ApiCsp : SecurityPolicy.SpaCsp(null);
        if (!development && context.Request.IsHttps) headers["Strict-Transport-Security"] = SecurityPolicy.Hsts;

        // The token lives in the browser's session storage, so what an API call returns for a signed-in person must never be
        // kept by the browser or a shared cache.
        if (isApi && (context.User.Identity?.IsAuthenticated == true || context.Request.Headers.ContainsKey("Authorization")))
        {
            headers["Cache-Control"] = "no-store";
            headers["Pragma"] = "no-cache";
        }
    }
}

// What a sign-up form tells us about whether a person filled it in. The honeypot is an extra field that people never see;
// a script fills it. The time trap is how long the form was open, measured in the browser so clock differences do not matter:
// a person needs more than a few seconds. A client that does not send it (an app) is checked by the honeypot only.
public record BotSignals(string? Honeypot, double? SecondsOnForm);

public static class BotRules
{
    public const int MinSeconds = 3;

    public static string? Check(BotSignals s)
    {
        if (!string.IsNullOrWhiteSpace(s.Honeypot)) return "HONEYPOT_FILLED";
        if (s.SecondsOnForm is { } seconds && seconds < MinSeconds) return "FORM_TOO_FAST";
        return null;
    }
}

// The hook where a real bot-protection service (a captcha or a risk score) plugs in. The mock applies the honeypot and
// the time trap only and says so.
public interface IBotCheck
{
    string Name { get; }
    bool IsMock { get; }
    Task<string?> CheckAsync(BotSignals signals, CancellationToken ct);
}

public class MockBotCheck : IBotCheck
{
    public string Name => "Honeypot and time trap";
    public bool IsMock => true;
    public Task<string?> CheckAsync(BotSignals signals, CancellationToken ct) => Task.FromResult(BotRules.Check(signals));
}
