namespace MeterWatch.Mcp;

/// <summary>Invalid tool name or arguments. Maps to JSON-RPC -32602.</summary>
public sealed class McpInvalidParamsException(string message) : Exception(message);

/// <summary>The upstream Meter Watch API failed. The client sees a generic tool error.</summary>
public sealed class McpUpstreamException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>A documented API failure such as a duplicate reading or a disabled write path.</summary>
public sealed class McpApiException(int statusCode, string code, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public int StatusCode { get; } = statusCode;

    public string Code { get; } = code;
}
