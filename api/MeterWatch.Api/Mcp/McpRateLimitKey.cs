namespace MeterWatch.Api.Mcp;

/// <summary>
/// Rate-limit key for the MCP gateway. ForwardedHeaders has already resolved X-Forwarded-For for
/// trusted proxies before this runs. If the request did not come through a trusted proxy, this is
/// the immediate peer and cannot be bypassed with a header.
/// </summary>
public static class McpRateLimitKey
{
    public static string From(HttpContext context)
    {
        return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }
}
