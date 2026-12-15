using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>
/// Applicant password change and reset, both through a one-time code: the code is the proof of the mailbox, so
/// a password is never replaced on the strength of a bearer token alone (a stolen session could otherwise lock
/// the owner out for good). The change flow additionally proves the current password; the forgot flow cannot,
/// which is why both end at the same confirm route after the code has been redeemed.
/// </summary>
public sealed class ApplicantPasswords
{
    private readonly OptimumCoreDbContext _db;
    private readonly ApplicantCredentials _credentials;
    private readonly OtpChallenges _otp;
    private readonly AuthSessions _sessions;
    private readonly ApplicantNotifications _notifications;
    private readonly UserAuditLog _audit;
    private readonly ISystemClock _clock;
    private readonly AuthOptions _options;

    public ApplicantPasswords(
        OptimumCoreDbContext db,
        ApplicantCredentials credentials,
        OtpChallenges otp,
        AuthSessions sessions,
        ApplicantNotifications notifications,
        UserAuditLog audit,
        ISystemClock clock,
        IOptions<AuthOptions> options)
    {
        _db = db;
        _credentials = credentials;
        _otp = otp;
        _sessions = sessions;
        _notifications = notifications;
        _audit = audit;
        _clock = clock;
        _options = options.Value;
    }

    /// <summary>Signed in: the current password is proven, then a code goes to the mailbox.</summary>
    public async Task<Result<ApplicantChallengeResponse>> RequestChangeAsync(
        Guid applicantId,
        ApplicantPasswordChangeRequest request,
        CancellationToken cancellationToken = default)
    {
        var wantsDevOtp = request.IsDev == 1;

        if (wantsDevOtp && !_options.AllowDevOtpResponse)
        {
            return DevOtpDisabled();
        }

        if (string.IsNullOrWhiteSpace(request.CurrentPassword))
        {
            return Result<ApplicantChallengeResponse>.Fail(
                AppError.Validation("currentPassword", "The current password is required."));
        }

        var applicant = await _credentials.FindByIdAsync(applicantId, cancellationToken);

        if (applicant is null || !applicant.IsActive)
        {
            return Inactive();
        }

        var credential = await _credentials.FindCredentialForApplicantAsync(applicant.Id, cancellationToken);

        if (credential is null || !credential.IsActive || !PasswordHasher.Verify(request.CurrentPassword, credential.PasswordHash))
        {
            return Result<ApplicantChallengeResponse>.Fail(
                ErrorCodes.CurrentPasswordInvalid, "The current password is not correct.");
        }

        return await IssueAsync(applicant, "password-change", wantsDevOtp, cancellationToken);
    }

    /// <summary>Forgotten: the customer and email name the account, and a code goes to its mailbox.</summary>
    public async Task<Result<ApplicantChallengeResponse>> RequestResetAsync(
        ApplicantForgotPasswordRequest request,
        CancellationToken cancellationToken = default)
    {
        var wantsDevOtp = request.IsDev == 1;

        if (wantsDevOtp && !_options.AllowDevOtpResponse)
        {
            return DevOtpDisabled();
        }

        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.CustomerId))
        {
            errors["customerId"] = ["A client (customer) code is required."];
        }

        if (string.IsNullOrWhiteSpace(request.Email))
        {
            errors["email"] = ["An email is required."];
        }

        if (errors.Count > 0)
        {
            return Result<ApplicantChallengeResponse>.Fail(AppError.Validation(errors));
        }

        var applicant = await _credentials.FindByEmailAsync(request.CustomerId!, request.Email!, cancellationToken);

        if (applicant is null)
        {
            return Result<ApplicantChallengeResponse>.Fail(ErrorCodes.ApplicantNotFound,
                "No applicant account matches that client and email.");
        }

        if (!applicant.IsActive)
        {
            return Inactive();
        }

        return await IssueAsync(applicant, "password-reset", wantsDevOtp, cancellationToken);
    }

    /// <summary>
    /// Ends either flow: the code is redeemed for the account it was issued to, the password is replaced, every
    /// session that account had is revoked (a password change is exactly when a stolen token stops working), and
    /// the change is audited and announced.
    /// </summary>
    public async Task<Result<ApplicantPasswordChangedResponse>> ConfirmAsync(
        ApplicantPasswordConfirmRequest request,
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
            return Result<ApplicantPasswordChangedResponse>.Fail(AppError.Validation(errors));
        }

        if (request.ConfirmPassword is not null
            && !string.Equals(request.ConfirmPassword, request.NewPassword, StringComparison.Ordinal))
        {
            return Result<ApplicantPasswordChangedResponse>.Fail(
                ErrorCodes.PasswordMismatch, "The confirmation does not match the new password.");
        }

        // The policy is judged before the code is redeemed: a weak password must not burn a valid challenge.
        if (_credentials.CheckPassword(request.NewPassword) is { } policyError)
        {
            return Result<ApplicantPasswordChangedResponse>.Fail(policyError);
        }

        var redeemed = await _otp.RedeemAsync(
            request.ChallengeId, request.Otp, OtpPurpose.PasswordReset, cancellationToken);

        if (redeemed.IsFailure)
        {
            return Result<ApplicantPasswordChangedResponse>.Fail(redeemed.Error!);
        }

        if (redeemed.Value.UserType != UserType.Applicant)
        {
            return Result<ApplicantPasswordChangedResponse>.Fail(
                ErrorCodes.OtpInvalid, "The one-time code is not valid.");
        }

        var applicant = await _credentials.FindByIdAsync(redeemed.Value.SubjectId, cancellationToken);

        if (applicant is null || !applicant.IsActive)
        {
            return Result<ApplicantPasswordChangedResponse>.Fail(
                ErrorCodes.ApplicantInactive, "This account is deactivated. Contact your client administrator.");
        }

        var now = _clock.UtcNow;

        await _credentials.CreateAsync(applicant, request.NewPassword!, mustChangePassword: false, cancellationToken);
        var revoked = await _sessions.RevokeAllAsync(
            UserType.Applicant, applicant.Id, "password-changed", cancellationToken);

        _audit.RecordFor(
            applicant.Id,
            applicant.FullName,
            UserAuditActions.ApplicantPasswordChanged,
            AuditEntityTypes.Applicant,
            applicant.Id,
            $"Applicant {applicant.Email} changed their password; {revoked} live session(s) revoked.");

        _notifications.PasswordChanged(applicant);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ApplicantPasswordChangedResponse>.Ok(
            new ApplicantPasswordChangedResponse(applicant.Id, now, revoked));
    }

    private async Task<Result<ApplicantChallengeResponse>> IssueAsync(
        Applicant applicant,
        string purpose,
        bool wantsDevOtp,
        CancellationToken cancellationToken)
    {
        var issued = await _otp.IssueAsync(
            UserType.Applicant, applicant.Id, OtpPurpose.PasswordReset, cancellationToken);

        _notifications.OtpIssued(applicant, issued.Code, issued.ExpiresInSeconds, purpose);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ApplicantChallengeResponse>.Ok(new ApplicantChallengeResponse(
            issued.ChallengeId, issued.ExpiresAt, issued.ExpiresInSeconds, purpose)
        {
            Otp = wantsDevOtp ? issued : null,
        });
    }

    private static Result<ApplicantChallengeResponse> DevOtpDisabled() =>
        Result<ApplicantChallengeResponse>.Fail(ErrorCodes.DevOtpNotEnabled,
            "This host does not return one-time codes. Set OptimumCore:Auth:AllowDevOtpResponse "
            + "to true on a development host and send isDev: 1 again.");

    private static Result<ApplicantChallengeResponse> Inactive() =>
        Result<ApplicantChallengeResponse>.Fail(ErrorCodes.ApplicantInactive,
            "This account is deactivated. Contact your client administrator.");
}
