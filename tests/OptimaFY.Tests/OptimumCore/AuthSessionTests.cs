using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.V1;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The session behind the token: <c>refresh</c> rotation, <c>logout</c>, and the revocations an
/// administrator's actions force. A sign-in that minted a token nobody could renew or cancel would still
/// pass a sign-in test, so these pin the pair instead of the token alone.
/// </summary>
public sealed class AuthSessionTests
{
    private const string Password = "Optima#2026-session";

    private static async Task<UserResponse> RegisterAsync(OptimumCoreHarness harness, string employeeCode)
    {
        var created = await harness.WriteAsync(services => services.GetRequiredService<UserAdmin>()
            .RegisterAsync(new RegisterUserRequest(
                employeeCode,
                $"{employeeCode.ToLowerInvariant()}@optimafy.local",
                "Session Agent",
                "HQ",
                [Roles.ValidationAgent],
                Password: Password)));

        Assert.True(created.IsSuccess, created.Error?.Message);

        return created.Value;
    }

    private static Task<Result<SignInResult>> SignInAsync(OptimumCoreHarness harness, string employeeCode) =>
        harness.WriteAsync(services => services.GetRequiredService<PasswordSignIn>()
            .SignInAsync(new LoginRequest("Internal", employeeCode, Password)));

    /// <summary>The rotation path the endpoint uses: rotate the pair, then rebuild the claims.</summary>
    private static Task<Result<SignInResult>> RefreshAsync(OptimumCoreHarness harness, string? refreshToken) =>
        harness.WriteAsync(async services =>
        {
            var rotated = await services.GetRequiredService<AuthSessions>()
                .RefreshAsync(refreshToken, CancellationToken.None);

            return rotated.IsFailure
                ? Result<SignInResult>.Fail(rotated.Error!)
                : await services.GetRequiredService<PasswordSignIn>()
                    .RefreshAsync(rotated.Value, CancellationToken.None);
        });

    private static Task<CoreUserSession[]> SessionsAsync(OptimumCoreHarness harness, Guid subjectId) =>
        harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .UserSessions
            .Where(row => row.UserType == UserType.Internal && row.SubjectId == subjectId)
            .OrderBy(row => row.CreatedAt)
            .ToArrayAsync());

    [Fact]
    public async Task A_sign_in_answers_a_refresh_pair_and_stores_only_its_hash()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var agent = await RegisterAsync(harness, "EMP-6001");

        var signedIn = await SignInAsync(harness, "EMP-6001");

        Assert.True(signedIn.IsSuccess, signedIn.Error?.Message);

        var result = signedIn.Value;

        Assert.StartsWith(CoreUserSession.Prefix, result.SessionId);
        Assert.StartsWith(AuthSessions.RefreshPrefix, result.RefreshToken);
        Assert.Equal(OptimumCoreHarness.Now.AddMinutes(480), result.RefreshExpiresAt);
        Assert.False(string.IsNullOrWhiteSpace(result.AccessToken));

        // The refresh window outlives the access token, which is the whole reason it exists.
        Assert.True(result.RefreshExpiresAt > result.ExpiresAt);

        var sessions = await SessionsAsync(harness, agent.Id);

        Assert.Single(sessions);
        Assert.Equal(result.SessionId, sessions[0].SessionId);
        Assert.True(sessions[0].IsLive(OptimumCoreHarness.Now));
        Assert.NotEqual(result.RefreshToken, sessions[0].RefreshTokenHash);
        Assert.Equal(CoreUserSession.Hash(result.RefreshToken), sessions[0].RefreshTokenHash);
    }

    [Fact]
    public async Task A_refresh_rotates_the_pair_and_spends_the_token_it_was_given()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var agent = await RegisterAsync(harness, "EMP-6002");

        var first = (await SignInAsync(harness, "EMP-6002")).Value;

        var refreshed = await RefreshAsync(harness, first.RefreshToken);

        Assert.True(refreshed.IsSuccess, refreshed.Error?.Message);

        var second = refreshed.Value;

        Assert.NotEqual(first.RefreshToken, second.RefreshToken);
        Assert.NotEqual(first.SessionId, second.SessionId);
        Assert.Equal(agent.Id, second.User.UserId);
        Assert.False(string.IsNullOrWhiteSpace(second.AccessToken));

        // A rotation replaces the session row; it never adds a second one.
        var sessions = await SessionsAsync(harness, agent.Id);

        Assert.Equal(2, sessions.Length);

        var spent = sessions.Single(row => row.SessionId == first.SessionId);

        Assert.Equal("rotated", spent.RevokedReason);
        Assert.Equal(second.SessionId, spent.ReplacedBySessionId);
        Assert.True(sessions.Single(row => row.SessionId == second.SessionId)
            .IsLive(OptimumCoreHarness.Now));

        var replay = await RefreshAsync(harness, first.RefreshToken);

        Assert.Equal(ErrorCodes.RefreshTokenInvalid, replay.Error!.Code);
        Assert.Equal(401, ErrorCodes.ToStatusCode(replay.Error.Code));
    }

    [Fact]
    public async Task Replaying_a_spent_refresh_token_revokes_every_live_session()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var agent = await RegisterAsync(harness, "EMP-6003");

        var first = (await SignInAsync(harness, "EMP-6003")).Value;
        var second = (await SignInAsync(harness, "EMP-6003")).Value;

        // The rotation itself is legitimate; the second use of the same token is the replay.
        Assert.True((await RefreshAsync(harness, first.RefreshToken)).IsSuccess);

        var replay = await RefreshAsync(harness, first.RefreshToken);

        Assert.Equal(ErrorCodes.RefreshTokenInvalid, replay.Error!.Code);

        var sessions = await SessionsAsync(harness, agent.Id);

        Assert.All(sessions, row => Assert.NotNull(row.RevokedAt));

        // The other sign-in is a bystander, and it dies too: the server cannot tell which device was stolen.
        Assert.Equal("reuse-detected",
            sessions.Single(row => row.SessionId == second.SessionId).RevokedReason);

        var afterwards = await RefreshAsync(harness, second.RefreshToken);

        Assert.Equal(ErrorCodes.RefreshTokenInvalid, afterwards.Error!.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("rt_0000000000000000000000000000000000000000000000000000000000000000")]
    public async Task An_unknown_or_missing_refresh_token_is_refused_as_invalid(string? refreshToken)
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await RegisterAsync(harness, "EMP-6004");

        var result = await RefreshAsync(harness, refreshToken);

        Assert.Equal(ErrorCodes.RefreshTokenInvalid, result.Error!.Code);
        Assert.Equal(401, ErrorCodes.ToStatusCode(result.Error.Code));
    }

    [Fact]
    public async Task Logout_ends_the_session_and_denylists_the_access_token()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var agent = await RegisterAsync(harness, "EMP-6005");

        var signedIn = (await SignInAsync(harness, "EMP-6005")).Value;
        var tokenId = Guid.NewGuid().ToString();

        var outcome = await harness.WriteAsync(services => services.GetRequiredService<AuthSessions>()
            .LogoutAsync(
                signedIn.RefreshToken,
                tokenId,
                signedIn.ExpiresAt,
                UserType.Internal,
                agent.Id,
                CancellationToken.None));

        Assert.Equal(signedIn.SessionId, outcome.RevokedSessionId);
        Assert.Equal(signedIn.ExpiresAt, outcome.AccessTokenExpiresAt);

        var sessions = await SessionsAsync(harness, agent.Id);

        Assert.Equal("logout", sessions.Single().RevokedReason);

        var denylisted = await harness.ReadAsync(services =>
            services.GetRequiredService<ITokenDenylist>().IsRevokedAsync(tokenId));

        Assert.True(denylisted);

        var refresh = await RefreshAsync(harness, signedIn.RefreshToken);

        Assert.Equal(ErrorCodes.RefreshTokenInvalid, refresh.Error!.Code);
    }

    [Fact]
    public async Task Logout_without_the_refresh_token_still_kills_the_access_token()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var agent = await RegisterAsync(harness, "EMP-6006");

        var signedIn = (await SignInAsync(harness, "EMP-6006")).Value;
        var tokenId = Guid.NewGuid().ToString();

        var outcome = await harness.WriteAsync(services => services.GetRequiredService<AuthSessions>()
            .LogoutAsync(null, tokenId, signedIn.ExpiresAt, UserType.Internal, agent.Id, CancellationToken.None));

        // Nothing identifies the session, so the answer says so instead of guessing at one.
        Assert.Null(outcome.RevokedSessionId);

        var denylisted = await harness.ReadAsync(services =>
            services.GetRequiredService<ITokenDenylist>().IsRevokedAsync(tokenId));

        Assert.True(denylisted);

        // The session the client did not name is untouched: logout is not "sign out everywhere".
        var sessions = await SessionsAsync(harness, agent.Id);

        Assert.Null(sessions.Single().RevokedAt);
    }

    [Fact]
    public async Task An_expired_access_token_is_not_denylisted_because_it_is_already_dead()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var agent = await RegisterAsync(harness, "EMP-6007");

        await SignInAsync(harness, "EMP-6007");

        var tokenId = Guid.NewGuid().ToString();
        var expiredAt = OptimumCoreHarness.Now.AddMinutes(-1);

        var outcome = await harness.WriteAsync(services => services.GetRequiredService<AuthSessions>()
            .LogoutAsync(null, tokenId, expiredAt, UserType.Internal, agent.Id, CancellationToken.None));

        Assert.Equal(expiredAt, outcome.AccessTokenExpiresAt);

        var denylisted = await harness.ReadAsync(services =>
            services.GetRequiredService<ITokenDenylist>().IsRevokedAsync(tokenId));

        Assert.False(denylisted);
    }

    [Fact]
    public async Task An_administrator_password_reset_ends_the_sessions_it_could_not_have_opened()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var agent = await RegisterAsync(harness, "EMP-6008");

        var signedIn = (await SignInAsync(harness, "EMP-6008")).Value;

        var reset = await harness.WriteAsync(services => services.GetRequiredService<UserAdmin>()
            .ResetPasswordAsync(agent.Id, new SetPasswordRequest("Optima#2026-reset")));

        Assert.True(reset.IsSuccess, reset.Error?.Message);

        var sessions = await SessionsAsync(harness, agent.Id);

        Assert.Equal("password-reset", sessions.Single().RevokedReason);

        var refresh = await RefreshAsync(harness, signedIn.RefreshToken);

        Assert.Equal(ErrorCodes.RefreshTokenInvalid, refresh.Error!.Code);
    }

    [Fact]
    public async Task Deactivating_a_user_ends_the_sessions_it_could_not_have_opened()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var agent = await RegisterAsync(harness, "EMP-6009");

        var signedIn = (await SignInAsync(harness, "EMP-6009")).Value;

        var deactivated = await harness.WriteAsync(services => services.GetRequiredService<UserAdmin>()
            .DeactivateAsync(agent.Id));

        Assert.True(deactivated.IsSuccess, deactivated.Error?.Message);

        var sessions = await SessionsAsync(harness, agent.Id);

        Assert.Equal("deactivated", sessions.Single().RevokedReason);

        var refresh = await RefreshAsync(harness, signedIn.RefreshToken);

        Assert.Equal(ErrorCodes.RefreshTokenInvalid, refresh.Error!.Code);
    }

    [Fact]
    public async Task A_refresh_for_an_account_deactivated_while_signed_in_answers_account_inactive()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var agent = await RegisterAsync(harness, "EMP-6010");

        var signedIn = (await SignInAsync(harness, "EMP-6010")).Value;

        // Deactivated behind the service's back, so the session row is still live and the refresh reaches
        // the principal re-read instead of stopping at the rotation.
        await harness.WriteAsync(async services =>
        {
            var db = services.GetRequiredService<OptimumCoreDbContext>();
            var stored = await db.Agents.SingleAsync(item => item.Id == agent.Id);

            stored.Deactivate(OptimumCoreHarness.Now);

            await db.SaveChangesAsync();
        });

        var refresh = await RefreshAsync(harness, signedIn.RefreshToken);

        Assert.Equal(ErrorCodes.AccountInactive, refresh.Error!.Code);
    }

    [Fact]
    public async Task A_refresh_for_a_user_type_without_a_sign_in_answers_not_implemented()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        // A PRO session cannot be opened by the public API yet, so the guard is exercised directly.
        // StartAsync leaves the commit to its caller, so the test commits the row the way a sign-in does.
        var grant = await harness.WriteAsync(async services =>
        {
            var started = await services.GetRequiredService<AuthSessions>()
                .StartAsync(UserType.Pro, Guid.NewGuid(), CancellationToken.None);

            await services.GetRequiredService<OptimumCoreDbContext>().SaveChangesAsync();

            return started;
        });

        var refresh = await RefreshAsync(harness, grant.RefreshToken);

        Assert.Equal(ErrorCodes.NotImplemented, refresh.Error!.Code);
        Assert.Equal(501, ErrorCodes.ToStatusCode(refresh.Error.Code));
    }

    [Fact]
    public async Task A_role_change_retires_the_sessions_that_hold_the_old_role_set()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var agent = await RegisterAsync(harness, "EMP-6011");

        var signedIn = (await SignInAsync(harness, "EMP-6011")).Value;

        var changed = await harness.WriteAsync(services => services.GetRequiredService<UserAdmin>()
            .SetRolesAsync(agent.Id, [Roles.ImtAgent]));

        Assert.True(changed.IsSuccess, changed.Error?.Message);

        var sessions = await SessionsAsync(harness, agent.Id);

        Assert.Equal("roles-changed", sessions.Single().RevokedReason);

        var refresh = await RefreshAsync(harness, signedIn.RefreshToken);

        Assert.Equal(ErrorCodes.RefreshTokenInvalid, refresh.Error!.Code);
    }

    [Fact]
    public async Task Saving_the_same_role_set_back_does_not_sign_anyone_out()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var agent = await RegisterAsync(harness, "EMP-6012");

        await SignInAsync(harness, "EMP-6012");

        var unchanged = await harness.WriteAsync(services => services.GetRequiredService<UserAdmin>()
            .SetRolesAsync(agent.Id, [Roles.ValidationAgent]));

        Assert.True(unchanged.IsSuccess, unchanged.Error?.Message);

        var sessions = await SessionsAsync(harness, agent.Id);

        Assert.Null(sessions.Single().RevokedAt);
    }

    [Fact]
    public void The_password_policy_screen_advertises_the_rules_the_check_applies()
    {
        var options = new AuthOptions().Password;

        var advertised = V1PasswordPolicyResponse.From(options);

        Assert.Equal(10, advertised.MinLength);
        Assert.Equal(128, advertised.MaxLength);
        Assert.True(advertised.RequireUpper);
        Assert.True(advertised.RequireLower);
        Assert.True(advertised.RequireDigit);
        Assert.True(advertised.RequireSpecial);

        // A password that meets every advertised rule must pass the check, or the form lies.
        Assert.Empty(PasswordPolicy.Evaluate("Optima#2026", options));
    }

    [Fact]
    public void A_host_cannot_advertise_a_length_window_the_check_does_not_apply()
    {
        var options = new PasswordPolicyOptions { MinLength = 4, MaxLength = 2 };

        var advertised = V1PasswordPolicyResponse.From(options);

        // The floor is eight characters, and the maximum can never fall below the minimum.
        Assert.Equal(8, advertised.MinLength);
        Assert.Equal(8, advertised.MaxLength);
        Assert.Equal(
            PasswordPolicy.Lengths(options),
            (advertised.MinLength, advertised.MaxLength));
    }
}
