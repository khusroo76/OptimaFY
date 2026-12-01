using System.Security.Cryptography;
using System.Text;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;

namespace OptimaFY.OptimumCore.Application;

/// <summary>
/// Decides whether a legacy token route may answer. It is pure so the decision can be tested without
/// an HTTP host: disabled first (403, so the caller learns which endpoint to move to), then the shared
/// secret when one is configured (401), compared in constant time.
/// </summary>
public static class LegacyTokenPolicy
{
    public static AppError? Evaluate(bool enabled, string route, AuthOptions options, string? suppliedKey)
    {
        if (!enabled)
        {
            return AppError.Create(ErrorCodes.Forbidden,
                $"{route} is disabled on this host. Sign in with POST /api/v1/core/auth/login "
                + "(userType, identifier and password).");
        }

        if (string.IsNullOrWhiteSpace(options.LegacyTokenKey))
        {
            return null;
        }

        if (string.IsNullOrEmpty(suppliedKey))
        {
            return AppError.Create(ErrorCodes.Unauthorized,
                $"{route} requires the {options.LegacyTokenHeaderName} header in this environment.");
        }

        return FixedTimeEquals(suppliedKey, options.LegacyTokenKey)
            ? null
            : AppError.Create(ErrorCodes.Unauthorized,
                $"The {options.LegacyTokenHeaderName} header is not valid.");
    }

    private static bool FixedTimeEquals(string left, string right) =>
        CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(left),
            Encoding.UTF8.GetBytes(right));
}
