namespace MeterWatch.Api.Security;

/// <summary>
/// Server-controlled labels for the audit trail. The client label is a channel marker set by the
/// sidecar or overwritten by the web proxy; it is not a user identity. Correlation ids come from
/// the request pipeline, not a caller header.
/// </summary>
public static class RequestIdentity
{
    public static string ClientLabel(HttpContext context)
    {
        var client = context.Request.Headers["X-Client"].FirstOrDefault();
        return string.Equals(client, "mcp", StringComparison.OrdinalIgnoreCase) ? "mcp" : "web";
    }

    public static string CorrelationId(HttpContext context) => context.TraceIdentifier;

    /// <summary>The local nginx proxy sets this header when it injects the write key.</summary>
    public static bool IsProxyWriteRequest(HttpContext context)
    {
        return string.Equals(
            context.Request.Headers["X-Proxy-Write-Key"].FirstOrDefault(),
            "true",
            StringComparison.OrdinalIgnoreCase);
    }
}
