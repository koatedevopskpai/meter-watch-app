using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MeterWatch.Mcp;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace MeterWatch.Mcp.Tests;

public sealed class McpServerTests
{
    [Fact]
    public async Task Initialize_echoes_a_supported_protocol_version()
    {
        var response = await CallAsync(
            CreateServer(),
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}""");

        Assert.Equal("2025-03-26", response!["result"]!["protocolVersion"]!.GetValue<string>());
    }

    [Fact]
    public async Task Initialize_falls_back_to_the_latest_version()
    {
        var response = await CallAsync(
            CreateServer(),
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2019-01-01"}}""");

        Assert.Equal(McpServer.ProtocolVersion, response!["result"]!["protocolVersion"]!.GetValue<string>());
    }

    [Fact]
    public async Task Notifications_never_receive_a_response()
    {
        Assert.Null(await CallAsync(
            CreateServer(),
            """{"jsonrpc":"2.0","method":"notifications/initialized"}"""));

        Assert.Null(await CallAsync(
            CreateServer(),
            """{"jsonrpc":"2.0","method":"notifications/something-new"}"""));
    }

    [Fact]
    public async Task Unknown_method_with_an_id_is_method_not_found()
    {
        var response = await CallAsync(
            CreateServer(),
            """{"jsonrpc":"2.0","id":7,"method":"tools/unknown"}""");

        Assert.Equal(-32601, response!["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task Tools_list_advertises_uuid_for_abnormal_property_filter()
    {
        var response = await CallAsync(
            CreateServer(),
            """{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""");

        var tool = response!["result"]!["tools"]!.AsArray()
            .First(item => item!["name"]!.GetValue<string>() == "find_abnormal_use");

        Assert.Equal("uuid", tool!["inputSchema"]!["properties"]!["propertyId"]!["format"]!.GetValue<string>());
        Assert.NotNull(tool["outputSchema"]);
    }

    [Fact]
    public async Task Invalid_date_is_invalid_params()
    {
        var response = await CallAsync(
            CreateServer(),
            """{"jsonrpc":"2.0","id":11,"method":"tools/call","params":{"name":"get_meter_readings","arguments":{"meterId":"11111111-1111-1111-1111-111111111111","from":"2026-13-01"}}}""");

        Assert.Equal(-32602, response!["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task Unknown_tool_is_invalid_params()
    {
        var response = await CallAsync(
            CreateServer(),
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"record_reading","arguments":{}}}""");

        Assert.Equal(-32602, response!["error"]!["code"]!.GetValue<int>());
        Assert.Null(response["result"]);
    }

    [Fact]
    public async Task Write_tools_are_not_advertised_when_writes_are_disabled()
    {
        var response = await CallAsync(
            CreateServer(),
            """{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""");

        var names = response!["result"]!["tools"]!.AsArray()
            .Select(item => item!["name"]!.GetValue<string>())
            .ToList();

        Assert.DoesNotContain("preview_reading", names);
        Assert.DoesNotContain("record_reading", names);
    }

    [Fact]
    public async Task Preview_value_schema_has_a_maximum_that_matches_the_storage_column()
    {
        var response = await CallAsync(
            CreateServer(writesEnabled: true),
            """{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""");

        var preview = response!["result"]!["tools"]!.AsArray()
            .First(item => item!["name"]!.GetValue<string>() == "preview_reading");
        var maximum = preview!["inputSchema"]!["properties"]!["value"]!["maximum"]!.GetValue<decimal>();

        Assert.Equal(999_999_999_999_999.999m, maximum);
    }

    [Fact]
    public async Task Write_tools_are_advertised_when_writes_are_enabled()
    {
        var response = await CallAsync(
            CreateServer(writesEnabled: true),
            """{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""");

        var tools = response!["result"]!["tools"]!.AsArray();
        var preview = tools.First(item => item!["name"]!.GetValue<string>() == "preview_reading");
        var record = tools.First(item => item!["name"]!.GetValue<string>() == "record_reading");

        Assert.True(preview!["annotations"]!["readOnlyHint"]!.GetValue<bool>());
        Assert.False(preview["annotations"]!["destructiveHint"]!.GetValue<bool>());
        Assert.False(preview["annotations"]!["idempotentHint"]!.GetValue<bool>());
        Assert.False(record!["annotations"]!["readOnlyHint"]!.GetValue<bool>());
        Assert.True(record["annotations"]!["destructiveHint"]!.GetValue<bool>());
        Assert.True(record["annotations"]!["idempotentHint"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Preview_then_record_sends_only_the_token_to_the_api()
    {
        var handler = new WriteStubHandler();
        var server = CreateServer(handler, writesEnabled: true);

        var preview = await CallAsync(
            server,
            """{"jsonrpc":"2.0","id":20,"method":"tools/call","params":{"name":"preview_reading","arguments":{"meterId":"11111111-1111-1111-1111-111111111111","readingDate":"2026-12-01","value":5000}}}""");

        Assert.True(preview!["result"] is not null, preview?.ToJsonString());
        var previewResult = preview!["result"]!;
        Assert.True(previewResult["structuredContent"] is not null, preview.ToJsonString());
        Assert.True(
            previewResult["structuredContent"]!["valid"]?.GetValue<bool>() == true,
            preview.ToJsonString());
        var token = previewResult["structuredContent"]!["confirmationToken"]!.GetValue<string>();
        Assert.True(previewResult["structuredContent"]!["valid"]!.GetValue<bool>());

        var recordRequest = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id = 21,
            method = "tools/call",
            @params = new
            {
                name = "record_reading",
                arguments = new { confirmationToken = token },
            },
        });
        var record = await CallAsync(server, recordRequest);

        Assert.Null(record!["error"]);
        Assert.False(record["result"]!["isError"]!.GetValue<bool>());
        Assert.False(record["result"]!["structuredContent"]!["idempotentReplay"]!.GetValue<bool>());
        Assert.Contains("/api/meters/11111111-1111-1111-1111-111111111111/readings", handler.RecordPath);
        Assert.Contains(token, handler.RecordBody);
    }

    [Fact]
    public async Task Preview_and_record_send_the_service_key_to_the_api()
    {
        var handler = new WriteStubHandler();
        var server = CreateServer(handler, writesEnabled: true, apiKey: "test-write-key");

        var preview = await CallAsync(
            server,
            """{"jsonrpc":"2.0","id":24,"method":"tools/call","params":{"name":"preview_reading","arguments":{"meterId":"11111111-1111-1111-1111-111111111111","readingDate":"2026-12-01","value":5000}}}""");

        var token = preview!["result"]!["structuredContent"]!["confirmationToken"]!.GetValue<string>();
        var recordRequest = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id = 25,
            method = "tools/call",
            @params = new
            {
                name = "record_reading",
                arguments = new { confirmationToken = token },
            },
        });
        await CallAsync(server, recordRequest);

        Assert.Equal("test-write-key", handler.PreviewApiKey);
        Assert.Equal("test-write-key", handler.RecordApiKey);
    }

    [Fact]
    public async Task Record_reading_requires_a_token()
    {
        var response = await CallAsync(
            CreateServer(writesEnabled: true),
            """{"jsonrpc":"2.0","id":22,"method":"tools/call","params":{"name":"record_reading","arguments":{}}}""");

        Assert.Equal(-32602, response!["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task An_api_error_maps_to_structured_tool_error()
    {
        var handler = new WriteStubHandler { PreviewStatus = HttpStatusCode.Forbidden };
        var response = await CallAsync(
            CreateServer(handler, writesEnabled: true),
            """{"jsonrpc":"2.0","id":23,"method":"tools/call","params":{"name":"preview_reading","arguments":{"meterId":"11111111-1111-1111-1111-111111111111","readingDate":"2026-12-01","value":5000}}}""");

        Assert.True(response!["result"]!["isError"]!.GetValue<bool>());
        Assert.Equal("writes_disabled", response["result"]!["structuredContent"]!["errorCode"]!.GetValue<string>());
    }

    [Fact]
    public async Task Invalid_enum_is_invalid_params()
    {
        var response = await CallAsync(
            CreateServer(),
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"find_abnormal_use","arguments":{"utility":"Steam"}}}""");

        Assert.Equal(-32602, response!["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task Invalid_uuid_is_invalid_params()
    {
        var response = await CallAsync(
            CreateServer(),
            """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"get_property","arguments":{"propertyId":"not-a-uuid"}}}""");

        Assert.Equal(-32602, response!["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task Unknown_argument_is_invalid_params()
    {
        var response = await CallAsync(
            CreateServer(),
            """{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"list_properties","arguments":{"foo":1}}}""");

        Assert.Equal(-32602, response!["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task List_properties_pushes_filters_to_the_api()
    {
        string? capturedQuery = null;
        var handler = new StubHandler(request =>
        {
            if (request.Method == HttpMethod.Post)
            {
                return JsonResponse("{}");
            }

            capturedQuery = request.RequestUri!.Query;
            return JsonResponse("""
                [{"id":"11111111-1111-1111-1111-111111111111","name":"Elm House","addressLine1":"77 Elm Grove","postcode":"BS1 5TT","meterCount":2}]
                """);
        });

        var response = await CallAsync(
            CreateServer(handler),
            """{"jsonrpc":"2.0","id":12,"method":"tools/call","params":{"name":"list_properties","arguments":{"query":"Elm"}}}""");

        Assert.Contains("query=Elm", capturedQuery);
        Assert.Contains("limit=101", capturedQuery);
        Assert.Equal(1, response!["result"]!["structuredContent"]!["count"]!.GetValue<int>());
    }

    [Fact]
    public async Task A_direct_tool_call_posts_a_sidecar_audit_event()
    {
        string? auditBody = null;
        var handler = new StubHandler(request =>
        {
            if (request.Method == HttpMethod.Post
                && request.RequestUri!.AbsolutePath.EndsWith("/api/audit/tool-calls", StringComparison.Ordinal))
            {
                auditBody = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonResponse("{}");
            }

            return JsonResponse("[]");
        });

        var response = await CallAsync(
            CreateServer(handler),
            """{"jsonrpc":"2.0","id":30,"method":"tools/call","params":{"name":"list_properties","arguments":{}}}""");

        Assert.Null(response!["error"]);
        Assert.NotNull(auditBody);
        using var document = JsonDocument.Parse(auditBody);
        Assert.Equal("list_properties", document.RootElement.GetProperty("tool").GetString());
        Assert.Equal("ok", document.RootElement.GetProperty("status").GetString());
        Assert.Equal("stdio", document.RootElement.GetProperty("source").GetString());
        Assert.True(document.RootElement.GetProperty("durationMs").GetInt64() >= 0);
    }

    [Fact]
    public async Task Upstream_failure_is_a_tool_error_not_a_protocol_error()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("upstream detail that must not leak", Encoding.UTF8, "text/plain"),
        });

        var response = await CallAsync(
            CreateServer(handler),
            """{"jsonrpc":"2.0","id":8,"method":"tools/call","params":{"name":"list_properties","arguments":{}}}""");

        Assert.Null(response!["error"]);
        Assert.True(response["result"]!["isError"]!.GetValue<bool>());
        Assert.DoesNotContain("upstream detail", response["result"]!["content"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task Readings_are_not_truncated_when_the_exact_count_exists()
    {
        var handler = ReadingHandler(available: 5);
        var response = await CallAsync(
            CreateServer(handler),
            """{"jsonrpc":"2.0","id":9,"method":"tools/call","params":{"name":"get_meter_readings","arguments":{"meterId":"11111111-1111-1111-1111-111111111111","take":5}}}""");

        var content = response!["result"]!["structuredContent"]!;
        Assert.False(content["truncated"]!.GetValue<bool>());
        Assert.Equal(5, content["count"]!.GetValue<int>());
    }

    [Fact]
    public async Task Readings_are_truncated_when_an_extra_row_exists()
    {
        var handler = ReadingHandler(available: 10);
        var response = await CallAsync(
            CreateServer(handler),
            """{"jsonrpc":"2.0","id":10,"method":"tools/call","params":{"name":"get_meter_readings","arguments":{"meterId":"11111111-1111-1111-1111-111111111111","take":5}}}""");

        var content = response!["result"]!["structuredContent"]!;
        Assert.True(content["truncated"]!.GetValue<bool>());
        Assert.Equal(5, content["count"]!.GetValue<int>());
    }

    private static McpServer CreateServer(
        HttpMessageHandler? handler = null,
        bool writesEnabled = false,
        string? apiKey = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["METERWATCH_API_URL"] = "http://api.test",
                ["METERWATCH_WRITES_ENABLED"] = writesEnabled.ToString(),
                ["METERWATCH_API_KEY"] = apiKey,
            })
            .Build();

        var http = new HttpClient(handler ?? new StubHandler(_ => JsonResponse("[]")));
        return new McpServer(new McpTools(new MeterWatchApiClient(http, configuration), configuration));
    }

    private static async Task<JsonNode?> CallAsync(McpServer server, string json)
    {
        using var document = JsonDocument.Parse(json);
        return await server.HandleAsync(document.RootElement, CancellationToken.None);
    }

    private static StubHandler ReadingHandler(int available)
    {
        return new StubHandler(request =>
        {
            var take = 0;
            var query = request.RequestUri!.Query;
            var marker = query.IndexOf("take=", StringComparison.Ordinal);
            if (marker >= 0)
            {
                var raw = query[(marker + 5)..].Split('&')[0];
                if (!int.TryParse(raw, out take))
                {
                    take = 0;
                }
            }

            var count = Math.Min(take, available);
            var rows = Enumerable.Range(0, count)
                .Select(index => new
                {
                    id = Guid.NewGuid(),
                    readingDate = "2026-11-01",
                    value = 100 + index,
                    source = "Manual",
                    recordedAt = "2026-11-02T00:00:00Z",
                })
                .ToArray();

            return JsonResponse(JsonSerializer.Serialize(rows));
        });
    }

    private static HttpResponseMessage JsonResponse(string json)
    {
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(respond(request));
        }
    }

    private sealed class WriteStubHandler : HttpMessageHandler
    {
        private const string MeterId = "11111111-1111-1111-1111-111111111111";
        private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

        public HttpStatusCode PreviewStatus { get; set; } = HttpStatusCode.OK;

        public string RecordPath { get; private set; } = string.Empty;

        public string RecordBody { get; private set; } = string.Empty;

        public string? PreviewApiKey { get; private set; }

        public string? RecordApiKey { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);

            if (request.RequestUri!.AbsolutePath.EndsWith("/readings/preview", StringComparison.Ordinal))
            {
                PreviewApiKey = request.Headers.TryGetValues("X-Api-Key", out var previewKeys)
                    ? previewKeys.FirstOrDefault()
                    : null;

                if (PreviewStatus != HttpStatusCode.OK)
                {
                    return new HttpResponseMessage(PreviewStatus)
                    {
                        Content = new StringContent(
                            """{"error":"writes_disabled","detail":"Writes are disabled."}""",
                            Encoding.UTF8,
                            "application/json"),
                    };
                }

                return JsonResponse(JsonSerializer.Serialize(new
                {
                    valid = true,
                    errors = Array.Empty<string>(),
                    meter = new
                    {
                        id = MeterId,
                        serialNumber = "E-1003",
                        unit = "kWh",
                        propertyId = "22222222-2222-2222-2222-222222222222",
                        propertyName = "Elm House",
                    },
                    duplicate = false,
                    previousReading = 1880,
                    baselineAverage = 1880,
                    projectedChangePercent = 166.0,
                    proposalId = "proposal-1",
                    confirmationToken = Token,
                    expiresAt = "2026-12-01T12:05:00Z",
                }, WebJson));
            }

            if (request.RequestUri.AbsolutePath.EndsWith("/readings", StringComparison.Ordinal))
            {
                RecordPath = request.RequestUri.AbsolutePath;
                RecordBody = body;
                RecordApiKey = request.Headers.TryGetValues("X-Api-Key", out var recordKeys)
                    ? recordKeys.FirstOrDefault()
                    : null;
                return JsonResponse(JsonSerializer.Serialize(new
                {
                    reading = new
                    {
                        id = "33333333-3333-3333-3333-333333333333",
                        readingDate = "2026-12-01",
                        value = 5000,
                        source = "Manual",
                        recordedAt = "2026-12-01T12:00:00Z",
                    },
                    auditId = "44444444-4444-4444-4444-444444444444",
                    idempotentReplay = false,
                }, WebJson));
            }

            return JsonResponse("[]");
        }

        private static string Token
        {
            get
            {
                var payload = Convert.ToBase64String(
                        Encoding.UTF8.GetBytes($$"""{"mid":"{{MeterId}}"}"""))
                    .TrimEnd('=')
                    .Replace('+', '-')
                    .Replace('/', '_');
                return $"{payload}.signature";
            }
        }
    }
}
