namespace MeterWatch.Api.Mcp;

public static class TextTruncation
{
    /// <summary>Truncate without splitting a UTF-16 surrogate pair at the boundary.</summary>
    public static string Truncate(string value, int maxLength)
    {
        if (maxLength <= 0)
        {
            return string.Empty;
        }

        if (value.Length <= maxLength)
        {
            return value;
        }

        var length = maxLength;
        if (char.IsHighSurrogate(value[length - 1]))
        {
            length--;
        }

        return value[..length];
    }
}
