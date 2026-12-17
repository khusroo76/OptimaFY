using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.Corporates;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// Corporate permissions (roadmap item 19, slice 4): the primary owner holds every permission implicitly and
/// the token carries the codes on a claim of their own while the role stays <c>pro</c>; a member starts with
/// none and gets exactly what is granted; the trade gate refuses a pending corporate, a missing permission and
/// a deactivated user; and a refresh re-reads the permissions from the PRO row.
/// </summary>
public sealed class CorporatePermissionTests
{
    private const string MemberPassword = "Member#2026-corporate";

    [Fact]
    public async Task A_primary_owner_token_carries_every_permission_and_the_role_stays_pro()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        await CorporateFixture.ApprovedAsync(harness);

        var session = await CorporateFixture.SignedInAsync(harness);

        Assert.Equal([Roles.Pro], session.User.Roles);
        Assert.Equal(
            [CorporatePermissions.CreateCase, CorporatePermissions.ViewBilling,
                CorporatePermissions.ViewAllCases, CorporatePermissions.ManageUsers],
            session.User.Permissions);

        var token = new JsonWebTokenHandler().ReadJsonWebToken(session.AccessToken);
        var permissionClaims = token.Claims
            .Where(claim => claim.Type == OptimaFyClaims.CorporatePermission)
            .Select(claim => claim.Value)
            .ToArray();

        Assert.Equal(session.User.Permissions, permissionClaims);
        Assert.Equal([Roles.Pro], token.Claims.Where(claim => claim.Type == OptimaFyClaims.Role).Select(c => c.Value));
        Assert.Equal(nameof(CaseActor.Pro), token.Claims.Single(claim => claim.Type == OptimaFyClaims.Actor).Value);

        // Slice 9: the sign-in code is queued with the corporate worded template.
        var outbox = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .OutboxMessages.ToArrayAsync());

        Assert.Contains(outbox, row => row.Payload.Contains("corporate.auth.otp", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_member_holds_only_what_is_granted_and_the_primary_owner_cannot_be_demoted()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        var corporate = await CorporateFixture.ApprovedAsync(harness);
        var ownerId = await CorporateFixture.OwnerIdAsync(harness, corporate.Id);

        var added = await harness.WriteAsync(services => services.GetRequiredService<CorporateMembers>()
            .AddAsync(corporate.Id, new CorporateMemberRequest(
                "Omar Ali", "omar@alnoor.example", "966500000222",
                [CorporatePermissions.CreateCase, CorporatePermissions.ViewBilling])));

        Assert.True(added.IsSuccess, added.Error?.Message);
        Assert.Equal(
            [CorporatePermissions.CreateCase, CorporatePermissions.ViewBilling],
            added.Value.Permissions);

        // Omitting the array keeps what the member has; sending one replaces it wholesale.
        var renamed = await harness.WriteAsync(services => services.GetRequiredService<CorporateMembers>()
            .UpdateAsync(corporate.Id, added.Value.ProId, new CorporateMemberUpdateRequest(FullName: "Omar Saleh")));

        Assert.True(renamed.IsSuccess, renamed.Error?.Message);
        Assert.Equal(
            [CorporatePermissions.CreateCase, CorporatePermissions.ViewBilling],
            renamed.Value.Permissions);

        var granted = await harness.WriteAsync(services => services.GetRequiredService<CorporateMembers>()
            .UpdateAsync(
                corporate.Id,
                added.Value.ProId,
                new CorporateMemberUpdateRequest(Permissions: [CorporatePermissions.ViewAllCases])));

        Assert.True(granted.IsSuccess, granted.Error?.Message);
        Assert.Equal([CorporatePermissions.ViewAllCases], granted.Value.Permissions);

        var stored = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Pros.SingleAsync(pro => pro.Id == added.Value.ProId));

        Assert.Equal(CorporatePermission.ViewAllCases, stored.Permissions);
        Assert.False(stored.HasPermission(CorporatePermission.CreateCase));

        var demoted = await harness.WriteAsync(services => services.GetRequiredService<CorporateMembers>()
            .UpdateAsync(
                corporate.Id,
                ownerId,
                new CorporateMemberUpdateRequest(Permissions: [CorporatePermissions.ViewBilling])));

        Assert.True(demoted.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, demoted.Error!.Code);

        var unknown = await harness.WriteAsync(services => services.GetRequiredService<CorporateMembers>()
            .UpdateAsync(
                corporate.Id,
                added.Value.ProId,
                new CorporateMemberUpdateRequest(Permissions: ["manage_everything"])));

        Assert.True(unknown.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, unknown.Error!.Code);

        var listed = await harness.WriteAsync(services => services.GetRequiredService<CorporateMembers>()
            .ListAsync(corporate.Id));

        Assert.True(listed.IsSuccess, listed.Error?.Message);
        Assert.Equal([CorporatePermissions.ViewAllCases], listed.Value.Single(m => m.ProId == added.Value.ProId).Permissions);
        Assert.Equal(4, listed.Value.Single(m => m.ProId == ownerId).Permissions.Count);
    }

    [Fact]
    public async Task The_gate_refuses_a_pending_corporate_a_missing_permission_and_a_deactivated_user()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        var pending = await CorporateFixture.RegisteredAsync(harness);
        var pendingOwner = await CorporateFixture.OwnerIdAsync(harness, pending.Id);

        var refusedPending = await harness.WriteAsync(services => services.GetRequiredService<CorporateGate>()
            .RequireActiveAsync(pendingOwner));

        Assert.True(refusedPending.IsFailure);
        Assert.Equal(ErrorCodes.CorporateNotActive, refusedPending.Error!.Code);
        Assert.Contains("pending review", refusedPending.Error!.Message);

        var approved = await CorporateFixture.ReviewAsync(harness, pending.Id, "active", "wallet_top_up");

        Assert.True(approved.IsSuccess, approved.Error?.Message);

        var owner = await harness.WriteAsync(services => services.GetRequiredService<CorporateGate>()
            .RequireActiveAsync(pendingOwner, CorporatePermission.ManageUsers));

        Assert.True(owner.IsSuccess, owner.Error?.Message);
        Assert.Equal(pending.Id, owner.Value.Corporate.Id);
        Assert.True(owner.Value.User.IsPrimaryOwner);

        var added = await harness.WriteAsync(services => services.GetRequiredService<CorporateMembers>()
            .AddAsync(pending.Id, new CorporateMemberRequest("Omar Ali", "omar@alnoor.example")));

        Assert.True(added.IsSuccess, added.Error?.Message);
        Assert.Empty(added.Value.Permissions);

        var noPermission = await harness.WriteAsync(services => services.GetRequiredService<CorporateGate>()
            .RequireActiveAsync(added.Value.ProId, CorporatePermission.ManageUsers));

        Assert.True(noPermission.IsFailure);
        Assert.Equal(ErrorCodes.CorporatePermissionDenied, noPermission.Error!.Code);

        var trade = await harness.WriteAsync(services => services.GetRequiredService<CorporateGate>()
            .RequireActiveAsync(added.Value.ProId, CorporatePermission.CreateCase));

        Assert.True(trade.IsFailure);
        Assert.Equal(ErrorCodes.CorporatePermissionDenied, trade.Error!.Code);

        // No permission asked: the corporate only has to be Active.
        var readable = await harness.WriteAsync(services => services.GetRequiredService<CorporateGate>()
            .RequireActiveAsync(added.Value.ProId));

        Assert.True(readable.IsSuccess, readable.Error?.Message);

        await harness.WriteAsync(services => services.GetRequiredService<CorporateMembers>()
            .UpdateAsync(
                pending.Id,
                added.Value.ProId,
                new CorporateMemberUpdateRequest(Permissions: [CorporatePermissions.ManageUsers])));

        var granted = await harness.WriteAsync(services => services.GetRequiredService<CorporateGate>()
            .RequireActiveAsync(added.Value.ProId, CorporatePermission.ManageUsers));

        Assert.True(granted.IsSuccess, granted.Error?.Message);

        await harness.WriteAsync(services => services.GetRequiredService<CorporateMembers>()
            .UpdateAsync(pending.Id, added.Value.ProId, new CorporateMemberUpdateRequest(IsActive: false)));

        var deactivated = await harness.WriteAsync(services => services.GetRequiredService<CorporateGate>()
            .RequireActiveAsync(added.Value.ProId, CorporatePermission.ManageUsers));

        Assert.True(deactivated.IsFailure);
        Assert.Equal(ErrorCodes.AccountInactive, deactivated.Error!.Code);

        await CorporateFixture.ReviewAsync(harness, pending.Id, "suspended", paymentMethod: null);

        var suspended = await harness.WriteAsync(services => services.GetRequiredService<CorporateGate>()
            .RequireActiveAsync(pendingOwner, CorporatePermission.ManageUsers));

        Assert.True(suspended.IsFailure);
        Assert.Equal(ErrorCodes.CorporateNotActive, suspended.Error!.Code);
    }

    [Fact]
    public async Task An_invited_member_signs_in_with_the_granted_permissions_and_a_refresh_keeps_them()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        var corporate = await CorporateFixture.ApprovedAsync(harness);

        var added = await harness.WriteAsync(services => services.GetRequiredService<CorporateMembers>()
            .AddAsync(corporate.Id, new CorporateMemberRequest(
                "Omar Ali", "omar@alnoor.example", Permissions: [CorporatePermissions.ViewBilling])));

        Assert.True(added.IsSuccess, added.Error?.Message);

        var requested = await ForgotAsync(harness, "omar@alnoor.example");

        Assert.True(requested.IsSuccess, requested.Error?.Message);

        var confirmed = await ConfirmAsync(harness, requested.Value);

        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);

        var challenge = await CorporateFixture.SignInAsync(
            harness, email: "omar@alnoor.example", password: MemberPassword);

        Assert.True(challenge.IsSuccess, challenge.Error?.Message);
        Assert.NotNull(challenge.Value.Otp);

        var verified = await harness.WriteAsync(services => services.GetRequiredService<CorporateAuthentication>()
            .VerifyOtpAsync(new VerifyOtpRequest(challenge.Value.ChallengeId, challenge.Value.Otp!.Code)));

        Assert.True(verified.IsSuccess, verified.Error?.Message);
        Assert.Equal([Roles.Pro], verified.Value.User.Roles);
        Assert.Equal([CorporatePermissions.ViewBilling], verified.Value.User.Permissions);

        await harness.WriteAsync(services => services.GetRequiredService<CorporateMembers>()
            .UpdateAsync(
                corporate.Id,
                added.Value.ProId,
                new CorporateMemberUpdateRequest(
                    Permissions: [CorporatePermissions.ViewBilling, CorporatePermissions.CreateCase])));

        var refreshed = await harness.WriteAsync(async services =>
        {
            var rotated = await services.GetRequiredService<AuthSessions>()
                .RefreshAsync(verified.Value.RefreshToken, CancellationToken.None);

            Assert.True(rotated.IsSuccess, rotated.Error?.Message);

            return await services.GetRequiredService<PasswordSignIn>()
                .RefreshAsync(rotated.Value, CancellationToken.None);
        });

        Assert.True(refreshed.IsSuccess, refreshed.Error?.Message);
        Assert.Equal(
            [CorporatePermissions.CreateCase, CorporatePermissions.ViewBilling],
            refreshed.Value.User.Permissions);

        var token = new JsonWebTokenHandler().ReadJsonWebToken(refreshed.Value.AccessToken);

        Assert.Equal(
            [CorporatePermissions.CreateCase, CorporatePermissions.ViewBilling],
            token.Claims.Where(claim => claim.Type == OptimaFyClaims.CorporatePermission).Select(c => c.Value));
    }

    private static Task<Result<CorporateChallengeResponse>> ForgotAsync(
        OptimumCoreHarness harness,
        string email) =>
        harness.WriteAsync(services => services.GetRequiredService<CorporatePasswords>()
            .RequestResetAsync(new CorporateForgotPasswordRequest(email, 1)));

    private static Task<Result<CorporatePasswordChangedResponse>> ConfirmAsync(
        OptimumCoreHarness harness,
        CorporateChallengeResponse challenge) =>
        harness.WriteAsync(services => services.GetRequiredService<CorporatePasswords>()
            .ConfirmAsync(new CorporatePasswordConfirmRequest(
                challenge.ChallengeId, challenge.Otp?.Code, MemberPassword, null)));
}