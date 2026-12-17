using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Corporates;

/// <summary>The List Corporate filters: one search box plus the columns the screen filters on, client included.</summary>
public sealed record CorporateQuery(
    string? Search = null,
    string? Status = null,
    string? CorporateType = null,
    string? PaymentMethod = null,
    string? Email = null,
    string? PhoneNumber = null,
    string? ClientCode = null,
    string? CorporateName = null);

/// <summary>One row of List Corporate: the profile plus the counters the row shows.</summary>
public sealed record CorporateListItemResponse(
    CorporateProfileResponse Profile,
    int MemberCount,
    int PendingInvitations,
    decimal WalletBalance,
    string? WalletCurrency,
    int ApplicationsCount = 0);

/// <summary>The List Corporate KPI strip: the counters above the table (roadmap item 19, slice 8).</summary>
public sealed record CorporateSummaryResponse(
    int TotalCorporates,
    int PendingCorporates,
    int TotalCorporateUsers,
    decimal TotalWalletBalance,
    int TotalDemoRequests,
    int ActiveCorporates = 0,
    int SuspendedCorporates = 0);

/// <summary>The review dialog: status and payment method are the decision, remarks are the note left with it.</summary>
public sealed record CorporateReviewRequest(
    string? ReviewStatus,
    string? PaymentMethod = null,
    string? Remarks = null);

public sealed record CorporateTopUpRequest(decimal? Amount, string? Currency, string? Reference = null, string? Note = null);

public sealed record CorporateDemoRequestUpdateRequest(string? Status, string? Notes = null);

/// <summary>
/// The IMS corporate surface: List Corporate with its counters, the profile edit, the review decision, the
/// corporate's users, the wallet ledger and the demo requests. It is wider than the portal's own reads
/// (<see cref="CorporateDirectory"/>) because an operator may look at any corporate, not only its own.
/// </summary>
public sealed class CorporateAdmin
{
    private readonly OptimumCoreDbContext _db;
    private readonly CorporateMembers _members;
    private readonly CorporateDirectory _directory;
    private readonly CorporateProfiles _profiles;
    private readonly ICorporateCaseGateway _cases;
    private readonly UserAuditLog _audit;
    private readonly ICurrentUser _currentUser;
    private readonly ISystemClock _clock;

    public CorporateAdmin(
        OptimumCoreDbContext db,
        CorporateMembers members,
        CorporateDirectory directory,
        CorporateProfiles profiles,
        ICorporateCaseGateway cases,
        UserAuditLog audit,
        ICurrentUser currentUser,
        ISystemClock clock)
    {
        _db = db;
        _members = members;
        _directory = directory;
        _profiles = profiles;
        _cases = cases;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<Result<PagedResponse<CorporateListItemResponse>>> ListAsync(
        CorporateQuery query,
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        var corporates = _db.Corporates.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            if (!CorporateReviewStatuses.TryParse(query.Status, out var status))
            {
                return Result<PagedResponse<CorporateListItemResponse>>.Fail(AppError.Validation(
                    "status", "Status must be pending, active, suspended or rejected."));
            }

            corporates = corporates.Where(corporate => corporate.ReviewStatus == status);
        }

        if (!string.IsNullOrWhiteSpace(query.PaymentMethod))
        {
            if (!CorporatePaymentMethods.TryParse(query.PaymentMethod, out var method))
            {
                return Result<PagedResponse<CorporateListItemResponse>>.Fail(AppError.Validation(
                    "paymentMethod",
                    "Payment method must be wallet_top_up, monthly_invoice or pay_on_submit."));
            }

            corporates = corporates.Where(corporate => corporate.PaymentMethod == method);
        }

        if (!string.IsNullOrWhiteSpace(query.CorporateType))
        {
            var corporateType = query.CorporateType.Trim();
            corporates = corporates.Where(corporate => corporate.CorporateType == corporateType);
        }

        if (!string.IsNullOrWhiteSpace(query.Email))
        {
            var email = Corporate.NormaliseEmail(query.Email);
            corporates = corporates.Where(corporate => corporate.Email == email);
        }

        if (!string.IsNullOrWhiteSpace(query.PhoneNumber))
        {
            var phone = query.PhoneNumber.Trim();
            corporates = corporates.Where(corporate => corporate.PhoneNumber == phone);
        }

        if (!string.IsNullOrWhiteSpace(query.ClientCode))
        {
            var clientCode = Client.Normalize(query.ClientCode);
            corporates = corporates.Where(corporate => _db.Clients.Any(client =>
                client.Id == corporate.ClientId && client.ClientCodeNormalized == clientCode));
        }

        if (!string.IsNullOrWhiteSpace(query.CorporateName))
        {
            var corporateName = query.CorporateName.Trim();
            corporates = corporates.Where(corporate => corporate.CorporateName.Contains(corporateName));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            corporates = corporates.Where(corporate =>
                corporate.CorporateName.Contains(search)
                || corporate.CorporateCode.Contains(search)
                || corporate.Email.Contains(search)
                || (corporate.CorporateRegistrationId != null && corporate.CorporateRegistrationId.Contains(search)));
        }

        var window = await corporates
            .OrderByDescending(corporate => corporate.CreatedAt)
            .ToPagedResponseAsync(page, cancellationToken);

        var items = await ComposeListItemsAsync(window.Items, cancellationToken);

        return Result<PagedResponse<CorporateListItemResponse>>.Ok(new PagedResponse<CorporateListItemResponse>(
            items, window.Page, window.PageSize, window.TotalCount));
    }

    /// <summary>The KPI strip: corporates, pending corporates, corporate users, wallet balance and demo requests.</summary>
    public async Task<CorporateSummaryResponse> SummaryAsync(CancellationToken cancellationToken = default)
    {
        var corporates = await _db.Corporates.AsNoTracking()
            .Select(corporate => corporate.ReviewStatus)
            .ToArrayAsync(cancellationToken);
        var corporateUsers = await _db.Pros.AsNoTracking()
            .CountAsync(pro => pro.CorporateId != null, cancellationToken);
        var demoRequests = await _db.CorporateDemoRequests.AsNoTracking()
            .CountAsync(cancellationToken);
        var ledger = await _db.CorporateWalletEntries.AsNoTracking()
            .Select(entry => entry.SignedAmount)
            .ToArrayAsync(cancellationToken);

        return new CorporateSummaryResponse(
            corporates.Length,
            corporates.Count(status => status == CorporateReviewStatus.Pending),
            corporateUsers,
            ledger.Sum(),
            demoRequests,
            corporates.Count(status => status == CorporateReviewStatus.Active),
            corporates.Count(status => status == CorporateReviewStatus.Suspended));
    }

    public async Task<Result<CorporateProfileResponse>> GetAsync(
        Guid corporateId,
        CancellationToken cancellationToken = default)
    {
        var corporate = await _db.Corporates.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == corporateId, cancellationToken);

        return corporate is null
            ? Result<CorporateProfileResponse>.Fail(ErrorCodes.CorporateNotFound, "No such corporate.")
            : Result<CorporateProfileResponse>.Ok(await _profiles.ComposeAsync(corporate, cancellationToken));
    }

    public async Task<Result<CorporateProfileResponse>> UpdateAsync(
        Guid corporateId,
        CorporateProfileUpdateRequest request,
        CancellationToken cancellationToken = default)
    {
        var corporate = await _db.Corporates
            .FirstOrDefaultAsync(item => item.Id == corporateId, cancellationToken);

        if (corporate is null)
        {
            return Result<CorporateProfileResponse>.Fail(ErrorCodes.CorporateNotFound, "No such corporate.");
        }

        // The IMS may (re)bind a corporate to a client - the portal cannot; a legacy corporate has no binding
        // and this is the only path that can attach one (roadmap item 18).
        if (request.ClientId is { } clientId && clientId != corporate.ClientId)
        {
            if (!await _db.Clients.AnyAsync(client => client.Id == clientId, cancellationToken))
            {
                return Result<CorporateProfileResponse>.Fail(AppError.Validation(
                    "clientId", "No such client."));
            }

            corporate.AttachClient(clientId, _clock.UtcNow);
        }

        corporate.UpdateProfile(
            _clock.UtcNow,
            request.CorporateName,
            request.CorporateRegistrationId,
            request.CorporateType,
            request.Sponsor,
            request.LogoUrl,
            request.ContactName,
            request.PhoneNumber,
            request.ContactType,
            request.Address,
            request.TradeName,
            request.BusinessActivity,
            request.Website,
            request.CountryOfRegistration,
            request.CountryOfOperation,
            request.City);

        _audit.Record(
            UserAuditActions.CorporateUpdated,
            AuditEntityTypes.Corporate,
            corporate.Id,
            $"Corporate {corporate.CorporateCode} updated.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CorporateProfileResponse>.Ok(await _profiles.ComposeAsync(corporate, cancellationToken));
    }

    /// <summary>
    /// The review decision: setting status and payment method and saving *is* the approval. A status that is
    /// not one of the four, or an unknown payment method, is a validation error rather than a stored guess.
    /// </summary>
    public async Task<Result<CorporateProfileResponse>> ReviewAsync(
        Guid corporateId,
        CorporateReviewRequest request,
        CancellationToken cancellationToken = default)
    {
        var corporate = await _db.Corporates
            .FirstOrDefaultAsync(item => item.Id == corporateId, cancellationToken);

        if (corporate is null)
        {
            return Result<CorporateProfileResponse>.Fail(ErrorCodes.CorporateNotFound, "No such corporate.");
        }

        if (!CorporateReviewStatuses.TryParse(request.ReviewStatus, out var status))
        {
            return Result<CorporateProfileResponse>.Fail(AppError.Validation(
                "reviewStatus", "Review status must be pending, active, suspended or rejected."));
        }

        var method = corporate.PaymentMethod;

        if (!string.IsNullOrWhiteSpace(request.PaymentMethod))
        {
            if (!CorporatePaymentMethods.TryParse(request.PaymentMethod, out var parsed))
            {
                return Result<CorporateProfileResponse>.Fail(AppError.Validation(
                    "paymentMethod",
                    "Payment method must be wallet_top_up, monthly_invoice or pay_on_submit."));
            }

            method = parsed;
        }

        corporate.Review(status, method, request.Remarks, _currentUser.SubjectId, _clock.UtcNow);

        _audit.Record(
            UserAuditActions.CorporateReviewed,
            AuditEntityTypes.Corporate,
            corporate.Id,
            $"Corporate {corporate.CorporateCode} reviewed: {CorporateReviewStatuses.ToCode(status)}"
            + (method is { } decided
                ? $", payment method {CorporatePaymentMethods.ToCode(decided)}."
                : "."));

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CorporateProfileResponse>.Ok(await _profiles.ComposeAsync(corporate, cancellationToken));
    }

    /// <summary>The per-row counters: members, pending invitations and the wallet balance.</summary>
    private async Task<CorporateListItemResponse[]> ComposeListItemsAsync(
        IReadOnlyList<Corporate> corporates,
        CancellationToken cancellationToken)
    {
        if (corporates.Count == 0)
        {
            return [];
        }

        var ids = corporates.Select(corporate => corporate.Id).ToArray();
        var members = await _db.Pros.AsNoTracking()
            .Where(pro => pro.CorporateId != null && ids.Contains(pro.CorporateId.Value))
            .Select(pro => new CorporateMemberKey(pro.Id, pro.CorporateId!.Value))
            .ToArrayAsync(cancellationToken);
        var memberIds = members.Select(member => member.ProId).ToArray();
        var invitations = await _db.Credentials.AsNoTracking()
            .Where(credential => credential.UserType == UserType.Pro
                && credential.MustSetPassword
                && memberIds.Contains(credential.SubjectId))
            .Select(credential => credential.SubjectId)
            .ToArrayAsync(cancellationToken);
        var ledger = await _db.CorporateWalletEntries.AsNoTracking()
            .Where(entry => ids.Contains(entry.CorporateId))
            .Select(entry => new CorporateLedgerLine(entry.CorporateId, entry.SignedAmount, entry.Currency))
            .ToArrayAsync(cancellationToken);

        var profiles = await _profiles.ComposeAsync(corporates, cancellationToken);

        // Slice 8: the Applications column asks CaseEngine for each row's count (fails soft: an unreachable
        // engine prints 0 rather than breaking the list).
        var applicationCounts = new Dictionary<Guid, int>();

        foreach (var id in ids)
        {
            var cases = await _cases.GetAsync(id, cancellationToken);

            applicationCounts[id] = cases.IsSuccess ? cases.Value.Cases.Count : 0;
        }

        return corporates
            .Select((corporate, index) =>
            {
                var entries = ledger.Where(entry => entry.CorporateId == corporate.Id).ToArray();
                var corporateMembers = members.Where(member => member.CorporateId == corporate.Id).ToArray();

                return new CorporateListItemResponse(
                    profiles[index],
                    corporateMembers.Length,
                    corporateMembers.Count(member => invitations.Contains(member.ProId)),
                    entries.Sum(entry => entry.SignedAmount),
                    entries.FirstOrDefault()?.Currency,
                    applicationCounts.GetValueOrDefault(corporate.Id));
            })
            .ToArray();
    }

    /// <summary>The CorpPro Users List: the corporate's own users, invited ones flagged as pending.</summary>
    public Task<Result<IReadOnlyList<CorporateMemberResponse>>> ListMembersAsync(
        Guid corporateId,
        CancellationToken cancellationToken = default) =>
        _members.ListAsync(corporateId, cancellationToken);

    /// <summary>
    /// Adds a user to a corporate: a PRO row placed inside the corporate, invited with an unusable hash so the
    /// account is listed at once but only first-login (the set-password flow) opens it.
    /// </summary>
    public Task<Result<CorporateMemberResponse>> AddMemberAsync(
        Guid corporateId,
        CorporateMemberRequest request,
        CancellationToken cancellationToken = default) =>
        _members.AddAsync(corporateId, request, cancellationToken);

    public Task<Result<CorporateMemberResponse>> UpdateMemberAsync(
        Guid corporateId,
        Guid proId,
        CorporateMemberUpdateRequest request,
        CancellationToken cancellationToken = default) =>
        _members.UpdateAsync(corporateId, proId, request, cancellationToken);

    /// <summary>Removes a user from a corporate. The primary owner cannot be removed: the corporate would lose its owner.</summary>
    public Task<Result<CorporateMemberResponse>> RemoveMemberAsync(
        Guid corporateId,
        Guid proId,
        CancellationToken cancellationToken = default) =>
        _members.RemoveAsync(corporateId, proId, cancellationToken);

    /// <summary>Resends the invitation: a fresh unusable hash and a fresh set-password requirement.</summary>
    public Task<Result<CorporateMemberResponse>> ResendInviteAsync(
        Guid corporateId,
        Guid proId,
        CancellationToken cancellationToken = default) =>
        _members.ResendInviteAsync(corporateId, proId, cancellationToken);

    /// <summary>
    /// Records a manual top-up (Q22: the solution has no payment gateway, so Finance records the payment and
    /// its external reference). The currency is fixed by the first entry: a wallet is in one currency.
    /// </summary>
    public async Task<Result<CorporateWalletSummaryResponse>> TopUpAsync(
        Guid corporateId,
        CorporateTopUpRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!await _db.Corporates.AnyAsync(item => item.Id == corporateId, cancellationToken))
        {
            return Result<CorporateWalletSummaryResponse>.Fail(ErrorCodes.CorporateNotFound, "No such corporate.");
        }

        var errors = new Dictionary<string, string[]>();

        if (request.Amount is null or <= 0)
        {
            errors["amount"] = ["A top-up amount greater than zero is required."];
        }

        var currency = CorporateWalletEntry.NormaliseCurrency(request.Currency);

        if (currency.Length != 3 || !currency.All(char.IsAsciiLetter))
        {
            errors["currency"] = ["A three-letter currency code is required."];
        }

        if (errors.Count > 0)
        {
            return Result<CorporateWalletSummaryResponse>.Fail(AppError.Validation(errors));
        }

        var existingCurrency = await _db.CorporateWalletEntries.AsNoTracking()
            .Where(entry => entry.CorporateId == corporateId)
            .Select(entry => entry.Currency)
            .FirstOrDefaultAsync(cancellationToken);

        if (existingCurrency is not null && !string.Equals(existingCurrency, currency, StringComparison.Ordinal))
        {
            return Result<CorporateWalletSummaryResponse>.Fail(
                ErrorCodes.CorporateWalletCurrencyMismatch,
                $"This wallet is held in {existingCurrency}; a top-up in {currency} is not accepted.");
        }

        _db.CorporateWalletEntries.Add(CorporateWalletEntry.TopUp(
            corporateId,
            request.Amount!.Value,
            currency,
            request.Reference,
            request.Note,
            _currentUser.SubjectId,
            _clock.UtcNow));

        _audit.Record(
            UserAuditActions.CorporateWalletToppedUp,
            AuditEntityTypes.Corporate,
            corporateId,
            $"Wallet topped up by {request.Amount.Value:0.00} {currency}.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CorporateWalletSummaryResponse>.Ok(
            await _directory.ComposeWalletAsync(corporateId, cancellationToken));
    }

    /// <summary>The demo requests the List Corporate counter counts, newest first.</summary>
    public async Task<Result<PagedResponse<CorporateDemoRequestResponse>>> ListDemoRequestsAsync(
        string? status,
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        var requests = _db.CorporateDemoRequests.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!TryParseDemoStatus(status, out var parsed))
            {
                return Result<PagedResponse<CorporateDemoRequestResponse>>.Fail(AppError.Validation(
                    "status", "Status must be new, contacted or closed."));
            }

            requests = requests.Where(request => request.Status == parsed);
        }

        var window = await requests
            .OrderByDescending(request => request.CreatedAt)
            .ToPagedResponseAsync(page, cancellationToken);

        return Result<PagedResponse<CorporateDemoRequestResponse>>.Ok(new PagedResponse<CorporateDemoRequestResponse>(
            window.Items.Select(CorporateDemoRequestResponse.From).ToArray(),
            window.Page,
            window.PageSize,
            window.TotalCount));
    }

    public async Task<Result<CorporateDemoRequestResponse>> UpdateDemoRequestAsync(
        Guid demoRequestId,
        CorporateDemoRequestUpdateRequest request,
        CancellationToken cancellationToken = default)
    {
        var demoRequest = await _db.CorporateDemoRequests
            .FirstOrDefaultAsync(item => item.Id == demoRequestId, cancellationToken);

        if (demoRequest is null)
        {
            return Result<CorporateDemoRequestResponse>.Fail(
                ErrorCodes.CorporateDemoRequestNotFound, "No such demo request.");
        }

        if (!TryParseDemoStatus(request.Status, out var status))
        {
            return Result<CorporateDemoRequestResponse>.Fail(AppError.Validation(
                "status", "Status must be new, contacted or closed."));
        }

        demoRequest.UpdateStatus(status, request.Notes, _currentUser.SubjectId, _clock.UtcNow);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CorporateDemoRequestResponse>.Ok(CorporateDemoRequestResponse.From(demoRequest));
    }

    private static bool TryParseDemoStatus(string? value, out CorporateDemoRequestStatus status)
    {
        switch ((value ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "new":
                status = CorporateDemoRequestStatus.New;
                return true;
            case "contacted":
                status = CorporateDemoRequestStatus.Contacted;
                return true;
            case "closed":
                status = CorporateDemoRequestStatus.Closed;
                return true;
            default:
                status = default;
                return false;
        }
    }

    private sealed record CorporateMemberKey(Guid ProId, Guid CorporateId);

    private sealed record CorporateLedgerLine(Guid CorporateId, decimal SignedAmount, string Currency);
}
