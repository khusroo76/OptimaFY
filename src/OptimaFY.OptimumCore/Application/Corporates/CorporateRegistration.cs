using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Corporates;

/// <summary>
/// The corporate registration form. Every member is nullable so a missing field answers 400 with the field
/// named, never a 500 from model binding.
/// </summary>
public sealed record CorporateRegisterRequest(
    string? CorporateName,
    string? ContactName,
    string? Email,
    string? Password,
    string? PhoneNumber = null,
    string? CorporateRegistrationId = null,
    string? CorporateType = null,
    string? Sponsor = null,
    string? LogoUrl = null,
    string? ContactType = null,
    string? Address = null);

public sealed record CorporateRegisterResponse(
    Guid CorporateId,
    string CorporateCode,
    string CorporateName,
    string Email,
    string ReviewStatus);

/// <summary>
/// Self registration of a corporate on the public portal. The corporate lands <c>Pending</c> with no payment
/// method; the registering person becomes the primary owner (a <see cref="Pro"/> row, Q20) with an email +
/// password credential, and the review the IMS screens drive is what makes the account Active.
/// </summary>
public sealed class CorporateRegistration
{
    private readonly OptimumCoreDbContext _db;
    private readonly CorporateCredentials _credentials;
    private readonly UserAuditLog _audit;
    private readonly ISystemClock _clock;

    public CorporateRegistration(
        OptimumCoreDbContext db,
        CorporateCredentials credentials,
        UserAuditLog audit,
        ISystemClock clock)
    {
        _db = db;
        _credentials = credentials;
        _audit = audit;
        _clock = clock;
    }

    public async Task<Result<CorporateRegisterResponse>> RegisterAsync(
        CorporateRegisterRequest request,
        CancellationToken cancellationToken = default)
    {
        var errors = Validate(request);

        if (errors.Count > 0)
        {
            return Result<CorporateRegisterResponse>.Fail(AppError.Validation(errors));
        }

        if (_credentials.CheckPassword(request.Password) is { } passwordError)
        {
            return Result<CorporateRegisterResponse>.Fail(passwordError);
        }

        var email = Corporate.NormaliseEmail(request.Email);

        if (await _credentials.EmailTakenAsync(email, cancellationToken))
        {
            return Result<CorporateRegisterResponse>.Fail(ErrorCodes.DuplicateCorporateEmail,
                $"'{email}' is already registered to another account.");
        }

        var now = _clock.UtcNow;
        var corporate = Corporate.Register(
            Corporate.GenerateCode(),
            request.CorporateName!,
            request.CorporateRegistrationId,
            request.CorporateType,
            request.Sponsor,
            request.LogoUrl,
            request.ContactName!,
            email,
            request.PhoneNumber,
            request.ContactType,
            request.Address,
            now);

        var owner = Pro.Register(
            GenerateProCode(),
            request.ContactName!,
            email,
            request.PhoneNumber,
            gender: null,
            createdBy: null,
            now);

        owner.JoinCorporate(corporate.Id, primaryOwner: true, now);

        _db.Corporates.Add(corporate);
        _db.Pros.Add(owner);

        await _credentials.SetPasswordAsync(owner, request.Password!, cancellationToken);

        _audit.RecordFor(
            owner.Id,
            owner.FullName,
            UserAuditActions.CorporateRegistered,
            AuditEntityTypes.Corporate,
            corporate.Id,
            $"Corporate {corporate.CorporateName} ({corporate.CorporateCode}) registered by {email}.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CorporateRegisterResponse>.Ok(new CorporateRegisterResponse(
            corporate.Id,
            corporate.CorporateCode,
            corporate.CorporateName,
            corporate.Email,
            CorporateReviewStatuses.ToCode(corporate.ReviewStatus)));
    }

    /// <summary>A display code for a corporate user: <c>PRO-</c> plus eight hex characters.</summary>
    public static string GenerateProCode() => $"PRO-{Guid.NewGuid():N}"[..12].ToUpperInvariant();

    private static Dictionary<string, string[]> Validate(CorporateRegisterRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.CorporateName))
        {
            errors["corporateName"] = ["A corporate name is required."];
        }

        if (string.IsNullOrWhiteSpace(request.ContactName))
        {
            errors["contactName"] = ["A contact name is required."];
        }

        if (!IsEmail(request.Email))
        {
            errors["email"] = ["A valid email address is required."];
        }

        if (string.IsNullOrWhiteSpace(request.Password))
        {
            errors["password"] = ["A password is required."];
        }

        if (request.PhoneNumber is { Length: > 32 })
        {
            errors["phoneNumber"] = ["A phone number cannot be longer than 32 characters."];
        }

        if (request.Address is { Length: > 500 })
        {
            errors["address"] = ["An address cannot be longer than 500 characters."];
        }

        return errors;
    }

    private static bool IsEmail(string? email)
    {
        var trimmed = (email ?? string.Empty).Trim();

        if (trimmed.Length is < 3 or > 320 || trimmed.Contains(' ', StringComparison.Ordinal))
        {
            return false;
        }

        var at = trimmed.IndexOf('@', StringComparison.Ordinal);

        return at > 0 && at < trimmed.Length - 1 && trimmed.IndexOf('@', at + 1) < 0;
    }
}
