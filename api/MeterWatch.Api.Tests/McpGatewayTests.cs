using System.Net;
using System.Text;
using System.Text.Json;
using MeterWatch.Api.Mcp;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;

namespace MeterWatch.Api.Tests;

public sealed class McpGatewayTests
{
    private const string Tools = """
        {"jsonrpc":"2.0","id":1,"result":{"tools":[
          {"name":"list_properties","description":"List","inputSchema":{"type":"object"},"outputSchema":{"type":"object"},"annotations":{"readOnlyHint":true}},
          {"name":"find_abnormal_use","description":"Find","inputSchema":{"type":"object"},"annotations":{"readOnlyHint":true}},
          {"name":"read_only_but_not_allowlisted","description":"Not allowed","inputSchema":{"type":"object"},"annotations":{"readOnlyHint":true}},
          {"name":"preview_reading","description":"Preview","inputSchema":{"type":"object"},"annotations":{"readOnlyHint":true,"destructiveHint":false}},
          {"name":"record_reading","description":"Write","inputSchema":{"type":"object"},"annotations":{"readOnlyHint":false,"destructiveHint":true,"idempotentHint":true}}
        ]}}
        """;

    [Fact]
    public async Task Lists_only_tools_marked_read_only()
    {
        var handler = new StubHandler(Tools);
        var gateway = CreateGateway(handler);

        var tools = await gateway.ListToolsAsync(CancellationToken.None);

        Assert.Equal(2, tools.Count);
        Assert.All(tools, tool => Assert.True(tool.ReadOnly));
        Assert.DoesNotContain(tools, tool => tool.Name == "record_reading");
        Assert.DoesNotContain(tools, tool => tool.Name == "preview_reading");
        Assert.DoesNotContain(tools, tool => tool.Name == "read_only_but_not_allowlisted");
        Assert.Equal("object", tools[0].OutputSchema.GetProperty("type").GetString());
    }

    [Fact]
    public async Task Lists_the_guarded_write_tools_only_when_writes_are_enabled()
    {
        var handler = new StubHandler(Tools);
        var gateway = CreateGateway(handler, writesEnabled: true, explorerWritesEnabled: true);

        var tools = await gateway.ListToolsAsync(CancellationToken.None);

        Assert.Contains(tools, tool => tool.Name == "preview_reading" && tool.ReadOnly && !tool.Destructive);
        Assert.Contains(tools, tool => tool.Name == "record_reading" && !tool.ReadOnly && tool.Destructive && tool.Idempotent);
    }

    [Fact]
    public async Task Does_not_list_write_tools_when_the_explorer_gate_is_off()
    {
        var handler = new StubHandler(Tools);
        var gateway = CreateGateway(handler, writesEnabled: true, explorerWritesEnabled: false);

        var tools = await gateway.ListToolsAsync(CancellationToken.None);

        Assert.DoesNotContain(tools, tool => tool.Name == "preview_reading");
        Assert.DoesNotContain(tools, tool => tool.Name == "record_reading");
    }

    [Fact]
    public async Task Initializes_once_and_caches_the_catalogue()
    {
        var handler = new StubHandler(Tools);
        var gateway = CreateGateway(handler);

        await gateway.ListToolsAsync(CancellationToken.None);
        await gateway.ListToolsAsync(CancellationToken.None);

        Assert.Equal(1, handler.InitializeCount);
        Assert.Equal(1, handler.NotificationCount);
        Assert.Equal(1, handler.ToolsListCount);
        Assert.Equal("2025-06-18", gateway.ServerProtocolVersion);
    }

    [Fact]
    public async Task Rejects_a_tool_outside_the_read_only_catalogue()
    {
        var handler = new StubHandler(Tools);
        var gateway = CreateGateway(handler);

        await Assert.ThrowsAsync<McpToolNotAllowedException>(() =>
            gateway.CallToolAsync("record_reading", default, CancellationToken.None));

        Assert.Equal(0, handler.ToolsCallCount);
    }

    [Fact]
    public async Task Preserves_a_protocol_error_code()
    {
        var handler = new StubHandler(
            Tools,
            """{"jsonrpc":"2.0","id":2,"error":{"code":-32602,"message":"Argument 'utility' is invalid."}}""");
        var gateway = CreateGateway(handler);

        var exception = await Assert.ThrowsAsync<McpProtocolException>(() =>
            gateway.CallToolAsync("find_abnormal_use", default, CancellationToken.None));

        Assert.Equal(-32602, exception.Code);
    }

    [Fact]
    public async Task Returns_a_transcript_without_the_server_url()
    {
        var handler = new StubHandler(
            Tools,
            """{"jsonrpc":"2.0","id":2,"result":{"content":[{"type":"text","text":"ok"}],"isError":false}}""");
        var gateway = CreateGateway(handler);
        var arguments = JsonDocument.Parse("""{"query":"Elm"}""").RootElement;

        var result = await gateway.CallToolAsync("list_properties", arguments, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal("list_properties", result.Tool);
        Assert.Equal("tools/call", result.TranscriptRequest["method"]?.GetValue<string>());
        Assert.DoesNotContain("mcp.test", result.TranscriptRequest.ToJsonString());
        Assert.DoesNotContain("mcp.test", result.TranscriptResponse.GetRawText());
    }

    private static McpGateway CreateGateway(
        StubHandler handler,
        bool writesEnabled = false,
        bool explorerWritesEnabled = false)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mcp:Enabled"] = "true",
                ["Mcp:ServerUrl"] = "http://mcp.test/mcp",
                ["Features:WritesEnabled"] = writesEnabled.ToString(),
                ["Features:ExplorerWritesEnabled"] = explorerWritesEnabled.ToString(),
            })
            .Build();

        return new McpGateway(
            new HttpClient(handler),
            configuration,
            new MemoryCache(new MemoryCacheOptions()));
    }

    private sealed class StubHandler(string toolsResponse, string? callResponse = null) : HttpMessageHandler
    {
        public int InitializeCount { get; private set; }
        public int NotificationCount { get; private set; }
        public int ToolsListCount { get; private set; }
        public int ToolsCallCount { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            using var document = JsonDocument.Parse(body);
            var method = document.RootElement.GetProperty("method").GetString();

            switch (method)
            {
                case "initialize":
                    InitializeCount++;
                    return Json("""
                        {"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2025-06-18","capabilities":{"tools":{}},"serverInfo":{"name":"meter-watch","version":"0.1.0"}}}
                        """);

                case "notifications/initialized":
                    NotificationCount++;
                    return new HttpResponseMessage(HttpStatusCode.Accepted);

                case "tools/list":
                    ToolsListCount++;
                    return Json(toolsResponse);

                case "tools/call":
                    ToolsCallCount++;
                    return Json(callResponse ?? """{"jsonrpc":"2.0","id":2,"result":{"content":[{"type":"text","text":"ok"}],"isError":false}}""");

                default:
                    return new HttpResponseMessage(HttpStatusCode.BadRequest);
            }
        }

        private static HttpResponseMessage Json(string json)
        {
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        }
    }
}
