using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Validation;
using OptimaFY.OptimumCore.Application.Definitions;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>
/// The package and check discovery surface for a signed-in applicant: only the packages its own client
/// has adopted and published, and the frozen field schema of each check so the portal can build the form
/// without another configuration call.
/// </summary>
public sealed partial class ApplicantPackageCatalog
{
    private readonly OptimumCoreDbContext _db;
    private readonly ApplicantCredentials _credentials;

    public ApplicantPackageCatalog(OptimumCoreDbContext db, ApplicantCredentials credentials)
    {
        _db = db;
        _credentials = credentials;
    }

    public async Task<Result<IReadOnlyList<ApplicantPackageResponse>>> ListAsync(
        Guid applicantId,
        CancellationToken cancellationToken = default)
    {
        var context = await LoadContextAsync(applicantId, cancellationToken);

        if (context.IsFailure)
        {
            return Result<IReadOnlyList<ApplicantPackageResponse>>.Fail(context.Error!);
        }

        var client = context.Value.Client;

        var packages = await _db.ClientCheckPackages
            .AsNoTracking()
            .Where(package => package.ClientId == client.Id && package.Status == ConfigurationStatus.Active)
            .OrderBy(package => package.PackageCode)
            .ToArrayAsync(cancellationToken);

        var copies = await ActiveChecksAsync(client.Id, cancellationToken);
        var responses = packages
            .Select(package => ToResponse(package, copies))
            .ToArray();

        return Result<IReadOnlyList<ApplicantPackageResponse>>.Ok(responses);
    }

    public async Task<Result<ApplicantPackageDetailResponse>> GetAsync(
        Guid applicantId,
        string packageCode,
        CancellationToken cancellationToken = default)
    {
        var context = await LoadContextAsync(applicantId, cancellationToken);

        if (context.IsFailure)
        {
            return Result<ApplicantPackageDetailResponse>.Fail(context.Error!);
        }

        if (string.IsNullOrWhiteSpace(packageCode))
        {
            return Result<ApplicantPackageDetailResponse>.Fail(
                ErrorCodes.ValidationFailed, "A package code is required.");
        }

        var client = context.Value.Client;
        var wanted = CoreCheckPackage.Normalize(packageCode);

        var package = await _db.ClientCheckPackages
            .AsNoTracking()
            .FirstOrDefaultAsync(
                row => row.ClientId == client.Id
                       && row.Status == ConfigurationStatus.Active
                       && row.PackageCode == wanted,
                cancellationToken);

        if (package is null)
        {
            return Result<ApplicantPackageDetailResponse>.Fail(
                ErrorCodes.ClientPackageNotFound,
                $"Package '{wanted}' is not offered to this applicant.");
        }

        var copies = await ActiveChecksAsync(client.Id, cancellationToken);
        var response = ToResponse(package, copies);
        var members = response.Checks.ToDictionary(member => member.CheckCode, StringComparer.OrdinalIgnoreCase);
        var checks = new List<ApplicantCheckDetailResponse>();

        foreach (var copy in copies)
        {
            if (!members.TryGetValue(copy.CheckCode, out var member))
            {
                continue;
            }

            checks.Add(ToDetail(member, copy));
        }

        return Result<ApplicantPackageDetailResponse>.Ok(
            new ApplicantPackageDetailResponse(response, checks));
    }
}
