using MeterWatch.Api.Mcp;
using Xunit;

namespace MeterWatch.Api.Tests;

public sealed class TextTruncationTests
{
    [Fact]
    public void Truncation_does_not_split_a_surrogate_pair()
    {
        var text = "a" + char.ConvertFromUtf32(0x1F600) + "b";

        var result = TextTruncation.Truncate(text, 2);

        Assert.Equal("a", result);
        Assert.False(char.IsHighSurrogate(result[^1]));
    }

    [Fact]
    public void A_complete_pair_is_kept()
    {
        var text = "a" + char.ConvertFromUtf32(0x1F600) + "b";

        var result = TextTruncation.Truncate(text, 3);

        Assert.Equal("a" + char.ConvertFromUtf32(0x1F600), result);
    }
}
