using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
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
    private readonly string _actor;

    public MeterWatchApiClient(HttpClient http, IConfiguration configuration)
    {
        _http = http;
        _apiKey = configuration["METERWATCH_API_KEY"];
        _actor = configuration["METERWATCH_ACTOR"] ?? "mcp";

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

    public async Task RecordToolCallAsync(
        string tool,
        string argumentsJson,
        string status,
        long durationMs,
        string source,
        string? correlationId,
        string? errorCode,
        CancellationToken cancellationToken)
    {
        try
        {
            await PostNoContentAsync(
                "api/audit/tool-calls",
                new
                {
                    tool,
                    argumentsJson,
                    status,
                    durationMs,
                    source,
                    actor = _actor,
                    correlationId,
                    errorCode,
                },
                cancellationToken);
        }
        catch
        {
            // Audit is best-effort at the sidecar. The tool result must not fail because audit is down.
        }
    }

    public async Task<ReadingPreview> PreviewReadingAsync(
        Guid meterId,
        DateOnly readingDate,
        decimal value,
        string source,
        CancellationToken cancellationToken)
    {
        return await PostAsync<ReadingPreview>(
            $"api/meters/{meterId}/readings/preview",
            new
            {
                readingDate = readingDate.ToString("yyyy-MM-dd"),
                value,
                source,
            },
            cancellationToken) ?? throw new McpUpstreamException("The Meter Watch API returned an empty preview.");
    }

    public async Task<ReadingRecord> RecordReadingAsync(
        string confirmationToken,
        CancellationToken cancellationToken)
    {
        // The token is the only input. Decode the unverified payload to choose the route; the API
        // verifies the signature, meter and expiry before it writes anything.
        var meterId = ReadMeterIdFromToken(confirmationToken)
            ?? throw new McpInvalidParamsException("confirmationToken is not a valid token.");

        return await PostAsync<ReadingRecord>(
            $"api/meters/{meterId}/readings",
            new { confirmationToken },
            cancellationToken) ?? throw new McpUpstreamException("The Meter Watch API returned an empty reading.");
    }

    private async Task<T?> GetAsync<T>(string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        AddServiceHeaders(request);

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

    private async Task<T?> PostAsync<T>(
        string path,
        object body,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body),
        };
        AddServiceHeaders(request);

        try
        {
            using var response = await _http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var (code, detail) = await ReadErrorAsync(response, cancellationToken);
                throw new McpApiException(
                    (int)response.StatusCode,
                    code ?? MapErrorCode(response.StatusCode),
                    detail ?? "The Meter Watch API rejected the request.");
            }

            return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken);
        }
        catch (McpApiException)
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
        catch (JsonException exception)
        {
            throw new McpUpstreamException("The Meter Watch API returned an invalid response.", exception);
        }
    }

    private static Guid? ReadMeterIdFromToken(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 2)
        {
            return null;
        }

        try
        {
            var payload = parts[0].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            using var document = JsonDocument.Parse(Convert.FromBase64String(payload));
            return document.RootElement.TryGetProperty("mid", out var meterId)
                && Guid.TryParse(meterId.GetString(), out var parsed)
                    ? parsed
                    : null;
        }
        catch (Exception exception) when (exception is FormatException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private async Task PostNoContentAsync(
        string path,
        object body,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body),
        };
        AddServiceHeaders(request);

        using var response = await _http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new McpUpstreamException(
                $"The Meter Watch API returned HTTP {(int)response.StatusCode}.");
        }
    }

    private void AddServiceHeaders(HttpRequestMessage request)
    {
        request.Headers.TryAddWithoutValidation("X-Actor", _actor);

        if (!string.IsNullOrWhiteSpace(_apiKey))
        {
            request.Headers.TryAddWithoutValidation("X-Api-Key", _apiKey);
        }
    }

    private static async Task<(string? Code, string? Detail)> ReadErrorAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(text))
            {
                return (null, null);
            }

            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            var code = root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String
                ? error.GetString()
                : null;
            var detail = root.TryGetProperty("detail", out var detailElement)
                && detailElement.ValueKind == JsonValueKind.String
                    ? detailElement.GetString()
                    : root.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String
                        ? title.GetString()
                        : null;

            return (code, detail);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    private static string MapErrorCode(HttpStatusCode statusCode)
    {
        return statusCode switch
        {
            HttpStatusCode.BadRequest => "validation_failed",
            HttpStatusCode.Unauthorized => "unauthorized",
            HttpStatusCode.Forbidden => "writes_disabled",
            HttpStatusCode.NotFound => "meter_not_found",
            HttpStatusCode.Conflict => "duplicate_reading",
            HttpStatusCode.Gone => "confirmation_token_expired",
            HttpStatusCode.RequestTimeout => "api_unavailable",
            HttpStatusCode.TooManyRequests => "rate_limited",
            HttpStatusCode.InternalServerError => "api_unavailable",
            HttpStatusCode.BadGateway => "api_unavailable",
            HttpStatusCode.ServiceUnavailable => "api_unavailable",
            HttpStatusCode.GatewayTimeout => "api_unavailable",
            _ => "api_error",
        };
    }
}
