using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Corporates;

/// <summary>The corporate profile as the portal and the IMS screens read it.</summary>
public sealed record CorporateProfileResponse(
    Guid Id,
    string CorporateCode,
    string CorporateName,
    string? CorporateRegistrationId,
    string? CorporateType,
    string? Sponsor,
    string? LogoUrl,
    string ContactName,
    string Email,
    string? PhoneNumber,
    string? ContactType,
    string? Address,
    string? PaymentMethod,
    string ReviewStatus,
    string? Remarks,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt,
    DateTimeOffset? ReviewedAt)
{
    public static CorporateProfileResponse From(Corporate corporate) => new(
        corporate.Id,
        corporate.CorporateCode,
        corporate.CorporateName,
        corporate.CorporateRegistrationId,
        corporate.CorporateType,
        corporate.Sponsor,
        corporate.LogoUrl,
        corporate.ContactName,
        corporate.Email,
        corporate.PhoneNumber,
        corporate.ContactType,
        corporate.Address,
        corporate.PaymentMethod is { } method ? CorporatePaymentMethods.ToCode(method) : null,
        CorporateReviewStatuses.ToCode(corporate.ReviewStatus),
        corporate.Remarks,
        corporate.CreatedAt,
        corporate.UpdatedAt,
        corporate.ReviewedAt);
}

/// <summary>One ledger row as the wallet screens show it: the amount is positive, the direction is the entry type.</summary>
public sealed record CorporateWalletEntryResponse(
    Guid Id,
    string EntryType,
    decimal Amount,
    decimal SignedAmount,
    string Currency,
    string? Reference,
    string? Note,
    DateTimeOffset OccurredAt,
    Guid? RecordedBy)
{
    public static CorporateWalletEntryResponse From(CorporateWalletEntry entry) => new(
        entry.Id,
        entry.EntryType.ToString(),
        Math.Abs(entry.SignedAmount),
        entry.SignedAmount,
        entry.Currency,
        entry.Reference,
        entry.Note,
        entry.OccurredAt,
        entry.RecordedBy);
}

/// <summary>
/// The wallet header: Topped Up, Used and Balance - sums of the ledger, never a stored number that could drift
/// from its entries - with the currency they are all in (null until the first top-up).
/// </summary>
public sealed record CorporateWalletSummaryResponse(
    Guid CorporateId,
    string? Currency,
    decimal TotalToppedUp,
    decimal TotalUsed,
    decimal Balance,
    IReadOnlyList<CorporateWalletEntryResponse> Entries);

/// <summary>One of a corporate's users: a <see cref="Pro"/> row that belongs to the corporate.</summary>
public sealed record CorporateMemberResponse(
    Guid ProId,
    string ProCode,
    string FullName,
    string Email,
    string? PhoneNumber,
    bool IsPrimaryOwner,
    bool IsActive,
    bool InvitationPending,
    DateTimeOffset CreatedAt)
{
    public static CorporateMemberResponse From(Pro pro, bool invitationPending) => new(
        pro.Id,
        pro.ProCode,
        pro.FullName,
        pro.Email,
        pro.PhoneNumber,
        pro.IsPrimaryOwner,
        pro.IsActive,
        invitationPending,
        pro.CreatedAt);
}

/// <summary>A demo request as the IMS list and the public form read it.</summary>
public sealed record CorporateDemoRequestResponse(
    Guid Id,
    string FullName,
    string Email,
    string? PhoneNumber,
    string? CorporateName,
    string? Message,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt,
    string? Notes)
{
    public static CorporateDemoRequestResponse From(CorporateDemoRequest request) => new(
        request.Id,
        request.FullName,
        request.Email,
        request.PhoneNumber,
        request.CorporateName,
        request.Message,
        request.Status.ToString(),
        request.CreatedAt,
        request.UpdatedAt,
        request.Notes);
}
