using System.Net;
using MeterWatch.Api.Mcp;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace MeterWatch.Api.Tests;

public sealed class McpRateLimitKeyTests
{
    [Fact]
    public void Rate_limit_key_ignores_a_forged_forwarded_for_header()
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.5");
        context.Request.Headers["X-Forwarded-For"] = "198.51.100.9";

        Assert.Equal("203.0.113.5", McpRateLimitKey.From(context));
    }

    [Fact]
    public void Rate_limit_key_has_a_stable_unknown_fallback()
    {
        var context = new DefaultHttpContext();

        Assert.Equal("unknown", McpRateLimitKey.From(context));
    }
}
