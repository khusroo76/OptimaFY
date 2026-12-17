using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.Corporates;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// Corporate password change and reset both go through a one-time code sent to the user's mailbox. These pin
/// the three gates (the current password for the change flow, the code for both, the policy before the code is
/// burned), that a change revokes every live session and is audited, and that an invited user - whose
/// credential no password opens - sets the first password through the forgot flow.
/// </summary>
public sealed class CorporatePasswordTests
{
    private const string NewPassword = "Newer#2026-corporate";

    private static Task<Result<CorporatePasswordChangedResponse>> ConfirmAsync(
        OptimumCoreHarness harness,
        CorporateChallengeResponse challenge,
        string? newPassword = NewPassword,
        string? confirmPassword = null,
        string? otp = null) =>
        harness.WriteAsync(services => services.GetRequiredService<CorporatePasswords>()
            .ConfirmAsync(new CorporatePasswordConfirmRequest(
                challenge.ChallengeId,
                otp ?? challenge.Otp?.Code,
                newPassword,
                confirmPassword)));

    private static Task<Result<CorporateChallengeResponse>> RequestChangeAsync(
        OptimumCoreHarness harness,
        Guid proId,
        string? currentPassword = CorporateFixture.Password) =>
        harness.WriteAsync(services => services.GetRequiredService<CorporatePasswords>()
            .RequestChangeAsync(proId, new CorporatePasswordChangeRequest(currentPassword, 1)));

    private static Task<Result<CorporateChallengeResponse>> ForgotAsync(
        OptimumCoreHarness harness,
        string email = CorporateFixture.Email) =>
        harness.WriteAsync(services => services.GetRequiredService<CorporatePasswords>()
            .RequestResetAsync(new CorporateForgotPasswordRequest(email, 1)));

    [Fact]
    public async Task A_change_request_with_the_right_current_password_answers_a_code()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        var corporate = await CorporateFixture.ApprovedAsync(harness);
        var ownerId = await CorporateFixture.OwnerIdAsync(harness, corporate.Id);

        var result = await RequestChangeAsync(harness, ownerId);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("password-change", result.Value.Purpose);
        Assert.NotNull(result.Value.Otp);

        var challenges = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .OtpChallenges.Where(row => row.SubjectId == ownerId && row.Purpose == OtpPurpose.PasswordReset)
            .ToArrayAsync());

        Assert.Single(challenges);
    }

    [Fact]
    public async Task A_change_request_with_a_wrong_current_password_is_current_password_invalid()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        var corporate = await CorporateFixture.ApprovedAsync(harness);
        var ownerId = await CorporateFixture.OwnerIdAsync(harness, corporate.Id);

        var result = await RequestChangeAsync(harness, ownerId, "Wrong#2026-password");

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.CurrentPasswordInvalid, result.Error!.Code);
    }

    [Fact]
    public async Task A_weak_new_password_is_refused_without_burning_the_code()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        var corporate = await CorporateFixture.ApprovedAsync(harness);
        var ownerId = await CorporateFixture.OwnerIdAsync(harness, corporate.Id);
        var challenge = (await RequestChangeAsync(harness, ownerId)).Value;

        var weak = await ConfirmAsync(harness, challenge, newPassword: "short");

        Assert.True(weak.IsFailure);
        Assert.Equal(ErrorCodes.PasswordPolicy, weak.Error!.Code);
        Assert.True(weak.Error.ValidationErrors!.ContainsKey("newPassword"));

        var confirmed = await ConfirmAsync(harness, challenge);

        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);
    }

    [Fact]
    public async Task Confirm_with_a_mismatched_confirmation_is_password_mismatch()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        var corporate = await CorporateFixture.ApprovedAsync(harness);
        var ownerId = await CorporateFixture.OwnerIdAsync(harness, corporate.Id);
        var challenge = (await RequestChangeAsync(harness, ownerId)).Value;

        var result = await ConfirmAsync(harness, challenge, confirmPassword: "Something#else-2026");

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.PasswordMismatch, result.Error!.Code);
    }

    [Fact]
    public async Task Confirm_validates_the_challenge_the_code_and_the_new_password()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);

        var result = await harness.WriteAsync(services => services.GetRequiredService<CorporatePasswords>()
            .ConfirmAsync(new CorporatePasswordConfirmRequest()));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, result.Error!.Code);

        var errors = result.Error.ValidationErrors!;

        Assert.True(errors.ContainsKey("challengeId"));
        Assert.True(errors.ContainsKey("otp"));
        Assert.True(errors.ContainsKey("newPassword"));
    }

    [Fact]
    public async Task Confirm_with_a_wrong_code_is_otp_invalid()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        var corporate = await CorporateFixture.ApprovedAsync(harness);
        var ownerId = await CorporateFixture.OwnerIdAsync(harness, corporate.Id);
        var challenge = (await RequestChangeAsync(harness, ownerId)).Value;

        var result = await ConfirmAsync(harness, challenge, otp: "000000");

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.OtpInvalid, result.Error!.Code);
    }


    [Fact]
    public async Task Confirm_replaces_the_password_revokes_sessions_audits_and_announces()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        var corporate = await CorporateFixture.ApprovedAsync(harness);
        var session = await CorporateFixture.SignedInAsync(harness);
        var challenge = (await RequestChangeAsync(harness, session.User.UserId)).Value;

        var confirmed = await ConfirmAsync(harness, challenge);

        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);
        Assert.Equal(session.User.UserId, confirmed.Value.ProId);
        Assert.Equal(corporate.Id, confirmed.Value.CorporateId);
        Assert.Equal(1, confirmed.Value.SessionsRevoked);
        Assert.Equal(OptimumCoreHarness.Now, confirmed.Value.ChangedAt);

        var credential = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Credentials.SingleAsync(row => row.UserType == UserType.Pro && row.SubjectId == session.User.UserId));

        Assert.False(credential.MustSetPassword);
        Assert.False(PasswordHasher.Verify(CorporateFixture.Password, credential.PasswordHash));
        Assert.True(PasswordHasher.Verify(NewPassword, credential.PasswordHash));

        var revoked = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .UserSessions.Where(row => row.SubjectId == session.User.UserId).ToArrayAsync());

        Assert.Contains(revoked, row => row.SessionId == session.SessionId && row.RevokedReason == "password-changed");

        var audit = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .AuditEntries.SingleAsync(row => row.Action == UserAuditActions.CorporatePasswordChanged));

        Assert.Equal(session.User.UserId, audit.ActorId);
        Assert.Equal(corporate.Id, audit.EntityId);

        var outbox = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .OutboxMessages.ToArrayAsync());

        Assert.Contains(outbox, row => row.Payload.Contains(
            "corporate.auth.password-changed", StringComparison.Ordinal));

        var oldPassword = await CorporateFixture.SignInAsync(harness, password: CorporateFixture.Password);

        Assert.True(oldPassword.IsFailure);
        Assert.Equal(ErrorCodes.InvalidCredentials, oldPassword.Error!.Code);

        var newPassword = await CorporateFixture.SignInAsync(harness, password: NewPassword);

        Assert.True(newPassword.IsSuccess, newPassword.Error?.Message);
    }


    [Fact]
    public async Task Forgot_password_names_the_account_and_issues_a_reset_code_confirm_consumes()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        var corporate = await CorporateFixture.ApprovedAsync(harness);

        var unknown = await ForgotAsync(harness, "nobody@alnoor.example");

        Assert.True(unknown.IsFailure);
        Assert.Equal(ErrorCodes.CorporateUserNotFound, unknown.Error!.Code);

        var requested = await ForgotAsync(harness);

        Assert.True(requested.IsSuccess, requested.Error?.Message);
        Assert.Equal("password-reset", requested.Value.Purpose);
        Assert.NotNull(requested.Value.Otp);

        var confirmed = await ConfirmAsync(harness, requested.Value);

        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);
        Assert.Equal(corporate.Id, confirmed.Value.CorporateId);

        var signedIn = await CorporateFixture.SignInAsync(harness, password: NewPassword);

        Assert.True(signedIn.IsSuccess, signedIn.Error?.Message);
    }

    [Fact]
    public async Task An_invited_member_sets_a_first_password_through_the_forgot_flow()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        var corporate = await CorporateFixture.ApprovedAsync(harness);
        var added = await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .AddMemberAsync(corporate.Id, new CorporateMemberRequest("Omar Ali", "omar@alnoor.example")));

        Assert.True(added.IsSuccess, added.Error?.Message);

        // The invitation is an unusable hash: no password opens the account until the mailbox proves itself.
        var refused = await CorporateFixture.SignInAsync(
            harness, email: "omar@alnoor.example", password: NewPassword);

        Assert.True(refused.IsFailure);
        Assert.Equal(ErrorCodes.InvalidCredentials, refused.Error!.Code);

        var requested = await ForgotAsync(harness, "omar@alnoor.example");

        Assert.True(requested.IsSuccess, requested.Error?.Message);

        var confirmed = await ConfirmAsync(harness, requested.Value);

        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);
        Assert.Equal(added.Value.ProId, confirmed.Value.ProId);

        var credential = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Credentials.SingleAsync(row => row.UserType == UserType.Pro && row.SubjectId == added.Value.ProId));

        Assert.False(credential.MustSetPassword);

        var signedIn = await CorporateFixture.SignInAsync(
            harness, email: "omar@alnoor.example", password: NewPassword);

        Assert.True(signedIn.IsSuccess, signedIn.Error?.Message);
    }

    [Fact]
    public async Task A_sign_in_code_cannot_be_redeemed_as_a_password_reset_code()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        await CorporateFixture.ApprovedAsync(harness);
        var signInChallenge = (await CorporateFixture.SignInAsync(harness)).Value;

        var result = await ConfirmAsync(harness, signInChallenge);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.OtpInvalid, result.Error!.Code);
    }

    [Fact]
    public async Task A_suspended_corporate_cannot_replace_a_password()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        var corporate = await CorporateFixture.ApprovedAsync(harness);
        var ownerId = await CorporateFixture.OwnerIdAsync(harness, corporate.Id);
        var challenge = (await RequestChangeAsync(harness, ownerId)).Value;

        var suspended = await CorporateFixture.ReviewAsync(
            harness, corporate.Id, "suspended", remarks: "KYC failed.");

        Assert.True(suspended.IsSuccess, suspended.Error?.Message);

        var afterChange = await RequestChangeAsync(harness, ownerId);
        var afterReset = await ForgotAsync(harness);
        var afterConfirm = await ConfirmAsync(harness, challenge);

        Assert.Equal(ErrorCodes.CorporateNotActive, afterChange.Error!.Code);
        Assert.Equal(ErrorCodes.CorporateNotActive, afterReset.Error!.Code);
        Assert.Equal(ErrorCodes.CorporateNotActive, afterConfirm.Error!.Code);
    }
}

