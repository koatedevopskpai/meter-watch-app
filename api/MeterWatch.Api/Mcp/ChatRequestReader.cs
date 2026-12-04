using System.Text.Json;

namespace MeterWatch.Api.Mcp;

/// <summary>Keeps the newest messages, not the oldest, when a client sends a long history.</summary>
public static class ChatRequestReader
{
    public static IReadOnlyList<LlmChatMessage> ReadMessages(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object
            || !body.TryGetProperty("messages", out var messages)
            || messages.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return messages.EnumerateArray()
            .TakeLast(8)
            .Select(message => new LlmChatMessage(
                ReadString(message, "role") ?? "user",
                ReadString(message, "content") ?? string.Empty))
            .Where(message => !string.IsNullOrWhiteSpace(message.Content))
            .ToList();
    }

    private static string? ReadString(JsonElement element, string name)
    {
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
    }
}
