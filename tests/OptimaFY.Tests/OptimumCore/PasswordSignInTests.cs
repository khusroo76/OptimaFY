using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// Password sign-in. The regression these tests pin is the one this module replaced: an employee code
/// alone must never mint a token, and an unknown identifier must be indistinguishable from a wrong
/// password so the form cannot be used to enumerate staff.
/// </summary>
public sealed class PasswordSignInTests
{
    private const string Password = "Optima#2026-dev";

    private static async Task<UserResponse> RegisterAsync(
        OptimumCoreHarness harness,
        string employeeCode,
        string role = Roles.ValidationAgent,
        string password = Password)
    {
        var created = await harness.WriteAsync(services => services.GetRequiredService<UserAdmin>()
            .RegisterAsync(new RegisterUserRequest(
                employeeCode,
                $"{employeeCode.ToLowerInvariant()}@optimafy.local",
                "Test Agent",
                "HQ",
                [role],
                Password: password)));

        Assert.True(created.IsSuccess, created.Error?.Message);

        return created.Value;
    }

    private static Task<Result<SignInResult>> SignInAsync(
        OptimumCoreHarness harness,
        string? userType,
        string? identifier,
        string? password) =>
        harness.WriteAsync(services => services.GetRequiredService<PasswordSignIn>()
            .SignInAsync(new LoginRequest(userType, identifier, password)));

    private static string[] ClaimValues(string accessToken, string claimType) =>
        new JsonWebToken(accessToken).Claims
            .Where(claim => claim.Type == claimType)
            .Select(claim => claim.Value)
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();

    [Fact]
    public async Task A_correct_password_mints_a_token_for_the_agent()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var agent = await RegisterAsync(harness, "EMP-4001");

        var result = await SignInAsync(harness, "Internal", "EMP-4001", Password);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("Bearer", result.Value.TokenType);
        Assert.Equal(agent.Id, result.Value.User.UserId);
        Assert.Equal("EMP-4001", result.Value.User.EmployeeCode);
        Assert.Equal("Internal", result.Value.User.UserType);
        Assert.False(result.Value.User.IsSuperAdmin);
        Assert.Equal([Roles.ValidationAgent], result.Value.User.RoleCodes);
        Assert.Equal(
            [Permissions.ClientsRead, Permissions.LookupsRead, Permissions.OrgRead, Permissions.UsersRead],
            result.Value.User.Permissions);
        Assert.Equal(
            [Permissions.ClientsRead, Permissions.LookupsRead, Permissions.OrgRead, Permissions.UsersRead],
            ClaimValues(result.Value.AccessToken, OptimaFyClaims.Permission));
        Assert.Equal([agent.Id.ToString()], ClaimValues(result.Value.AccessToken, OptimaFyClaims.Subject));
    }

    [Fact]
    public async Task An_administrator_sign_in_is_flagged_as_super_admin()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await RegisterAsync(harness, "EMP-4002", Roles.Admin);

        var result = await SignInAsync(harness, "internal", "EMP-4002", Password);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.True(result.Value.User.IsSuperAdmin);
        Assert.Equal(Permissions.All.OrderBy(code => code, StringComparer.Ordinal),
            ClaimValues(result.Value.AccessToken, OptimaFyClaims.Permission));
    }

    [Fact]
    public async Task The_identifier_is_trimmed_and_case_insensitive()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await RegisterAsync(harness, "EMP-4003");

        var result = await SignInAsync(harness, " Internal ", "  emp-4003  ", Password);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("EMP-4003", result.Value.User.EmployeeCode);
    }

    [Fact]
    public async Task An_unknown_identifier_and_a_wrong_password_are_indistinguishable()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await RegisterAsync(harness, "EMP-4004");

        var wrongPassword = await SignInAsync(harness, "Internal", "EMP-4004", "not-the-password");
        var unknownIdentifier = await SignInAsync(harness, "Internal", "EMP-9999", "not-the-password");

        Assert.Equal(ErrorCodes.InvalidCredentials, wrongPassword.Error!.Code);
        Assert.Equal(ErrorCodes.InvalidCredentials, unknownIdentifier.Error!.Code);
        Assert.Equal(wrongPassword.Error.Message, unknownIdentifier.Error.Message);
    }

    [Fact]
    public async Task Repeated_failures_lock_the_account_even_for_the_right_password()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await RegisterAsync(harness, "EMP-4005");

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            var failed = await SignInAsync(harness, "Internal", "EMP-4005", $"wrong-{attempt}");

            Assert.Equal(ErrorCodes.InvalidCredentials, failed.Error!.Code);
        }

        var locked = await SignInAsync(harness, "Internal", "EMP-4005", Password);
        var retry = await SignInAsync(harness, "Internal", "EMP-4005", Password);

        Assert.Equal(ErrorCodes.AccountLocked, locked.Error!.Code);
        Assert.Equal(ErrorCodes.AccountLocked, retry.Error!.Code);
    }

    [Fact]
    public async Task A_successful_sign_in_clears_the_failure_counter()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await RegisterAsync(harness, "EMP-4006");

        await SignInAsync(harness, "Internal", "EMP-4006", "wrong-1");
        await SignInAsync(harness, "Internal", "EMP-4006", "wrong-2");

        var signedIn = await SignInAsync(harness, "Internal", "EMP-4006", Password);

        Assert.True(signedIn.IsSuccess, signedIn.Error?.Message);

        await SignInAsync(harness, "Internal", "EMP-4006", "wrong-3");
        await SignInAsync(harness, "Internal", "EMP-4006", "wrong-4");

        var stillOpen = await SignInAsync(harness, "Internal", "EMP-4006", Password);

        Assert.True(stillOpen.IsSuccess, stillOpen.Error?.Message);
    }

    [Fact]
    public async Task A_deactivated_agent_cannot_sign_in()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var agent = await RegisterAsync(harness, "EMP-4007");

        await harness.WriteAsync(services =>
            services.GetRequiredService<UserAdmin>().DeactivateAsync(agent.Id));

        var result = await SignInAsync(harness, "Internal", "EMP-4007", Password);

        Assert.Equal(ErrorCodes.AccountInactive, result.Error!.Code);
    }

    [Fact]
    public async Task The_user_type_is_required_and_validated()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await RegisterAsync(harness, "EMP-4008");

        var missing = await SignInAsync(harness, null, "EMP-4008", Password);
        var unknown = await SignInAsync(harness, "Contractor", "EMP-4008", Password);

        Assert.Equal(ErrorCodes.ValidationFailed, missing.Error!.Code);
        Assert.True(missing.Error.ValidationErrors!.ContainsKey("userType"));
        Assert.Equal(ErrorCodes.ValidationFailed, unknown.Error!.Code);
        Assert.True(unknown.Error.ValidationErrors!.ContainsKey("userType"));
    }

    [Fact]
    public async Task The_identifier_and_password_are_required()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var noIdentifier = await SignInAsync(harness, "Internal", " ", Password);
        var noPassword = await SignInAsync(harness, "Internal", "EMP-4009", null);

        Assert.True(noIdentifier.Error!.ValidationErrors!.ContainsKey("identifier"));
        Assert.True(noPassword.Error!.ValidationErrors!.ContainsKey("password"));
    }

    [Fact]
    public async Task Pro_and_applicant_sign_in_is_not_built_yet()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var pro = await SignInAsync(harness, "Pro", "PRO-1001", Password);
        var applicant = await SignInAsync(harness, "Applicant", "IMS-1001", Password);

        Assert.Equal(ErrorCodes.NotImplemented, pro.Error!.Code);
        Assert.Equal(ErrorCodes.NotImplemented, applicant.Error!.Code);
    }

    [Fact]
    public async Task A_password_below_the_policy_length_is_refused_at_registration()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var created = await harness.WriteAsync(services => services.GetRequiredService<UserAdmin>()
            .RegisterAsync(new RegisterUserRequest(
                "EMP-4010", "emp-4010@optimafy.local", "Test Agent", "HQ", [Roles.ValidationAgent],
                Password: "short")));

        Assert.Equal(ErrorCodes.ValidationFailed, created.Error!.Code);
        Assert.True(created.Error.ValidationErrors!.ContainsKey("Password"));
    }

    [Fact]
    public async Task An_administrator_reset_replaces_the_password()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var agent = await RegisterAsync(harness, "EMP-4011");

        var reset = await harness.WriteAsync(services => services.GetRequiredService<UserAdmin>()
            .ResetPasswordAsync(agent.Id, new SetPasswordRequest("Rotated#2026-dev")));

        Assert.True(reset.IsSuccess, reset.Error?.Message);

        var previous = await SignInAsync(harness, "Internal", "EMP-4011", Password);
        var rotated = await SignInAsync(harness, "Internal", "EMP-4011", "Rotated#2026-dev");

        Assert.Equal(ErrorCodes.InvalidCredentials, previous.Error!.Code);
        Assert.True(rotated.IsSuccess, rotated.Error?.Message);
    }
}
