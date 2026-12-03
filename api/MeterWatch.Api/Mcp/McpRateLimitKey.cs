namespace MeterWatch.Api.Mcp;

/// <summary>
/// Rate-limit key for the MCP gateway. The API is internal and a caller can forge
/// X-Forwarded-For, so the limit is keyed on the immediate peer. Behind the web proxy this is
/// effectively a global bucket for the demo; it cannot be bypassed with a header.
/// </summary>
public static class McpRateLimitKey
{
    public static string From(HttpContext context)
    {
        return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }
}
