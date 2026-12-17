using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Corporates;

/// <summary>A corporate user the IMS or the portal adds: the credential is an invitation, set at first sign-in.</summary>
public sealed record CorporateMemberRequest(
    string? FullName,
    string? Email,
    string? PhoneNumber = null,
    IReadOnlyList<string>? Permissions = null);

/// <summary>
/// An edit to a corporate user. <c>permissions</c> is the full set, not a delta; omitted keeps what the user has.
/// </summary>
public sealed record CorporateMemberUpdateRequest(
    string? FullName = null,
    string? PhoneNumber = null,
    bool? IsActive = null,
    IReadOnlyList<string>? Permissions = null);

/// <summary>
/// The corporate's users - invite, edit, deactivate, remove, resend the invitation - shared by the IMS
/// (CorpPro Users List) and the portal (<c>/corporate/users</c>, gated on <c>manage_users</c>) so the two
/// surfaces cannot drift apart (roadmap item 19, slice 4).
/// </summary>
public sealed class CorporateMembers
{
    private readonly OptimumCoreDbContext _db;
    private readonly CorporateCredentials _credentials;
    private readonly UserAuditLog _audit;
    private readonly ICurrentUser _currentUser;
    private readonly ISystemClock _clock;

    public CorporateMembers(
        OptimumCoreDbContext db,
        CorporateCredentials credentials,
        UserAuditLog audit,
        ICurrentUser currentUser,
        ISystemClock clock)
    {
        _db = db;
        _credentials = credentials;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    /// <summary>The CorpPro Users List: the corporate's own users, invited ones flagged as pending.</summary>
    public async Task<Result<IReadOnlyList<CorporateMemberResponse>>> ListAsync(
        Guid corporateId,
        CancellationToken cancellationToken = default)
    {
        if (!await _db.Corporates.AnyAsync(item => item.Id == corporateId, cancellationToken))
        {
            return Result<IReadOnlyList<CorporateMemberResponse>>.Fail(
                ErrorCodes.CorporateNotFound, "No such corporate.");
        }

        var members = await _db.Pros.AsNoTracking()
            .Where(pro => pro.CorporateId == corporateId)
            .OrderByDescending(pro => pro.IsPrimaryOwner)
            .ThenBy(pro => pro.FullName)
            .ToArrayAsync(cancellationToken);
        var ids = members.Select(member => member.Id).ToArray();
        var invitations = await _db.Credentials.AsNoTracking()
            .Where(credential => credential.UserType == UserType.Pro
                && credential.MustSetPassword
                && ids.Contains(credential.SubjectId))
            .Select(credential => credential.SubjectId)
            .ToArrayAsync(cancellationToken);

        return Result<IReadOnlyList<CorporateMemberResponse>>.Ok(
            members.Select(member => CorporateMemberResponse.From(member, invitations.Contains(member.Id))).ToArray());
    }

    /// <summary>
    /// Adds a user to a corporate: a PRO row placed inside the corporate, invited with an unusable hash so the
    /// account is listed at once but only first-login (the set-password flow) opens it. A new user holds no
    /// permission until one is granted - the request's <c>permissions</c> array, or an edit afterwards.
    /// </summary>
    public async Task<Result<CorporateMemberResponse>> AddAsync(
        Guid corporateId,
        CorporateMemberRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!await _db.Corporates.AnyAsync(item => item.Id == corporateId, cancellationToken))
        {
            return Result<CorporateMemberResponse>.Fail(ErrorCodes.CorporateNotFound, "No such corporate.");
        }

        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.FullName))
        {
            errors["fullName"] = ["A full name is required."];
        }

        if (!IsEmail(request.Email))
        {
            errors["email"] = ["A valid email address is required."];
        }

        if (!CorporatePermissions.TryParse(request.Permissions, out var permissions, out _))
        {
            errors["permissions"] = [CorporatePermissions.ValidationMessage];
        }

        if (errors.Count > 0)
        {
            return Result<CorporateMemberResponse>.Fail(AppError.Validation(errors));
        }

        var email = Corporate.NormaliseEmail(request.Email);

        if (await _credentials.EmailTakenAsync(email, cancellationToken))
        {
            return Result<CorporateMemberResponse>.Fail(ErrorCodes.DuplicateCorporateEmail,
                $"'{email}' is already registered to another account.");
        }

        var now = _clock.UtcNow;
        var member = Pro.Register(
            CorporateRegistration.GenerateProCode(),
            request.FullName!,
            email,
            request.PhoneNumber,
            gender: null,
            createdBy: _currentUser.SubjectId,
            now);

        member.JoinCorporate(corporateId, primaryOwner: false, now);
        member.SetPermissions(permissions, now);

        _db.Pros.Add(member);

        await _credentials.InviteAsync(member, cancellationToken);

        _audit.Record(
            UserAuditActions.CorporateMemberAdded,
            AuditEntityTypes.Corporate,
            corporateId,
            $"Corporate user {member.Email} added and invited.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CorporateMemberResponse>.Ok(CorporateMemberResponse.From(member, invitationPending: true));
    }

    public async Task<Result<CorporateMemberResponse>> UpdateAsync(
        Guid corporateId,
        Guid proId,
        CorporateMemberUpdateRequest request,
        CancellationToken cancellationToken = default)
    {
        var member = await FindAsync(corporateId, proId, cancellationToken);

        if (member is null)
        {
            return Result<CorporateMemberResponse>.Fail(
                ErrorCodes.CorporateMemberNotFound, "No such user in this corporate.");
        }

        var now = _clock.UtcNow;

        if (request.Permissions is not null)
        {
            if (member.IsPrimaryOwner)
            {
                return Result<CorporateMemberResponse>.Fail(AppError.Validation(
                    "permissions", "The primary owner of a corporate always holds every permission."));
            }

            if (!CorporatePermissions.TryParse(request.Permissions, out var permissions, out _))
            {
                return Result<CorporateMemberResponse>.Fail(AppError.Validation(
                    "permissions", CorporatePermissions.ValidationMessage));
            }

            member.SetPermissions(permissions, now);
        }

        member.Update(request.FullName, email: null, request.PhoneNumber, gender: null, now);

        var credential = await _credentials.FindCredentialForUserAsync(member.Id, cancellationToken);

        if (request.IsActive is { } active)
        {
            if (active)
            {
                member.Activate(now);
                credential?.Reactivate();
            }
            else
            {
                member.Deactivate(now);
                credential?.Deactivate();
            }
        }

        _audit.Record(
            UserAuditActions.CorporateMemberUpdated,
            AuditEntityTypes.Corporate,
            corporateId,
            $"Corporate user {member.Email} updated.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CorporateMemberResponse>.Ok(
            CorporateMemberResponse.From(member, credential?.MustSetPassword ?? false));
    }

    /// <summary>Removes a user from a corporate. The primary owner cannot be removed: the corporate would lose its owner.</summary>
    public async Task<Result<CorporateMemberResponse>> RemoveAsync(
        Guid corporateId,
        Guid proId,
        CancellationToken cancellationToken = default)
    {
        var member = await FindAsync(corporateId, proId, cancellationToken);

        if (member is null)
        {
            return Result<CorporateMemberResponse>.Fail(
                ErrorCodes.CorporateMemberNotFound, "No such user in this corporate.");
        }

        if (member.IsPrimaryOwner)
        {
            return Result<CorporateMemberResponse>.Fail(AppError.Validation(
                "member", "The primary owner of a corporate cannot be removed."));
        }

        member.DetachFromCorporate(_clock.UtcNow);

        var credential = await _credentials.FindCredentialForUserAsync(member.Id, cancellationToken);
        credential?.Deactivate();

        _audit.Record(
            UserAuditActions.CorporateMemberRemoved,
            AuditEntityTypes.Corporate,
            corporateId,
            $"Corporate user {member.Email} removed.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CorporateMemberResponse>.Ok(CorporateMemberResponse.From(member, invitationPending: false));
    }

    /// <summary>Resends the invitation: a fresh unusable hash and a fresh set-password requirement.</summary>
    public async Task<Result<CorporateMemberResponse>> ResendInviteAsync(
        Guid corporateId,
        Guid proId,
        CancellationToken cancellationToken = default)
    {
        var member = await FindAsync(corporateId, proId, cancellationToken);

        if (member is null)
        {
            return Result<CorporateMemberResponse>.Fail(
                ErrorCodes.CorporateMemberNotFound, "No such user in this corporate.");
        }

        if (!member.IsActive)
        {
            return Result<CorporateMemberResponse>.Fail(AppError.Validation(
                "member", "A deactivated user cannot be re-invited; activate the user first."));
        }

        await _credentials.ReinviteAsync(member, cancellationToken);

        _audit.Record(
            UserAuditActions.CorporateMemberInvited,
            AuditEntityTypes.Corporate,
            corporateId,
            $"Corporate user {member.Email} re-invited.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CorporateMemberResponse>.Ok(CorporateMemberResponse.From(member, invitationPending: true));
    }

    private Task<Pro?> FindAsync(Guid corporateId, Guid proId, CancellationToken cancellationToken) =>
        _db.Pros.FirstOrDefaultAsync(pro => pro.Id == proId && pro.CorporateId == corporateId, cancellationToken);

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