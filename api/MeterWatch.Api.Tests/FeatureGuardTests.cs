using MeterWatch.Api.Configuration;
using Xunit;

namespace MeterWatch.Api.Tests;

public sealed class FeatureGuardTests
{
    [Fact]
    public void Writes_without_a_key_are_rejected_without_the_explicit_override()
    {
        var features = new FeatureOptions
        {
            WritesEnabled = true,
            RequireWriteKey = false,
        };

        Assert.Throws<InvalidOperationException>(() => FeatureGuard.Validate(features));
    }

    [Fact]
    public void Proxy_injection_is_rejected_without_the_explicit_override()
    {
        var features = new FeatureOptions
        {
            WritesEnabled = true,
            RequireWriteKey = true,
            ProxyWriteKeyEnabled = true,
        };

        Assert.Throws<InvalidOperationException>(() => FeatureGuard.Validate(features));
    }

    [Fact]
    public void Api_writes_with_a_key_and_no_proxy_injection_are_allowed_without_the_override()
    {
        var features = new FeatureOptions
        {
            WritesEnabled = true,
            RequireWriteKey = true,
            ProxyWriteKeyEnabled = false,
            ExplorerWritesEnabled = false,
        };

        FeatureGuard.Validate(features);
    }

    [Fact]
    public void The_explicit_local_override_allows_the_proxy_injected_write_path()
    {
        var features = new FeatureOptions
        {
            WritesEnabled = true,
            RequireWriteKey = false,
            ProxyWriteKeyEnabled = true,
            ExplorerWritesEnabled = true,
            AllowUnsafeLocalOverrides = true,
        };

        FeatureGuard.Validate(features);
    }

    [Fact]
    public void A_development_named_environment_without_the_override_is_still_rejected()
    {
        // The guard has no environment-name bypass. Only the explicit flag allows local writes.
        var features = new FeatureOptions
        {
            WritesEnabled = true,
            RequireWriteKey = false,
            ProxyWriteKeyEnabled = true,
            ExplorerWritesEnabled = true,
        };

        Assert.Throws<InvalidOperationException>(() => FeatureGuard.Validate(features));
    }

    [Fact]
    public void Public_read_only_is_allowed()
    {
        FeatureGuard.Validate(new FeatureOptions());
    }
}
