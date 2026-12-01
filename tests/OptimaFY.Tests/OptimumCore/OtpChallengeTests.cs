using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The one-time code store. These tests pin the three properties a second factor is worthless without:
/// the code is not stored, it works exactly once, and it dies on time or on too many wrong tries.
/// </summary>
public sealed class OtpChallengeTests
{
    private static readonly Guid Subject = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static Task<IssuedOtp> IssueAsync(OptimumCoreHarness harness) =>
        harness.WriteAsync(services => services.GetRequiredService<OtpChallenges>()
            .IssueAsync(UserType.Internal, Subject, OtpPurpose.SignIn));

    private static Task<Core.Common.Results.Result<OtpSubject>> RedeemAsync(
        OptimumCoreHarness harness,
        string? challengeId,
        string? code) =>
        harness.WriteAsync(services => services.GetRequiredService<OtpChallenges>()
            .RedeemAsync(challengeId, code, OtpPurpose.SignIn));

    private static Task<CoreOtpChallenge[]> RowsAsync(OptimumCoreHarness harness) =>
        harness.WriteAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .OtpChallenges.AsNoTracking().ToArrayAsync());

    [Fact]
    public async Task Issuing_stores_a_salted_hash_and_never_the_code_itself()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var issued = await IssueAsync(harness);
        var rows = await RowsAsync(harness);

        var row = Assert.Single(rows);

        Assert.StartsWith("otp_", issued.ChallengeId);
        Assert.Equal(6, issued.Code.Length);
        Assert.True(int.TryParse(issued.Code, out _));
        Assert.Equal(300, issued.ExpiresInSeconds);
        Assert.Equal(issued.ChallengeId, row.ChallengeId);
        Assert.NotEqual(issued.Code, row.CodeHash);
        Assert.DoesNotContain(issued.Code, row.CodeHash, StringComparison.Ordinal);
        Assert.Equal(32, row.Salt.Length);
        Assert.Equal(64, row.CodeHash.Length);
        Assert.Equal(CoreOtpChallenge.HashCode(row.Salt, issued.Code), row.CodeHash);
    }

    [Fact]
    public async Task A_correct_code_is_redeemable_exactly_once()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var issued = await IssueAsync(harness);

        var redeemed = await RedeemAsync(harness, issued.ChallengeId, issued.Code);

        Assert.True(redeemed.IsSuccess, redeemed.Error?.Message);
        Assert.Equal(UserType.Internal, redeemed.Value.UserType);
        Assert.Equal(Subject, redeemed.Value.SubjectId);

        var second = await RedeemAsync(harness, issued.ChallengeId, issued.Code);

        Assert.Equal(ErrorCodes.OtpAlreadyUsed, second.Error!.Code);
        Assert.Equal(400, ErrorCodes.ToStatusCode(second.Error.Code));
    }

    [Fact]
    public async Task An_expired_code_is_refused()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var issued = await IssueAsync(harness);

        harness.Clock.Advance(TimeSpan.FromSeconds(301));

        var redeemed = await RedeemAsync(harness, issued.ChallengeId, issued.Code);

        Assert.Equal(ErrorCodes.OtpExpired, redeemed.Error!.Code);
    }

    [Fact]
    public async Task A_wrong_code_counts_an_attempt_and_burns_the_challenge_at_the_limit()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(
            authOptions: new AuthOptions { OtpMaxAttempts = 3 });

        var issued = await IssueAsync(harness);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            var wrong = await RedeemAsync(harness, issued.ChallengeId, "000000");

            Assert.Equal(ErrorCodes.OtpInvalid, wrong.Error!.Code);
        }

        var burned = await RedeemAsync(harness, issued.ChallengeId, issued.Code);

        Assert.Equal(ErrorCodes.OtpAttemptsExceeded, burned.Error!.Code);
        Assert.Equal(429, ErrorCodes.ToStatusCode(burned.Error.Code));
        Assert.Equal(3, Assert.Single(await RowsAsync(harness)).Attempts);
    }

    [Fact]
    public async Task An_unknown_challenge_id_answers_like_a_wrong_code()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var redeemed = await RedeemAsync(harness, "otp_deadbeef", "123456");

        Assert.Equal(ErrorCodes.OtpInvalid, redeemed.Error!.Code);
    }

    [Fact]
    public async Task Issuing_again_invalidates_the_previous_code()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var first = await IssueAsync(harness);
        var second = await IssueAsync(harness);

        Assert.Single(await RowsAsync(harness));

        var stale = await RedeemAsync(harness, first.ChallengeId, first.Code);

        Assert.Equal(ErrorCodes.OtpInvalid, stale.Error!.Code);

        var current = await RedeemAsync(harness, second.ChallengeId, second.Code);

        Assert.True(current.IsSuccess, current.Error?.Message);
    }

    [Fact]
    public async Task A_missing_challenge_id_or_code_is_a_validation_error()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var issued = await IssueAsync(harness);

        var noId = await RedeemAsync(harness, null, issued.Code);

        Assert.Equal(ErrorCodes.ValidationFailed, noId.Error!.Code);
        Assert.Equal(400, ErrorCodes.ToStatusCode(noId.Error.Code));

        var noCode = await RedeemAsync(harness, issued.ChallengeId, " ");

        Assert.Equal(ErrorCodes.ValidationFailed, noCode.Error!.Code);
    }
}
