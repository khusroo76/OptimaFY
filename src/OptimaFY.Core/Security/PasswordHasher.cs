using System.Globalization;
using System.Security.Cryptography;

namespace OptimaFY.Core.Security;

/// <summary>
/// PBKDF2-HMAC-SHA256 password hashing in a self-describing string, so the work factor can be raised
/// later without a schema change:
/// <c>pbkdf2-sha256$&lt;iterations&gt;$&lt;base64 salt&gt;$&lt;base64 hash&gt;</c>.
/// No third-party dependency: <see cref="Rfc2898DeriveBytes"/> ships with the framework, and
/// verification is constant-time so a wrong password cannot be recovered by timing the comparison.
/// </summary>
public static class PasswordHasher
{
    /// <summary>OWASP 2023 guidance for PBKDF2-HMAC-SHA256; raise it and old rows keep verifying.</summary>
    public const int DefaultIterations = 210_000;

    private const string Algorithm = "pbkdf2-sha256";
    private const int SaltSize = 16;
    private const int HashSize = 32;
    private const int PartCount = 4;

    /// <summary>Hashes a password with a fresh random salt. The clear text is never stored anywhere.</summary>
    public static string Hash(string password, int iterations = DefaultIterations)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        if (iterations < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(iterations), iterations, "Iterations must be positive.");
        }

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Derive(password, salt, iterations);

        return string.Join('$',
            Algorithm,
            iterations.ToString(CultureInfo.InvariantCulture),
            Convert.ToBase64String(salt),
            Convert.ToBase64String(hash));
    }

    /// <summary>
    /// Compares a candidate with a stored hash. A malformed or empty stored value answers <c>false</c>
    /// rather than throwing: a corrupt row must read as "wrong password", never as a 500.
    /// </summary>
    public static bool Verify(string password, string? encoded)
    {
        if (string.IsNullOrWhiteSpace(password) || string.IsNullOrWhiteSpace(encoded))
        {
            return false;
        }

        if (!TryParse(encoded, out var iterations, out var salt, out var expected))
        {
            return false;
        }

        var actual = Derive(password, salt, iterations);

        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <summary>True when the stored hash was produced with a weaker cost than the current default.</summary>
    public static bool NeedsRehash(string? encoded) =>
        !TryParse(encoded, out var iterations, out _, out var hash) || iterations < DefaultIterations
        || hash.Length != HashSize;

    private static byte[] Derive(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, HashSize);

    private static bool TryParse(
        string? encoded,
        out int iterations,
        out byte[] salt,
        out byte[] hash)
    {
        iterations = 0;
        salt = [];
        hash = [];

        if (string.IsNullOrWhiteSpace(encoded))
        {
            return false;
        }

        var parts = encoded.Split('$');

        if (parts.Length != PartCount || parts[0] != Algorithm)
        {
            return false;
        }

        if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out iterations)
            || iterations < 1)
        {
            return false;
        }

        try
        {
            salt = Convert.FromBase64String(parts[2]);
            hash = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return false;
        }

        return salt.Length > 0 && hash.Length == HashSize;
    }
}
