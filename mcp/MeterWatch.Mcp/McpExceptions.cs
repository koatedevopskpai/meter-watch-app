namespace MeterWatch.Mcp;

/// <summary>Invalid tool name or arguments. Maps to JSON-RPC -32602.</summary>
public sealed class McpInvalidParamsException(string message) : Exception(message);

/// <summary>The upstream Meter Watch API failed. The client sees a generic tool error.</summary>
public sealed class McpUpstreamException(string message, Exception? innerException = null)
    : Exception(message, innerException);
