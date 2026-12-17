using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Corporates;

/// <summary>
/// A corporate user's sign-in identity in one place: the credential lives under <c>userType = Pro</c> keyed by
/// the user's email (Q20), the password is judged by the same policy as every other password on the platform,
/// and an invited user gets an unusable hash until they set their own.
/// </summary>
public sealed class CorporateCredentials
{
    private readonly OptimumCoreDbContext _db;
    private readonly CredentialStore _credentials;
    private readonly ISystemClock _clock;
    private readonly AuthOptions _options;

    public CorporateCredentials(
        OptimumCoreDbContext db,
        CredentialStore credentials,
        ISystemClock clock,
        IOptions<AuthOptions> options)
    {
        _db = db;
        _credentials = credentials;
        _clock = clock;
        _options = options.Value;
    }

    /// <summary>
    /// True when the mailbox already belongs to a staff member or a PRO (a corporate user is a PRO), so the
    /// same mailbox cannot resolve to two principals.
    /// </summary>
    public async Task<bool> EmailTakenAsync(string email, CancellationToken cancellationToken = default)
    {
        var normalised = Corporate.NormaliseEmail(email);

        return await _db.Agents.AnyAsync(agent => agent.Email == normalised, cancellationToken)
            || await _db.Pros.AnyAsync(pro => pro.Email == normalised, cancellationToken);
    }

    /// <summary>Null when the password satisfies the policy, otherwise the rule-per-violation error the form shows.</summary>
    public AppError? CheckPassword(string? password, string field = "password")
    {
        var violations = PasswordPolicy.Evaluate(password, _options.Password);

        if (violations.Count == 0)
        {
            return null;
        }

        return AppError.Rules(
            ErrorCodes.PasswordPolicy,
            "The password does not meet the password policy.",
            field,
            violations.Select(violation => (violation.Code, violation.Message)).ToArray());
    }

    /// <summary>Creates or replaces the password of a corporate user; the identifier is the user's email.</summary>
    public Task<CoreCredential> SetPasswordAsync(
        Pro pro,
        string password,
        CancellationToken cancellationToken = default) =>
        _credentials.SetPasswordAsync(UserType.Pro, pro.Id, pro.Email, password, cancellationToken);

    /// <summary>Invites a user: the credential exists, but no password opens it until first-login sets one.</summary>
    public Task<CoreCredential> InviteAsync(Pro pro, CancellationToken cancellationToken = default) =>
        _credentials.InviteAsync(UserType.Pro, pro.Id, pro.Email, cancellationToken);

    /// <summary>Re-issues an invitation, dropping whatever hash an earlier invitation left behind.</summary>
    public async Task<CoreCredential> ReinviteAsync(Pro pro, CancellationToken cancellationToken = default)
    {
        var credential = await _credentials.FindForSubjectAsync(UserType.Pro, pro.Id, cancellationToken);

        if (credential is null)
        {
            return await _credentials.InviteAsync(UserType.Pro, pro.Id, pro.Email, cancellationToken);
        }

        credential.SetPassword(PasswordHasher.Hash(Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")), _clock.UtcNow);
        credential.RequirePasswordChange(_clock.UtcNow);
        credential.Reactivate();

        return credential;
    }

    public Task<CoreCredential?> FindCredentialAsync(string email, CancellationToken cancellationToken = default) =>
        _credentials.FindAsync(UserType.Pro, email, cancellationToken);

    public Task<CoreCredential?> FindCredentialForUserAsync(
        Guid proId,
        CancellationToken cancellationToken = default) =>
        _credentials.FindForSubjectAsync(UserType.Pro, proId, cancellationToken);

    public Task<Pro?> FindByIdAsync(Guid proId, CancellationToken cancellationToken = default) =>
        _db.Pros.FirstOrDefaultAsync(pro => pro.Id == proId, cancellationToken);
}
