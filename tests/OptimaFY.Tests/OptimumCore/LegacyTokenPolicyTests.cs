using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The gate on the pre-password token routes. Staff tokens are off unless a host opts in, because an
/// employee code is not a credential; when a shared key is configured the opt-in alone is not enough.
/// </summary>
public sealed class LegacyTokenPolicyTests
{
    private const string Route = "POST /api/auth/agent-token";

    [Fact]
    public void Staff_tokens_are_closed_by_default()
    {
        var error = LegacyTokenPolicy.Evaluate(false, Route, new AuthOptions(), null);

        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.Forbidden, error.Code);
        Assert.Contains("/api/v1/core/auth/login", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_opted_in_route_without_a_shared_key_answers()
    {
        var options = new AuthOptions { AllowLegacyEmployeeCodeTokens = true };

        Assert.Null(LegacyTokenPolicy.Evaluate(true, Route, options, null));
    }

    [Fact]
    public void A_configured_shared_key_must_be_supplied()
    {
        var options = new AuthOptions { AllowLegacyEmployeeCodeTokens = true, LegacyTokenKey = "legacy-key" };

        var missing = LegacyTokenPolicy.Evaluate(true, Route, options, null);
        var wrong = LegacyTokenPolicy.Evaluate(true, Route, options, "not-the-key");
        var right = LegacyTokenPolicy.Evaluate(true, Route, options, "legacy-key");

        Assert.Equal(ErrorCodes.Unauthorized, missing!.Code);
        Assert.Equal(ErrorCodes.Unauthorized, wrong!.Code);
        Assert.Null(right);
    }

    [Fact]
    public void Applicant_tokens_are_closed_by_default_now_that_applicants_sign_in_themselves()
    {
        var options = new AuthOptions();

        Assert.False(options.AllowApplicantExternalIdTokens);
        Assert.False(options.AllowLegacyEmployeeCodeTokens);

        var error = LegacyTokenPolicy.Evaluate(
            options.AllowApplicantExternalIdTokens, "POST /api/auth/applicant-token", options, null);

        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.Forbidden, error!.Code);
    }
}
