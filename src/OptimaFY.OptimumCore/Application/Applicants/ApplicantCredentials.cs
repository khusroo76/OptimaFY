using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>
/// The applicant's sign-in identity in one place: the composite identifier (<c>{CLIENTCODE}:{email}</c>), the
/// password policy check, the temporary password the platform can issue, and the credential write that goes
/// with either. Sign-up, password confirm and the reset flow all come through here so they cannot drift apart.
/// </summary>
public sealed class ApplicantCredentials
{
    private const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const string Lower = "abcdefghijkmnpqrstuvwxyz";
    private const string Digits = "23456789";
    private const string Specials = "!@#$%&*?-_";
    private const int PreferredTemporaryLength = 14;

    private readonly OptimumCoreDbContext _db;
    private readonly CredentialStore _credentials;
    private readonly ISystemClock _clock;
    private readonly AuthOptions _options;

    public ApplicantCredentials(
        OptimumCoreDbContext db,
        CredentialStore credentials,
        ISystemClock clock,
        IOptions<AuthOptions> options)
    {
        _db = db;
        _credentials = credentials;
        _clock = clock;
        _options = options.Value;
    }

    /// <summary>The identifier the credential row is keyed by; also the applicant's <c>ExternalId</c>.</summary>
    public static string Identifier(string customerId, string email) =>
        Applicant.ComposeExternalId(customerId, email);

    /// <summary>
    /// Null when the password satisfies the policy, otherwise the rule-per-violation error the form highlights.
    /// <paramref name="field"/> is the JSON name, so the response red-lines the right input.
    /// </summary>
    public AppError? CheckPassword(string? password, string field = PasswordPolicy.Field)
    {
        var violations = PasswordPolicy.Evaluate(password, _options.Password);

        if (violations.Count == 0)
        {
            return null;
        }

        return AppError.Rules(
            ErrorCodes.PasswordPolicy,
            "The password does not meet the password policy.",
            field,
            violations.Select(violation => (violation.Code, violation.Message)).ToArray());
    }

    /// <summary>
    /// A password nobody chose: generated from the cryptographic RNG, guaranteed to satisfy every rule the policy
    /// currently enforces, and shuffled so the required characters are not in fixed positions.
    /// </summary>
    public string GenerateTemporaryPassword()
    {
        var (minimum, maximum) = PasswordPolicy.Lengths(_options.Password);
        var length = Math.Min(Math.Max(minimum, PreferredTemporaryLength), maximum);
        var alphabet = Upper + Lower + Digits + Specials;
        var characters = new List<char>(length)
        {
            Pick(Upper),
            Pick(Lower),
            Pick(Digits),
            Pick(Specials),
        };

        while (characters.Count < length)
        {
            characters.Add(Pick(alphabet));
        }

        for (var index = characters.Count - 1; index > 0; index--)
        {
            var swap = RandomNumberGenerator.GetInt32(index + 1);
            (characters[index], characters[swap]) = (characters[swap], characters[index]);
        }

        var password = new string(characters.ToArray());

        return PasswordPolicy.Evaluate(password, _options.Password).Count == 0
            ? password
            : throw new InvalidOperationException(
                "The password policy cannot be satisfied by the temporary-password generator.");
    }

    /// <summary>
    /// Creates or replaces the applicant's credential. A temporary password is marked as one, so the next
    /// sign-in answers <c>mustChangePassword</c> and the portal routes straight to the change flow.
    /// </summary>
    public async Task<CoreCredential> CreateAsync(
        Applicant applicant,
        string password,
        bool mustChangePassword,
        CancellationToken cancellationToken = default)
    {
        var credential = await _credentials.SetPasswordAsync(
            UserType.Applicant,
            applicant.Id,
            applicant.ExternalId,
            password,
            cancellationToken);

        if (mustChangePassword)
        {
            credential.RequirePasswordChange(_clock.UtcNow);
        }

        return credential;
    }

    public Task<CoreCredential?> FindCredentialAsync(
        string customerId,
        string email,
        CancellationToken cancellationToken = default) =>
        _credentials.FindAsync(UserType.Applicant, Identifier(customerId, email), cancellationToken);

    public Task<CoreCredential?> FindCredentialForApplicantAsync(
        Guid applicantId,
        CancellationToken cancellationToken = default) =>
        _credentials.FindForSubjectAsync(UserType.Applicant, applicantId, cancellationToken);

    /// <summary>Looks an account up by the pair the applicant types; null when there is none.</summary>
    public Task<Applicant?> FindByEmailAsync(
        string customerId,
        string email,
        CancellationToken cancellationToken = default)
    {
        var externalId = Identifier(customerId, email);

        return _db.Applicants.FirstOrDefaultAsync(applicant => applicant.ExternalId == externalId, cancellationToken);
    }

    public Task<Applicant?> FindByIdAsync(Guid applicantId, CancellationToken cancellationToken = default) =>
        _db.Applicants.FirstOrDefaultAsync(applicant => applicant.Id == applicantId, cancellationToken);

    private static char Pick(string alphabet) => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
}
