using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// Shared setup for the applicant suites: a published client (walked through onboarding by the harness) and the
/// reference-data sets seeded the way start-up seeds them, so every test starts from a host an applicant could
/// actually register against.
/// </summary>
internal static class ApplicantFixture
{
    public const string Customer = "ACME";
    public const string Email = "applicant@example.com";
    public const string Password = "Optima#2026-applicant";
    public const string DocumentNumber = "X1234567";

    /// <summary>The ICAO specimen passport of an unrelated person, used to prove MRZ mismatches are warnings.</summary>
    public const string OtherPersonsMrz =
        "P<UTOERIKSSON<<ANNA<MARIA<<<<<<<<<<<<<<<<<<<\n"
        + "L898902C36UTO7408122F1204159ZE184226B<<<<<10";

    public static AuthOptions DevOptions => new() { AllowDevOtpResponse = true };

    public static async Task<Client> PrepareAsync(OptimumCoreHarness harness, string customer = Customer)
    {
        var client = await harness.CreatePublishedClientAsync(customer);
        await harness.SeedReferenceDataAsync();

        return client;
    }

    public static ApplicantRegisterRequest RegisterRequest(
        string customer = Customer,
        string email = Email,
        string? password = Password,
        string documentNumber = DocumentNumber,
        DateOnly? expiry = null,
        string? mrzText = null,
        int? isDev = null) => new(
            CustomerId: customer,
            Email: email,
            Password: password,
            FullName: "ANNA MARIA ERIKSSON",
            FirstName: "ANNA MARIA",
            LastName: "ERIKSSON",
            FatherName: "IBRAHIM",
            PhoneNumber: "966500000000",
            DateOfBirth: new DateOnly(1990, 1, 1),
            Gender: "F",
            Nationality: "SAU",
            IdentityDocumentType: "PASSPORT",
            IdentityDocumentNumber: documentNumber,
            IdentityDocumentExpiry: expiry ?? new DateOnly(2035, 1, 1),
            MrzText: mrzText,
            IsDev: isDev);

    public static Task<Result<ApplicantRegisterResponse>> RegisterAsync(
        OptimumCoreHarness harness,
        ApplicantRegisterRequest? request = null) =>
        harness.WriteAsync(services => services.GetRequiredService<ApplicantRegistration>()
            .RegisterAsync(request ?? RegisterRequest()));

    public static async Task<Applicant> RegisteredAsync(
        OptimumCoreHarness harness,
        ApplicantRegisterRequest? request = null)
    {
        var registered = await RegisterAsync(harness, request);

        Assert.True(registered.IsSuccess, registered.Error?.Message);

        return await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Applicants.SingleAsync(applicant => applicant.Id == registered.Value.ApplicantId));
    }

    public static Task<Result<ApplicantChallengeResponse>> SignInAsync(
        OptimumCoreHarness harness,
        string? password = Password,
        string? email = Email,
        int? isDev = 1) =>
        harness.WriteAsync(services => services.GetRequiredService<ApplicantAuthentication>()
            .SignInAsync(new ApplicantSignInRequest(Customer, email, password ?? Password, isDev)));

    public static Task<Result<ApplicantSessionResponse>> VerifyAsync(
        OptimumCoreHarness harness,
        ApplicantChallengeResponse challenge) =>
        harness.WriteAsync(services => services.GetRequiredService<ApplicantAuthentication>()
            .VerifyOtpAsync(new VerifyOtpRequest(challenge.ChallengeId, challenge.Otp?.Code)));

    /// <summary>Sign-in plus the code step, on a harness that echoes the dev OTP.</summary>
    public static async Task<ApplicantSessionResponse> SignedInAsync(OptimumCoreHarness harness)
    {
        var challenge = await SignInAsync(harness);

        Assert.True(challenge.IsSuccess, challenge.Error?.Message);
        Assert.NotNull(challenge.Value.Otp);

        var verified = await VerifyAsync(harness, challenge.Value);

        Assert.True(verified.IsSuccess, verified.Error?.Message);

        return verified.Value;
    }

    public static Task<Result<ApplicantChallengeResponse>> RequestPasswordChangeAsync(
        OptimumCoreHarness harness,
        Guid applicantId,
        string? currentPassword = Password) =>
        harness.WriteAsync(services => services.GetRequiredService<ApplicantPasswords>()
            .RequestChangeAsync(applicantId, new ApplicantPasswordChangeRequest(currentPassword, IsDev: 1)));
}
