namespace MeterWatch.Mcp;

public sealed record PropertySummary(
    Guid Id,
    string Name,
    string AddressLine1,
    string? Postcode,
    int MeterCount);

public sealed record PropertyDetail(
    Guid Id,
    string Name,
    string AddressLine1,
    string? Postcode,
    string TimeZoneId,
    IReadOnlyList<MeterSummary> Meters);

public sealed record MeterSummary(
    Guid Id,
    string SerialNumber,
    string UtilityType,
    string Unit,
    DateOnly InstalledOn,
    decimal? LatestReading,
    DateOnly? LatestReadingDate,
    decimal? PreviousReading,
    DateOnly? PreviousReadingDate);

public sealed record Reading(
    Guid Id,
    DateOnly ReadingDate,
    decimal Value,
    string Source,
    DateTimeOffset RecordedAt);

public sealed record Anomaly(
    Guid MeterId,
    string SerialNumber,
    Guid PropertyId,
    string PropertyName,
    string UtilityType,
    string Unit,
    DateOnly ReadingDate,
    decimal LatestValue,
    decimal BaselineAverage,
    decimal ChangePercent,
    int BaselineSampleCount);

public sealed record MeterPreview(
    Guid Id,
    string SerialNumber,
    string Unit,
    Guid PropertyId,
    string PropertyName);

public sealed record ReadingPreview(
    bool Valid,
    IReadOnlyList<string> Errors,
    MeterPreview? Meter,
    bool Duplicate,
    decimal? PreviousReading,
    decimal? BaselineAverage,
    decimal? ProjectedChangePercent,
    string? ProposalId,
    string? ConfirmationToken,
    DateTimeOffset? ExpiresAt);

public sealed record ReadingRecord(
    Reading Reading,
    Guid AuditId,
    bool IdempotentReplay);
