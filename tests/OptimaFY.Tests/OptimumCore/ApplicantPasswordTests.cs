using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// Password change and reset both go through a one-time code. These pin the three gates (current password for
/// the change flow, the code for both, the policy before the code is burned) and that a change revokes every
/// live session and is audited.
/// </summary>
public sealed class ApplicantPasswordTests
{
    private const string NewPassword = "Newer#2026-applicant";

    private static Task<OptimaFY.Core.Common.Results.Result<ApplicantPasswordChangedResponse>> ConfirmAsync(
        OptimumCoreHarness harness,
        ApplicantChallengeResponse challenge,
        string? newPassword = NewPassword,
        string? confirmPassword = null,
        string? otp = null) =>
        harness.WriteAsync(services => services.GetRequiredService<ApplicantPasswords>()
            .ConfirmAsync(new ApplicantPasswordConfirmRequest(
                challenge.ChallengeId,
                otp ?? challenge.Otp?.Code,
                newPassword,
                confirmPassword)));

    [Fact]
    public async Task A_change_request_with_the_right_current_password_answers_a_code()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: ApplicantFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);

        var result = await ApplicantFixture.RequestPasswordChangeAsync(harness, applicant.Id);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("password-change", result.Value.Purpose);
        Assert.NotNull(result.Value.Otp);

        var challenges = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .OtpChallenges.Where(row => row.SubjectId == applicant.Id && row.Purpose == OtpPurpose.PasswordReset)
            .ToArrayAsync());

        Assert.Single(challenges);
    }

    [Fact]
    public async Task A_change_request_with_a_wrong_current_password_is_current_password_invalid()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: ApplicantFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);

        var result = await ApplicantFixture.RequestPasswordChangeAsync(
            harness, applicant.Id, currentPassword: "Wrong#Password1");

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.CurrentPasswordInvalid, result.Error!.Code);

        var challenges = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .OtpChallenges.Where(row => row.SubjectId == applicant.Id).ToArrayAsync());

        Assert.Empty(challenges);
    }

    [Fact]
    public async Task A_mismatch_or_a_weak_password_is_refused_without_burning_the_code()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: ApplicantFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);
        var challenge = (await ApplicantFixture.RequestPasswordChangeAsync(harness, applicant.Id)).Value;

        var mismatch = await ConfirmAsync(harness, challenge, NewPassword, confirmPassword: "Different#2026-pass");

        Assert.True(mismatch.IsFailure);
        Assert.Equal(ErrorCodes.PasswordMismatch, mismatch.Error!.Code);

        var weak = await ConfirmAsync(harness, challenge, newPassword: "short");

        Assert.True(weak.IsFailure);
        Assert.Equal(ErrorCodes.PasswordPolicy, weak.Error!.Code);

        var confirmed = await ConfirmAsync(harness, challenge);

        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);
    }

    [Fact]
    public async Task Confirm_replaces_the_password_revokes_sessions_audits_and_announces()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: ApplicantFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);
        var session = await ApplicantFixture.SignedInAsync(harness);
        var challenge = (await ApplicantFixture.RequestPasswordChangeAsync(harness, applicant.Id)).Value;

        var confirmed = await ConfirmAsync(harness, challenge);

        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);
        Assert.Equal(applicant.Id, confirmed.Value.ApplicantId);
        Assert.Equal(1, confirmed.Value.SessionsRevoked);
        Assert.Equal(OptimumCoreHarness.Now, confirmed.Value.ChangedAt);

        var credential = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Credentials.SingleAsync(row => row.SubjectId == applicant.Id));

        Assert.False(credential.MustSetPassword);
        Assert.False(PasswordHasher.Verify(ApplicantFixture.Password, credential.PasswordHash));
        Assert.True(PasswordHasher.Verify(NewPassword, credential.PasswordHash));

        var sessions = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .UserSessions.Where(row => row.SubjectId == applicant.Id).ToArrayAsync());

        Assert.Contains(sessions, row => row.SessionId == session.SessionId && row.RevokedReason == "password-changed");

        var audit = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .AuditEntries.SingleAsync(row => row.Action == UserAuditActions.ApplicantPasswordChanged));

        Assert.Equal(applicant.Id, audit.ActorId);

        var outbox = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .OutboxMessages.ToArrayAsync());

        Assert.Contains(outbox, row => row.Payload.Contains("auth.password-changed", StringComparison.Ordinal));

        var oldPassword = await ApplicantFixture.SignInAsync(harness, password: ApplicantFixture.Password);

        Assert.Equal(ErrorCodes.InvalidCredentials, oldPassword.Error!.Code);

        var newPassword = await ApplicantFixture.SignInAsync(harness, password: NewPassword);

        Assert.True(newPassword.IsSuccess, newPassword.Error?.Message);
    }

    [Fact]
    public async Task Confirm_with_a_wrong_code_is_otp_invalid()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: ApplicantFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);
        var challenge = (await ApplicantFixture.RequestPasswordChangeAsync(harness, applicant.Id)).Value;

        var result = await ConfirmAsync(harness, challenge, otp: "000000");

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.OtpInvalid, result.Error!.Code);
    }

    [Fact]
    public async Task Forgot_password_names_the_account_and_issues_a_reset_code_confirm_consumes()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: ApplicantFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);
        var applicant = await ApplicantFixture.RegisteredAsync(harness);

        var unknown = await harness.WriteAsync(services => services.GetRequiredService<ApplicantPasswords>()
            .RequestResetAsync(new ApplicantForgotPasswordRequest("ACME", "nobody@example.com", 1)));

        Assert.True(unknown.IsFailure);
        Assert.Equal(ErrorCodes.ApplicantNotFound, unknown.Error!.Code);

        var requested = await harness.WriteAsync(services => services.GetRequiredService<ApplicantPasswords>()
            .RequestResetAsync(new ApplicantForgotPasswordRequest(ApplicantFixture.Customer, ApplicantFixture.Email, 1)));

        Assert.True(requested.IsSuccess, requested.Error?.Message);
        Assert.Equal("password-reset", requested.Value.Purpose);
        Assert.NotNull(requested.Value.Otp);

        var confirmed = await ConfirmAsync(harness, requested.Value);

        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);

        var signedIn = await ApplicantFixture.SignInAsync(harness, password: NewPassword);

        Assert.True(signedIn.IsSuccess, signedIn.Error?.Message);

        var session = await ApplicantFixture.VerifyAsync(harness, signedIn.Value);

        Assert.True(session.IsSuccess, session.Error?.Message);
        Assert.Equal(applicant.Id, session.Value.User.ApplicantId);
    }

    [Fact]
    public async Task A_sign_in_code_cannot_be_redeemed_as_a_password_reset_code()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: ApplicantFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);
        await ApplicantFixture.RegisteredAsync(harness);

        var signInChallenge = (await ApplicantFixture.SignInAsync(harness)).Value;

        var result = await ConfirmAsync(harness, signInChallenge);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.OtpInvalid, result.Error!.Code);
    }

    [Fact]
    public async Task Confirm_validates_challenge_code_and_new_password()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: ApplicantFixture.DevOptions);

        var result = await harness.WriteAsync(services => services.GetRequiredService<ApplicantPasswords>()
            .ConfirmAsync(new ApplicantPasswordConfirmRequest()));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, result.Error!.Code);

        var errors = result.Error.ValidationErrors!;

        Assert.True(errors.ContainsKey("challengeId"));
        Assert.True(errors.ContainsKey("otp"));
        Assert.True(errors.ContainsKey("newPassword"));
    }

    [Fact]
    public async Task A_temporary_password_signs_in_with_must_change_password_set()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: ApplicantFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);

        var registered = await ApplicantFixture.RegisterAsync(
            harness, ApplicantFixture.RegisterRequest(password: null, isDev: 1));

        Assert.True(registered.IsSuccess, registered.Error?.Message);

        var temporary = registered.Value.TemporaryPassword!;
        var challenge = await ApplicantFixture.SignInAsync(harness, password: temporary);

        Assert.True(challenge.IsSuccess, challenge.Error?.Message);
        Assert.True(challenge.Value.MustChangePassword);

        var session = await ApplicantFixture.VerifyAsync(harness, challenge.Value);

        Assert.True(session.IsSuccess, session.Error?.Message);
        Assert.True(session.Value.MustChangePassword);
    }
}
