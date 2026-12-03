using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using MeterWatch.Api.Contracts;
using MeterWatch.Api.Domain;

namespace MeterWatch.Api.Tests;

[Collection("api")]
public sealed class ApiEndpointsTests(PostgresFixture postgres) : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly MeterWatchAppFactory _factory = new(postgres.ConnectionString);

    [Fact]
    public async Task Live_health_reports_healthy_without_touching_the_database()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/health/live");
        var body = await response.Content.ReadFromJsonAsync<HealthResponse>(Json);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(body);
        Assert.Equal("Healthy", body.Status);
        Assert.Contains("self", body.Checks.Keys);
    }

    [Fact]
    public async Task Ready_health_reports_postgres()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/health/ready");
        var body = await response.Content.ReadFromJsonAsync<HealthResponse>(Json);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(body);
        Assert.Equal("Healthy", body.Status);
        Assert.Contains("postgres", body.Checks.Keys);
    }

    [Fact]
    public async Task Properties_are_listed_with_meter_counts()
    {
        var client = _factory.CreateClient();

        var properties = await client.GetFromJsonAsync<List<PropertySummary>>("/api/properties", Json);

        Assert.NotNull(properties);
        Assert.Equal(3, properties.Count);
        Assert.Contains(properties, p => p.Name == "Northgate Court" && p.MeterCount == 3);
        Assert.Contains(properties, p => p.Name == "Riverside Wharf" && p.MeterCount == 2);
    }

    [Fact]
    public async Task Property_detail_includes_latest_and_previous_readings()
    {
        var client = _factory.CreateClient();
        var properties = await client.GetFromJsonAsync<List<PropertySummary>>("/api/properties", Json);
        var northgate = properties!.Single(p => p.Name == "Northgate Court");

        var detail = await client.GetFromJsonAsync<PropertyDetail>($"/api/properties/{northgate.Id}", Json);

        Assert.NotNull(detail);
        Assert.Equal(3, detail.Meters.Count);
        Assert.All(detail.Meters, meter =>
        {
            Assert.NotNull(meter.LatestReading);
            Assert.NotNull(meter.PreviousReading);
            Assert.True(meter.LatestReadingDate > meter.PreviousReadingDate);
        });
    }

    [Fact]
    public async Task Unknown_property_returns_not_found()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync($"/api/properties/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Anomalies_flag_only_the_seeded_spikes()
    {
        var client = _factory.CreateClient();

        var anomalies = await client.GetFromJsonAsync<List<AnomalyDto>>("/api/anomalies", Json);

        Assert.NotNull(anomalies);
        Assert.Equal(2, anomalies.Count);
        Assert.Contains(anomalies, a => a.SerialNumber == "E-1001" && a.ChangePercent > 20m);
        Assert.Contains(anomalies, a => a.SerialNumber == "W-3002" && a.ChangePercent > 20m);
        Assert.All(anomalies, a => Assert.Equal(3, a.BaselineSampleCount));
    }

    [Fact]
    public async Task A_custom_threshold_narrows_the_results()
    {
        var client = _factory.CreateClient();

        var anomalies = await client.GetFromJsonAsync<List<AnomalyDto>>("/api/anomalies?threshold=0.25", Json);

        Assert.NotNull(anomalies);
        Assert.Single(anomalies);
        Assert.Equal("E-1001", anomalies[0].SerialNumber);
    }

    [Fact]
    public async Task Properties_can_be_filtered_and_limited()
    {
        var client = _factory.CreateClient();

        var filtered = await client.GetFromJsonAsync<List<PropertySummary>>(
            "/api/properties?query=Elm&limit=1",
            Json);
        var limited = await client.GetFromJsonAsync<List<PropertySummary>>(
            "/api/properties?limit=2",
            Json);

        Assert.NotNull(filtered);
        Assert.Single(filtered);
        Assert.Equal("Elm House", filtered[0].Name);
        Assert.NotNull(limited);
        Assert.Equal(2, limited.Count);
    }

    [Fact]
    public async Task Anomalies_can_be_filtered_and_limited()
    {
        var client = _factory.CreateClient();
        var properties = await client.GetFromJsonAsync<List<PropertySummary>>("/api/properties", Json);
        var northgate = properties!.Single(p => p.Name == "Northgate Court");

        var water = await client.GetFromJsonAsync<List<AnomalyDto>>("/api/anomalies?utility=Water", Json);
        var northgateOnly = await client.GetFromJsonAsync<List<AnomalyDto>>(
            $"/api/anomalies?propertyId={northgate.Id}&limit=1",
            Json);

        Assert.NotNull(water);
        Assert.Single(water);
        Assert.Equal("W-3002", water[0].SerialNumber);
        Assert.NotNull(northgateOnly);
        Assert.Single(northgateOnly);
        Assert.Equal("E-1001", northgateOnly[0].SerialNumber);
    }

    [Fact]
    public async Task Readings_can_be_filtered_by_date_range()
    {
        var client = _factory.CreateClient();
        var meter = await FindMeter(client, "E-1001");
        var all = await client.GetFromJsonAsync<List<ReadingDto>>(
            $"/api/meters/{meter.Id}/readings?take=50",
            Json);
        var latest = all![0].ReadingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var ranged = await client.GetFromJsonAsync<List<ReadingDto>>(
            $"/api/meters/{meter.Id}/readings?from={latest}&to={latest}",
            Json);
        var invalid = await client.GetAsync(
            $"/api/meters/{meter.Id}/readings?from=2026-12-31&to=2026-01-01");

        Assert.NotNull(ranged);
        Assert.NotEmpty(ranged);
        Assert.All(ranged, reading => Assert.Equal(all[0].ReadingDate, reading.ReadingDate));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task Readings_are_returned_newest_first_and_limited()
    {
        var client = _factory.CreateClient();
        var meter = await FindMeter(client, "E-1001");

        var readings = await client.GetFromJsonAsync<List<ReadingDto>>(
            $"/api/meters/{meter.Id}/readings?take=3",
            Json);

        Assert.NotNull(readings);
        Assert.Equal(3, readings.Count);
        Assert.True(readings[0].ReadingDate > readings[1].ReadingDate);
        Assert.True(readings[1].ReadingDate > readings[2].ReadingDate);
    }

    [Fact]
    public async Task A_manual_reading_can_be_added_and_duplicates_are_rejected()
    {
        var client = _factory.CreateClient();
        var meter = await FindMeter(client, "E-1003");
        var request = new { readingDate = "2024-06-15", value = 123.456m };

        var created = await client.PostAsJsonAsync($"/api/meters/{meter.Id}/readings", request);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var reading = await created.Content.ReadFromJsonAsync<ReadingDto>(Json);
        Assert.NotNull(reading);
        Assert.Equal(123.456m, reading.Value);
        Assert.Equal(ReadingSource.Manual, reading.Source);

        var duplicate = await client.PostAsJsonAsync($"/api/meters/{meter.Id}/readings", request);

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [Fact]
    public async Task Invalid_readings_are_rejected()
    {
        var client = _factory.CreateClient();
        var meter = await FindMeter(client, "E-1003");
        var future = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7);

        var negative = await client.PostAsJsonAsync(
            $"/api/meters/{meter.Id}/readings",
            new { readingDate = "2024-06-16", value = -1m });
        var futureDated = await client.PostAsJsonAsync(
            $"/api/meters/{meter.Id}/readings",
            new { readingDate = future.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), value = 10m });

        Assert.Equal(HttpStatusCode.BadRequest, negative.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, futureDated.StatusCode);
    }

    [Fact]
    public async Task Writes_are_forbidden_when_the_public_demo_switch_is_off()
    {
        using var readOnlyFactory = new MeterWatchAppFactory(postgres.ConnectionString, writesEnabled: false);
        var client = readOnlyFactory.CreateClient();
        var meter = await FindMeter(client, "E-1003");

        var response = await client.PostAsJsonAsync(
            $"/api/meters/{meter.Id}/readings",
            new { readingDate = "2024-06-17", value = 10m });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        var config = await client.GetFromJsonAsync<AppConfigDto>("/api/config", Json);
        Assert.NotNull(config);
        Assert.False(config.WritesEnabled);
    }

    [Fact]
    public async Task Unknown_meter_readings_return_not_found()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync($"/api/meters/{Guid.NewGuid()}/readings");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    public void Dispose() => _factory.Dispose();

    private static async Task<MeterSummary> FindMeter(HttpClient client, string serialNumber)
    {
        var properties = await client.GetFromJsonAsync<List<PropertySummary>>("/api/properties", Json);

        foreach (var property in properties!)
        {
            var detail = await client.GetFromJsonAsync<PropertyDetail>(
                $"/api/properties/{property.Id}",
                Json);

            var meter = detail?.Meters.SingleOrDefault(m => m.SerialNumber == serialNumber);
            if (meter is not null)
            {
                return meter;
            }
        }

        throw new InvalidOperationException($"Meter {serialNumber} was not seeded.");
    }

    public sealed record HealthResponse(string Status, Dictionary<string, string> Checks);
}
