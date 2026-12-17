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

namespace OptimaFY.OptimumCore.Application;

/// <summary>
/// The v1 sign-in body. <c>userType</c> is explicit because three identifier namespaces live side by
/// side; the server must not guess from the shape of the identifier. Every member is nullable so a
/// missing field answers 400 with the field named, never a 500 from model binding.
/// </summary>
/// <param name="IsDev">
/// <c>1</c> asks the host to echo the one-time code it just issued, for a front end that is being wired
/// up against a host with no SMS gateway. It is a hint, not an authority: the host must also enable
/// <see cref="AuthOptions.AllowDevOtpResponse"/>, and anything other than <c>1</c> is an ordinary
/// sign-in.
/// </param>
public sealed record LoginRequest(string? UserType, string? Identifier, string? Password, int? IsDev = null);

/// <summary>Who the token was minted for; the shape the SPA reads from <c>data.user</c>.</summary>
public sealed record SignInUser(
    Guid UserId,
    string UserType,
    bool IsSuperAdmin,
    string? EmployeeCode,
    string EmployeeName,
    IReadOnlyList<string> RoleCodes,
    IReadOnlyList<string> Permissions,
    Guid? OrgUnitId);

public sealed record SignInResult(
    string AccessToken,
    string TokenType,
    DateTimeOffset ExpiresAt,
    SignInUser User,
    string SessionId,
    string RefreshToken,
    DateTimeOffset RefreshExpiresAt)
{
    /// <summary>
    /// Set only when the caller asked with <c>isDev: 1</c> on a host that allows it. Omitted from the
    /// JSON entirely otherwise, so an ordinary sign-in response does not grow a field that could be
    /// mistaken for a second factor being delivered for free.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IssuedOtp? Otp { get; init; }
}

/// <summary>
/// Password sign-in for staff. An employee code alone is not a credential: this service is the only
/// path that turns an identifier plus a verified password into a token.
/// </summary>
/// <remarks>
/// Deliberate asymmetries, both so the sign-in form cannot be used to enumerate staff: an unknown
/// identifier and a wrong password answer with the same <c>invalid_credentials</c> code and message,
/// and an unknown identifier still pays for one hash verification so the response time gives nothing
/// away. <c>account_inactive</c> is only reachable after a correct password.
/// </remarks>
public sealed class PasswordSignIn
{
    private const string InvalidCredentialsMessage = "The identifier or password is incorrect.";

    /// <summary>Verified against when no credential exists, so the miss costs the same as the hit.</summary>
    private static readonly string TimingDecoyHash = PasswordHasher.Hash("optimafy-timing-decoy-credential");

    private readonly OptimumCoreDbContext _db;
    private readonly CredentialStore _credentials;
    private readonly TokenService _tokens;
    private readonly RoleCatalogService _roles;
    private readonly OtpChallenges _otp;
    private readonly AuthSessions _sessions;
    private readonly ISystemClock _clock;
    private readonly ILogger<PasswordSignIn> _logger;
    private readonly AuthOptions _options;

    public PasswordSignIn(
        OptimumCoreDbContext db,
        CredentialStore credentials,
        TokenService tokens,
        RoleCatalogService roles,
        OtpChallenges otp,
        AuthSessions sessions,
        ISystemClock clock,
        ILogger<PasswordSignIn> logger,
        IOptions<AuthOptions> options)
    {
        _db = db;
        _credentials = credentials;
        _tokens = tokens;
        _roles = roles;
        _otp = otp;
        _sessions = sessions;
        _clock = clock;
        _logger = logger;
        _options = options.Value;
    }

    public async Task<Result<SignInResult>> SignInAsync(
        LoginRequest request,
        CancellationToken cancellationToken = default)
    {
        var rawType = request.UserType?.Trim();

        if (string.IsNullOrWhiteSpace(rawType))
        {
            return Validation("userType", "A user type is required: Internal, Pro or Applicant.");
        }

        if (!Enum.TryParse<UserType>(rawType, ignoreCase: true, out var userType)
            || !Enum.IsDefined(userType))
        {
            return Validation("userType",
                $"Unknown user type '{rawType}'. Expected Internal, Pro or Applicant.");
        }

        if (string.IsNullOrWhiteSpace(request.Identifier))
        {
            return Validation("identifier", "An identifier is required.");
        }

        if (string.IsNullOrWhiteSpace(request.Password))
        {
            return Validation("password", "A password is required.");
        }

        // A user type with no password flow answers first: the dev flag is irrelevant to a principal
        // who cannot sign in at all, and "not built" is the more useful answer than "a setting is off".
        if (userType != UserType.Internal)
        {
            return Result<SignInResult>.Fail(ErrorCodes.NotImplemented,
                $"{userType} sign-in ships with the OTP challenge, which is not built yet. "
                + "Use POST /api/auth/applicant-token for applicants until it lands.");
        }

        // The dev echo is decided before any credential work: a host that does not expose codes must
        // not pay for a hash just to say no, and the answer must not depend on whether the password
        // happened to be right.
        var wantsDevOtp = request.IsDev == 1;

        if (wantsDevOtp && !_options.AllowDevOtpResponse)
        {
            return Result<SignInResult>.Fail(ErrorCodes.DevOtpNotEnabled,
                "This host does not return one-time codes. Set OptimumCore:Auth:AllowDevOtpResponse "
                + "to true on a development host and send isDev: 1 again.");
        }

        var credential = await _credentials.FindAsync(userType, request.Identifier, cancellationToken);
        var now = _clock.UtcNow;

        if (credential is null)
        {
            PasswordHasher.Verify(request.Password, TimingDecoyHash);

            return Result<SignInResult>.Fail(ErrorCodes.InvalidCredentials, InvalidCredentialsMessage);
        }

        if (credential.IsLocked(now))
        {
            return Result<SignInResult>.Fail(ErrorCodes.AccountLocked,
                $"Too many failed sign-in attempts. Try again after {credential.LockedUntil:u}.");
        }

        if (!credential.IsActive)
        {
            return Result<SignInResult>.Fail(ErrorCodes.AccountInactive, "This account is deactivated.");
        }

        if (!PasswordHasher.Verify(request.Password, credential.PasswordHash))
        {
            credential.RecordFailure(now, _options.MaxFailedAttempts, _options.LockoutDuration);

            await SaveBookkeepingAsync(cancellationToken);

            return Result<SignInResult>.Fail(ErrorCodes.InvalidCredentials, InvalidCredentialsMessage);
        }

        var agent = await _db.Agents
            .FirstOrDefaultAsync(item => item.Id == credential.SubjectId, cancellationToken);

        if (agent is null || !agent.IsActive)
        {
            return Result<SignInResult>.Fail(ErrorCodes.AccountInactive,
                "This account is deactivated. Contact an administrator.");
        }

        if (PasswordHasher.NeedsRehash(credential.PasswordHash))
        {
            credential.UpgradeHash(PasswordHasher.Hash(request.Password));
        }

        credential.RecordSuccess(now);

        await SaveBookkeepingAsync(cancellationToken);

        var signedIn = await IssueAsync(agent, cancellationToken);

        if (!wantsDevOtp)
        {
            return Result<SignInResult>.Ok(signedIn);
        }

        // Verification already succeeded, so the code is issued only for a real sign-in. A failed
        // attempt above never reaches this point.
        var issued = await _otp.IssueAsync(UserType.Internal, agent.Id, OtpPurpose.SignIn, cancellationToken);

        _logger.LogInformation(
            "Dev one-time code issued to {EmployeeCode}; OptimumCore:Auth:AllowDevOtpResponse is on.",
            agent.EmployeeCode);

        return Result<SignInResult>.Ok(signedIn with { Otp = issued });
    }

    /// <summary>
    /// The second step: exchange the challenge the sign-in returned for the token. The challenge is
    /// single-use and bound to the subject, so a code cannot be replayed or moved to another account.
    /// </summary>
    public async Task<Result<SignInResult>> VerifyOtpAsync(
        VerifyOtpRequest request,
        CancellationToken cancellationToken = default)
    {
        var redeemed = await _otp.RedeemAsync(request.ChallengeId, request.Otp, OtpPurpose.SignIn, cancellationToken);

        if (redeemed.IsFailure)
        {
            return Result<SignInResult>.Fail(redeemed.Error!);
        }

        var subject = redeemed.Value;

        if (subject.UserType != UserType.Internal)
        {
            return Result<SignInResult>.Fail(ErrorCodes.NotImplemented,
                $"{subject.UserType} two-step sign-in is not built yet.");
        }

        var agent = await _db.Agents
            .FirstOrDefaultAsync(item => item.Id == subject.SubjectId, cancellationToken);

        if (agent is null || !agent.IsActive)
        {
            return Result<SignInResult>.Fail(ErrorCodes.AccountInactive,
                "This account is deactivated. Contact an administrator.");
        }

        return Result<SignInResult>.Ok(await IssueAsync(agent, cancellationToken));
    }

    /// <summary>
    /// Persists the failure counter / last-seen stamp. Two sign-ins for the same principal can collide
    /// on the credential's <c>rowversion</c>; the verdict is already decided by then, so losing that
    /// race must not turn a plain 401 into a 409 the sign-in form cannot explain.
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
                "Sign-in bookkeeping was superseded by a concurrent sign-in for the same credential.");

            _db.ChangeTracker.Clear();
        }
    }

    /// <summary>
    /// Mints the pair for an already verified principal: the claims come from the roster and the role
    /// catalogue, never from the request body, and the session row commits with the sign-in it belongs to
    /// because a token issued without one could never be refreshed or revoked.
    /// </summary>
    public async Task<SignInResult> IssueAsync(Agent agent, CancellationToken cancellationToken = default)
    {
        var grant = await _sessions.StartAsync(UserType.Internal, agent.Id, cancellationToken);
        var signedIn = await ComposeAsync(agent, grant, cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);

        return signedIn;
    }

    /// <summary>
    /// Rebuilds the pair for a session that was just rotated. The rotation has already opened the new
    /// session, so this only refreshes the claims: a refresh must never add a second session row.
    /// </summary>
    public async Task<Result<SignInResult>> RefreshAsync(
        RefreshedSession rotated,
        CancellationToken cancellationToken = default)
    {
        // The applicant portal signs in through its own two-step flow but refreshes here, on the shared route.
        if (rotated.UserType == UserType.Applicant)
        {
            return await RefreshApplicantAsync(rotated, cancellationToken);
        }

        // The corporate portal also refreshes here: its users sign in through their own two-step flow, but the
        // session row they were given is rotated on the shared route.
        if (rotated.UserType == UserType.Pro)
        {
            return await RefreshCorporateAsync(rotated, cancellationToken);
        }

        // A guard rather than a flow: no standalone PRO sign-in exists, so no other session type can be minted.
        if (rotated.UserType != UserType.Internal)
        {
            return Result<SignInResult>.Fail(ErrorCodes.NotImplemented,
                $"{rotated.UserType} refresh ships with {rotated.UserType} sign-in, which is not built yet.");
        }

        var agent = await _db.Agents
            .FirstOrDefaultAsync(item => item.Id == rotated.SubjectId, cancellationToken);

        if (agent is null || !agent.IsActive)
        {
            return Result<SignInResult>.Fail(ErrorCodes.AccountInactive,
                "This account is deactivated. Contact an administrator.");
        }

        return Result<SignInResult>.Ok(await ComposeAsync(agent, rotated.Grant, cancellationToken));
    }

    /// <summary>
    /// Rebuilds the claims for a rotated corporate session: the PRO row is the record of truth for the name,
    /// the role is always <c>pro</c>, and a corporate that has been suspended or rejected in the meantime
    /// cannot refresh its way back in.
    /// </summary>
    private async Task<Result<SignInResult>> RefreshCorporateAsync(
        RefreshedSession rotated,
        CancellationToken cancellationToken)
    {
        var user = await _db.Pros
            .FirstOrDefaultAsync(item => item.Id == rotated.SubjectId, cancellationToken);

        var corporate = user?.CorporateId is { } corporateId
            ? await _db.Corporates.FirstOrDefaultAsync(item => item.Id == corporateId, cancellationToken)
            : null;

        if (user is null || !user.IsActive || corporate is null
            || corporate.ReviewStatus is CorporateReviewStatus.Suspended or CorporateReviewStatus.Rejected)
        {
            return Result<SignInResult>.Fail(ErrorCodes.AccountInactive,
                "This account is deactivated. Contact your corporate administrator.");
        }

        var token = _tokens.Issue(
            UserType.Pro,
            user.Id,
            user.FullName,
            [Roles.Pro],
            [],
            CaseActor.Pro,
            corporatePermissions: user.PermissionCodes());

        return Result<SignInResult>.Ok(new SignInResult(
            token.AccessToken,
            token.TokenType,
            token.ExpiresAt,
            new SignInUser(
                user.Id,
                nameof(UserType.Pro),
                IsSuperAdmin: false,
                EmployeeCode: null,
                user.FullName,
                [Roles.Pro],
                user.PermissionCodes(),
                OrgUnitId: null),
            rotated.Grant.SessionId,
            rotated.Grant.RefreshToken,
            rotated.Grant.RefreshExpiresAt));
    }

    /// <summary>
    /// Rebuilds the claims for a rotated applicant session: the applicant row is the record of truth for the
    /// name and customer, the role is always <c>applicant</c>, and the session row was already written by the
    /// rotation.
    /// </summary>
    private async Task<Result<SignInResult>> RefreshApplicantAsync(
        RefreshedSession rotated,
        CancellationToken cancellationToken)
    {
        var applicant = await _db.Applicants
            .FirstOrDefaultAsync(item => item.Id == rotated.SubjectId, cancellationToken);

        if (applicant is null || !applicant.IsActive)
        {
            return Result<SignInResult>.Fail(ErrorCodes.AccountInactive,
                "This account is deactivated. Contact your client administrator.");
        }

        var token = _tokens.Issue(
            UserType.Applicant,
            applicant.Id,
            applicant.FullName,
            [Roles.Applicant],
            [],
            CaseActor.Applicant,
            customerId: applicant.CustomerId);

        return Result<SignInResult>.Ok(new SignInResult(
            token.AccessToken,
            token.TokenType,
            token.ExpiresAt,
            new SignInUser(
                applicant.Id,
                nameof(UserType.Applicant),
                IsSuperAdmin: false,
                EmployeeCode: null,
                applicant.FullName,
                [Roles.Applicant],
                [],
                OrgUnitId: null),
            rotated.Grant.SessionId,
            rotated.Grant.RefreshToken,
            rotated.Grant.RefreshExpiresAt));
    }

    /// <summary>The token plus the session it belongs to; the one place the two are put together.</summary>
    private async Task<SignInResult> ComposeAsync(
        Agent agent,
        SessionGrant grant,
        CancellationToken cancellationToken)
    {
        var roles = agent.Roles;
        var permissions = await _roles.PermissionsForRolesAsync(roles, cancellationToken);
        var actor = CaseActorRoles.ToActor(roles);
        var token = _tokens.Issue(UserType.Internal, agent.Id, agent.FullName, roles, permissions, actor, agent.Branch);

        return new SignInResult(
            token.AccessToken,
            token.TokenType,
            token.ExpiresAt,
            new SignInUser(
                agent.Id,
                nameof(UserType.Internal),
                roles.Contains(Roles.Admin, StringComparer.OrdinalIgnoreCase),
                agent.EmployeeCode,
                agent.FullName,
                roles,
                permissions.ToArray(),
                agent.OrgUnitId),
            grant.SessionId,
            grant.RefreshToken,
            grant.RefreshExpiresAt);
    }

    private static Result<SignInResult> Validation(string field, string message) =>
        Result<SignInResult>.Fail(AppError.Validation(field, message));
}
