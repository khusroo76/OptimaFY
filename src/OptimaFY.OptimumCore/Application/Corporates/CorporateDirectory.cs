using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Corporates;

/// <summary>The corporate profile form as the portal edits it; an omitted member keeps its value.</summary>
public sealed record CorporateProfileUpdateRequest(
    string? CorporateName = null,
    string? CorporateRegistrationId = null,
    string? CorporateType = null,
    string? Sponsor = null,
    string? LogoUrl = null,
    string? ContactName = null,
    string? PhoneNumber = null,
    string? ContactType = null,
    string? Address = null);

/// <summary>The public "Request for demo" form.</summary>
public sealed record CorporateDemoRequestRequest(
    string? FullName,
    string? Email,
    string? PhoneNumber = null,
    string? CorporateName = null,
    string? Message = null);

/// <summary>
/// The corporate portal's own reads and writes. Everything here is scoped to the <c>sub</c> of the corporate
/// token: the portal never names a corporate id, so one corporate can never read or edit another.
/// </summary>
public sealed class CorporateDirectory
{
    /// <summary>The wallet screen shows the most recent entries; the totals are always over the whole ledger.</summary>
    public const int WalletEntryPageSize = 200;

    private readonly OptimumCoreDbContext _db;
    private readonly CorporateAuthentication _authentication;
    private readonly UserAuditLog _audit;
    private readonly ISystemClock _clock;

    public CorporateDirectory(
        OptimumCoreDbContext db,
        CorporateAuthentication authentication,
        UserAuditLog audit,
        ISystemClock clock)
    {
        _db = db;
        _authentication = authentication;
        _audit = audit;
        _clock = clock;
    }

    public async Task<Result<CorporateProfileResponse>> GetProfileAsync(
        Guid proId,
        CancellationToken cancellationToken = default)
    {
        var (user, corporate) = await _authentication.ResolveAsync(proId, cancellationToken);

        if (user is null || corporate is null)
        {
            return Result<CorporateProfileResponse>.Fail(
                ErrorCodes.AccountInactive, "This account is not attached to a corporate.");
        }

        return Result<CorporateProfileResponse>.Ok(CorporateProfileResponse.From(corporate));
    }

    public async Task<Result<CorporateProfileResponse>> UpdateProfileAsync(
        Guid proId,
        CorporateProfileUpdateRequest request,
        CancellationToken cancellationToken = default)
    {
        var (user, corporate) = await _authentication.ResolveAsync(proId, cancellationToken);

        if (user is null || corporate is null)
        {
            return Result<CorporateProfileResponse>.Fail(
                ErrorCodes.AccountInactive, "This account is not attached to a corporate.");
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
            request.Address);

        _audit.RecordFor(
            user.Id,
            user.FullName,
            UserAuditActions.CorporateUpdated,
            AuditEntityTypes.Corporate,
            corporate.Id,
            $"Corporate {corporate.CorporateCode} profile updated from the portal.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CorporateProfileResponse>.Ok(CorporateProfileResponse.From(corporate));
    }

    public async Task<Result<CorporateWalletSummaryResponse>> GetWalletAsync(
        Guid proId,
        CancellationToken cancellationToken = default)
    {
        var (user, corporate) = await _authentication.ResolveAsync(proId, cancellationToken);

        if (user is null || corporate is null)
        {
            return Result<CorporateWalletSummaryResponse>.Fail(
                ErrorCodes.AccountInactive, "This account is not attached to a corporate.");
        }

        return Result<CorporateWalletSummaryResponse>.Ok(
            await ComposeWalletAsync(corporate.Id, cancellationToken));
    }

    /// <summary>
    /// Topped Up, Used and Balance, plus the most recent entries. The sums are computed over the ledger in
    /// memory so they cannot disagree with two providers' translation of <c>SUM</c>.
    /// </summary>
    public async Task<CorporateWalletSummaryResponse> ComposeWalletAsync(
        Guid corporateId,
        CancellationToken cancellationToken = default)
    {
        var entries = await _db.CorporateWalletEntries
            .AsNoTracking()
            .Where(entry => entry.CorporateId == corporateId)
            .OrderByDescending(entry => entry.OccurredAt)
            .ToArrayAsync(cancellationToken);

        var currency = entries.FirstOrDefault()?.Currency;
        var toppedUp = entries
            .Where(entry => entry.EntryType is CorporateWalletEntryType.TopUp or CorporateWalletEntryType.Refund)
            .Sum(entry => Math.Abs(entry.SignedAmount));
        var used = entries
            .Where(entry => entry.EntryType == CorporateWalletEntryType.Usage)
            .Sum(entry => Math.Abs(entry.SignedAmount));
        var balance = entries.Sum(entry => entry.SignedAmount);

        return new CorporateWalletSummaryResponse(
            corporateId,
            currency,
            toppedUp,
            used,
            balance,
            entries.Take(WalletEntryPageSize).Select(CorporateWalletEntryResponse.From).ToArray());
    }

    /// <summary>Public: the demo request form needs no account. A visitor may leave one.</summary>
    public async Task<Result<CorporateDemoRequestResponse>> SubmitDemoRequestAsync(
        CorporateDemoRequestRequest request,
        CancellationToken cancellationToken = default)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.FullName))
        {
            errors["fullName"] = ["A name is required."];
        }

        if (!IsEmail(request.Email))
        {
            errors["email"] = ["A valid email address is required."];
        }

        if (request.Message is { Length: > 1000 })
        {
            errors["message"] = ["A message cannot be longer than 1000 characters."];
        }

        if (errors.Count > 0)
        {
            return Result<CorporateDemoRequestResponse>.Fail(AppError.Validation(errors));
        }

        var demoRequest = CorporateDemoRequest.Submit(
            request.FullName!,
            request.Email!,
            request.PhoneNumber,
            request.CorporateName,
            request.Message,
            _clock.UtcNow);

        _db.CorporateDemoRequests.Add(demoRequest);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CorporateDemoRequestResponse>.Ok(CorporateDemoRequestResponse.From(demoRequest));
    }

    private static bool IsEmail(string? email)
    {
        var trimmed = (email ?? string.Empty).Trim();

        if (trimmed.Length is < 3 or > 320 || trimmed.Contains(' ', StringComparison.Ordinal))
        {
            return false;
        }

        var at = trimmed.IndexOf('@', StringComparison.Ordinal);

        return at > 0 && at < trimmed.Length - 1 && trimmed.IndexOf('@', at + 1) < 0;
    }
}
