using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using MeterWatch.Api.Contracts;
using MeterWatch.Api.Data;
using MeterWatch.Api.Domain;
using MeterWatch.Api.Mcp;
using MeterWatch.Api.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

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
    public async Task A_previewed_reading_is_recorded_once_and_replays_idempotently()
    {
        var client = _factory.CreateClient();
        var meter = await FindMeter(client, "E-1003");
        var readingDate = "2024-06-15";

        var first = await PreviewAsync(client, meter.Id, readingDate, 123.456m);
        var second = await PreviewAsync(client, meter.Id, readingDate, 123.456m);

        Assert.True(first.Preview.Valid);
        Assert.NotNull(first.Preview.ConfirmationToken);
        Assert.True(second.Preview.Valid);

        var created = await RecordAsync(client, meter.Id, first.Preview.ConfirmationToken!);
        Assert.True(
            created.StatusCode == HttpStatusCode.Created,
            await created.Content.ReadAsStringAsync());
        var recorded = await created.Content.ReadFromJsonAsync<RecordedReadingDto>(Json);
        Assert.NotNull(recorded);
        Assert.False(recorded.IdempotentReplay);
        Assert.Equal(123.456m, recorded.Reading.Value);
        Assert.Equal(ReadingSource.Manual, recorded.Reading.Source);

        var replay = await RecordAsync(client, meter.Id, first.Preview.ConfirmationToken!);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        var replayed = await replay.Content.ReadFromJsonAsync<RecordedReadingDto>(Json);
        Assert.NotNull(replayed);
        Assert.True(replayed.IdempotentReplay);
        Assert.Equal(recorded.Reading.Id, replayed.Reading.Id);
        Assert.Equal(recorded.AuditId, replayed.AuditId);

        var duplicate = await RecordAsync(client, meter.Id, second.Preview.ConfirmationToken!);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [Fact]
    public async Task Invalid_readings_are_rejected_by_preview_before_a_token_is_issued()
    {
        var client = _factory.CreateClient();
        var meter = await FindMeter(client, "E-1003");
        var future = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7);

        var negative = await PreviewAsync(client, meter.Id, "2024-06-16", -1m);
        var futureDated = await PreviewAsync(
            client,
            meter.Id,
            future.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            10m);

        Assert.False(negative.Preview.Valid);
        Assert.Null(negative.Preview.ConfirmationToken);
        Assert.Contains(negative.Preview.Errors, error => error.Contains("greater than zero", StringComparison.OrdinalIgnoreCase));
        Assert.False(futureDated.Preview.Valid);
        Assert.Null(futureDated.Preview.ConfirmationToken);
        Assert.Contains(futureDated.Preview.Errors, error => error.Contains("future", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Preview_rejects_more_than_three_decimal_places()
    {
        var client = _factory.CreateClient();
        var meter = await FindMeter(client, "E-1003");

        var preview = await PreviewAsync(client, meter.Id, "2024-06-26", 100.1234m);

        Assert.False(preview.Preview.Valid);
        Assert.Null(preview.Preview.ConfirmationToken);
        Assert.Contains(preview.Preview.Errors, error => error.Contains("3 decimal places", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Preview_rejects_a_value_above_the_numeric_column()
    {
        var client = _factory.CreateClient();
        var meter = await FindMeter(client, "E-1003");

        var preview = await PreviewAsync(client, meter.Id, "2024-06-27", 1_000_000_000_000_000m);

        Assert.False(preview.Preview.Valid);
        Assert.Null(preview.Preview.ConfirmationToken);
        Assert.Contains(preview.Preview.Errors, error => error.Contains("at most", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Preview_accepts_three_decimal_places()
    {
        var client = _factory.CreateClient();
        var meter = await FindMeter(client, "E-1003");

        var preview = await PreviewAsync(client, meter.Id, "2024-06-28", 100.123m);

        Assert.True(preview.Preview.Valid);
        Assert.NotNull(preview.Preview.ConfirmationToken);
    }

    [Fact]
    public async Task Preview_echoes_the_values_the_token_binds()
    {
        var client = _factory.CreateClient();
        var meter = await FindMeter(client, "E-1003");

        var preview = await PreviewAsync(client, meter.Id, "2024-06-29", 100.123m);

        Assert.True(preview.Preview.Valid);
        Assert.Equal(new DateOnly(2024, 6, 29), preview.Preview.ReadingDate);
        Assert.Equal(100.123m, preview.Preview.Value);

        var tokens = _factory.Services.GetRequiredService<ConfirmationTokenService>();
        Assert.True(tokens.TryRead(
            preview.Preview.ConfirmationToken!,
            meter.Id,
            out var proposal,
            out _));
        Assert.Equal(proposal!.ReadingDate, preview.Preview.ReadingDate);
        Assert.Equal(proposal.Value, preview.Preview.Value);
    }

    [Fact]
    public async Task Writes_are_forbidden_when_the_public_demo_switch_is_off()
    {
        using var readOnlyFactory = new MeterWatchAppFactory(postgres.ConnectionString, writesEnabled: false);
        var client = readOnlyFactory.CreateClient();
        var meter = await FindMeter(client, "E-1003");

        var preview = await client.PostAsJsonAsync(
            $"/api/meters/{meter.Id}/readings/preview",
            new { readingDate = "2024-06-17", value = 10m });
        var record = await client.PostAsJsonAsync(
            $"/api/meters/{meter.Id}/readings",
            new { confirmationToken = "not-a-token" });

        Assert.Equal(HttpStatusCode.Forbidden, preview.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, record.StatusCode);

        var config = await client.GetFromJsonAsync<AppConfigDto>("/api/config", Json);
        Assert.NotNull(config);
        Assert.False(config.WritesEnabled);
        Assert.Equal(20m, config.AnomalyThresholdPercent);
    }

    [Fact]
    public async Task Config_publishes_the_configured_anomaly_threshold()
    {
        using var factory = _factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Anomaly:ThresholdPercent", "25"));
        var client = factory.CreateClient();

        var config = await client.GetFromJsonAsync<AppConfigDto>("/api/config", Json);

        Assert.NotNull(config);
        Assert.Equal(25m, config.AnomalyThresholdPercent);
    }

    [Fact]
    public async Task A_tampered_confirmation_token_is_rejected()
    {
        var client = _factory.CreateClient();
        var meter = await FindMeter(client, "E-1003");
        var preview = await PreviewAsync(client, meter.Id, "2024-06-18", 50m);
        var token = preview.Preview.ConfirmationToken!;
        var tampered = (token[0] == 'A' ? 'B' : 'A') + token[1..];

        var response = await RecordAsync(client, meter.Id, tampered);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task An_expired_confirmation_token_is_rejected()
    {
        var client = _factory.CreateClient();
        var meter = await FindMeter(client, "E-1003");
        var past = new TestTimeProvider(new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Features:ConfirmationSigningKey"] = "test-confirmation-signing-key-32-characters",
                ["Features:ConfirmationTokenMinutes"] = "1",
            })
            .Build();
        var tokens = new ConfirmationTokenService(
            Microsoft.Extensions.Options.Options.Create(new MeterWatch.Api.Configuration.FeatureOptions
            {
                ConfirmationSigningKey = "test-confirmation-signing-key-32-characters",
                ConfirmationTokenMinutes = 1,
            }),
            past);
        var proposal = tokens.Create(meter.Id, new DateOnly(2024, 6, 19), 25m, ReadingSource.Manual);
        var expiredToken = tokens.Sign(proposal);

        var response = await RecordAsync(client, meter.Id, expiredToken);

        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
    }

    [Fact]
    public async Task Write_and_audit_endpoints_require_the_service_key_when_configured()
    {
        using var securedFactory = new MeterWatchAppFactory(
            postgres.ConnectionString,
            requireWriteKey: true,
            writeApiKey: "expected-write-key");
        var client = securedFactory.CreateClient();
        var meter = await FindMeter(client, "E-1003");

        var missing = await client.PostAsJsonAsync(
            $"/api/meters/{meter.Id}/readings/preview",
            new { readingDate = "2024-06-20", value = 10m });
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);

        using var securedRequest = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/meters/{meter.Id}/readings/preview")
        {
            Content = JsonContent.Create(new { readingDate = "2024-06-20", value = 10m }),
        };
        securedRequest.Headers.Add("X-Api-Key", "expected-write-key");

        var allowed = await client.SendAsync(securedRequest);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);

        var auditWithoutKey = await client.GetAsync("/api/audit/events");
        Assert.Equal(HttpStatusCode.Unauthorized, auditWithoutKey.StatusCode);

        var sidecarWithoutKey = await client.PostAsJsonAsync("/api/audit/tool-calls", new
        {
            tool = "find_abnormal_use",
            argumentsJson = "{}",
            status = "ok",
            durationMs = 1,
            source = "stdio",
        });
        Assert.Equal(HttpStatusCode.Unauthorized, sidecarWithoutKey.StatusCode);
    }

    [Fact]
    public async Task A_recorded_reading_writes_one_audit_event()
    {
        var client = _factory.CreateClient();
        var meter = await FindMeter(client, "E-1003");
        var preview = await PreviewAsync(client, meter.Id, "2024-06-21", 75m);
        var recordedResponse = await RecordAsync(client, meter.Id, preview.Preview.ConfirmationToken!);
        var recorded = await recordedResponse.Content.ReadFromJsonAsync<RecordedReadingDto>(Json);

        var events = await client.GetFromJsonAsync<List<AuditEventResponse>>(
            $"/api/audit/events?entityId={recorded!.Reading.Id}",
            Json);

        Assert.NotNull(events);
        var created = Assert.Single(events, entry => entry.Action == "reading.created");
        Assert.Equal("meter_reading", created.EntityType);
        Assert.Equal("web", created.Actor);
        Assert.Equal(preview.Preview.ProposalId, created.IdempotencyKey);
        Assert.NotNull(created.After);
        Assert.NotNull(created.Details);
    }

    [Fact]
    public async Task Write_audit_actor_comes_from_the_client_label_not_the_actor_header()
    {
        var client = _factory.CreateClient();
        var meter = await FindMeter(client, "E-1003");
        var preview = await PreviewAsync(client, meter.Id, "2024-06-22", 60m);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/meters/{meter.Id}/readings")
        {
            Content = JsonContent.Create(new { confirmationToken = preview.Preview.ConfirmationToken }),
        };
        request.Headers.Add("X-Client", "mcp");
        request.Headers.Add("X-Actor", "admin");

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var recorded = await response.Content.ReadFromJsonAsync<RecordedReadingDto>(Json);

        var events = await client.GetFromJsonAsync<List<AuditEventResponse>>(
            $"/api/audit/events?entityId={recorded!.Reading.Id}",
            Json);
        var created = Assert.Single(events!, entry => entry.Action == "reading.created");
        Assert.Equal("mcp", created.Actor);
    }

    [Fact]
    public async Task Audit_is_not_public_when_writes_are_disabled()
    {
        using var readOnlyFactory = new MeterWatchAppFactory(postgres.ConnectionString, writesEnabled: false);
        var client = readOnlyFactory.CreateClient();

        var get = await client.GetAsync("/api/audit/events");
        var post = await client.PostAsJsonAsync("/api/audit/tool-calls", new
        {
            tool = "find_abnormal_use",
            argumentsJson = "{}",
            status = "ok",
            durationMs = 1,
            source = "stdio",
        });

        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
    }

    [Fact]
    public async Task Proxy_write_header_is_rejected_when_proxy_injection_is_disabled()
    {
        using var factory = new MeterWatchAppFactory(
            postgres.ConnectionString,
            writesEnabled: true,
            requireWriteKey: true,
            writeApiKey: "expected-write-key",
            proxyWriteKeyEnabled: false);
        var client = factory.CreateClient();
        var meter = await FindMeter(client, "E-1003");

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/meters/{meter.Id}/readings/preview")
        {
            Content = JsonContent.Create(new { readingDate = "2024-06-24", value = 10m }),
        };
        request.Headers.Add("X-Api-Key", "expected-write-key");
        request.Headers.Add("X-Proxy-Write-Key", "true");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Proxy_write_header_is_allowed_when_proxy_injection_is_enabled()
    {
        using var factory = new MeterWatchAppFactory(
            postgres.ConnectionString,
            writesEnabled: true,
            requireWriteKey: true,
            writeApiKey: "expected-write-key",
            proxyWriteKeyEnabled: true);
        var client = factory.CreateClient();
        var meter = await FindMeter(client, "E-1003");

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/meters/{meter.Id}/readings/preview")
        {
            Content = JsonContent.Create(new { readingDate = "2024-06-25", value = 10m }),
        };
        request.Headers.Add("X-Api-Key", "expected-write-key");
        request.Headers.Add("X-Proxy-Write-Key", "true");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Explorer_write_tools_are_denied_when_the_explorer_gate_is_off()
    {
        using var factory = new MeterWatchAppFactory(
            postgres.ConnectionString,
            writesEnabled: true,
            explorerWritesEnabled: false,
            mcpEnabled: true);
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/mcp/tools/preview_reading/invoke",
            new { arguments = new { } });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Explorer_write_tools_require_the_write_key_when_the_gate_is_on()
    {
        using var factory = new MeterWatchAppFactory(
            postgres.ConnectionString,
            writesEnabled: true,
            explorerWritesEnabled: true,
            requireWriteKey: true,
            writeApiKey: "expected-write-key",
            mcpEnabled: true);
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/mcp/tools/preview_reading/invoke",
            new { arguments = new { } });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_sidecar_tool_call_writes_an_audit_event_with_a_server_assigned_actor()
    {
        var client = _factory.CreateClient();
        var tool = $"sidecar-test-{Guid.NewGuid():N}";

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/audit/tool-calls")
        {
            Content = JsonContent.Create(new
            {
                tool,
                argumentsJson = """{"utility":"Water"}""",
                status = "ok",
                durationMs = 12,
                source = "stdio",
                errorCode = (string?)null,
            }),
        };
        request.Headers.Add("X-Client", "mcp");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        var events = await client.GetFromJsonAsync<List<AuditEventResponse>>(
            "/api/audit/events?action=mcp.tool.called&limit=100",
            Json);
        var entry = Assert.Single(events!, item =>
            item.Details is { } details
            && details.GetProperty("tool").GetString() == tool);
        Assert.Equal("mcp", entry.Actor);
        Assert.Equal("stdio", entry.Source);
        Assert.NotNull(entry.CorrelationId);
        Assert.Equal("ok", entry.Details!.Value.GetProperty("status").GetString());
        Assert.Equal(12, entry.Details.Value.GetProperty("durationMs").GetInt64());
    }

    [Fact]
    public async Task Chat_requires_the_service_key_when_configured()
    {
        using var securedFactory = new MeterWatchAppFactory(
            postgres.ConnectionString,
            chatEnabled: true,
            requireChatKey: true,
            chatApiKey: "expected-chat-key");
        var client = securedFactory.CreateClient();
        var body = new { messages = new[] { new { role = "user", content = "hello" } } };

        var missing = await client.PostAsJsonAsync("/api/mcp/chat", body);
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);

        using var allowedRequest = new HttpRequestMessage(HttpMethod.Post, "/api/mcp/chat")
        {
            Content = JsonContent.Create(body),
        };
        allowedRequest.Headers.Add("X-Api-Key", "expected-chat-key");

        var allowed = await client.SendAsync(allowedRequest);
        Assert.Equal(HttpStatusCode.BadGateway, allowed.StatusCode);
    }

    [Fact]
    public async Task An_exhausted_chat_budget_returns_429()
    {
        var options = new DbContextOptionsBuilder<MeterWatchDbContext>()
            .UseNpgsql(postgres.ConnectionString)
            .Options;
        await using var db = new MeterWatchDbContext(options);
        await db.ChatBudgetDays.ExecuteDeleteAsync();

        try
        {
            using var factory = new MeterWatchAppFactory(
                postgres.ConnectionString,
                chatEnabled: true,
                chatDailyBudget: 1);
            var client = factory.CreateClient();
            var body = new
            {
                messages = new[] { new { role = "user", content = "hello" } },
            };

            // The provider is unreachable, but the first request reserves the only budget slot.
            var first = await client.PostAsJsonAsync("/api/mcp/chat", body);
            var second = await client.PostAsJsonAsync("/api/mcp/chat", body);

            Assert.Equal(HttpStatusCode.BadGateway, first.StatusCode);
            Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
            Assert.True(second.Headers.Contains("Retry-After"));
        }
        finally
        {
            await db.ChatBudgetDays.ExecuteDeleteAsync();
        }
    }

    [Fact]
    public async Task The_whole_api_is_rate_limited_after_the_configured_budget()
    {
        using var limitedFactory = new MeterWatchAppFactory(postgres.ConnectionString)
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("RateLimiting:ApiPermitLimit", "1");
                builder.UseSetting("RateLimiting:ApiWindowSeconds", "60");
            });
        var client = limitedFactory.CreateClient();

        var first = await client.GetAsync("/api/config");
        var second = await client.GetAsync("/api/config");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
    }

    [Fact]
    public async Task Forwarded_client_addresses_get_separate_rate_limit_buckets()
    {
        using var limitedFactory = new MeterWatchAppFactory(postgres.ConnectionString)
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("RateLimiting:ApiPermitLimit", "1");
                builder.UseSetting("RateLimiting:ApiWindowSeconds", "60");
            });
        var client = limitedFactory.CreateClient();

        async Task<HttpResponseMessage> GetAsync(string forwardedFor)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/config");
            request.Headers.Add("X-Forwarded-For", forwardedFor);
            return await client.SendAsync(request);
        }

        var first = await GetAsync("198.51.100.10");
        var second = await GetAsync("198.51.100.11");
        var third = await GetAsync("198.51.100.10");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
    }

    [Fact]
    public async Task A_private_ipv6_proxy_hop_is_trusted()
    {
        using var limitedFactory = new MeterWatchAppFactory(postgres.ConnectionString)
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("RateLimiting:ApiPermitLimit", "1");
                builder.UseSetting("RateLimiting:ApiWindowSeconds", "60");
            });
        var client = limitedFactory.CreateClient();

        async Task<HttpResponseMessage> GetAsync(string forwardedFor)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/config");
            request.Headers.Add("X-Forwarded-For", forwardedFor);
            return await client.SendAsync(request);
        }

        var first = await GetAsync("198.51.100.30, fd00::1");
        var second = await GetAsync("198.51.100.31, fd00::1");
        var third = await GetAsync("198.51.100.30, fd00::1");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
    }

    [Fact]
    public async Task Carrier_grade_nat_proxy_hops_are_trusted()
    {
        using var limitedFactory = new MeterWatchAppFactory(postgres.ConnectionString)
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("RateLimiting:ApiPermitLimit", "1");
                builder.UseSetting("RateLimiting:ApiWindowSeconds", "60");
            });
        var client = limitedFactory.CreateClient();

        async Task<HttpResponseMessage> GetAsync(string forwardedFor)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/config");
            request.Headers.Add("X-Forwarded-For", forwardedFor);
            return await client.SendAsync(request);
        }

        var first = await GetAsync("198.51.100.40, 100.100.0.5, 100.100.0.6");
        var second = await GetAsync("198.51.100.41, 100.100.0.5, 100.100.0.6");
        var third = await GetAsync("198.51.100.40, 100.100.0.5, 100.100.0.6");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
    }

    [Fact]
    public async Task Two_trusted_proxy_hops_resolve_the_client_address_for_the_rate_limit()
    {
        using var limitedFactory = new MeterWatchAppFactory(postgres.ConnectionString)
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("RateLimiting:ApiPermitLimit", "1");
                builder.UseSetting("RateLimiting:ApiWindowSeconds", "60");
            });
        var client = limitedFactory.CreateClient();

        async Task<HttpResponseMessage> GetAsync(string forwardedFor)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/config");
            request.Headers.Add("X-Forwarded-For", forwardedFor);
            return await client.SendAsync(request);
        }

        // The immediate peer is loopback (nginx in the test). The rightmost entry is the trusted
        // ingress (10.20.0.5); the first entry is the client.
        var first = await GetAsync("198.51.100.20, 10.20.0.5");
        var second = await GetAsync("198.51.100.21, 10.20.0.5");
        var third = await GetAsync("198.51.100.20, 10.20.0.5");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
    }

    [Fact]
    public async Task Unknown_meter_readings_return_not_found()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync($"/api/meters/{Guid.NewGuid()}/readings");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    public void Dispose() => _factory.Dispose();

    private static async Task<(ReadingPreviewDto Preview, string? Token)> PreviewAsync(
        HttpClient client,
        Guid meterId,
        string readingDate,
        decimal value)
    {
        var response = await client.PostAsJsonAsync(
            $"/api/meters/{meterId}/readings/preview",
            new { readingDate, value });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var preview = await response.Content.ReadFromJsonAsync<ReadingPreviewDto>(Json);
        Assert.NotNull(preview);
        return (preview, preview.ConfirmationToken);
    }

    private static Task<HttpResponseMessage> RecordAsync(HttpClient client, Guid meterId, string token)
    {
        return client.PostAsJsonAsync(
            $"/api/meters/{meterId}/readings",
            new { confirmationToken = token });
    }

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

    public sealed record AuditEventResponse(
        Guid Id,
        DateTimeOffset OccurredAt,
        string Actor,
        string Action,
        string EntityType,
        Guid? EntityId,
        JsonElement? Before,
        JsonElement? After,
        string? IdempotencyKey,
        string Source,
        string? CorrelationId,
        JsonElement? Details);
}
