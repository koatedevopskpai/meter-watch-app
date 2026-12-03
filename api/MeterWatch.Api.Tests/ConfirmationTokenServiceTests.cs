using MeterWatch.Api.Configuration;
using MeterWatch.Api.Domain;
using MeterWatch.Api.Security;
using Microsoft.Extensions.Options;
using Xunit;

namespace MeterWatch.Api.Tests;

public sealed class ConfirmationTokenServiceTests
{
    private static readonly Guid MeterId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Fact]
    public void A_signed_token_round_trips_the_exact_values()
    {
        var service = CreateService(out _);
        var proposal = service.Create(MeterId, new DateOnly(2026, 12, 1), 123.456m, ReadingSource.Manual);
        var token = service.Sign(proposal);

        Assert.True(service.TryRead(token, MeterId, out var read, out var error));
        Assert.Equal(ConfirmationTokenError.Invalid, error);
        Assert.NotNull(read);
        Assert.Equal(proposal.ProposalId, read.ProposalId);
        Assert.Equal(123.456m, read.Value);
        Assert.Equal(new DateOnly(2026, 12, 1), read.ReadingDate);
        Assert.Equal(ReadingSource.Manual, read.Source);
    }

    [Fact]
    public void A_token_for_another_meter_is_rejected()
    {
        var service = CreateService(out _);
        var token = service.Sign(service.Create(MeterId, new DateOnly(2026, 12, 1), 1m, ReadingSource.Manual));

        Assert.False(service.TryRead(token, Guid.NewGuid(), out _, out var error));
        Assert.Equal(ConfirmationTokenError.WrongMeter, error);
    }

    [Fact]
    public void A_tampered_token_is_rejected()
    {
        var service = CreateService(out _);
        var token = service.Sign(service.Create(MeterId, new DateOnly(2026, 12, 1), 1m, ReadingSource.Manual));
        var tampered = (token[0] == 'A' ? 'B' : 'A') + token[1..];

        Assert.False(service.TryRead(tampered, MeterId, out _, out var error));
        Assert.Equal(ConfirmationTokenError.Invalid, error);
    }

    [Fact]
    public void An_expired_token_is_rejected()
    {
        var service = CreateService(out var clock);
        var token = service.Sign(service.Create(MeterId, new DateOnly(2026, 12, 1), 1m, ReadingSource.Manual));

        clock.UtcNow = clock.UtcNow.AddMinutes(10);

        Assert.False(service.TryRead(token, MeterId, out _, out var error));
        Assert.Equal(ConfirmationTokenError.Expired, error);
    }

    private static ConfirmationTokenService CreateService(out TestTimeProvider clock)
    {
        clock = new TestTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var options = Options.Create(new FeatureOptions
        {
            ConfirmationSigningKey = "test-confirmation-signing-key-32-characters",
            ConfirmationTokenMinutes = 5,
        });

        return new ConfirmationTokenService(options, clock);
    }
}
