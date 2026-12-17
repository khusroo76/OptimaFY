using Microsoft.EntityFrameworkCore;
using OptimaFY.CaseEngine.Contracts;
using OptimaFY.CaseEngine.Persistence;

namespace OptimaFY.CaseEngine.Application;

/// <summary>
/// The applicant's own read: the cases one applicant has, which the portal lists and OptimumCore's profile lock
/// counts. It is the same aggregate the desk reads, projected to what a portal needs and nothing more.
/// </summary>
public sealed partial class CaseService
{
    /// <summary>
    /// Every case of one applicant, newest first, capped at 200. An empty applicant id answers an empty list
    /// rather than every case: the filter is the only thing keeping one applicant out of another's list.
    /// </summary>
    public async Task<ApplicantCasesResult> GetForApplicantAsync(
        string applicantId,
        CancellationToken cancellationToken = default)
    {
        var trimmed = (applicantId ?? string.Empty).Trim();

        if (trimmed.Length == 0)
        {
            return new ApplicantCasesResult(trimmed, []);
        }

        var files = await _db.Cases
            .AsNoTracking()
            .Where(file => file.ApplicantId == trimmed)
            .OrderByDescending(file => file.SubmittedAt)
            .Take(200)
            .ToListAsync(cancellationToken);

        return new ApplicantCasesResult(
            trimmed,
            files.Select(file => new ApplicantCaseItem(
                file.Id,
                file.ReferenceNumber,
                file.CustomerId,
                file.Stage,
                file.Status,
                file.PortalStatus,
                file.Configuration?.Package?.PackageCode,
                file.SubmittedAt,
                file.LastTransitionAt,
                file.ClosedAt,
                file.SubmittedByCorporateId,
                file.SubmittedByUserId,
                file.SubmittedByUserName,
                file.ApplicantName)).ToArray());
    }

    /// <summary>
    /// Every case one corporate submitted through the portal (roadmap item 19, slice 5), newest first, capped
    /// at 200. An empty id answers an empty list rather than every case: the filter is the only thing keeping
    /// one corporate out of another's list.
    /// </summary>
    public async Task<CorporateCasesResult> GetForCorporateAsync(
        Guid corporateId,
        CancellationToken cancellationToken = default)
    {
        if (corporateId == Guid.Empty)
        {
            return new CorporateCasesResult(corporateId, []);
        }

        var files = await _db.Cases
            .AsNoTracking()
            .Where(file => file.SubmittedByCorporateId == corporateId)
            .OrderByDescending(file => file.SubmittedAt)
            .Take(200)
            .ToListAsync(cancellationToken);

        return new CorporateCasesResult(
            corporateId,
            files.Select(file => new ApplicantCaseItem(
                file.Id,
                file.ReferenceNumber,
                file.CustomerId,
                file.Stage,
                file.Status,
                file.PortalStatus,
                file.Configuration?.Package?.PackageCode,
                file.SubmittedAt,
                file.LastTransitionAt,
                file.ClosedAt,
                file.SubmittedByCorporateId,
                file.SubmittedByUserId,
                file.SubmittedByUserName,
                file.ApplicantName)).ToArray());
    }
}
