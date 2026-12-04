using System.Net.Http.Json;
using System.Text.Json;

namespace MeterWatch.Evals;

public sealed class OracleClient(HttpClient http)
{
    public async Task<OracleSnapshot> ResolveAsync(EvalCase evalCase, CancellationToken cancellationToken)
    {
        return evalCase.Oracle.Kind switch
        {
            "none" => new OracleSnapshot(),
            "portfolio" => await PortfolioAsync(cancellationToken),
            "anomalies" => await AnomaliesAsync(cancellationToken),
            "property_meters" => await PropertyMetersAsync(evalCase.Oracle.Property, cancellationToken),
            "meter_reading" => await MeterReadingAsync(evalCase.Oracle.Serial, cancellationToken),
            _ => throw new InvalidOperationException($"Unknown oracle kind: {evalCase.Oracle.Kind}"),
        };
    }

    private async Task<OracleSnapshot> PortfolioAsync(CancellationToken cancellationToken)
    {
        var properties = await GetAsync<List<PropertySummaryDto>>("/api/properties", cancellationToken);
        return new OracleSnapshot(
            properties.Count,
            properties.Sum(property => property.MeterCount));
    }

    private async Task<OracleSnapshot> AnomaliesAsync(CancellationToken cancellationToken)
    {
        var anomalies = await GetAsync<List<AnomalyDto>>("/api/anomalies", cancellationToken);
        return new OracleSnapshot(
            Anomalies: anomalies
                .Select(anomaly => new OracleAnomaly(
                    anomaly.SerialNumber,
                    anomaly.PropertyName,
                    anomaly.ChangePercent))
                .ToList());
    }

    private async Task<OracleSnapshot> PropertyMetersAsync(string? propertyName, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(propertyName))
        {
            throw new InvalidOperationException("A property_meters oracle needs a property name.");
        }

        var matches = await GetAsync<List<PropertySummaryDto>>(
            $"/api/properties?query={Uri.EscapeDataString(propertyName)}",
            cancellationToken);
        var property = matches.FirstOrDefault(match =>
            string.Equals(match.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Property '{propertyName}' was not found.");
        var detail = await GetAsync<PropertyDetailDto>($"/api/properties/{property.Id}", cancellationToken);

        return new OracleSnapshot(
            MeterSerials: detail.Meters.Select(meter => meter.SerialNumber).ToList());
    }

    private async Task<OracleSnapshot> MeterReadingAsync(string? serial, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(serial))
        {
            throw new InvalidOperationException("A meter_reading oracle needs a meter serial.");
        }

        var properties = await GetAsync<List<PropertySummaryDto>>("/api/properties", cancellationToken);
        foreach (var property in properties)
        {
            var detail = await GetAsync<PropertyDetailDto>($"/api/properties/{property.Id}", cancellationToken);
            var meter = detail.Meters.FirstOrDefault(candidate =>
                string.Equals(candidate.SerialNumber, serial, StringComparison.OrdinalIgnoreCase));
            if (meter is null)
            {
                continue;
            }

            var readings = await GetAsync<List<ReadingDto>>(
                $"/api/meters/{meter.Id}/readings?take=1",
                cancellationToken);
            return new OracleSnapshot(LatestValue: readings.FirstOrDefault()?.Value);
        }

        throw new InvalidOperationException($"Meter '{serial}' was not found.");
    }

    private async Task<T> GetAsync<T>(string path, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(path, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new InvalidOperationException($"GET {path} returned {(int)response.StatusCode}: {body}");
        }

        return await response.Content.ReadFromJsonAsync<T>(EvalJson.Options, cancellationToken)
            ?? throw new InvalidOperationException($"GET {path} returned no body.");
    }

    private sealed record PropertySummaryDto(Guid Id, string Name, int MeterCount);

    private sealed record PropertyDetailDto(Guid Id, string Name, IReadOnlyList<MeterSummaryDto> Meters);

    private sealed record MeterSummaryDto(Guid Id, string SerialNumber);

    private sealed record ReadingDto(DateOnly ReadingDate, decimal Value);

    private sealed record AnomalyDto(string SerialNumber, string PropertyName, decimal ChangePercent);

    public static JsonElement Empty { get; } = JsonDocument.Parse("{}").RootElement.Clone();
}
