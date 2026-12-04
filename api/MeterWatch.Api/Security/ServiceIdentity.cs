using MeterWatch.Api.Configuration;

namespace MeterWatch.Api.Security;

public enum ServiceIdentityResult
{
    /// <summary>No service key is configured, or the request did not present one.</summary>
    None,

    /// <summary>A configured service key was presented and matched.</summary>
    Valid,

    /// <summary>A key was presented but did not match the configured service key.</summary>
    Invalid,
}

/// <summary>
/// Identity of an internal service calling the MCP gateway. This is not an access gate for public
/// reads and it never authorizes writes. It reads only the Authorization header so nginx's
/// X-Api-Key write-key injection cannot be confused with it.
/// </summary>
public static class ServiceIdentity
{
    private const string BearerPrefix = "Bearer ";

    public static ServiceIdentityResult Authenticate(HttpContext context, string expectedKey)
    {
        if (string.IsNullOrWhiteSpace(expectedKey))
        {
            return ServiceIdentityResult.None;
        }

        var header = context.Request.Headers["Authorization"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(header))
        {
            return ServiceIdentityResult.None;
        }

        if (!header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return ServiceIdentityResult.Invalid;
        }

        var provided = header[BearerPrefix.Length..].Trim();
        return ApiKeyAuth.FixedTimeEquals(provided, expectedKey)
            ? ServiceIdentityResult.Valid
            : ServiceIdentityResult.Invalid;
    }

    /// <summary>Boolean-only form for the rate limiter; never throws or logs.</summary>
    public static bool Matches(HttpContext context, string expectedKey)
    {
        return Authenticate(context, expectedKey) == ServiceIdentityResult.Valid;
    }

    public static (string Actor, string Source) AuditIdentity(HttpContext context, FeatureOptions features)
    {
        return Authenticate(context, features.InvestigatorServiceKey) == ServiceIdentityResult.Valid
            ? ("investigator", "investigator")
            : ("public-explorer", "explorer");
    }
}
