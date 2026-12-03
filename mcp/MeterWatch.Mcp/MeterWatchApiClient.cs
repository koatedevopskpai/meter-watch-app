using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;

namespace MeterWatch.Mcp;

/// <summary>
/// Thin HTTP client for the Meter Watch API. The MCP process never sees a database
/// connection string and never applies business rules itself.
/// </summary>
public sealed class MeterWatchApiClient
{
    private readonly HttpClient _http;
    private readonly string? _apiKey;

    public MeterWatchApiClient(HttpClient http, IConfiguration configuration)
    {
        _http = http;
        _apiKey = configuration["METERWATCH_API_KEY"];

        var baseUrl = configuration["METERWATCH_API_URL"] ?? "http://localhost:5080";
        _http.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
        _http.Timeout = TimeSpan.FromSeconds(10);
    }

    public async Task<IReadOnlyList<PropertySummary>> ListPropertiesAsync(
        string? query,
        int? limit,
        CancellationToken cancellationToken)
    {
        var parameters = new List<string>();
        if (!string.IsNullOrWhiteSpace(query))
        {
            parameters.Add($"query={Uri.EscapeDataString(query)}");
        }

        if (limit is not null)
        {
            parameters.Add($"limit={limit.Value}");
        }

        var path = parameters.Count == 0
            ? "api/properties"
            : $"api/properties?{string.Join("&", parameters)}";

        return await GetAsync<IReadOnlyList<PropertySummary>>(path, cancellationToken) ?? [];
    }

    public async Task<PropertyDetail?> GetPropertyAsync(Guid propertyId, CancellationToken cancellationToken)
    {
        return await GetAsync<PropertyDetail>($"api/properties/{propertyId}", cancellationToken);
    }

    public async Task<IReadOnlyList<Reading>> GetReadingsAsync(
        Guid meterId,
        int take,
        DateOnly? from,
        DateOnly? to,
        CancellationToken cancellationToken)
    {
        var parameters = new List<string> { $"take={take}" };
        if (from is not null)
        {
            parameters.Add($"from={from.Value:yyyy-MM-dd}");
        }

        if (to is not null)
        {
            parameters.Add($"to={to.Value:yyyy-MM-dd}");
        }

        return await GetAsync<IReadOnlyList<Reading>>(
            $"api/meters/{meterId}/readings?{string.Join("&", parameters)}",
            cancellationToken) ?? [];
    }

    public async Task<IReadOnlyList<Anomaly>> ListAnomaliesAsync(
        Guid? propertyId,
        string? utility,
        int? limit,
        CancellationToken cancellationToken)
    {
        var parameters = new List<string>();
        if (propertyId is not null)
        {
            parameters.Add($"propertyId={propertyId.Value}");
        }

        if (!string.IsNullOrWhiteSpace(utility))
        {
            parameters.Add($"utility={Uri.EscapeDataString(utility)}");
        }

        if (limit is not null)
        {
            parameters.Add($"limit={limit.Value}");
        }

        var path = parameters.Count == 0
            ? "api/anomalies"
            : $"api/anomalies?{string.Join("&", parameters)}";

        return await GetAsync<IReadOnlyList<Anomaly>>(path, cancellationToken) ?? [];
    }

    private async Task<T?> GetAsync<T>(string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (!string.IsNullOrWhiteSpace(_apiKey))
        {
            request.Headers.TryAddWithoutValidation("X-Api-Key", _apiKey);
        }

        try
        {
            using var response = await _http.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return default;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new McpUpstreamException($"The Meter Watch API returned HTTP {(int)response.StatusCode}.");
            }

            return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken);
        }
        catch (McpUpstreamException)
        {
            throw;
        }
        catch (HttpRequestException exception)
        {
            throw new McpUpstreamException("The Meter Watch API request failed.", exception);
        }
        catch (TaskCanceledException exception)
        {
            throw new McpUpstreamException("The Meter Watch API request timed out.", exception);
        }
        catch (System.Text.Json.JsonException exception)
        {
            throw new McpUpstreamException("The Meter Watch API returned an invalid response.", exception);
        }
    }
}
