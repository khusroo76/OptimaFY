namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>Where a client's onboarding record stands, as every onboarding route answers it.</summary>
public sealed record ClientOnboardingResponse(
    Guid ClientId,
    string ClientCode,
    string OnboardingStatus,
    int ConfigurationVersion,
    int PublishedVersion,
    DateTimeOffset? SubmittedAt,
    DateTimeOffset? ApprovedAt,
    DateTimeOffset? RejectedAt,
    string? RejectionReason,
    DateTimeOffset? PublishedAt,
    bool HasUnpublishedChanges);

/// <summary>One decision on the record. <c>Reason</c> is present on a rejection and on nothing else.</summary>
public sealed record ClientApprovalResponse(
    Guid Id,
    string Action,
    int ConfigurationVersion,
    string? Reason,
    string ActorName,
    DateTimeOffset OccurredAt);

/// <summary>The release: the version that went live and the fingerprint of the bytes that were approved.</summary>
public sealed record ClientPublicationResponse(
    Guid ClientId,
    string ClientCode,
    int PublicationNumber,
    int ConfigurationVersion,
    string Fingerprint,
    string PublishedBy,
    DateTimeOffset PublishedAt,
    string SnapshotJson);

/// <summary>A rejection carries a reason and no free-text comment (decision 9).</summary>
public sealed record RejectClientRequest(string? Reason);

/// <summary>One active check on the review screen.</summary>
public sealed record ReviewCheckItem(
    string CheckCode,
    string CheckNameEn,
    string Family,
    int Version,
    string Origin);

/// <summary>One price of an offered package, in one currency.</summary>
public sealed record ReviewPriceItem(string CurrencyCode, decimal Amount, bool IsPriceInclusiveWithTax, int DecimalPlaces);

/// <summary>One offered package on the review screen, with its per-currency prices.</summary>
public sealed record ReviewPackageItem(
    Guid PackageId,
    string PackageCode,
    string PackageNameEn,
    int Version,
    string Origin,
    IReadOnlyList<ReviewPriceItem> Prices);

/// <summary>One personal-data field pinned to a case.</summary>
public sealed record ReviewPersonalDataItem(
    string FieldCode,
    string LabelEn,
    string FieldType,
    int Version,
    bool IsRequired);

/// <summary>
/// Everything a reviewer needs in one answer: the record, what it would publish, and - when something is
/// missing - exactly which rule blocks it, so the author is never told "no" without being told why.
/// </summary>
public sealed record ClientReviewDetailsResponse(
    ClientOnboardingResponse Onboarding,
    string? CountryCode,
    string? CountryName,
    string? CaseflowDefinitionId,
    int? CaseflowVersion,
    IReadOnlyList<ReviewCheckItem> Checks,
    IReadOnlyList<ReviewPackageItem> Packages,
    IReadOnlyList<ReviewPersonalDataItem> PersonalDataFields,
    IReadOnlyList<string> BlockingIssues,
    IReadOnlyList<ClientApprovalResponse> History);

/// <summary>The rule codes <see cref="ClientReviewDetailsResponse.BlockingIssues"/> reports. API contract.</summary>
public static class ClientPublishBlockers
{
    public const string Inactive = "client-inactive";
    public const string Country = "country";
    public const string Caseflow = "caseflow";
    public const string Checks = "checks";
    public const string Packages = "packages";
    public const string PackagePrice = "package-price";
    public const string PersonalData = "personal-data";
}
