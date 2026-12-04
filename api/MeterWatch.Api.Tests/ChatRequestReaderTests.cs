using System.Text.Json;
using MeterWatch.Api.Mcp;
using Xunit;

namespace MeterWatch.Api.Tests;

public sealed class ChatRequestReaderTests
{
    [Fact]
    public void Keeps_the_newest_eight_messages()
    {
        var messages = Enumerable.Range(0, 10)
            .Select(index => new { role = "user", content = $"message-{index}" })
            .ToArray();
        var body = JsonSerializer.SerializeToElement(new { messages });

        var result = ChatRequestReader.ReadMessages(body);

        Assert.Equal(8, result.Count);
        Assert.Equal("message-2", result[0].Content);
        Assert.Equal("message-9", result[^1].Content);
    }

    [Fact]
    public void Non_string_content_and_roles_are_handled_safely()
    {
        var body = JsonSerializer.SerializeToElement(new
        {
            messages = new object[]
            {
                new { role = "user", content = 42 },
                new { role = 1, content = "ok" },
            },
        });

        var result = ChatRequestReader.ReadMessages(body);

        var message = Assert.Single(result);
        Assert.Equal("ok", message.Content);
        Assert.Equal("user", message.Role);
    }

    [Fact]
    public void An_invalid_shape_returns_empty()
    {
        Assert.Empty(ChatRequestReader.ReadMessages(default));
        Assert.Empty(ChatRequestReader.ReadMessages(JsonSerializer.SerializeToElement(new { })));
    }
}
