using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// Applicant sign-in is always two steps: the password is verified and a one-time code leaves for the mailbox,
/// and only the code step mints a session. These pin that the password alone never answers a token, that a
/// deactivated applicant or a staff challenge cannot open a session, and that the code step returns the
/// dashboard the portal lands on.
/// </summary>
public sealed class ApplicantSignInTests
{
    [Fact]
    public async Task The_password_step_answers_a_challenge_and_no_token()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: ApplicantFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);

        var result = await ApplicantFixture.SignInAsync(harness);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("sign-in", result.Value.Purpose);
        Assert.StartsWith("otp_", result.Value.ChallengeId);
        Assert.NotNull(result.Value.Otp);
        Assert.False(result.Value.MustChangePassword);

        var sessions = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .UserSessions.Where(row => row.UserType == UserType.Applicant && row.SubjectId == applicant.Id)
            .ToArrayAsync());

        Assert.Empty(sessions);

        var credential = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Credentials.SingleAsync(row => row.SubjectId == applicant.Id));

        Assert.Equal(OptimumCoreHarness.Now, credential.LastSignInAt);

        var outbox = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .OutboxMessages.ToArrayAsync());

        Assert.Contains(outbox, row => row.Payload.Contains("auth.otp", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_wrong_password_answers_invalid_credentials_and_counts_the_attempt()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: ApplicantFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);

        var result = await ApplicantFixture.SignInAsync(harness, password: "Wrong#Password1");

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.InvalidCredentials, result.Error!.Code);

        var credential = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Credentials.SingleAsync(row => row.SubjectId == applicant.Id));

        Assert.Equal(1, credential.FailedAttempts);
    }

    [Fact]
    public async Task An_unknown_account_answers_exactly_like_a_wrong_password()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: ApplicantFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);

        var result = await ApplicantFixture.SignInAsync(harness, email: "nobody@example.com");

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.InvalidCredentials, result.Error!.Code);
    }

    [Fact]
    public async Task The_account_locks_after_the_configured_number_of_failures()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: ApplicantFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);
        await ApplicantFixture.RegisteredAsync(harness);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            var wrong = await ApplicantFixture.SignInAsync(harness, password: "Wrong#Password1");

            Assert.Equal(ErrorCodes.InvalidCredentials, wrong.Error!.Code);
        }

        var locked = await ApplicantFixture.SignInAsync(harness);

        Assert.True(locked.IsFailure);
        Assert.Equal(ErrorCodes.AccountLocked, locked.Error!.Code);
    }

    [Fact]
    public async Task The_code_step_answers_the_session_the_dashboard_and_the_applicant_claims()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: ApplicantFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);

        var session = await ApplicantFixture.SignedInAsync(harness);

        Assert.False(string.IsNullOrWhiteSpace(session.AccessToken));
        Assert.Equal("Bearer", session.TokenType);
        Assert.StartsWith(AuthSessions.RefreshPrefix, session.RefreshToken);
        Assert.Equal(applicant.Id, session.User.ApplicantId);
        Assert.Equal("ACME", session.User.CustomerId);
        Assert.Equal(applicant.Email, session.User.Email);
        Assert.Contains(Roles.Applicant, session.User.Roles);
        Assert.Equal(applicant.Id, session.Dashboard.Profile.Id);
        Assert.False(session.Dashboard.CasesUnavailable);
        Assert.False(session.MustChangePassword);

        var claims = new JsonWebTokenHandler().ReadJsonWebToken(session.AccessToken);

        Assert.Equal(applicant.Id.ToString(), Claim(claims, "sub"));
        Assert.Equal("Applicant", Claim(claims, OptimaFyClaims.UserType));
        Assert.Equal("ACME", Claim(claims, OptimaFyClaims.CustomerId));
        Assert.Equal("Applicant", Claim(claims, OptimaFyClaims.Actor));
        Assert.Contains(Roles.Applicant, claims.Claims
            .Where(claim => claim.Type == OptimaFyClaims.Role)
            .Select(claim => claim.Value));

        var sessions = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .UserSessions.Where(row => row.UserType == UserType.Applicant && row.SubjectId == applicant.Id)
            .ToArrayAsync());

        Assert.Single(sessions);
        Assert.Equal(session.SessionId, sessions[0].SessionId);
    }

    [Fact]
    public async Task A_wrong_code_is_otp_invalid_and_the_code_is_single_use()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: ApplicantFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);
        await ApplicantFixture.RegisteredAsync(harness);

        var challenge = (await ApplicantFixture.SignInAsync(harness)).Value;
        var wrong = await harness.WriteAsync(services => services.GetRequiredService<ApplicantAuthentication>()
            .VerifyOtpAsync(new VerifyOtpRequest(challenge.ChallengeId, "000000")));

        Assert.True(wrong.IsFailure);
        Assert.Equal(ErrorCodes.OtpInvalid, wrong.Error!.Code);

        var verified = await ApplicantFixture.VerifyAsync(harness, challenge);

        Assert.True(verified.IsSuccess, verified.Error?.Message);

        var replay = await ApplicantFixture.VerifyAsync(harness, challenge);

        Assert.True(replay.IsFailure);
        Assert.Equal(ErrorCodes.OtpAlreadyUsed, replay.Error!.Code);
    }

    [Fact]
    public async Task An_expired_code_is_otp_expired()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: ApplicantFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);
        await ApplicantFixture.RegisteredAsync(harness);

        var challenge = (await ApplicantFixture.SignInAsync(harness)).Value;

        harness.Clock.Advance(TimeSpan.FromMinutes(30));

        var result = await ApplicantFixture.VerifyAsync(harness, challenge);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.OtpExpired, result.Error!.Code);
    }

    [Fact]
    public async Task A_deactivated_applicant_cannot_sign_in()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: ApplicantFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);

        await harness.WriteAsync(async services =>
        {
            var db = services.GetRequiredService<OptimumCoreDbContext>();
            var tracked = await db.Applicants.SingleAsync(row => row.Id == applicant.Id);
            tracked.Deactivate(harness.Clock.UtcNow);
            await db.SaveChangesAsync();
        });

        var result = await ApplicantFixture.SignInAsync(harness);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.AccountInactive, result.Error!.Code);
    }

    [Fact]
    public async Task A_code_issued_for_a_staff_sign_in_cannot_open_an_applicant_session()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: ApplicantFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);
        await ApplicantFixture.RegisteredAsync(harness);

        var issued = await harness.WriteAsync(services => services.GetRequiredService<OtpChallenges>()
            .IssueAsync(UserType.Internal, Guid.NewGuid(), OtpPurpose.SignIn));

        var result = await harness.WriteAsync(services => services.GetRequiredService<ApplicantAuthentication>()
            .VerifyOtpAsync(new VerifyOtpRequest(issued.ChallengeId, issued.Code)));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.OtpInvalid, result.Error!.Code);
    }

    [Fact]
    public async Task The_dev_code_echo_needs_both_the_flag_and_the_host_switch()
    {
        await using var denied = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(denied);
        await ApplicantFixture.RegisteredAsync(denied);

        var refused = await ApplicantFixture.SignInAsync(denied, isDev: 1);

        Assert.True(refused.IsFailure);
        Assert.Equal(ErrorCodes.DevOtpNotEnabled, refused.Error!.Code);

        var quiet = await ApplicantFixture.SignInAsync(denied, isDev: null);

        Assert.True(quiet.IsSuccess, quiet.Error?.Message);
        Assert.Null(quiet.Value.Otp);
    }

    [Fact]
    public async Task A_rotated_applicant_refresh_rebuilds_the_applicant_claims()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: ApplicantFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);
        var session = await ApplicantFixture.SignedInAsync(harness);

        var refreshed = await harness.WriteAsync(async services =>
        {
            var rotated = await services.GetRequiredService<AuthSessions>()
                .RefreshAsync(session.RefreshToken, CancellationToken.None);

            return rotated.IsFailure
                ? OptimaFY.Core.Common.Results.Result<SignInResult>.Fail(rotated.Error!)
                : await services.GetRequiredService<PasswordSignIn>()
                    .RefreshAsync(rotated.Value, CancellationToken.None);
        });

        Assert.True(refreshed.IsSuccess, refreshed.Error?.Message);
        Assert.Equal(applicant.Id, refreshed.Value.User.UserId);
        Assert.Equal("Applicant", refreshed.Value.User.UserType);
        Assert.Null(refreshed.Value.User.EmployeeCode);
        Assert.Contains(Roles.Applicant, refreshed.Value.User.RoleCodes);

        var claims = new JsonWebTokenHandler().ReadJsonWebToken(refreshed.Value.AccessToken);

        Assert.Equal("ACME", Claim(claims, OptimaFyClaims.CustomerId));
    }

    private static string? Claim(JsonWebToken token, string type) =>
        token.Claims.FirstOrDefault(claim => claim.Type == type)?.Value;
}
