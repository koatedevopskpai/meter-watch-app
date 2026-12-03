using System.Net;
using System.Text;
using System.Text.Json;
using MeterWatch.Api.Mcp;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;

namespace MeterWatch.Api.Tests;

public sealed class LlmChatServiceTests
{
    [Fact]
    public async Task Chat_executes_a_read_tool_and_returns_the_answer()
    {
        var handler = new StubHandler();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mcp:Enabled"] = "true",
                ["Mcp:ServerUrl"] = "http://mcp.test/mcp",
                ["LlmChat:Enabled"] = "true",
                ["LlmChat:ApiKey"] = "test-key",
                ["LlmChat:BaseUrl"] = "http://llm.test/v1",
                ["LlmChat:Model"] = "gpt-4o-mini",
                ["LlmChat:MaxToolCalls"] = "3",
            })
            .Build();

        var gateway = new McpGateway(new HttpClient(handler), configuration, new MemoryCache(new MemoryCacheOptions()));
        var chat = new LlmChatService(new HttpClient(handler), configuration, gateway);

        var result = await chat.ChatAsync(
            [new LlmChatMessage("user", "Which meters are abnormal?")],
            CancellationToken.None);

        Assert.Contains("E-1001", result.Message);
        var toolCall = Assert.Single(result.ToolCalls);
        Assert.Equal("find_abnormal_use", toolCall.Name);
        Assert.False(toolCall.IsError);
        Assert.Equal("gpt-4o-mini", result.Usage.Model);
    }

    [Fact]
    public void Chat_is_disabled_without_a_key()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["LlmChat:Enabled"] = "true",
            })
            .Build();

        Assert.False(LlmChatService.IsEnabled(configuration));
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private int _chatCalls;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);

            if (request.RequestUri!.AbsolutePath.EndsWith("/mcp", StringComparison.Ordinal))
            {
                using var document = JsonDocument.Parse(body);
                var method = document.RootElement.GetProperty("method").GetString();
                if (method == "initialize")
                {
                    return Json("""{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2025-06-18","capabilities":{"tools":{}},"serverInfo":{"name":"meter-watch","version":"0.1.0"}}}""");
                }

                if (method == "notifications/initialized")
                {
                    return new HttpResponseMessage(HttpStatusCode.Accepted);
                }

                var response = method == "tools/list"
                    ? """{"jsonrpc":"2.0","id":1,"result":{"tools":[{"name":"find_abnormal_use","description":"Find","inputSchema":{"type":"object"},"annotations":{"readOnlyHint":true}}]}}"""
                    : """{"jsonrpc":"2.0","id":2,"result":{"content":[{"type":"text","text":"{\"items\":[{\"serialNumber\":\"E-1001\"}]}"}],"isError":false}}""";

                return Json(response);
            }

            _chatCalls++;
            var chatResponse = _chatCalls == 1
                ? """{"choices":[{"message":{"role":"assistant","content":null,"tool_calls":[{"id":"call_1","type":"function","function":{"name":"find_abnormal_use","arguments":"{}"}}]}}],"usage":{"prompt_tokens":10,"completion_tokens":5}}"""
                : """{"choices":[{"message":{"role":"assistant","content":"Meter E-1001 is abnormal."}}],"usage":{"prompt_tokens":20,"completion_tokens":8}}""";

            return Json(chatResponse);
        }

        private static HttpResponseMessage Json(string body)
        {
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
        }
    }
}
