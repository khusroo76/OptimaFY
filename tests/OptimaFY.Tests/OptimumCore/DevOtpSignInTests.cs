using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// <c>isDev</c> on <c>POST /api/v1/core/auth/login</c>. The flag exists so a front end can be wired up
/// against a host with no SMS gateway; these tests pin that it stays a hint — off by default, refused
/// with a code that names the setting, and never able to shorten the sign-in itself.
/// </summary>
public sealed class DevOtpSignInTests
{
    private const string Password = "Optima#2026-dev";

    private static readonly AuthOptions DevEnabled = new() { AllowDevOtpResponse = true };

    private static async Task<UserResponse> RegisterAsync(OptimumCoreHarness harness, string employeeCode)
    {
        var created = await harness.WriteAsync(services => services.GetRequiredService<UserAdmin>()
            .RegisterAsync(new RegisterUserRequest(
                employeeCode,
                $"{employeeCode.ToLowerInvariant()}@optimafy.local",
                "Test Agent",
                "HQ",
                [Roles.ValidationAgent],
                Password: Password)));

        Assert.True(created.IsSuccess, created.Error?.Message);

        return created.Value;
    }

    private static Task<Result<SignInResult>> SignInAsync(
        OptimumCoreHarness harness,
        LoginRequest request) =>
        harness.WriteAsync(services => services.GetRequiredService<PasswordSignIn>()
            .SignInAsync(request));

    private static Task<Result<SignInResult>> VerifyAsync(
        OptimumCoreHarness harness,
        string? challengeId,
        string? code) =>
        harness.WriteAsync(services => services.GetRequiredService<PasswordSignIn>()
            .VerifyOtpAsync(new VerifyOtpRequest(challengeId, code)));

    private static Task<int> ChallengeCountAsync(OptimumCoreHarness harness) =>
        harness.WriteAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .OtpChallenges.CountAsync());

    [Fact]
    public async Task Without_the_host_flag_isDev_is_refused_and_names_the_setting()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await RegisterAsync(harness, "EMP-5001");

        var result = await SignInAsync(harness,
            new LoginRequest("Internal", "EMP-5001", Password, IsDev: 1));

        Assert.Equal(ErrorCodes.DevOtpNotEnabled, result.Error!.Code);
        Assert.Equal(403, ErrorCodes.ToStatusCode(result.Error.Code));
        Assert.Contains("AllowDevOtpResponse", result.Error.Message, StringComparison.Ordinal);
        Assert.Equal(0, await ChallengeCountAsync(harness));
    }

    [Fact]
    public async Task A_failed_sign_in_never_issues_a_code()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: DevEnabled);

        await RegisterAsync(harness, "EMP-5004");

        var wrong = await SignInAsync(harness,
            new LoginRequest("Internal", "EMP-5004", "not-the-password", IsDev: 1));

        Assert.Equal(ErrorCodes.InvalidCredentials, wrong.Error!.Code);
        Assert.Equal(0, await ChallengeCountAsync(harness));
    }

    [Fact]
    public async Task A_user_type_without_a_password_flow_answers_not_implemented_even_with_isDev()
    {
        // Flag off on purpose: a PRO cannot sign in at all, so "not built" is the useful answer and the
        // dev-flag 403 must not mask it.
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var result = await SignInAsync(harness,
            new LoginRequest("Pro", "PRO-1001", "Optima#2026-dev", IsDev: 1));

        Assert.Equal(ErrorCodes.NotImplemented, result.Error!.Code);
        Assert.Equal(501, ErrorCodes.ToStatusCode(result.Error.Code));
    }

    [Fact]
    public async Task With_the_host_flag_isDev_echoes_a_real_single_use_challenge()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: DevEnabled);

        var agent = await RegisterAsync(harness, "EMP-5002");

        var result = await SignInAsync(harness,
            new LoginRequest("Internal", "EMP-5002", Password, IsDev: 1));

        Assert.True(result.IsSuccess, result.Error?.Message);

        var otp = result.Value.Otp;

        Assert.NotNull(otp);
        Assert.StartsWith("otp_", otp.ChallengeId);
        Assert.Equal(6, otp.Code.Length);
        Assert.Equal(300, otp.ExpiresInSeconds);
        Assert.Equal(agent.Id, result.Value.User.UserId);

        // The token is still the one password sign-in mints; the code is an extra, not a replacement.
        Assert.False(string.IsNullOrWhiteSpace(result.Value.AccessToken));
        Assert.Equal(1, await ChallengeCountAsync(harness));

        var verified = await VerifyAsync(harness, otp.ChallengeId, otp.Code);

        Assert.True(verified.IsSuccess, verified.Error?.Message);
        Assert.Equal(agent.Id, verified.Value.User.UserId);
        Assert.Null(verified.Value.Otp);
    }

    [Fact]
    public async Task An_ordinary_sign_in_carries_no_challenge_even_when_the_flag_is_on()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: DevEnabled);

        await RegisterAsync(harness, "EMP-5003");

        var missing = await SignInAsync(harness, new LoginRequest("Internal", "EMP-5003", Password));
        var zero = await SignInAsync(harness, new LoginRequest("Internal", "EMP-5003", Password, IsDev: 0));

        Assert.True(missing.IsSuccess, missing.Error?.Message);
        Assert.Null(missing.Value.Otp);
        Assert.True(zero.IsSuccess, zero.Error?.Message);
        Assert.Null(zero.Value.Otp);
        Assert.Equal(0, await ChallengeCountAsync(harness));
    }

    [Fact]
    public async Task A_code_is_single_use_and_an_unknown_challenge_reads_like_a_wrong_code()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: DevEnabled);

        await RegisterAsync(harness, "EMP-5005");

        var signedIn = await SignInAsync(harness,
            new LoginRequest("Internal", "EMP-5005", Password, IsDev: 1));

        var otp = signedIn.Value.Otp!;

        var first = await VerifyAsync(harness, otp.ChallengeId, otp.Code);
        var replay = await VerifyAsync(harness, otp.ChallengeId, otp.Code);
        var unknown = await VerifyAsync(harness, "otp_deadbeef", otp.Code);

        Assert.True(first.IsSuccess, first.Error?.Message);
        Assert.Equal(ErrorCodes.OtpAlreadyUsed, replay.Error!.Code);
        Assert.Equal(ErrorCodes.OtpInvalid, unknown.Error!.Code);
    }

    [Fact]
    public async Task Verifying_with_the_wrong_code_leaves_the_token_unissued()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: DevEnabled);

        await RegisterAsync(harness, "EMP-5006");

        var signedIn = await SignInAsync(harness,
            new LoginRequest("Internal", "EMP-5006", Password, IsDev: 1));

        var wrong = await VerifyAsync(harness, signedIn.Value.Otp!.ChallengeId, "000000");

        Assert.Equal(ErrorCodes.OtpInvalid, wrong.Error!.Code);

        var right = await VerifyAsync(harness, signedIn.Value.Otp!.ChallengeId, signedIn.Value.Otp!.Code);

        Assert.True(right.IsSuccess, right.Error?.Message);
    }
}
