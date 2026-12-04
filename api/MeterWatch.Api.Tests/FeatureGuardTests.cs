using MeterWatch.Api.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace MeterWatch.Api.Tests;

public sealed class FeatureGuardTests
{
    [Fact]
    public void Production_writes_without_a_key_are_rejected()
    {
        var features = new FeatureOptions
        {
            WritesEnabled = true,
            RequireWriteKey = false,
        };

        Assert.Throws<InvalidOperationException>(() => FeatureGuard.Validate(features, Env("Production")));
    }

    [Fact]
    public void Production_proxy_injected_write_keys_are_rejected()
    {
        var features = new FeatureOptions
        {
            WritesEnabled = true,
            RequireWriteKey = true,
            ProxyWriteKeyEnabled = true,
        };

        Assert.Throws<InvalidOperationException>(() => FeatureGuard.Validate(features, Env("Production")));
    }

    [Fact]
    public void Production_api_writes_with_a_key_but_no_proxy_injection_are_allowed()
    {
        var features = new FeatureOptions
        {
            WritesEnabled = true,
            RequireWriteKey = true,
            ProxyWriteKeyEnabled = false,
            ExplorerWritesEnabled = false,
        };

        FeatureGuard.Validate(features, Env("Production"));
    }

    [Fact]
    public void Development_allows_the_proxy_injected_write_path()
    {
        var features = new FeatureOptions
        {
            WritesEnabled = true,
            RequireWriteKey = false,
            ProxyWriteKeyEnabled = true,
            ExplorerWritesEnabled = true,
        };

        FeatureGuard.Validate(features, Env("Development"));
    }

    [Fact]
    public void Public_read_only_is_allowed()
    {
        FeatureGuard.Validate(new FeatureOptions(), Env("Production"));
    }

    private static IHostEnvironment Env(string name) => new StubEnvironment(name);

    private sealed class StubEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "MeterWatch.Api.Tests";

        public string ContentRootPath { get; set; } = ".";

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
