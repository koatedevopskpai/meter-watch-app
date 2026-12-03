namespace MeterWatch.Api.Configuration;

/// <summary>Feature switches that differ between the local demo and the public read-only deployment.</summary>
public sealed class FeatureOptions
{
    public const string SectionName = "Features";

    public bool WritesEnabled { get; set; }

    /// <summary>Require a service key on write and audit endpoints. This is not user authentication.</summary>
    public bool RequireWriteKey { get; set; }

    public string WriteApiKey { get; set; } = string.Empty;

    /// <summary>Require a service key on the private chat endpoint.</summary>
    public bool RequireChatKey { get; set; }

    public string ChatApiKey { get; set; } = string.Empty;

    /// <summary>HMAC key for reading confirmation tokens. Required only when writes are enabled.</summary>
    public string ConfirmationSigningKey { get; set; } = string.Empty;

    public int ConfirmationTokenMinutes { get; set; } = 5;
}
