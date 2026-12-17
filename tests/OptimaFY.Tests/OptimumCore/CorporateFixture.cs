using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Application.Corporates;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// Shared setup for the corporate suites: the registration form a corporate posts on the public portal, the
/// review call the IMS makes, and the two-step sign-in a corporate user walks through. Registration names a
/// client (roadmap item 18), so the fixture publishes one with the business-partner switch on before the
/// first registration.
/// </summary>
internal static class CorporateFixture
{
    public const string CorporateName = "Al Noor Trading Est.";
    public const string ContactName = "Layla Hassan";
    public const string Email = "layla@alnoor.example";
    public const string Password = "Optima#2026-corporate";
    public const string ClientCode = "SCE";

    public static AuthOptions DevOptions => new() { AllowDevOtpResponse = true };

    /// <summary>
    /// Publishes a client through the real onboarding flow and sets its business-partner switches. The first
    /// client on a harness walks the onboarding fixture; later codes adopt the global catalogue it created.
    /// </summary>
    public static async Task<Client> PrepareClientAsync(
        OptimumCoreHarness harness,
        string clientCode = ClientCode,
        bool enableBusinessPartners = true,
        bool autoApproveBusinessPartners = false)
    {
        var snapshot = await harness.ReadAsync(async services =>
        {
            var db = services.GetRequiredService<OptimumCoreDbContext>();

            return new
            {
                Any = await db.Clients.AnyAsync(),
                Existing = await db.Clients.FirstOrDefaultAsync(client => client.ClientCode == clientCode),
            };
        });

        var client = snapshot.Existing ?? (snapshot.Any
            ? await harness.CreateAdditionalPublishedClientAsync(clientCode)
            : await harness.CreatePublishedClientAsync(clientCode));

        var updated = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetPortalFeaturesAsync(client.Id, enableBusinessPartners, autoApproveBusinessPartners));

        Assert.True(updated.IsSuccess, updated.Error?.Message);

        return client;
    }

    /// <summary>Publishes the default client when the harness has none yet, so a registration has one to name.</summary>
    public static async Task EnsureClientAsync(OptimumCoreHarness harness)
    {
        var exists = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Clients.AnyAsync(client => client.ClientCode == ClientCode));

        if (!exists)
        {
            await PrepareClientAsync(harness);
        }
    }

    public static CorporateRegisterRequest RegisterRequest(
        string corporateName = CorporateName,
        string email = Email,
        string? password = Password,
        string? clientCode = ClientCode) => new(
            CorporateName: corporateName,
            ContactName: ContactName,
            Email: email,
            Password: password,
            PhoneNumber: "966500000111",
            CorporateRegistrationId: "CR-1010101010",
            CorporateType: "LIMITED_LIABILITY",
            Sponsor: "OptimaFY",
            ContactType: "OWNER",
            Address: "Riyadh",
            ClientCode: clientCode);

    public static async Task<Result<CorporateRegisterResponse>> RegisterAsync(
        OptimumCoreHarness harness,
        CorporateRegisterRequest? request = null)
    {
        await EnsureClientAsync(harness);

        return await harness.WriteAsync(services => services.GetRequiredService<CorporateRegistration>()
            .RegisterAsync(request ?? RegisterRequest()));
    }

    public static async Task<Corporate> RegisteredAsync(
        OptimumCoreHarness harness,
        CorporateRegisterRequest? request = null)
    {
        var registered = await RegisterAsync(harness, request);

        Assert.True(registered.IsSuccess, registered.Error?.Message);

        return await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Corporates.SingleAsync(corporate => corporate.Id == registered.Value.CorporateId));
    }

    /// <summary>Registers the corporate and runs the IMS review that makes it Active.</summary>
    public static async Task<Corporate> ApprovedAsync(
        OptimumCoreHarness harness,
        CorporateRegisterRequest? request = null,
        string paymentMethod = "wallet_top_up")
    {
        var corporate = await RegisteredAsync(harness, request);
        var reviewed = await ReviewAsync(harness, corporate.Id, "active", paymentMethod);

        Assert.True(reviewed.IsSuccess, reviewed.Error?.Message);

        return await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Corporates.SingleAsync(row => row.Id == corporate.Id));
    }

    public static Task<Result<CorporateProfileResponse>> ReviewAsync(
        OptimumCoreHarness harness,
        Guid corporateId,
        string status = "active",
        string? paymentMethod = "wallet_top_up",
        string? remarks = "Approved") =>
        harness.WriteAsync(services => services.GetRequiredService<CorporateAdmin>()
            .ReviewAsync(corporateId, new CorporateReviewRequest(status, paymentMethod, remarks)));

    /// <summary>The Pro row of the corporate's primary owner - the account registration created.</summary>
    public static Task<Guid> OwnerIdAsync(OptimumCoreHarness harness, Guid corporateId) =>
        harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Pros.Where(pro => pro.CorporateId == corporateId && pro.IsPrimaryOwner)
            .Select(pro => pro.Id)
            .SingleAsync());

    public static Task<Result<CorporateChallengeResponse>> SignInAsync(
        OptimumCoreHarness harness,
        string? email = Email,
        string? password = Password,
        int? isDev = 1) =>
        harness.WriteAsync(services => services.GetRequiredService<CorporateAuthentication>()
            .SignInAsync(new CorporateSignInRequest(email, password ?? Password, isDev)));

    public static async Task<CorporateSessionResponse> SignedInAsync(OptimumCoreHarness harness)
    {
        var challenge = await SignInAsync(harness);

        Assert.True(challenge.IsSuccess, challenge.Error?.Message);
        Assert.NotNull(challenge.Value.Otp);

        var verified = await harness.WriteAsync(services => services.GetRequiredService<CorporateAuthentication>()
            .VerifyOtpAsync(new VerifyOtpRequest(challenge.Value.ChallengeId, challenge.Value.Otp!.Code)));

        Assert.True(verified.IsSuccess, verified.Error?.Message);

        return verified.Value;
    }
}
