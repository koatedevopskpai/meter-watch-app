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
                take = new
                {
                    type = "integer",
                    minimum = 1,
                    maximum = MaxReadings,
                    @default = 12,
                    description = "Number of readings to return.",
                },
            }, "meterId"),
            true),
        new(
            "find_abnormal_use",
            "Find meters whose latest reading is above the configured anomaly threshold.",
            Schema(new
            {
                propertyId = UuidProperty("Optional property id filter."),
                utility = new
                {
                    type = "string",
                    @enum = new[] { "Electricity", "Gas", "Water" },
                    description = "Optional utility filter.",
                },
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
        var descriptor = Descriptors.FirstOrDefault(tool => tool.Name == name)
            ?? throw new McpInvalidParamsException($"Unknown tool '{name}'.");

        ValidateArguments(descriptor, arguments);

        return name switch
        {
            "list_properties" => await ListProperties(GetOptionalString(arguments, "query"), cancellationToken),
            "get_property" => await GetProperty(RequireGuid(arguments, "propertyId"), cancellationToken),
            "get_meter_readings" => await GetMeterReadings(
                RequireGuid(arguments, "meterId"),
                GetOptionalInt(arguments, "take") ?? 12,
                cancellationToken),
            "find_abnormal_use" => await FindAbnormalUse(
                GetOptionalGuid(arguments, "propertyId"),
                GetOptionalString(arguments, "utility"),
                cancellationToken),
            "get_portfolio_summary" => await GetPortfolioSummary(cancellationToken),
            _ => throw new McpInvalidParamsException($"Unknown tool '{name}'."),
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
        var readings = await api.GetReadingsAsync(meterId, capped + 1, cancellationToken);
        var truncated = readings.Count > capped;
        var items = readings
            .Take(capped)
            .Select(r => new { r.Id, r.ReadingDate, r.Value, r.Source, r.RecordedAt })
            .ToList();

        return new { meterId, items, count = items.Count, truncated };
    }

    private async Task<object> FindAbnormalUse(Guid? propertyId, string? utility, CancellationToken cancellationToken)
    {
        var anomalies = await api.ListAnomaliesAsync(cancellationToken);
        var filtered = anomalies
            .Where(a => propertyId is null || a.PropertyId == propertyId.Value)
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

    private static void ValidateArguments(ToolDescriptor descriptor, JsonElement arguments)
    {
        if (arguments.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            return;
        }

        if (arguments.ValueKind != JsonValueKind.Object)
        {
            throw new McpInvalidParamsException("Tool arguments must be a JSON object.");
        }

        var properties = descriptor.InputSchema["properties"] as JsonObject ?? new JsonObject();
        foreach (var argument in arguments.EnumerateObject())
        {
            if (!properties.TryGetPropertyValue(argument.Name, out var schemaNode)
                || schemaNode is not JsonObject schema)
            {
                throw new McpInvalidParamsException($"Unknown argument '{argument.Name}'.");
            }

            ValidateValue(argument.Name, argument.Value, schema);
        }

        if (descriptor.InputSchema["required"] is JsonArray required)
        {
            foreach (var requiredNode in required)
            {
                var requiredName = requiredNode?.GetValue<string>();
                if (requiredName is not null && !arguments.TryGetProperty(requiredName, out _))
                {
                    throw new McpInvalidParamsException($"Missing required argument '{requiredName}'.");
                }
            }
        }
    }

    private static void ValidateValue(string name, JsonElement value, JsonObject schema)
    {
        var type = schema["type"]?.GetValue<string>();
        switch (type)
        {
            case "string":
                if (value.ValueKind != JsonValueKind.String)
                {
                    throw new McpInvalidParamsException($"Argument '{name}' must be a string.");
                }

                var text = value.GetString()!;
                if (schema["enum"] is JsonArray allowed
                    && !allowed.Any(item => item?.GetValue<string>() == text))
                {
                    var values = string.Join(", ", allowed.Select(item => item?.GetValue<string>()));
                    throw new McpInvalidParamsException($"Argument '{name}' must be one of: {values}.");
                }

                if (schema["format"]?.GetValue<string>() == "uuid"
                    && !Guid.TryParse(text, out _))
                {
                    throw new McpInvalidParamsException($"Argument '{name}' must be a UUID.");
                }

                break;

            case "integer":
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number))
                {
                    throw new McpInvalidParamsException($"Argument '{name}' must be an integer.");
                }

                if (schema["minimum"] is JsonValue minimum && number < minimum.GetValue<int>())
                {
                    throw new McpInvalidParamsException(
                        $"Argument '{name}' must be at least {minimum.GetValue<int>()}.");
                }

                if (schema["maximum"] is JsonValue maximum && number > maximum.GetValue<int>())
                {
                    throw new McpInvalidParamsException(
                        $"Argument '{name}' must be at most {maximum.GetValue<int>()}.");
                }

                break;
        }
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

    private static Guid? GetOptionalGuid(JsonElement arguments, string name)
    {
        var raw = GetOptionalString(arguments, name);
        return raw is null ? null : Guid.Parse(raw);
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
            : throw new McpInvalidParamsException($"Argument '{name}' must be a UUID.");
    }
}
