using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>
/// Applicant sign-in is two steps, always: the password proves the credential, the one-time code proves the
/// mailbox, and only the second step mints a token. The password is never exchanged for a token on its own, so
/// a stolen password without the mailbox is not enough.
/// </summary>
public sealed class ApplicantAuthentication
{
    private const string InvalidCredentialsMessage = "The client, email or password is incorrect.";

    /// <summary>Verified against when no credential exists, so the miss costs the same as the hit.</summary>
    private static readonly string TimingDecoyHash = PasswordHasher.Hash("optimafy-timing-decoy-applicant");

    private readonly OptimumCoreDbContext _db;
    private readonly ApplicantCredentials _credentials;
    private readonly ApplicantDirectory _directory;
    private readonly ApplicantProfiles _profiles;
    private readonly ApplicantNotifications _notifications;
    private readonly OtpChallenges _otp;
    private readonly AuthSessions _sessions;
    private readonly TokenService _tokens;
    private readonly ISystemClock _clock;
    private readonly ILogger<ApplicantAuthentication> _logger;
    private readonly AuthOptions _options;

    public ApplicantAuthentication(
        OptimumCoreDbContext db,
        ApplicantCredentials credentials,
        ApplicantDirectory directory,
        ApplicantProfiles profiles,
        ApplicantNotifications notifications,
        OtpChallenges otp,
        AuthSessions sessions,
        TokenService tokens,
        ISystemClock clock,
        ILogger<ApplicantAuthentication> logger,
        IOptions<AuthOptions> options)
    {
        _db = db;
        _credentials = credentials;
        _directory = directory;
        _profiles = profiles;
        _notifications = notifications;
        _otp = otp;
        _sessions = sessions;
        _tokens = tokens;
        _clock = clock;
        _logger = logger;
        _options = options.Value;
    }

    /// <summary>Step one: the password is verified and a one-time code is sent to the applicant's mailbox.</summary>
    public async Task<Result<ApplicantChallengeResponse>> SignInAsync(
        ApplicantSignInRequest request,
        CancellationToken cancellationToken = default)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.CustomerId))
        {
            errors["customerId"] = ["A client (customer) code is required."];
        }

        if (string.IsNullOrWhiteSpace(request.Email))
        {
            errors["email"] = ["An email is required."];
        }

        if (string.IsNullOrWhiteSpace(request.Password))
        {
            errors["password"] = ["A password is required."];
        }

        if (errors.Count > 0)
        {
            return Result<ApplicantChallengeResponse>.Fail(AppError.Validation(errors));
        }

        var wantsDevOtp = request.IsDev == 1;

        if (wantsDevOtp && !_options.AllowDevOtpResponse)
        {
            return Result<ApplicantChallengeResponse>.Fail(ErrorCodes.DevOtpNotEnabled,
                "This host does not return one-time codes. Set OptimumCore:Auth:AllowDevOtpResponse "
                + "to true on a development host and send isDev: 1 again.");
        }

        var credential = await _credentials.FindCredentialAsync(
            request.CustomerId!, request.Email!, cancellationToken);
        var now = _clock.UtcNow;

        if (credential is null)
        {
            PasswordHasher.Verify(request.Password!, TimingDecoyHash);

            return Invalid();
        }

        if (credential.IsLocked(now))
        {
            return Result<ApplicantChallengeResponse>.Fail(ErrorCodes.AccountLocked,
                $"Too many failed sign-in attempts. Try again after {credential.LockedUntil:u}.");
        }

        if (!credential.IsActive)
        {
            return Result<ApplicantChallengeResponse>.Fail(ErrorCodes.AccountInactive, "This account is deactivated.");
        }

        if (!PasswordHasher.Verify(request.Password!, credential.PasswordHash))
        {
            credential.RecordFailure(now, _options.MaxFailedAttempts, _options.LockoutDuration);

            await SaveBookkeepingAsync(cancellationToken);

            return Invalid();
        }

        var applicant = await _credentials.FindByIdAsync(credential.SubjectId, cancellationToken);
        var client = applicant?.CustomerId is { } customerId
            ? await _directory.FindClientAsync(customerId, cancellationToken)
            : null;

        if (applicant is null || !applicant.IsActive)
        {
            return Result<ApplicantChallengeResponse>.Fail(ErrorCodes.AccountInactive,
                "This account is deactivated. Contact your client administrator.");
        }

        if (client is null || !client.IsActive)
        {
            return Result<ApplicantChallengeResponse>.Fail(ErrorCodes.AccountInactive,
                "The client this account belongs to is deactivated.");
        }

        if (PasswordHasher.NeedsRehash(credential.PasswordHash))
        {
            credential.UpgradeHash(PasswordHasher.Hash(request.Password!));
        }

        credential.RecordSuccess(now);

        await SaveBookkeepingAsync(cancellationToken);

        var issued = await _otp.IssueAsync(UserType.Applicant, applicant.Id, OtpPurpose.SignIn, cancellationToken);

        _notifications.OtpIssued(applicant, issued.Code, issued.ExpiresInSeconds, "sign-in");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ApplicantChallengeResponse>.Ok(new ApplicantChallengeResponse(
            issued.ChallengeId,
            issued.ExpiresAt,
            issued.ExpiresInSeconds,
            "sign-in",
            credential.MustSetPassword)
        {
            Otp = wantsDevOtp ? issued : null,
        });
    }

    /// <summary>Step two: the code is redeemed for the token and the landing page the portal shows after sign-in.</summary>
    public async Task<Result<ApplicantSessionResponse>> VerifyOtpAsync(
        VerifyOtpRequest request,
        CancellationToken cancellationToken = default)
    {
        var redeemed = await _otp.RedeemAsync(request.ChallengeId, request.Otp, OtpPurpose.SignIn, cancellationToken);

        if (redeemed.IsFailure)
        {
            return Result<ApplicantSessionResponse>.Fail(redeemed.Error!);
        }

        var subject = redeemed.Value;

        // A code issued for a staff sign-in must never open an applicant session.
        if (subject.UserType != UserType.Applicant)
        {
            return Result<ApplicantSessionResponse>.Fail(ErrorCodes.OtpInvalid, "The one-time code is not valid.");
        }

        var applicant = await _credentials.FindByIdAsync(subject.SubjectId, cancellationToken);

        if (applicant is null || !applicant.IsActive)
        {
            return Result<ApplicantSessionResponse>.Fail(ErrorCodes.AccountInactive,
                "This account is deactivated. Contact your client administrator.");
        }

        var credential = await _credentials.FindCredentialForApplicantAsync(applicant.Id, cancellationToken);
        var grant = await _sessions.StartAsync(UserType.Applicant, applicant.Id, cancellationToken);
        var token = _tokens.Issue(
            UserType.Applicant,
            applicant.Id,
            applicant.FullName,
            [Roles.Applicant],
            [],
            CaseActor.Applicant,
            customerId: applicant.CustomerId);

        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "Applicant {ApplicantId} signed in for client {CustomerId}.", applicant.Id, applicant.CustomerId);

        var dashboard = await _profiles.ComposeAsync(applicant, cancellationToken);

        return Result<ApplicantSessionResponse>.Ok(new ApplicantSessionResponse(
            token.AccessToken,
            token.TokenType,
            token.ExpiresAt,
            new ApplicantSessionUser(
                applicant.Id,
                applicant.CustomerId ?? string.Empty,
                applicant.Email,
                applicant.FullName,
                [Roles.Applicant]),
            grant.SessionId,
            grant.RefreshToken,
            grant.RefreshExpiresAt,
            credential?.MustSetPassword ?? false,
            dashboard));
    }

    /// <summary>
    /// Persists the failure counter / last-seen stamp; a concurrent sign-in can collide on the credential's
    /// rowversion, and losing that race must not turn a plain 401 into a 409 the form cannot explain.
    /// </summary>
    private async Task SaveBookkeepingAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            _logger.LogInformation(
                "Sign-in bookkeeping was superseded by a concurrent sign-in for the same applicant credential.");

            _db.ChangeTracker.Clear();
        }
    }

    private static Result<ApplicantChallengeResponse> Invalid() =>
        Result<ApplicantChallengeResponse>.Fail(ErrorCodes.InvalidCredentials, InvalidCredentialsMessage);
}
