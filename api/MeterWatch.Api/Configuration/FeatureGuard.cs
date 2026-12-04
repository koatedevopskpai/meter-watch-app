namespace MeterWatch.Api.Configuration;

/// <summary>
/// Startup checks for combinations that are safe only with an explicit local/test override.
/// The checks are deliberately independent of the environment name.
/// </summary>
public static class FeatureGuard
{
    public static void Validate(FeatureOptions features)
    {
        // Runs before the local-override return so a short service key cannot be hidden by it.
        if (!string.IsNullOrWhiteSpace(features.InvestigatorServiceKey)
            && features.InvestigatorServiceKey.Length < 32)
        {
            throw new InvalidOperationException(
                "Features:InvestigatorServiceKey must be at least 32 characters when set.");
        }

        if (features.AllowUnsafeLocalOverrides)
        {
            return;
        }

        if (features.WritesEnabled && !features.RequireWriteKey)
        {
            throw new InvalidOperationException(
                "Features:WritesEnabled requires Features:RequireWriteKey. "
                + "Set Features:AllowUnsafeLocalOverrides only for a local/test run.");
        }

        if (features.ProxyWriteKeyEnabled)
        {
            throw new InvalidOperationException(
                "Features:ProxyWriteKeyEnabled is only allowed with Features:AllowUnsafeLocalOverrides. "
                + "Do not inject a write key into a public web proxy.");
        }
    }
}
