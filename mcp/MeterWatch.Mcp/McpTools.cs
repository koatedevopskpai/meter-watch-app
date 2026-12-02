using System.Text.Json;
using System.Text.Json.Nodes;

namespace MeterWatch.Mcp;

public sealed record ToolDescriptor(
    string Name,
    string Description,
    JsonObject InputSchema,
    bool ReadOnly);

public sealed class McpTools(MeterWatchApiClient api)
{
    private const int MaxProperties = 100;
    private const int MaxAnomalies = 50;
    private const int MaxReadings = 50;

    public IReadOnlyList<ToolDescriptor> Descriptors { get; } =
    [
        new(
            "list_properties",
            "List managed properties, optionally filtered by name or address.",
            Schema(new { query = StringProperty("Optional case-insensitive name or address filter.") }),
            true),
        new(
            "get_property",
            "Get one property and its meters, including the latest and previous reading.",
            Schema(new { propertyId = UuidProperty("Property id from list_properties.") }, "propertyId"),
            true),
        new(
            "get_meter_readings",
            "Get the most recent readings for one meter, newest first.",
            Schema(new
            {
                meterId = UuidProperty("Meter id from get_property."),
                take = new { type = "integer", minimum = 1, maximum = MaxReadings, @default = 12, description = "Number of readings to return." },
            }, "meterId"),
            true),
        new(
            "find_abnormal_use",
            "Find meters whose latest reading is above the current 20% threshold.",
            Schema(new
            {
                propertyId = StringProperty("Optional property id filter."),
                utility = new { type = "string", @enum = new[] { "Electricity", "Gas", "Water" }, description = "Optional utility filter." },
            }),
            true),
        new(
            "get_portfolio_summary",
            "Summarise the portfolio: properties, meters and current anomalies by utility.",
            Schema(new { }),
            true),
    ];

    public async Task<object> CallAsync(string name, JsonElement arguments, CancellationToken cancellationToken)
    {
        return name switch
        {
            "list_properties" => await ListProperties(GetOptionalString(arguments, "query"), cancellationToken),
            "get_property" => await GetProperty(RequireGuid(arguments, "propertyId"), cancellationToken),
            "get_meter_readings" => await GetMeterReadings(
                RequireGuid(arguments, "meterId"),
                GetOptionalInt(arguments, "take") ?? 12,
                cancellationToken),
            "find_abnormal_use" => await FindAbnormalUse(
                GetOptionalString(arguments, "propertyId"),
                GetOptionalString(arguments, "utility"),
                cancellationToken),
            "get_portfolio_summary" => await GetPortfolioSummary(cancellationToken),
            _ => throw new KeyNotFoundException($"Unknown tool '{name}'."),
        };
    }

    private async Task<object> ListProperties(string? query, CancellationToken cancellationToken)
    {
        var properties = await api.ListPropertiesAsync(cancellationToken);
        var filtered = properties
            .Where(p => string.IsNullOrWhiteSpace(query)
                || p.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || p.AddressLine1.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Take(MaxProperties)
            .Select(p => new { p.Id, p.Name, p.AddressLine1, p.Postcode, p.MeterCount })
            .ToList();

        return new { items = filtered, count = filtered.Count, truncated = properties.Count > MaxProperties };
    }

    private async Task<object> GetProperty(Guid propertyId, CancellationToken cancellationToken)
    {
        var property = await api.GetPropertyAsync(propertyId, cancellationToken)
            ?? throw new KeyNotFoundException($"Property {propertyId} was not found.");

        return new
        {
            property.Id,
            property.Name,
            property.AddressLine1,
            property.Postcode,
            property.TimeZoneId,
            meters = property.Meters.Select(m => new
            {
                m.Id,
                m.SerialNumber,
                m.UtilityType,
                m.Unit,
                m.InstalledOn,
                m.LatestReading,
                m.LatestReadingDate,
                m.PreviousReading,
                m.PreviousReadingDate,
            }),
        };
    }

    private async Task<object> GetMeterReadings(Guid meterId, int take, CancellationToken cancellationToken)
    {
        var capped = Math.Clamp(take, 1, MaxReadings);
        var readings = await api.GetReadingsAsync(meterId, capped, cancellationToken);

        return new
        {
            meterId,
            items = readings.Select(r => new { r.Id, r.ReadingDate, r.Value, r.Source, r.RecordedAt }),
            count = readings.Count,
            truncated = readings.Count == capped,
        };
    }

    private async Task<object> FindAbnormalUse(string? propertyId, string? utility, CancellationToken cancellationToken)
    {
        var anomalies = await api.ListAnomaliesAsync(cancellationToken);
        var filtered = anomalies
            .Where(a => string.IsNullOrWhiteSpace(propertyId)
                || string.Equals(a.PropertyId.ToString(), propertyId, StringComparison.OrdinalIgnoreCase))
            .Where(a => string.IsNullOrWhiteSpace(utility)
                || string.Equals(a.UtilityType, utility, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(a => a.ChangePercent)
            .Take(MaxAnomalies)
            .ToList();

        return new { items = filtered, count = filtered.Count, truncated = anomalies.Count > MaxAnomalies };
    }

    private async Task<object> GetPortfolioSummary(CancellationToken cancellationToken)
    {
        var properties = await api.ListPropertiesAsync(cancellationToken);
        var anomalies = await api.ListAnomaliesAsync(cancellationToken);
        return new
        {
            properties = properties.Count,
            meters = properties.Sum(p => p.MeterCount),
            anomalies = anomalies.Count,
            byUtility = anomalies.GroupBy(a => a.UtilityType)
                .OrderBy(g => g.Key)
                .Select(g => new { utility = g.Key, anomalies = g.Count() }),
        };
    }

    private static JsonObject Schema(object properties, params string[] required)
    {
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = JsonSerializer.SerializeToNode(properties),
            ["additionalProperties"] = false,
        };

        if (required.Length > 0)
        {
            schema["required"] = new JsonArray(required.Select(r => JsonValue.Create(r)).ToArray());
        }

        return schema;
    }

    private static object StringProperty(string description) => new { type = "string", description };

    private static object UuidProperty(string description) => new { type = "string", format = "uuid", description };

    private static string? GetOptionalString(JsonElement arguments, string name)
    {
        return arguments.ValueKind == JsonValueKind.Object
            && arguments.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
    }

    private static int? GetOptionalInt(JsonElement arguments, string name)
    {
        return arguments.ValueKind == JsonValueKind.Object
            && arguments.TryGetProperty(name, out var value)
            && value.TryGetInt32(out var number)
                ? number
                : null;
    }

    private static Guid RequireGuid(JsonElement arguments, string name)
    {
        var raw = GetOptionalString(arguments, name);
        return Guid.TryParse(raw, out var value)
            ? value
            : throw new ArgumentException($"'{name}' must be a UUID.");
    }
}
