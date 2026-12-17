using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Corporates;

/// <summary>The caller resolved from the token's subject: the PRO row and the corporate it belongs to.</summary>
public sealed record CorporateContext(Pro User, Corporate Corporate);

/// <summary>
/// The trade gate every corporate write and trade read passes through (roadmap item 19, slice 4). A pending
/// corporate can sign in and read its own profile and status; it is refused every trade action with
/// <c>corporate_not_active</c> until the IMS review makes it Active. A suspended or rejected corporate is
/// refused the same way. The permission check runs only once the corporate is Active, so a user is told
/// about the corporate's state before being told about a missing permission.
/// </summary>
public sealed class CorporateGate
{
    private readonly OptimumCoreDbContext _db;

    public CorporateGate(OptimumCoreDbContext db) => _db = db;

    /// <summary>
    /// Resolves the corporate user and enforces the gate: the account is active, the corporate is Active and
    /// (when <paramref name="permission"/> is given) the user holds that permission.
    /// </summary>
    public async Task<Result<CorporateContext>> RequireActiveAsync(
        Guid proId,
        CorporatePermission? permission = null,
        CancellationToken cancellationToken = default)
    {
        var user = await _db.Pros.AsNoTracking()
            .FirstOrDefaultAsync(pro => pro.Id == proId, cancellationToken);

        if (user?.CorporateId is not { } corporateId || !user.IsActive)
        {
            return Inactive();
        }

        var corporate = await _db.Corporates.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == corporateId, cancellationToken);

        if (corporate is null)
        {
            return Inactive();
        }

        if (corporate.ReviewStatus != CorporateReviewStatus.Active)
        {
            return Result<CorporateContext>.Fail(
                ErrorCodes.CorporateNotActive,
                corporate.ReviewStatus == CorporateReviewStatus.Pending
                    ? $"Corporate '{corporate.CorporateName}' is pending review, so the portal cannot take trade actions yet."
                    : $"Corporate '{corporate.CorporateName}' is {CorporateReviewStatuses.ToCode(corporate.ReviewStatus)}.");
        }

        if (permission is { } required && !user.HasPermission(required))
        {
            return Result<CorporateContext>.Fail(
                ErrorCodes.CorporatePermissionDenied,
                $"This action needs the corporate permission '{CorporatePermissions.ToCodes(required)[0]}'.");
        }

        return Result<CorporateContext>.Ok(new CorporateContext(user, corporate));
    }

    private static Result<CorporateContext> Inactive() =>
        Result<CorporateContext>.Fail(
            ErrorCodes.AccountInactive,
            "This account is deactivated. Contact your corporate administrator.");
}
