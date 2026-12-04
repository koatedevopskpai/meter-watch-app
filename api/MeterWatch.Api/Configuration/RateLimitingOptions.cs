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

    // The key is the immediate peer, which is the web proxy in the demo. Keep this high enough for
    // several reviewers to click through the catalogue without sharing a tiny global bucket.
    public int McpPermitLimit { get; set; } = 120;

    public int McpWindowSeconds { get; set; } = 60;

    // A registered internal service gets its own partition so an eval run cannot drain the public
    // bucket. The limiter is in-memory per replica; N replicas multiply these caps.
    public int ServiceApiPermitLimit { get; set; } = 600;

    public int ServiceMcpPermitLimit { get; set; } = 300;
}
