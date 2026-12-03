using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MeterWatch.Api.Configuration;
using MeterWatch.Api.Domain;
using Microsoft.Extensions.Options;

namespace MeterWatch.Api.Security;

public enum ConfirmationTokenError
{
    Invalid,
    Expired,
    WrongMeter,
}

public sealed record ReadingProposal(
    string ProposalId,
    Guid MeterId,
    DateOnly ReadingDate,
    decimal Value,
    ReadingSource Source,
    DateTimeOffset IssuedAt,
    DateTimeOffset ExpiresAt);

/// <summary>
/// Short-lived HMAC token binding a preview to an exact meter, date, value and source. The token is
/// the approval artifact: record_reading accepts only the token, so the model cannot change a value
/// between preview and write.
/// </summary>
public sealed class ConfirmationTokenService(IOptions<FeatureOptions> options, TimeProvider clock)
{
    private const int Version = 1;

    private readonly FeatureOptions _options = options.Value;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.ConfirmationSigningKey);

    public ReadingProposal Create(Guid meterId, DateOnly readingDate, decimal value, ReadingSource source)
    {
        if (!IsConfigured)
        {
            throw new InvalidOperationException("Confirmation signing is not configured.");
        }

        var issuedAt = clock.GetUtcNow();
        var expiresAt = issuedAt.AddMinutes(Math.Clamp(_options.ConfirmationTokenMinutes, 1, 30));
        var proposal = new ReadingProposal(
            Guid.NewGuid().ToString("N"),
            meterId,
            readingDate,
            value,
            source,
            issuedAt,
            expiresAt);

        return proposal;
    }

    public string Sign(ReadingProposal proposal)
    {
        var payload = new JsonObject
        {
            ["v"] = Version,
            ["jti"] = proposal.ProposalId,
            ["mid"] = proposal.MeterId.ToString("D"),
            ["date"] = proposal.ReadingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["value"] = proposal.Value.ToString("0.############################", CultureInfo.InvariantCulture),
            ["source"] = (int)proposal.Source,
            ["iat"] = proposal.IssuedAt.ToUnixTimeSeconds(),
            ["exp"] = proposal.ExpiresAt.ToUnixTimeSeconds(),
        };

        var payloadBytes = Encoding.UTF8.GetBytes(payload.ToJsonString());
        var signature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(_options.ConfirmationSigningKey), payloadBytes);

        return $"{Base64UrlEncode(payloadBytes)}.{Base64UrlEncode(signature)}";
    }

    public bool TryRead(
        string token,
        Guid expectedMeterId,
        out ReadingProposal? proposal,
        out ConfirmationTokenError error)
    {
        proposal = null;
        error = ConfirmationTokenError.Invalid;

        if (string.IsNullOrWhiteSpace(token) || !IsConfigured)
        {
            return false;
        }

        var parts = token.Split('.');
        if (parts.Length != 2)
        {
            return false;
        }

        byte[] payloadBytes;
        byte[] signatureBytes;
        try
        {
            payloadBytes = Base64UrlDecode(parts[0]);
            signatureBytes = Base64UrlDecode(parts[1]);
        }
        catch (FormatException)
        {
            return false;
        }

        var expectedSignature = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(_options.ConfirmationSigningKey),
            payloadBytes);

        if (signatureBytes.Length != expectedSignature.Length
            || !CryptographicOperations.FixedTimeEquals(signatureBytes, expectedSignature))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(payloadBytes);
            var root = document.RootElement;

            if (!root.TryGetProperty("v", out var version)
                || version.ValueKind != JsonValueKind.Number
                || version.GetInt32() != Version
                || !root.TryGetProperty("jti", out var jti)
                || jti.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("mid", out var meterId)
                || !Guid.TryParse(meterId.GetString(), out var parsedMeterId)
                || !root.TryGetProperty("date", out var date)
                || !DateOnly.TryParseExact(
                    date.GetString(),
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var parsedDate)
                || !root.TryGetProperty("value", out var value)
                || !decimal.TryParse(
                    value.GetString(),
                    NumberStyles.Number,
                    CultureInfo.InvariantCulture,
                    out var parsedValue)
                || parsedValue <= 0
                || !root.TryGetProperty("source", out var source)
                || !Enum.IsDefined(typeof(ReadingSource), source.GetInt32())
                || !root.TryGetProperty("iat", out var issuedAt)
                || !root.TryGetProperty("exp", out var expiresAt))
            {
                return false;
            }

            var expires = DateTimeOffset.FromUnixTimeSeconds(expiresAt.GetInt64());
            if (expires <= clock.GetUtcNow())
            {
                error = ConfirmationTokenError.Expired;
                return false;
            }

            if (parsedMeterId != expectedMeterId)
            {
                error = ConfirmationTokenError.WrongMeter;
                return false;
            }

            proposal = new ReadingProposal(
                jti.GetString()!,
                parsedMeterId,
                parsedDate,
                parsedValue,
                (ReadingSource)source.GetInt32(),
                DateTimeOffset.FromUnixTimeSeconds(issuedAt.GetInt64()),
                expires);

            return true;
        }
        catch (Exception exception) when (exception is JsonException
            or InvalidOperationException
            or FormatException
            or ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    private static string Base64UrlEncode(byte[] value)
    {
        return Convert.ToBase64String(value)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static byte[] Base64UrlDecode(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        padded = padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '=');
        return Convert.FromBase64String(padded);
    }
}
