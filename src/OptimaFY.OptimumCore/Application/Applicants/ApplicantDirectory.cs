using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>
/// What the applicant portal asks OptimumCore before it knows who the caller is: the published clients the
/// sign-up form picks from, the identity-document types it offers, the MRZ scan, and the client lookup every
/// service here resolves the customer code through.
/// </summary>
public sealed class ApplicantDirectory
{
    private readonly OptimumCoreDbContext _db;
    private readonly IMrzReader _mrz;
    private readonly ISystemClock _clock;

    public ApplicantDirectory(OptimumCoreDbContext db, IMrzReader mrz, ISystemClock clock)
    {
        _db = db;
        _mrz = mrz;
        _clock = clock;
    }

    /// <summary>Only an active, published client can take a sign-up: a draft has no configuration to run.</summary>
    public async Task<IReadOnlyList<ApplicantClientOption>> ListClientsAsync(
        CancellationToken cancellationToken = default) =>
        await _db.Clients
            .AsNoTracking()
            .Where(client => client.Status == ClientStatus.Active
                && client.OnboardingStatus == ClientOnboardingStatus.Published)
            .OrderBy(client => client.ClientNameEn)
            .Select(client => new ApplicantClientOption(
                client.ClientCode, client.ClientNameEn, client.ClientNameAr, client.CountryCode))
            .ToArrayAsync(cancellationToken);

    public async Task<IReadOnlyList<ApplicantIdentityDocumentType>> ListIdentityDocumentTypesAsync(
        CancellationToken cancellationToken = default)
    {
        var set = ReferenceDataSets.Normalize(ReferenceDataSets.IdentityDocumentTypes);

        return await _db.ReferenceDataItems
            .AsNoTracking()
            .Where(item => item.SetCode == set && item.IsActive)
            .OrderBy(item => item.DisplayOrder)
            .ThenBy(item => item.LabelEn)
            .Select(item => new ApplicantIdentityDocumentType(item.Code, item.LabelEn, item.LabelAr))
            .ToArrayAsync(cancellationToken);
    }

    public async Task<Result<MrzScanResponse>> ScanAsync(
        MrzScanRequest request,
        CancellationToken cancellationToken = default)
    {
        var read = await _mrz.ReadAsync(request, cancellationToken);

        if (read.IsFailure)
        {
            return Result<MrzScanResponse>.Fail(read.Error!);
        }

        var today = DateOnly.FromDateTime(_clock.UtcNow.UtcDateTime);

        return Result<MrzScanResponse>.Ok(MrzScanResponse.From(read.Value, today));
    }

    /// <summary>The client by its business key, case-insensitively; null when no such client exists.</summary>
    public Task<Client?> FindClientAsync(string? customerId, CancellationToken cancellationToken = default)
    {
        var normalized = Client.Normalize(customerId);

        return _db.Clients.FirstOrDefaultAsync(
            client => client.ClientCodeNormalized == normalized, cancellationToken);
    }

    /// <summary>True when the code is an active row of the <c>identity-document-types</c> reference-data set.</summary>
    public async Task<bool> IsIdentityDocumentTypeAsync(
        string? code,
        CancellationToken cancellationToken = default)
    {
        var normalizedSet = ReferenceDataSets.Normalize(ReferenceDataSets.IdentityDocumentTypes);
        var normalizedCode = ReferenceDataItem.NormalizeCode(code);

        return await _db.ReferenceDataItems
            .AsNoTracking()
            .AnyAsync(item => item.SetCode == normalizedSet
                && item.CodeNormalized == normalizedCode
                && item.IsActive, cancellationToken);
    }
}
