using Microsoft.Extensions.Hosting;

namespace MeterWatch.Api.Configuration;

/// <summary>
/// Startup checks for combinations that are safe locally but unsafe on a public deployment.
/// </summary>
public static class FeatureGuard
{
    public static void Validate(FeatureOptions features, IHostEnvironment environment)
    {
        if (environment.IsDevelopment() || environment.IsEnvironment("Testing"))
        {
            return;
        }

        if (features.WritesEnabled && !features.RequireWriteKey)
        {
            throw new InvalidOperationException(
                "Features:WritesEnabled requires Features:RequireWriteKey outside Development/Testing.");
        }

        if (features.ProxyWriteKeyEnabled)
        {
            throw new InvalidOperationException(
                "Features:ProxyWriteKeyEnabled is only allowed in Development/Testing. "
                + "Do not inject a write key into a public web proxy.");
        }
    }
}
