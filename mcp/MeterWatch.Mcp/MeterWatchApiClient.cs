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

    public async Task<IReadOnlyList<PropertySummary>> ListPropertiesAsync(CancellationToken cancellationToken)
    {
        return await GetAsync<IReadOnlyList<PropertySummary>>("api/properties", cancellationToken) ?? [];
    }

    public async Task<PropertyDetail?> GetPropertyAsync(Guid propertyId, CancellationToken cancellationToken)
    {
        return await GetAsync<PropertyDetail>($"api/properties/{propertyId}", cancellationToken);
    }

    public async Task<IReadOnlyList<Reading>> GetReadingsAsync(Guid meterId, int take, CancellationToken cancellationToken)
    {
        return await GetAsync<IReadOnlyList<Reading>>(
            $"api/meters/{meterId}/readings?take={take}",
            cancellationToken) ?? [];
    }

    public async Task<IReadOnlyList<Anomaly>> ListAnomaliesAsync(CancellationToken cancellationToken)
    {
        return await GetAsync<IReadOnlyList<Anomaly>>("api/anomalies", cancellationToken) ?? [];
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
