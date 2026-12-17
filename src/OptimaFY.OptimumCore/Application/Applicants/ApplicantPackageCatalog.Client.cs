using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>
/// The same package discovery, addressed by client rather than by applicant: the corporate portal resolves
/// the packages of the client its corporate is bound to (roadmap item 19, slice 5), so the applicant flow
/// and the corporate flow read one catalogue.
/// </summary>
public sealed partial class ApplicantPackageCatalog
{
    public async Task<Result<IReadOnlyList<ApplicantPackageResponse>>> ListForClientAsync(
        Guid clientId,
        CancellationToken cancellationToken = default)
    {
        var packages = await _db.ClientCheckPackages
            .AsNoTracking()
            .Where(package => package.ClientId == clientId && package.Status == ConfigurationStatus.Active)
            .OrderBy(package => package.PackageCode)
            .ToArrayAsync(cancellationToken);

        var copies = await ActiveChecksAsync(clientId, cancellationToken);

        return Result<IReadOnlyList<ApplicantPackageResponse>>.Ok(
            packages.Select(package => ToResponse(package, copies)).ToArray());
    }

    public async Task<Result<ApplicantPackageDetailResponse>> GetForClientAsync(
        Guid clientId,
        string packageCode,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(packageCode))
        {
            return Result<ApplicantPackageDetailResponse>.Fail(
                ErrorCodes.ValidationFailed, "A package code is required.");
        }

        var wanted = CoreCheckPackage.Normalize(packageCode);

        var package = await _db.ClientCheckPackages
            .AsNoTracking()
            .FirstOrDefaultAsync(
                row => row.ClientId == clientId
                       && row.Status == ConfigurationStatus.Active
                       && row.PackageCode == wanted,
                cancellationToken);

        if (package is null)
        {
            return Result<ApplicantPackageDetailResponse>.Fail(
                ErrorCodes.ClientPackageNotFound,
                $"Package '{wanted}' is not offered to this client.");
        }

        var copies = await ActiveChecksAsync(clientId, cancellationToken);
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
