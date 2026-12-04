using System.Security.Cryptography;
using System.Text;
using Microsoft.Net.Http.Headers;

namespace MeterWatch.Api.Security;

/// <summary>
/// Service-to-service key check. This proves possession of a shared secret; it does not identify a
/// user or grant a role. Keep that limitation in the README and the ADR.
/// </summary>
public static class ApiKeyAuth
{
    public const string HeaderName = "X-Api-Key";

    public static bool IsAuthorized(HttpContext context, string expectedKey)
    {
        if (string.IsNullOrWhiteSpace(expectedKey))
        {
            return false;
        }

        var provided = context.Request.Headers[HeaderName].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(provided))
        {
            var authorization = context.Request.Headers[HeaderNames.Authorization].FirstOrDefault();
            const string prefix = "Bearer ";
            if (!string.IsNullOrWhiteSpace(authorization)
                && authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                provided = authorization[prefix.Length..].Trim();
            }
        }

        return FixedTimeEquals(provided, expectedKey);
    }

    internal static bool FixedTimeEquals(string? provided, string expected)
    {
        if (string.IsNullOrEmpty(provided))
        {
            return false;
        }

        var providedBytes = Encoding.UTF8.GetBytes(provided);
        var expectedBytes = Encoding.UTF8.GetBytes(expected);

        return providedBytes.Length == expectedBytes.Length
            && CryptographicOperations.FixedTimeEquals(providedBytes, expectedBytes);
    }
}
