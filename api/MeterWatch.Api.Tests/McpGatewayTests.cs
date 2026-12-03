using System.Net;
using System.Text;
using MeterWatch.Api.Mcp;
using Microsoft.Extensions.Configuration;

namespace MeterWatch.Api.Tests;

public sealed class McpGatewayTests
{
    private static IConfiguration Configuration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mcp:Enabled"] = "true",
                ["Mcp:ServerUrl"] = "http://mcp.test/mcp",
            })
            .Build();

    [Fact]
    public async Task Lists_only_allowlisted_tools()
    {
        const string response = """
            {"jsonrpc":"2.0","id":1,"result":{"tools":[
              {"name":"list_properties","description":"List","inputSchema":{"type":"object"},"annotations":{"readOnlyHint":true}},
              {"name":"record_reading","description":"Write","inputSchema":{"type":"object"},"annotations":{"readOnlyHint":false}}
            ]}}
            """;

        var gateway = CreateGateway(response);

        var tools = await gateway.ListToolsAsync(CancellationToken.None);

        var tool = Assert.Single(tools);
        Assert.Equal("list_properties", tool.Name);
        Assert.True(tool.ReadOnly);
    }

    [Fact]
    public async Task Rejects_a_tool_outside_the_allowlist()
    {
        var gateway = CreateGateway("""{"jsonrpc":"2.0","id":1,"result":{}}""");

        await Assert.ThrowsAsync<McpToolNotAllowedException>(() =>
            gateway.CallToolAsync("record_reading", default, CancellationToken.None));
    }

    [Fact]
    public async Task Preserves_a_protocol_error_code()
    {
        var gateway = CreateGateway("""
            {"jsonrpc":"2.0","id":1,"error":{"code":-32602,"message":"Argument 'utility' is invalid."}}
            """);

        var exception = await Assert.ThrowsAsync<McpProtocolException>(() =>
            gateway.CallToolAsync("find_abnormal_use", default, CancellationToken.None));

        Assert.Equal(-32602, exception.Code);
    }

    [Fact]
    public async Task Returns_a_transcript_without_the_server_url()
    {
        const string response = """
            {"jsonrpc":"2.0","id":2,"result":{"content":[{"type":"text","text":"ok"}],"isError":false}}
            """;

        var gateway = CreateGateway(response);
        var arguments = System.Text.Json.JsonDocument.Parse("""{"query":"Elm"}""").RootElement;

        var result = await gateway.CallToolAsync("list_properties", arguments, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal("list_properties", result.Tool);
        Assert.Equal("tools/call", result.TranscriptRequest["method"]?.GetValue<string>());
        Assert.DoesNotContain("mcp.test", result.TranscriptRequest.ToJsonString());
        Assert.DoesNotContain("mcp.test", result.TranscriptResponse.GetRawText());
    }

    private static McpGateway CreateGateway(string response)
    {
        var handler = new StubHandler(response);
        return new McpGateway(new HttpClient(handler), Configuration());
    }

    private sealed class StubHandler(string response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(response, Encoding.UTF8, "application/json"),
            });
        }
    }
}
