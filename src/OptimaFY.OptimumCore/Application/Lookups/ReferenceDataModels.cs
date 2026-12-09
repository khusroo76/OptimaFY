namespace OptimaFY.OptimumCore.Application.Lookups;

/// <summary>One reference-data set, as the admin screen lists the module, with what it holds.</summary>
public sealed record ReferenceDataSetResponse(
    string Code,
    string NameEn,
    string? NameAr,
    string Description,
    bool IsTyped,
    bool IsSystem,
    bool AllowsDelete,
    int TotalItems,
    int ActiveItems);

/// <summary>
/// One row of a set in the single shape both halves answer in, so the screen renders a country and a document
/// type with the same table. <c>CanDelete</c> is the service answering "may this row go?" up front.
/// </summary>
public sealed record ReferenceDataItemResponse(
    string SetCode,
    string Code,
    string LabelEn,
    string? LabelAr,
    string? Description,
    int DisplayOrder,
    string? AttributesJson,
    bool IsActive,
    bool IsSystem,
    bool CanDelete,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt);

public sealed record CreateReferenceDataItemRequest(
    string? Code,
    string? LabelEn,
    string? LabelAr = null,
    string? Description = null,
    int? DisplayOrder = null,
    string? AttributesJson = null);

public sealed record UpdateReferenceDataItemRequest(
    string? LabelEn,
    string? LabelAr = null,
    string? Description = null,
    int? DisplayOrder = null,
    string? AttributesJson = null);

/// <summary>Who holds a value, so a refused delete can say why - and so an audit can be answered.</summary>
public sealed record ReferenceDataUsageResponse(
    string SetCode,
    string ItemCode,
    string UsedByType,
    Guid UsedById,
    string UsedByLabel,
    string SnapshotJson,
    DateTimeOffset RecordedAt,
    string RecordedBy);

/// <summary>The answer to a delete that went through; a refused one comes back as <c>lookup_in_use</c>.</summary>
public sealed record ReferenceDataDeleteResponse(string SetCode, string Code, bool Deleted);

/// <summary>One recorded exchange rate, as the rates screen reads it.</summary>
public sealed record CurrencyRateResponse(
    string CurrencyCode,
    string BaseCurrencyCode,
    decimal Rate,
    DateTimeOffset EffectiveFrom,
    DateTimeOffset RecordedAt,
    string RecordedBy);

/// <summary>
/// A rate to record. <c>EffectiveFrom</c> is when the market said so, not when it was typed: a rate entered
/// late still applies to the day it describes.
/// </summary>
public sealed record RecordCurrencyRateRequest(
    string? BaseCurrencyCode,
    decimal? Rate,
    DateTimeOffset? EffectiveFrom = null);
