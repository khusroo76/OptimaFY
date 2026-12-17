using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Corporates;

/// <summary>Change password while signed in: the current password is proven before a code is issued.</summary>
public sealed record CorporatePasswordChangeRequest(string? CurrentPassword = null, int? IsDev = null);

/// <summary>
/// Forgotten password - and the way an invited user sets a first password: the email names the account and a
/// code goes to its mailbox.
/// </summary>
public sealed record CorporateForgotPasswordRequest(string? Email = null, int? IsDev = null);

public sealed record CorporatePasswordConfirmRequest(
    string? ChallengeId = null,
    string? Otp = null,
    string? NewPassword = null,
    string? ConfirmPassword = null);

public sealed record CorporatePasswordChangedResponse(
    Guid ProId,
    Guid CorporateId,
    DateTimeOffset ChangedAt,
    int SessionsRevoked);

/// <summary>
/// Corporate password change and reset, both through a one-time code sent to the user's mailbox: the code is
/// the proof of the mailbox, so a password is never replaced on the strength of a bearer token alone. The
/// change flow additionally proves the current password; an invited user - whose credential no password opens -
/// sets the first one through the forgot flow. A Suspended or Rejected corporate cannot replace a password.
/// </summary>
public sealed class CorporatePasswords
{
    private readonly OptimumCoreDbContext _db;
    private readonly CorporateCredentials _credentials;
    private readonly CorporateAuthentication _authentication;
    private readonly OtpChallenges _otp;
    private readonly AuthSessions _sessions;
    private readonly CorporateNotifications _notifications;
    private readonly UserAuditLog _audit;
    private readonly ISystemClock _clock;
    private readonly AuthOptions _options;

    public CorporatePasswords(
        OptimumCoreDbContext db,
        CorporateCredentials credentials,
        CorporateAuthentication authentication,
        OtpChallenges otp,
        AuthSessions sessions,
        CorporateNotifications notifications,
        UserAuditLog audit,
        ISystemClock clock,
        IOptions<AuthOptions> options)
    {
        _db = db;
        _credentials = credentials;
        _authentication = authentication;
        _otp = otp;
        _sessions = sessions;
        _notifications = notifications;
        _audit = audit;
        _clock = clock;
        _options = options.Value;
    }

    /// <summary>Signed in: the current password is proven, then a code goes to the mailbox.</summary>
    public async Task<Result<CorporateChallengeResponse>> RequestChangeAsync(
        Guid proId,
        CorporatePasswordChangeRequest request,
        CancellationToken cancellationToken = default)
    {
        var wantsDevOtp = request.IsDev == 1;

        if (wantsDevOtp && !_options.AllowDevOtpResponse)
        {
            return Result<CorporateChallengeResponse>.Fail(DevOtpDisabled());
        }

        if (string.IsNullOrWhiteSpace(request.CurrentPassword))
        {
            return Result<CorporateChallengeResponse>.Fail(
                AppError.Validation("currentPassword", "The current password is required."));
        }

        var (user, corporate) = await _authentication.ResolveAsync(proId, cancellationToken);

        if (user is null || !user.IsActive || corporate is null)
        {
            return Result<CorporateChallengeResponse>.Fail(InactiveError());
        }

        if (corporate.ReviewStatus is CorporateReviewStatus.Suspended or CorporateReviewStatus.Rejected)
        {
            return Result<CorporateChallengeResponse>.Fail(NotActiveError(corporate));
        }

        var credential = await _credentials.FindCredentialForUserAsync(user.Id, cancellationToken);

        if (credential is null
            || !credential.IsActive
            || !PasswordHasher.Verify(request.CurrentPassword, credential.PasswordHash))
        {
            return Result<CorporateChallengeResponse>.Fail(
                ErrorCodes.CurrentPasswordInvalid, "The current password is not correct.");
        }

        return await IssueAsync(user, "password-change", wantsDevOtp, cancellationToken);
    }

    /// <summary>Forgotten: the email names the account, and a code goes to its mailbox.</summary>
    public async Task<Result<CorporateChallengeResponse>> RequestResetAsync(
        CorporateForgotPasswordRequest request,
        CancellationToken cancellationToken = default)
    {
        var wantsDevOtp = request.IsDev == 1;

        if (wantsDevOtp && !_options.AllowDevOtpResponse)
        {
            return Result<CorporateChallengeResponse>.Fail(DevOtpDisabled());
        }

        if (string.IsNullOrWhiteSpace(request.Email))
        {
            return Result<CorporateChallengeResponse>.Fail(
                AppError.Validation("email", "An email is required."));
        }

        var credential = await _credentials.FindCredentialAsync(
            Corporate.NormaliseEmail(request.Email), cancellationToken);

        if (credential is null)
        {
            return Result<CorporateChallengeResponse>.Fail(
                ErrorCodes.CorporateUserNotFound, "No corporate user matches that email.");
        }

        if (!credential.IsActive)
        {
            return Result<CorporateChallengeResponse>.Fail(
                ErrorCodes.AccountInactive, "This account is deactivated. Contact your corporate administrator.");
        }

        var (user, corporate) = await _authentication.ResolveAsync(credential.SubjectId, cancellationToken);

        if (user is null || !user.IsActive || corporate is null)
        {
            return Result<CorporateChallengeResponse>.Fail(InactiveError());
        }

        if (corporate.ReviewStatus is CorporateReviewStatus.Suspended or CorporateReviewStatus.Rejected)
        {
            return Result<CorporateChallengeResponse>.Fail(NotActiveError(corporate));
        }

        return await IssueAsync(user, "password-reset", wantsDevOtp, cancellationToken);
    }

    /// <summary>
    /// Ends either flow: the code is redeemed for the account it was issued to, the password is replaced, every
    /// session the user had is revoked (a password change is exactly when a stolen token stops working), and the
    /// change is audited and announced.
    /// </summary>
    public async Task<Result<CorporatePasswordChangedResponse>> ConfirmAsync(
        CorporatePasswordConfirmRequest request,
        CancellationToken cancellationToken = default)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.ChallengeId))
        {
            errors["challengeId"] = ["A challenge id is required."];
        }

        if (string.IsNullOrWhiteSpace(request.Otp))
        {
            errors["otp"] = ["The one-time code is required."];
        }

        if (string.IsNullOrWhiteSpace(request.NewPassword))
        {
            errors["newPassword"] = ["A new password is required."];
        }

        if (errors.Count > 0)
        {
            return Result<CorporatePasswordChangedResponse>.Fail(AppError.Validation(errors));
        }

        if (request.ConfirmPassword is not null
            && !string.Equals(request.ConfirmPassword, request.NewPassword, StringComparison.Ordinal))
        {
            return Result<CorporatePasswordChangedResponse>.Fail(
                ErrorCodes.PasswordMismatch, "The confirmation does not match the new password.");
        }

        // The policy is judged before the code is redeemed: a weak password must not burn a valid challenge.
        if (_credentials.CheckPassword(request.NewPassword, "newPassword") is { } policyError)
        {
            return Result<CorporatePasswordChangedResponse>.Fail(policyError);
        }

        var redeemed = await _otp.RedeemAsync(
            request.ChallengeId, request.Otp, OtpPurpose.PasswordReset, cancellationToken);

        if (redeemed.IsFailure)
        {
            return Result<CorporatePasswordChangedResponse>.Fail(redeemed.Error!);
        }

        if (redeemed.Value.UserType != UserType.Pro)
        {
            return Result<CorporatePasswordChangedResponse>.Fail(
                ErrorCodes.OtpInvalid, "The one-time code is not valid.");
        }

        var (user, corporate) = await _authentication.ResolveAsync(redeemed.Value.SubjectId, cancellationToken);

        if (user is null || !user.IsActive || corporate is null)
        {
            return Result<CorporatePasswordChangedResponse>.Fail(InactiveError());
        }

        if (corporate.ReviewStatus is CorporateReviewStatus.Suspended or CorporateReviewStatus.Rejected)
        {
            return Result<CorporatePasswordChangedResponse>.Fail(NotActiveError(corporate));
        }

        var now = _clock.UtcNow;

        await _credentials.SetPasswordAsync(user, request.NewPassword!, cancellationToken);
        var revoked = await _sessions.RevokeAllAsync(
            UserType.Pro, user.Id, "password-changed", cancellationToken);

        _audit.RecordFor(
            user.Id,
            user.FullName,
            UserAuditActions.CorporatePasswordChanged,
            AuditEntityTypes.Corporate,
            corporate.Id,
            $"Corporate user {user.Email} changed their password; {revoked} live session(s) revoked.");

        _notifications.PasswordChanged(user);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CorporatePasswordChangedResponse>.Ok(
            new CorporatePasswordChangedResponse(user.Id, corporate.Id, now, revoked));
    }

    private async Task<Result<CorporateChallengeResponse>> IssueAsync(
        Pro user,
        string purpose,
        bool wantsDevOtp,
        CancellationToken cancellationToken)
    {
        var issued = await _otp.IssueAsync(UserType.Pro, user.Id, OtpPurpose.PasswordReset, cancellationToken);

        _notifications.OtpIssued(user, issued.Code, issued.ExpiresInSeconds, purpose);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CorporateChallengeResponse>.Ok(new CorporateChallengeResponse(
            issued.ChallengeId, issued.ExpiresAt, issued.ExpiresInSeconds, purpose)
        {
            Otp = wantsDevOtp ? issued : null,
        });
    }

    private static AppError DevOtpDisabled() => AppError.Create(ErrorCodes.DevOtpNotEnabled,
        "This host does not return one-time codes. Set OptimumCore:Auth:AllowDevOtpResponse "
        + "to true on a development host and send isDev: 1 again.");

    private static AppError InactiveError() => AppError.Create(ErrorCodes.AccountInactive,
        "This account is deactivated. Contact your corporate administrator.");

    private static AppError NotActiveError(Corporate corporate) => AppError.Create(ErrorCodes.CorporateNotActive,
        $"Corporate '{corporate.CorporateName}' is {CorporateReviewStatuses.ToCode(corporate.ReviewStatus)}.");
}

