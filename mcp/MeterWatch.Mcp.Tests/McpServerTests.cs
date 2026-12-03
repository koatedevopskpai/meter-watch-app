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

    private static McpServer CreateServer(HttpMessageHandler? handler = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["METERWATCH_API_URL"] = "http://api.test",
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
}
