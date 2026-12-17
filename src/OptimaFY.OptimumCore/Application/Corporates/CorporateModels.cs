using Microsoft.EntityFrameworkCore;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Corporates;

/// <summary>
/// Composes the corporate profile with its client binding and the reviewer's name, each looked up once for
/// a whole page rather than per row. The profile itself stays a pure projection of the entity; this is where
/// the two foreign keys become something a screen can print.
/// </summary>
public sealed class CorporateProfiles
{
    private readonly OptimumCoreDbContext _db;

    public CorporateProfiles(OptimumCoreDbContext db) => _db = db;

    public async Task<CorporateProfileResponse> ComposeAsync(
        Corporate corporate,
        CancellationToken cancellationToken = default) =>
        (await ComposeAsync([corporate], cancellationToken))[0];

    public async Task<CorporateProfileResponse[]> ComposeAsync(
        IReadOnlyList<Corporate> corporates,
        CancellationToken cancellationToken = default)
    {
        if (corporates.Count == 0)
        {
            return [];
        }

        var clientIds = corporates
            .Where(corporate => corporate.ClientId is not null)
            .Select(corporate => corporate.ClientId!.Value)
            .Distinct()
            .ToArray();
        CorporateClientRef[] clients = clientIds.Length == 0
            ? []
            : await _db.Clients.AsNoTracking()
                .Where(client => clientIds.Contains(client.Id))
                .Select(client => new CorporateClientRef(client.Id, client.ClientCode, client.ClientNameEn))
                .ToArrayAsync(cancellationToken);

        var reviewerIds = corporates
            .Where(corporate => corporate.ReviewedBy is not null)
            .Select(corporate => corporate.ReviewedBy!.Value)
            .Distinct()
            .ToArray();
        var reviewers = reviewerIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await _db.Agents.AsNoTracking()
                .Where(agent => reviewerIds.Contains(agent.Id))
                .ToDictionaryAsync(agent => agent.Id, agent => agent.FullName, cancellationToken);

        return corporates
            .Select(corporate => CorporateProfileResponse.From(
                corporate,
                corporate.ClientId is { } clientId
                    ? clients.FirstOrDefault(client => client.Id == clientId)
                    : null,
                corporate.ReviewedBy is { } reviewerId
                    ? reviewers.GetValueOrDefault(reviewerId)
                    : null))
            .ToArray();
    }
}

/// <summary>The client a corporate is bound to, as the profile prints it.</summary>
public sealed record CorporateClientRef(Guid Id, string ClientCode, string ClientName);

/// <summary>
/// The corporate profile as the portal and the IMS screens read it. The client binding (roadmap item 18)
/// is printed as code and name; <c>reviewedByName</c> resolves the reviewer when the agent row still exists.
/// </summary>
public sealed record CorporateProfileResponse(
    Guid Id,
    string CorporateCode,
    Guid? ClientId,
    string? ClientCode,
    string? ClientName,
    string CorporateName,
    string? TradeName,
    string? CorporateRegistrationId,
    string? CorporateType,
    string? BusinessActivity,
    string? Website,
    string? Sponsor,
    string? LogoUrl,
    string ContactName,
    string Email,
    string? PhoneNumber,
    string? ContactType,
    string? Address,
    string? CountryOfRegistration,
    string? CountryOfOperation,
    string? City,
    string? PaymentMethod,
    string ReviewStatus,
    string? Remarks,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt,
    DateTimeOffset? ReviewedAt,
    Guid? ReviewedBy,
    string? ReviewedByName)
{
    public static CorporateProfileResponse From(
        Corporate corporate,
        CorporateClientRef? client = null,
        string? reviewedByName = null) => new(
        corporate.Id,
        corporate.CorporateCode,
        corporate.ClientId,
        client?.ClientCode,
        client?.ClientName,
        corporate.CorporateName,
        corporate.TradeName,
        corporate.CorporateRegistrationId,
        corporate.CorporateType,
        corporate.BusinessActivity,
        corporate.Website,
        corporate.Sponsor,
        corporate.LogoUrl,
        corporate.ContactName,
        corporate.Email,
        corporate.PhoneNumber,
        corporate.ContactType,
        corporate.Address,
        corporate.CountryOfRegistration,
        corporate.CountryOfOperation,
        corporate.City,
        corporate.PaymentMethod is { } method ? CorporatePaymentMethods.ToCode(method) : null,
        CorporateReviewStatuses.ToCode(corporate.ReviewStatus),
        corporate.Remarks,
        corporate.CreatedAt,
        corporate.UpdatedAt,
        corporate.ReviewedAt,
        corporate.ReviewedBy,
        reviewedByName);
}

/// <summary>
/// One client the corporate registration form's picker lists: an active, published client that accepts
/// business partners. <c>autoApprove</c> tells the form the registration lands Active rather than Pending.
/// </summary>
public sealed record CorporateClientOption(
    string ClientCode,
    string ClientNameEn,
    string? ClientNameAr,
    string? CountryCode,
    bool AutoApprove);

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

/// <summary>
/// One of a corporate's users: a <see cref="Pro"/> row that belongs to the corporate, with the corporate
/// permission codes it holds. The primary owner prints every code because it holds all of them implicitly
/// (roadmap item 19, slice 4).
/// </summary>
public sealed record CorporateMemberResponse(
    Guid ProId,
    string ProCode,
    string FullName,
    string Email,
    string? PhoneNumber,
    bool IsPrimaryOwner,
    bool IsActive,
    bool InvitationPending,
    DateTimeOffset CreatedAt,
    IReadOnlyList<string> Permissions)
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
        pro.CreatedAt,
        pro.PermissionCodes());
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
