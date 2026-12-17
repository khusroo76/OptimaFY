using System.Text.Json.Serialization;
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

namespace OptimaFY.OptimumCore.Application.Corporates;

/// <summary>The corporate sign-in form: the email the user registered with and the password they chose.</summary>
public sealed record CorporateSignInRequest(string? Email, string? Password, int? IsDev = null);

public sealed record CorporateChallengeResponse(
    string ChallengeId,
    DateTimeOffset ExpiresAt,
    int ExpiresInSeconds,
    string Purpose)
{
    /// <summary>Set only for a caller that asked with <c>isDev: 1</c> on a host that allows the echo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IssuedOtp? Otp { get; init; }
}

/// <summary>Who the corporate token was minted for; the shape the portal reads from <c>data.user</c>.</summary>
public sealed record CorporateSignInUser(
    Guid UserId,
    Guid CorporateId,
    string CorporateCode,
    string CorporateName,
    string Email,
    string FullName,
    string ReviewStatus,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions);

public sealed record CorporateSessionResponse(
    string AccessToken,
    string TokenType,
    DateTimeOffset ExpiresAt,
    CorporateSignInUser User,
    string SessionId,
    string RefreshToken,
    DateTimeOffset RefreshExpiresAt,
    CorporateProfileResponse Profile);

/// <summary>
/// Corporate sign-in is the same two steps the applicant portal uses: the password proves the credential and
/// the one-time code sent to the mailbox proves the mailbox, and only the second step mints a token. A
/// corporate that is Pending may sign in and see its status; a Suspended or Rejected one may not trade.
/// </summary>
public sealed class CorporateAuthentication
{
    private const string InvalidCredentialsMessage = "The email or password is incorrect.";

    /// <summary>Verified against when no credential exists, so the miss costs the same as the hit.</summary>
    private static readonly string TimingDecoyHash = PasswordHasher.Hash("optimafy-timing-decoy-corporate");

    private readonly OptimumCoreDbContext _db;
    private readonly CorporateCredentials _credentials;
    private readonly CorporateNotifications _notifications;
    private readonly CorporateProfiles _profiles;
    private readonly OtpChallenges _otp;
    private readonly AuthSessions _sessions;
    private readonly TokenService _tokens;
    private readonly ISystemClock _clock;
    private readonly ILogger<CorporateAuthentication> _logger;
    private readonly AuthOptions _options;

    public CorporateAuthentication(
        OptimumCoreDbContext db,
        CorporateCredentials credentials,
        CorporateNotifications notifications,
        CorporateProfiles profiles,
        OtpChallenges otp,
        AuthSessions sessions,
        TokenService tokens,
        ISystemClock clock,
        ILogger<CorporateAuthentication> logger,
        IOptions<AuthOptions> options)
    {
        _db = db;
        _credentials = credentials;
        _notifications = notifications;
        _profiles = profiles;
        _otp = otp;
        _sessions = sessions;
        _tokens = tokens;
        _clock = clock;
        _logger = logger;
        _options = options.Value;
    }

    public async Task<Result<CorporateChallengeResponse>> SignInAsync(
        CorporateSignInRequest request,
        CancellationToken cancellationToken = default)
    {
        var errors = new Dictionary<string, string[]>();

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
            return Result<CorporateChallengeResponse>.Fail(AppError.Validation(errors));
        }

        var wantsDevOtp = request.IsDev == 1;

        if (wantsDevOtp && !_options.AllowDevOtpResponse)
        {
            return Result<CorporateChallengeResponse>.Fail(ErrorCodes.DevOtpNotEnabled,
                "This host does not return one-time codes. Set OptimumCore:Auth:AllowDevOtpResponse "
                + "to true on a development host and send isDev: 1 again.");
        }

        var email = Corporate.NormaliseEmail(request.Email);
        var credential = await _credentials.FindCredentialAsync(email, cancellationToken);
        var now = _clock.UtcNow;

        if (credential is null)
        {
            PasswordHasher.Verify(request.Password!, TimingDecoyHash);

            return Invalid();
        }

        if (credential.IsLocked(now))
        {
            return Result<CorporateChallengeResponse>.Fail(ErrorCodes.AccountLocked,
                $"Too many failed sign-in attempts. Try again after {credential.LockedUntil:u}.");
        }

        if (!credential.IsActive)
        {
            return Result<CorporateChallengeResponse>.Fail(ErrorCodes.AccountInactive, "This account is deactivated.");
        }

        if (!PasswordHasher.Verify(request.Password!, credential.PasswordHash))
        {
            credential.RecordFailure(now, _options.MaxFailedAttempts, _options.LockoutDuration);

            await SaveBookkeepingAsync(cancellationToken);

            return Invalid();
        }

        var (user, corporate) = await ResolveAsync(credential.SubjectId, cancellationToken);

        if (user is null || !user.IsActive || corporate is null)
        {
            return Result<CorporateChallengeResponse>.Fail(ErrorCodes.AccountInactive,
                "This account is deactivated. Contact your corporate administrator.");
        }

        if (corporate.ReviewStatus is CorporateReviewStatus.Suspended or CorporateReviewStatus.Rejected)
        {
            return Result<CorporateChallengeResponse>.Fail(ErrorCodes.CorporateNotActive,
                $"Corporate '{corporate.CorporateName}' is {CorporateReviewStatuses.ToCode(corporate.ReviewStatus)}.");
        }

        if (PasswordHasher.NeedsRehash(credential.PasswordHash))
        {
            credential.UpgradeHash(PasswordHasher.Hash(request.Password!));
        }

        credential.RecordSuccess(now);

        await SaveBookkeepingAsync(cancellationToken);

        var issued = await _otp.IssueAsync(UserType.Pro, user.Id, OtpPurpose.SignIn, cancellationToken);

        _notifications.OtpIssued(user, issued.Code, issued.ExpiresInSeconds, "sign-in");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CorporateChallengeResponse>.Ok(new CorporateChallengeResponse(
            issued.ChallengeId,
            issued.ExpiresAt,
            issued.ExpiresInSeconds,
            "sign-in")
        {
            Otp = wantsDevOtp ? issued : null,
        });
    }

    /// <summary>Step two: the code is redeemed for the token and the corporate profile the portal lands on.</summary>
    public async Task<Result<CorporateSessionResponse>> VerifyOtpAsync(
        VerifyOtpRequest request,
        CancellationToken cancellationToken = default)
    {
        var redeemed = await _otp.RedeemAsync(request.ChallengeId, request.Otp, OtpPurpose.SignIn, cancellationToken);

        if (redeemed.IsFailure)
        {
            return Result<CorporateSessionResponse>.Fail(redeemed.Error!);
        }

        var subject = redeemed.Value;

        // A code issued for a staff or applicant sign-in must never open a corporate session.
        if (subject.UserType != UserType.Pro)
        {
            return Result<CorporateSessionResponse>.Fail(ErrorCodes.OtpInvalid, "The one-time code is not valid.");
        }

        var (user, corporate) = await ResolveAsync(subject.SubjectId, cancellationToken);

        if (user is null || !user.IsActive || corporate is null)
        {
            return Result<CorporateSessionResponse>.Fail(ErrorCodes.AccountInactive,
                "This account is deactivated. Contact your corporate administrator.");
        }

        if (corporate.ReviewStatus is CorporateReviewStatus.Suspended or CorporateReviewStatus.Rejected)
        {
            return Result<CorporateSessionResponse>.Fail(ErrorCodes.CorporateNotActive,
                $"Corporate '{corporate.CorporateName}' is {CorporateReviewStatuses.ToCode(corporate.ReviewStatus)}.");
        }

        var grant = await _sessions.StartAsync(UserType.Pro, user.Id, cancellationToken);
        var token = _tokens.Issue(
            UserType.Pro,
            user.Id,
            user.FullName,
            [Roles.Pro],
            [],
            CaseActor.Pro,
            corporatePermissions: user.PermissionCodes());

        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "Corporate user {ProId} of corporate {CorporateCode} signed in.", user.Id, corporate.CorporateCode);

        return Result<CorporateSessionResponse>.Ok(new CorporateSessionResponse(
            token.AccessToken,
            token.TokenType,
            token.ExpiresAt,
            ComposeUser(user, corporate),
            grant.SessionId,
            grant.RefreshToken,
            grant.RefreshExpiresAt,
            await _profiles.ComposeAsync(corporate, cancellationToken)));
    }

    /// <summary>The claims a corporate token carries, for a session that was rotated rather than just opened.</summary>
    public static CorporateSignInUser ComposeUser(Pro user, Corporate corporate) => new(
        user.Id,
        corporate.Id,
        corporate.CorporateCode,
        corporate.CorporateName,
        user.Email,
        user.FullName,
        CorporateReviewStatuses.ToCode(corporate.ReviewStatus),
        [Roles.Pro],
        user.PermissionCodes());

    /// <summary>The corporate user and the corporate it belongs to; both null when the user is not a member.</summary>
    public async Task<(Pro? User, Corporate? Corporate)> ResolveAsync(
        Guid proId,
        CancellationToken cancellationToken = default)
    {
        var user = await _credentials.FindByIdAsync(proId, cancellationToken);

        if (user?.CorporateId is not { } corporateId)
        {
            return (user, null);
        }

        var corporate = await _db.Corporates.FirstOrDefaultAsync(
            item => item.Id == corporateId, cancellationToken);

        return (user, corporate);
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
                "Sign-in bookkeeping was superseded by a concurrent sign-in for the same corporate credential.");

            _db.ChangeTracker.Clear();
        }
    }

    private static Result<CorporateChallengeResponse> Invalid() =>
        Result<CorporateChallengeResponse>.Fail(ErrorCodes.InvalidCredentials, InvalidCredentialsMessage);
}
