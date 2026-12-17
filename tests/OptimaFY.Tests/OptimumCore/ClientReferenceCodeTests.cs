using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Application.Corporates;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// Roadmap item 18: the client's reference codes. A code is unique platform-wide and canonical upper case, a
/// revoked code is kept so its redemptions stay explainable, and a partner who registers with a code is bound
/// to the client that issued it - the registration itself bumps the code's <c>UseCount</c> and
/// <c>LastUsedAt</c>, and an unknown, revoked or switched-off code is refused.
/// </summary>
public sealed class ClientReferenceCodeTests
{
    /// <summary>A published client that accepts business partners and reference-based registration.</summary>
    private static async Task<Client> ClientWithReferenceRegistrationAsync(OptimumCoreHarness harness)
    {
        var client = await CorporateFixture.PrepareClientAsync(harness);

        var profile = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetProfileAsync(
                client.Id,
                new SetClientProfileRequest(EnableReferenceBasedRegistration: true)));

        Assert.True(profile.IsSuccess, profile.Error?.Message);

        return client;
    }

    private static Task<OptimaFY.Core.Common.Results.Result<ClientReferenceCodeResponse>> Issue(
        OptimumCoreHarness harness,
        Guid clientId,
        IssueReferenceCodeRequest request) =>
        harness.WriteAsync(services => services.GetRequiredService<ClientReferenceCodeAdmin>()
            .IssueAsync(clientId, request));

    [Fact]
    public async Task Issuing_generates_a_code_when_none_is_given_and_canonicalises_one_that_is()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var client = await harness.CreateClientAsync("REF");

        var generated = await Issue(harness, client.Id, new IssueReferenceCodeRequest(Label: "Chamber of Commerce"));

        Assert.True(generated.IsSuccess, generated.Error?.Message);
        Assert.StartsWith("REF-", generated.Value.Code);
        Assert.Equal(12, generated.Value.Code.Length);
        Assert.Equal(generated.Value.Code.ToUpperInvariant(), generated.Value.Code);
        Assert.True(generated.Value.IsActive);
        Assert.Equal(0, generated.Value.UseCount);
        Assert.Null(generated.Value.LastUsedAt);
        Assert.Equal("Chamber of Commerce", generated.Value.Label);
        Assert.Equal(OptimumCoreHarness.Now, generated.Value.CreatedAt);

        harness.Clock.Advance(TimeSpan.FromMinutes(1));

        var named = await Issue(harness, client.Id, new IssueReferenceCodeRequest(" spring-2026 "));

        Assert.True(named.IsSuccess, named.Error?.Message);
        Assert.Equal("SPRING-2026", named.Value.Code);
        Assert.Null(named.Value.Label);

        // Newest first inside the active group.
        var listed = await harness.ReadAsync(services => services.GetRequiredService<ClientReferenceCodeAdmin>()
            .ListAsync(client.Id));

        Assert.True(listed.IsSuccess, listed.Error?.Message);
        Assert.Equal(["SPRING-2026", generated.Value.Code], listed.Value.Select(row => row.Code).ToArray());

        var audit = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .AuditEntries.CountAsync(row => row.Action == UserAuditActions.ClientReferenceCodeIssued));

        Assert.Equal(2, audit);
    }

    [Fact]
    public async Task A_code_is_unique_across_the_platform()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var first = await harness.CreateClientAsync("ONE");
        var second = await harness.CreateClientAsync("TWO");

        var issued = await Issue(harness, first.Id, new IssueReferenceCodeRequest("SHARED"));

        Assert.True(issued.IsSuccess, issued.Error?.Message);

        var clashElsewhere = await Issue(harness, second.Id, new IssueReferenceCodeRequest("shared"));

        Assert.True(clashElsewhere.IsFailure);
        Assert.Equal(ErrorCodes.ReferenceCodeExists, clashElsewhere.Error!.Code);

        var clashSameClient = await Issue(harness, first.Id, new IssueReferenceCodeRequest("Shared"));

        Assert.True(clashSameClient.IsFailure);
        Assert.Equal(ErrorCodes.ReferenceCodeExists, clashSameClient.Error!.Code);

        var listed = await harness.ReadAsync(services => services.GetRequiredService<ClientReferenceCodeAdmin>()
            .ListAsync(second.Id));

        Assert.Empty(listed.Value);
        Assert.Equal(1, await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .ClientReferenceCodes.CountAsync()));
    }

    [Fact]
    public async Task A_code_that_is_too_short_or_carries_odd_characters_is_a_validation_error()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var client = await harness.CreateClientAsync("REF");

        var tooShort = await Issue(harness, client.Id, new IssueReferenceCodeRequest("AB"));

        Assert.True(tooShort.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, tooShort.Error!.Code);
        Assert.True(tooShort.Error.ValidationErrors!.ContainsKey("code"));

        var oddCharacters = await Issue(harness, client.Id, new IssueReferenceCodeRequest("SPRING 2026!"));

        Assert.True(oddCharacters.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, oddCharacters.Error!.Code);
        Assert.True(oddCharacters.Error.ValidationErrors!.ContainsKey("code"));

        var longLabel = await Issue(
            harness, client.Id, new IssueReferenceCodeRequest("GOOD-CODE", new string('L', 201)));

        Assert.True(longLabel.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, longLabel.Error!.Code);
        Assert.True(longLabel.Error.ValidationErrors!.ContainsKey("label"));

        var unknownClient = await Issue(harness, Guid.NewGuid(), new IssueReferenceCodeRequest("GOOD-CODE"));

        Assert.True(unknownClient.IsFailure);
        Assert.Equal(ErrorCodes.ClientNotFound, unknownClient.Error!.Code);

        // Refused before anything was written: no code, no audit row.
        Assert.Equal(0, await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .ClientReferenceCodes.CountAsync()));
    }

    [Fact]
    public async Task Revoking_keeps_the_row_and_a_second_revoke_changes_nothing()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var client = await harness.CreateClientAsync("REF");
        var other = await harness.CreateClientAsync("OTHR");

        var issued = await Issue(harness, client.Id, new IssueReferenceCodeRequest("SPRING-2026"));

        Assert.True(issued.IsSuccess, issued.Error?.Message);

        var revoked = await harness.WriteAsync(services => services.GetRequiredService<ClientReferenceCodeAdmin>()
            .RevokeAsync(client.Id, issued.Value.Id));

        Assert.True(revoked.IsSuccess, revoked.Error?.Message);
        Assert.False(revoked.Value.IsActive);
        Assert.Equal(OptimumCoreHarness.Now, revoked.Value.RevokedAt);

        harness.Clock.Advance(TimeSpan.FromHours(2));

        var again = await harness.WriteAsync(services => services.GetRequiredService<ClientReferenceCodeAdmin>()
            .RevokeAsync(client.Id, issued.Value.Id));

        Assert.True(again.IsSuccess, again.Error?.Message);
        Assert.False(again.Value.IsActive);
        Assert.Equal(OptimumCoreHarness.Now, again.Value.RevokedAt);

        var foreign = await harness.WriteAsync(services => services.GetRequiredService<ClientReferenceCodeAdmin>()
            .RevokeAsync(other.Id, issued.Value.Id));

        Assert.True(foreign.IsFailure);
        Assert.Equal(ErrorCodes.ReferenceCodeNotFound, foreign.Error!.Code);

        var unknown = await harness.WriteAsync(services => services.GetRequiredService<ClientReferenceCodeAdmin>()
            .RevokeAsync(client.Id, Guid.NewGuid()));

        Assert.True(unknown.IsFailure);
        Assert.Equal(ErrorCodes.ReferenceCodeNotFound, unknown.Error!.Code);

        // Kept, not deleted: the row still lists, now inactive.
        var listed = await harness.ReadAsync(services => services.GetRequiredService<ClientReferenceCodeAdmin>()
            .ListAsync(client.Id));

        Assert.Single(listed.Value);
        Assert.Equal("SPRING-2026", listed.Value[0].Code);
        Assert.False(listed.Value[0].IsActive);

        var audit = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .AuditEntries.CountAsync(row => row.Action == UserAuditActions.ClientReferenceCodeRevoked));

        Assert.Equal(1, audit);
    }

    [Fact]
    public async Task Registration_with_a_code_binds_the_partner_to_the_client_that_issued_it()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var client = await ClientWithReferenceRegistrationAsync(harness);
        var issued = await Issue(harness, client.Id, new IssueReferenceCodeRequest("SPRING-2026"));

        Assert.True(issued.IsSuccess, issued.Error?.Message);

        // The code names the client: the partner sends no ClientCode at all, and the code is typed in any case.
        var registered = await CorporateFixture.RegisterAsync(
            harness,
            CorporateFixture.RegisterRequest(clientCode: null) with { ReferenceCode = " spring-2026 " });

        Assert.True(registered.IsSuccess, registered.Error?.Message);
        Assert.Equal(client.ClientCode, registered.Value.ClientCode);

        var corporate = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Corporates.SingleAsync());

        Assert.Equal(client.Id, corporate.ClientId);

        var afterFirst = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .ClientReferenceCodes.AsNoTracking().SingleAsync(row => row.Id == issued.Value.Id));

        Assert.Equal(1, afterFirst.UseCount);
        Assert.Equal(OptimumCoreHarness.Now, afterFirst.LastUsedAt);

        harness.Clock.Advance(TimeSpan.FromMinutes(15));

        var second = await CorporateFixture.RegisterAsync(
            harness,
            CorporateFixture.RegisterRequest(
                    corporateName: "Beta Works",
                    email: "beta@example.com",
                    clientCode: null) with
            {
                CorporateRegistrationId = "CR-2020202020",
                ReferenceCode = "SPRING-2026",
            });

        Assert.True(second.IsSuccess, second.Error?.Message);
        Assert.Equal(client.ClientCode, second.Value.ClientCode);

        var afterSecond = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .ClientReferenceCodes.AsNoTracking().SingleAsync(row => row.Id == issued.Value.Id));

        Assert.Equal(2, afterSecond.UseCount);
        Assert.Equal(OptimumCoreHarness.Now.AddMinutes(15), afterSecond.LastUsedAt);

        // Both partners belong to the same client: the code is the selector, not a hint.
        Assert.Equal(2, await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Corporates.CountAsync(row => row.ClientId == client.Id)));
    }

    [Fact]
    public async Task Registration_refuses_unknown_revoked_and_switched_off_codes()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var client = await ClientWithReferenceRegistrationAsync(harness);

        var unknown = await CorporateFixture.RegisterAsync(
            harness,
            CorporateFixture.RegisterRequest(clientCode: null) with { ReferenceCode = "NOPE-CODE" });

        Assert.True(unknown.IsFailure);
        Assert.Equal(ErrorCodes.ReferenceCodeInvalid, unknown.Error!.Code);

        var issued = await Issue(harness, client.Id, new IssueReferenceCodeRequest("SPRING-2026"));

        Assert.True(issued.IsSuccess, issued.Error?.Message);

        var revoked = await harness.WriteAsync(services => services.GetRequiredService<ClientReferenceCodeAdmin>()
            .RevokeAsync(client.Id, issued.Value.Id));

        Assert.True(revoked.IsSuccess, revoked.Error?.Message);

        var withRevoked = await CorporateFixture.RegisterAsync(
            harness,
            CorporateFixture.RegisterRequest(clientCode: null) with { ReferenceCode = "SPRING-2026" });

        Assert.True(withRevoked.IsFailure);
        Assert.Equal(ErrorCodes.ReferenceCodeInvalid, withRevoked.Error!.Code);

        // The code is live, but its client has not turned reference-based registration on.
        var closedClient = await CorporateFixture.PrepareClientAsync(harness, "NOREF");
        var closedCode = await Issue(harness, closedClient.Id, new IssueReferenceCodeRequest("CLOSED-2026"));

        Assert.True(closedCode.IsSuccess, closedCode.Error?.Message);

        var switchedOff = await CorporateFixture.RegisterAsync(
            harness,
            CorporateFixture.RegisterRequest(clientCode: null) with { ReferenceCode = "CLOSED-2026" });

        Assert.True(switchedOff.IsFailure);
        Assert.Equal(ErrorCodes.CorporateRegistrationClosed, switchedOff.Error!.Code);

        // A live code issued by another, switched-on client does not override the ClientCode the caller sent.
        var altClient = await CorporateFixture.PrepareClientAsync(harness, "ALT");
        var altProfile = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetProfileAsync(altClient.Id, new SetClientProfileRequest(EnableReferenceBasedRegistration: true)));

        Assert.True(altProfile.IsSuccess, altProfile.Error?.Message);

        var otherCode = await Issue(harness, altClient.Id, new IssueReferenceCodeRequest("OTHER-2026"));

        Assert.True(otherCode.IsSuccess, otherCode.Error?.Message);

        var mismatched = await CorporateFixture.RegisterAsync(
            harness,
            CorporateFixture.RegisterRequest() with { ReferenceCode = "OTHER-2026" });

        Assert.True(mismatched.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, mismatched.Error!.Code);
        Assert.True(mismatched.Error.ValidationErrors!.ContainsKey("referenceCode"));

        var neither = await CorporateFixture.RegisterAsync(
            harness, CorporateFixture.RegisterRequest(clientCode: null));

        Assert.True(neither.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, neither.Error!.Code);
        Assert.True(neither.Error.ValidationErrors!.ContainsKey("clientCode"));

        // No refused attempt redeemed a code and no corporate was created.
        Assert.Equal(0, await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Corporates.CountAsync()));

        var uses = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .ClientReferenceCodes.AsNoTracking().Select(row => row.UseCount).ToArrayAsync());

        Assert.All(uses, count => Assert.Equal(0, count));
    }
}
