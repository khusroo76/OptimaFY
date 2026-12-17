using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.Corporates;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// Shared setup for the corporate suites: the registration form a corporate posts on the public portal, the
/// review call the IMS makes, and the two-step sign-in a corporate user walks through.
/// </summary>
internal static class CorporateFixture
{
    public const string CorporateName = "Al Noor Trading Est.";
    public const string ContactName = "Layla Hassan";
    public const string Email = "layla@alnoor.example";
    public const string Password = "Optima#2026-corporate";

    public static AuthOptions DevOptions => new() { AllowDevOtpResponse = true };

    public static CorporateRegisterRequest RegisterRequest(
        string corporateName = CorporateName,
        string email = Email,
        string? password = Password) => new(
            CorporateName: corporateName,
            ContactName: ContactName,
            Email: email,
            Password: password,
            PhoneNumber: "966500000111",
            CorporateRegistrationId: "CR-1010101010",
            CorporateType: "LIMITED_LIABILITY",
            Sponsor: "OptimaFY",
            ContactType: "OWNER",
            Address: "Riyadh");

    public static Task<Result<CorporateRegisterResponse>> RegisterAsync(
        OptimumCoreHarness harness,
        CorporateRegisterRequest? request = null) =>
        harness.WriteAsync(services => services.GetRequiredService<CorporateRegistration>()
            .RegisterAsync(request ?? RegisterRequest()));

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
