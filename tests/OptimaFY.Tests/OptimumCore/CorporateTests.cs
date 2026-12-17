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
/// The corporate (PRO) portal: registration lands Pending with a primary owner inside the corporate, the IMS
/// review decides status and payment method, a corporate user signs in through the two-step flow, the wallet is
/// the sum of its ledger, and a corporate's users are invited rather than given a password.
/// </summary>
public sealed class CorporateTests
{
    [Fact]
    public async Task Registration_creates_a_pending_corporate_and_a_primary_owner_pro()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var corporate = await CorporateFixture.RegisteredAsync(harness);

        Assert.Equal(CorporateReviewStatus.Pending, corporate.ReviewStatus);
        Assert.Null(corporate.PaymentMethod);
        Assert.StartsWith("CORP-", corporate.CorporateCode, StringComparison.Ordinal);
        Assert.False(corporate.IsActive);

        var owner = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Pros.SingleAsync(pro => pro.CorporateId == corporate.Id));

        Assert.True(owner.IsPrimaryOwner);
        Assert.Equal(CorporateFixture.Email, owner.Email);

        var credential = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Credentials.SingleAsync(row => row.UserType == UserType.Pro && row.SubjectId == owner.Id));

        Assert.Equal(CorporateFixture.Email, credential.Identifier);
        Assert.False(credential.MustSetPassword);
    }

    [Fact]
    public async Task Registration_refuses_an_email_that_already_has_an_account()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await CorporateFixture.RegisteredAsync(harness);

        var duplicate = await CorporateFixture.RegisterAsync(harness);

        Assert.True(duplicate.IsFailure);
        Assert.Equal(ErrorCodes.DuplicateCorporateEmail, duplicate.Error!.Code);
    }

    [Fact]
    public async Task Registration_enforces_the_password_policy()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var result = await CorporateFixture.RegisterAsync(
            harness, CorporateFixture.RegisterRequest(password: "short"));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.PasswordPolicy, result.Error!.Code);
    }

    [Fact]
    public async Task Review_sets_status_and_payment_method_and_is_audited()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var corporate = await CorporateFixture.RegisteredAsync(harness);

        var reviewed = await CorporateFixture.ReviewAsync(
            harness, corporate.Id, "active", "monthly_invoice", "KYC checked.");

        Assert.True(reviewed.IsSuccess, reviewed.Error?.Message);
        Assert.Equal("active", reviewed.Value.ReviewStatus);
        Assert.Equal("monthly_invoice", reviewed.Value.PaymentMethod);

        var stored = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Corporates.SingleAsync(row => row.Id == corporate.Id));

        Assert.Equal(CorporateReviewStatus.Active, stored.ReviewStatus);
        Assert.Equal(CorporatePaymentMethod.MonthlyInvoice, stored.PaymentMethod);
        Assert.Equal("KYC checked.", stored.Remarks);
        Assert.NotNull(stored.ReviewedAt);

        var entry = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .AuditEntries.SingleAsync(row => row.Action == UserAuditActions.CorporateReviewed));

        Assert.Equal(corporate.Id, entry.EntityId);
    }

    [Fact]
    public async Task Review_refuses_an_unknown_status()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var corporate = await CorporateFixture.RegisteredAsync(harness);

        var reviewed = await CorporateFixture.ReviewAsync(harness, corporate.Id, "approved-ish");

        Assert.True(reviewed.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, reviewed.Error!.Code);
    }

    [Fact]
    public async Task The_finance_role_grants_the_review_and_the_wallet_but_not_the_profile_write()
    {
        var grants = AccessCatalog.PermissionsFor(Roles.Finance);

        Assert.Contains(Permissions.CorporatesRead, grants);
        Assert.Contains(Permissions.CorporatesReview, grants);
        Assert.Contains(Permissions.CorporatesWallet, grants);
        Assert.DoesNotContain(Permissions.CorporatesWrite, grants);

        var kam = AccessCatalog.PermissionsFor(Roles.KeyAccountManager);

        Assert.Contains(Permissions.CorporatesRead, kam);
        Assert.Contains(Permissions.CorporatesWrite, kam);
        Assert.Contains(Permissions.CorporatesReview, kam);

        await Task.CompletedTask;
    }

    [Fact]
    public async Task Sign_in_is_two_steps_and_the_verified_session_carries_the_pro_role()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        await CorporateFixture.ApprovedAsync(harness);

        var session = await CorporateFixture.SignedInAsync(harness);

        Assert.Equal(CorporateFixture.Email, session.User.Email);
        Assert.Equal(["pro"], session.User.Roles);
        Assert.Equal("active", session.Profile.ReviewStatus);
        Assert.Equal("wallet_top_up", session.Profile.PaymentMethod);
        Assert.NotEmpty(session.AccessToken);
        Assert.NotEmpty(session.RefreshToken);
    }

    [Fact]
    public async Task A_suspended_corporate_cannot_sign_in()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        var corporate = await CorporateFixture.ApprovedAsync(harness);
        await CorporateFixture.ReviewAsync(harness, corporate.Id, "suspended", paymentMethod: null);

        var challenge = await CorporateFixture.SignInAsync(harness);

        Assert.True(challenge.IsFailure);
        Assert.Equal(ErrorCodes.CorporateNotActive, challenge.Error!.Code);
    }

    [Fact]
    public async Task A_wrong_password_is_refused_with_the_same_answer_as_an_unknown_email()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        await CorporateFixture.ApprovedAsync(harness);

        var wrong = await CorporateFixture.SignInAsync(harness, password: "Wrong#2026-password");
        var unknown = await CorporateFixture.SignInAsync(harness, email: "nobody@alnoor.example");

        Assert.True(wrong.IsFailure);
        Assert.True(unknown.IsFailure);
        Assert.Equal(ErrorCodes.InvalidCredentials, wrong.Error!.Code);
        Assert.Equal(ErrorCodes.InvalidCredentials, unknown.Error!.Code);
    }

    [Fact]
    public async Task A_top_up_adds_to_the_balance_and_a_second_currency_is_refused()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var corporate = await CorporateFixture.ApprovedAsync(harness);

        var toppedUp = await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .TopUpAsync(corporate.Id, new CorporateTopUpRequest(1500m, "SAR", "BANK-001", "Initial top-up")));

        Assert.True(toppedUp.IsSuccess, toppedUp.Error?.Message);
        Assert.Equal(1500m, toppedUp.Value.Balance);
        Assert.Equal(1500m, toppedUp.Value.TotalToppedUp);
        Assert.Equal(0m, toppedUp.Value.TotalUsed);
        Assert.Equal("SAR", toppedUp.Value.Currency);

        var mismatch = await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .TopUpAsync(corporate.Id, new CorporateTopUpRequest(100m, "USD")));

        Assert.True(mismatch.IsFailure);
        Assert.Equal(ErrorCodes.CorporateWalletCurrencyMismatch, mismatch.Error!.Code);

        var ownerId = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Pros.Where(pro => pro.CorporateId == corporate.Id && pro.IsPrimaryOwner)
            .Select(pro => pro.Id)
            .SingleAsync());
        var wallet = await harness.WriteAsync(services => services.GetRequiredService<CorporateDirectory>()
            .GetWalletAsync(ownerId));

        Assert.True(wallet.IsSuccess, wallet.Error?.Message);
        Assert.Equal(1500m, wallet.Value.Balance);
        Assert.Single(wallet.Value.Entries);
    }

    [Fact]
    public async Task An_added_member_is_invited_and_the_primary_owner_cannot_be_removed()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var corporate = await CorporateFixture.ApprovedAsync(harness);

        var added = await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .AddMemberAsync(corporate.Id, new CorporateMemberRequest("Omar Ali", "omar@alnoor.example", "966500000222")));

        Assert.True(added.IsSuccess, added.Error?.Message);
        Assert.True(added.Value.InvitationPending);
        Assert.False(added.Value.IsPrimaryOwner);

        var credential = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Credentials.SingleAsync(row => row.UserType == UserType.Pro && row.SubjectId == added.Value.ProId));

        Assert.True(credential.MustSetPassword);

        var owner = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Pros.SingleAsync(pro => pro.CorporateId == corporate.Id && pro.IsPrimaryOwner));

        var refused = await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .RemoveMemberAsync(corporate.Id, owner.Id));

        Assert.True(refused.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, refused.Error!.Code);

        var removed = await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .RemoveMemberAsync(corporate.Id, added.Value.ProId));

        Assert.True(removed.IsSuccess, removed.Error?.Message);
        Assert.False(removed.Value.IsActive);

        var members = await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .ListMembersAsync(corporate.Id));

        Assert.True(members.IsSuccess, members.Error?.Message);
        Assert.Single(members.Value);
    }

    [Fact]
    public async Task The_summary_counts_corporates_users_wallet_and_demo_requests()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var corporate = await CorporateFixture.ApprovedAsync(harness);
        await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .TopUpAsync(corporate.Id, new CorporateTopUpRequest(900m, "SAR")));
        await harness.WriteAsync(services => services.GetRequiredService<CorporateDirectory>()
            .SubmitDemoRequestAsync(new CorporateDemoRequestRequest("Sara Nasser", "sara@example.com")));

        var summary = await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .SummaryAsync());

        Assert.Equal(1, summary.TotalCorporates);
        Assert.Equal(0, summary.PendingCorporates);
        Assert.Equal(1, summary.TotalCorporateUsers);
        Assert.Equal(900m, summary.TotalWalletBalance);
        Assert.Equal(1, summary.TotalDemoRequests);
    }

    [Fact]
    public async Task The_list_filters_by_status_and_the_demo_request_is_listed()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var approved = await CorporateFixture.ApprovedAsync(harness);
        await CorporateFixture.RegisteredAsync(
            harness, CorporateFixture.RegisterRequest(corporateName: "Beta Works", email: "beta@example.com"));
        await harness.WriteAsync(services => services.GetRequiredService<CorporateDirectory>()
            .SubmitDemoRequestAsync(new CorporateDemoRequestRequest("Sara Nasser", "sara@example.com")));

        var pending = await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .ListAsync(new CorporateQuery(Status: "pending"), new PageRequest(1, 25)));

        Assert.True(pending.IsSuccess, pending.Error?.Message);
        Assert.Equal(1, pending.Value.TotalCount);
        Assert.Equal("Beta Works", pending.Value.Items[0].Profile.CorporateName);

        var active = await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .ListAsync(
                new CorporateQuery(Status: "active", PaymentMethod: "wallet_top_up"),
                new PageRequest(1, 25)));

        Assert.True(active.IsSuccess, active.Error?.Message);
        Assert.Equal(approved.Id, active.Value.Items.Single().Profile.Id);
        Assert.Equal(1, active.Value.Items.Single().MemberCount);

        var demoRequests = await harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .ListDemoRequestsAsync("new", new PageRequest(1, 25)));

        Assert.True(demoRequests.IsSuccess, demoRequests.Error?.Message);
        Assert.Equal(1, demoRequests.Value.TotalCount);
    }

    [Fact]
    public async Task A_corporate_session_refreshes_on_the_shared_route_with_the_pro_role()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        await CorporateFixture.ApprovedAsync(harness);
        var session = await CorporateFixture.SignedInAsync(harness);

        var refreshed = await harness.WriteAsync(async services =>
        {
            var rotated = await services.GetRequiredService<AuthSessions>()
                .RefreshAsync(session.RefreshToken, CancellationToken.None);

            Assert.True(rotated.IsSuccess, rotated.Error?.Message);

            return await services.GetRequiredService<PasswordSignIn>()
                .RefreshAsync(rotated.Value, CancellationToken.None);
        });

        Assert.True(refreshed.IsSuccess, refreshed.Error?.Message);
        Assert.Equal([Roles.Pro], refreshed.Value.User.RoleCodes);
        Assert.NotEqual(session.RefreshToken, refreshed.Value.RefreshToken);
    }
}
