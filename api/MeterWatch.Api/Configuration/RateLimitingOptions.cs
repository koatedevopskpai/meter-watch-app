namespace MeterWatch.Api.Configuration;

/// <summary>
/// Coarse protection for the public edge. The key is the immediate peer, so behind the web proxy
/// this is a shared bucket rather than a per-browser limit. A trusted edge should replace it.
/// </summary>
public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    public int ApiPermitLimit { get; set; } = 300;

    public int ApiWindowSeconds { get; set; } = 60;

    public int McpPermitLimit { get; set; } = 60;

    public int McpWindowSeconds { get; set; } = 600;
}
