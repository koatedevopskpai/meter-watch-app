using MeterWatch.Api.Domain;

namespace MeterWatch.Api.Contracts;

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
    UtilityType UtilityType,
    string Unit,
    DateOnly InstalledOn,
    decimal? LatestReading,
    DateOnly? LatestReadingDate,
    decimal? PreviousReading,
    DateOnly? PreviousReadingDate);

public sealed record ReadingDto(
    Guid Id,
    DateOnly ReadingDate,
    decimal Value,
    ReadingSource Source,
    DateTimeOffset RecordedAt);

public sealed record PreviewReadingRequest(
    DateOnly ReadingDate,
    decimal Value,
    ReadingSource? Source);

public sealed record RecordReadingRequest(string ConfirmationToken);

public sealed record MeterPreviewDto(
    Guid Id,
    string SerialNumber,
    string Unit,
    Guid PropertyId,
    string PropertyName);

public sealed record ReadingPreviewDto(
    bool Valid,
    IReadOnlyList<string> Errors,
    MeterPreviewDto? Meter,
    DateOnly ReadingDate,
    decimal Value,
    bool Duplicate,
    decimal? PreviousReading,
    decimal? BaselineAverage,
    decimal? ProjectedChangePercent,
    string? ProposalId,
    string? ConfirmationToken,
    DateTimeOffset? ExpiresAt);

public sealed record RecordedReadingDto(
    ReadingDto Reading,
    Guid AuditId,
    bool IdempotentReplay);

public sealed record AnomalyDto(
    Guid MeterId,
    string SerialNumber,
    Guid PropertyId,
    string PropertyName,
    UtilityType UtilityType,
    string Unit,
    DateOnly ReadingDate,
    decimal LatestValue,
    decimal BaselineAverage,
    decimal ChangePercent,
    int BaselineSampleCount);

public sealed record AppConfigDto(
    bool WritesEnabled,
    string Environment,
    decimal AnomalyThresholdPercent);

public sealed record ToolCallAuditRequest(
    string Tool,
    string? ArgumentsJson,
    string? Status,
    long DurationMs,
    string? Source,
    string? ErrorCode);
