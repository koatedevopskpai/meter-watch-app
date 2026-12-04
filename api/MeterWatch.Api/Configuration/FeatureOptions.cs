namespace MeterWatch.Api.Configuration;

/// <summary>Feature switches that differ between the local demo and the public read-only deployment.</summary>
public sealed class FeatureOptions
{
    public const string SectionName = "Features";

    public bool WritesEnabled { get; set; }

    /// <summary>
    /// Explicit local/test override. Do not set this in a deployment; it is not tied to the
    /// environment name, so naming a production deployment "Development" does not disable the
    /// guards.
    /// </summary>
    public bool AllowUnsafeLocalOverrides { get; set; }

    /// <summary>
    /// Separate gate for the browser Explorer. Keep false on any deployment that is reachable by
    /// anonymous users, even if writes are enabled for a private API/MCP client.
    /// </summary>
    public bool ExplorerWritesEnabled { get; set; }

    /// <summary>
    /// True only when the local web proxy injects the write key. The API refuses this outside
    /// Development/Testing because the proxy would hand the key to every visitor.
    /// </summary>
    public bool ProxyWriteKeyEnabled { get; set; }

    /// <summary>Require a service key on write and audit endpoints. This is not user authentication.</summary>
    public bool RequireWriteKey { get; set; }

    public string WriteApiKey { get; set; } = string.Empty;

    /// <summary>Require a service key on the private chat endpoint.</summary>
    public bool RequireChatKey { get; set; }

    public string ChatApiKey { get; set; } = string.Empty;

    /// <summary>HMAC key for reading confirmation tokens. Required only when writes are enabled.</summary>
    public string ConfirmationSigningKey { get; set; } = string.Empty;

    public int ConfirmationTokenMinutes { get; set; } = 5;

    /// <summary>
    /// Optional service identity for the MCP gateway. When set, a matching
    /// <c>Authorization: Bearer</c> marks the caller as the Investigator for audit and rate-limit
    /// partitioning. Empty means the public Explorer path only. It never authorizes writes.
    /// </summary>
    public string InvestigatorServiceKey { get; set; } = string.Empty;
}
