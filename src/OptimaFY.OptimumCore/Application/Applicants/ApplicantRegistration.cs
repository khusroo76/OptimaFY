using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Identity;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>
/// Self sign-up against a published client. Every refusal happens before a row exists: the client must be
/// active and published, the identity-document type must be one the reference data offers, the email and
/// document number must be unused <em>for that client</em> (one mailbox may be an applicant of two clients),
/// and a password the applicant typed is judged by the same policy as every other password on the platform.
/// </summary>
public sealed class ApplicantRegistration
{
    private readonly OptimumCoreDbContext _db;
    private readonly ApplicantDirectory _directory;
    private readonly ApplicantCredentials _credentials;
    private readonly ApplicantNotifications _notifications;
    private readonly UserAuditLog _audit;
    private readonly ISystemClock _clock;
    private readonly AuthOptions _options;

    public ApplicantRegistration(
        OptimumCoreDbContext db,
        ApplicantDirectory directory,
        ApplicantCredentials credentials,
        ApplicantNotifications notifications,
        UserAuditLog audit,
        ISystemClock clock,
        IOptions<AuthOptions> options)
    {
        _db = db;
        _directory = directory;
        _credentials = credentials;
        _notifications = notifications;
        _audit = audit;
        _clock = clock;
        _options = options.Value;
    }

    public async Task<Result<ApplicantRegisterResponse>> RegisterAsync(
        ApplicantRegisterRequest request,
        CancellationToken cancellationToken = default)
    {
        var wantsDevEcho = request.IsDev == 1;

        if (wantsDevEcho && !_options.AllowDevOtpResponse)
        {
            return Result<ApplicantRegisterResponse>.Fail(ErrorCodes.DevOtpNotEnabled,
                "This host does not return secrets in responses. Set OptimumCore:Auth:AllowDevOtpResponse "
                + "to true on a development host and send isDev: 1 again.");
        }

        var errors = Validate(request);

        if (errors.Count > 0)
        {
            return Result<ApplicantRegisterResponse>.Fail(AppError.Validation(errors));
        }

        var customerId = request.CustomerId!.Trim();
        var email = Applicant.NormaliseEmail(request.Email);
        var client = await _directory.FindClientAsync(customerId, cancellationToken);

        if (client is null)
        {
            return Result<ApplicantRegisterResponse>.Fail(
                ErrorCodes.ClientNotFound, $"No client exists with code '{customerId}'.");
        }

        if (!client.IsActive)
        {
            return Result<ApplicantRegisterResponse>.Fail(
                ErrorCodes.ClientInactive, $"Client '{client.ClientCode}' is deactivated.");
        }

        if (!client.IsPublished)
        {
            return Result<ApplicantRegisterResponse>.Fail(ErrorCodes.ClientNotPublished,
                $"Client '{client.ClientCode}' has no released configuration yet, so sign-up is not open.");
        }

        var documentType = request.IdentityDocumentType!.Trim().ToUpperInvariant();

        if (!await _directory.IsIdentityDocumentTypeAsync(documentType, cancellationToken))
        {
            return Result<ApplicantRegisterResponse>.Fail(ErrorCodes.IdentityDocumentTypeNotAllowed,
                $"'{documentType}' is not an identity-document type this platform accepts.");
        }

        return await RegisterAsync(request, customerId, email, client, documentType, cancellationToken);
    }

    /// <summary>The write half, once the request has passed validation and the client and type are resolved.</summary>
    private async Task<Result<ApplicantRegisterResponse>> RegisterAsync(
        ApplicantRegisterRequest request,
        string customerId,
        string email,
        Client client,
        string documentType,
        CancellationToken cancellationToken)
    {
        var password = request.Password;
        string? temporaryPassword = null;
        var mustChangePassword = false;

        if (string.IsNullOrWhiteSpace(password))
        {
            temporaryPassword = _credentials.GenerateTemporaryPassword();
            password = temporaryPassword;
            mustChangePassword = true;
        }
        else if (_credentials.CheckPassword(password) is { } policyError)
        {
            return Result<ApplicantRegisterResponse>.Fail(policyError);
        }

        var warnings = new List<string>();
        var mrzText = ReadMrz(request.MrzText, request, warnings);

        if (mrzText.IsFailure)
        {
            return Result<ApplicantRegisterResponse>.Fail(mrzText.Error!);
        }

        var documentNumber = request.IdentityDocumentNumber!.Trim().ToUpperInvariant();
        var externalId = Applicant.ComposeExternalId(customerId, email);

        var duplicate = await _db.Applicants.AnyAsync(
            applicant => applicant.ExternalId == externalId
                || (applicant.CustomerId == client.ClientCode
                    && (applicant.Email == email
                        || (applicant.IdentityDocumentNumber != null
                            && applicant.IdentityDocumentNumber == documentNumber))),
            cancellationToken);

        if (duplicate)
        {
            return Result<ApplicantRegisterResponse>.Fail(ErrorCodes.DuplicateApplicant,
                "An applicant with that email or identity document is already registered against this client.");
        }

        var now = _clock.UtcNow;
        var fullName = string.IsNullOrWhiteSpace(request.FullName)
            ? $"{request.FirstName!.Trim()} {request.LastName!.Trim()}"
            : request.FullName.Trim();

        var applicant = Applicant.SignUp(
            customerId,
            email,
            fullName,
            request.FirstName!,
            request.LastName!,
            request.FatherName,
            request.DateOfBirth,
            request.Gender,
            request.Nationality,
            documentType,
            documentNumber,
            request.IdentityDocumentExpiry,
            request.PhoneNumber,
            mrzText.Value,
            now);

        _db.Applicants.Add(applicant);

        await _credentials.CreateAsync(applicant, password!, mustChangePassword, cancellationToken);

        _audit.RecordFor(
            applicant.Id,
            applicant.FullName,
            UserAuditActions.ApplicantRegistered,
            AuditEntityTypes.Applicant,
            applicant.Id,
            $"Applicant {applicant.Email} registered against client {client.ClientCode}.");

        _notifications.Welcome(applicant, client);

        if (temporaryPassword is not null)
        {
            _notifications.TemporaryPasswordIssued(applicant, temporaryPassword);
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ApplicantRegisterResponse>.Ok(new ApplicantRegisterResponse(
            applicant.Id,
            client.ClientCode,
            applicant.Email,
            applicant.FullName,
            mustChangePassword,
            warnings)
        {
            TemporaryPassword = request.IsDev == 1 ? temporaryPassword : null,
        });
    }

    /// <summary>Every missing or malformed field at once, so the form can red-line all of them in one pass.</summary>
    private Dictionary<string, string[]> Validate(ApplicantRegisterRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        var today = DateOnly.FromDateTime(_clock.UtcNow.UtcDateTime);

        if (string.IsNullOrWhiteSpace(request.CustomerId))
        {
            errors["customerId"] = ["A client (customer) code is required."];
        }

        if (!IsEmail(request.Email))
        {
            errors["email"] = ["A valid email address is required."];
        }

        if (string.IsNullOrWhiteSpace(request.FirstName))
        {
            errors["firstName"] = ["A first name is required."];
        }

        if (string.IsNullOrWhiteSpace(request.LastName))
        {
            errors["lastName"] = ["A last name is required."];
        }

        if (request.DateOfBirth is null)
        {
            errors["dateOfBirth"] = ["A date of birth is required."];
        }
        else if (request.DateOfBirth >= today)
        {
            errors["dateOfBirth"] = ["The date of birth must be in the past."];
        }

        if (!string.IsNullOrWhiteSpace(request.Gender)
            && request.Gender.Trim().ToUpperInvariant() is not ("M" or "F"))
        {
            errors["gender"] = ["Gender must be M or F."];
        }

        if (!IsNationality(request.Nationality))
        {
            errors["nationality"] = ["A nationality (2 or 3 letter country code) is required."];
        }

        if (string.IsNullOrWhiteSpace(request.IdentityDocumentType))
        {
            errors["identityDocumentType"] = ["An identity-document type is required."];
        }

        if (string.IsNullOrWhiteSpace(request.IdentityDocumentNumber))
        {
            errors["identityDocumentNumber"] = ["An identity-document number is required."];
        }

        if (request.IdentityDocumentExpiry is null)
        {
            errors["identityDocumentExpiry"] = ["An identity-document expiry date is required."];
        }
        else if (request.IdentityDocumentExpiry <= today)
        {
            errors["identityDocumentExpiry"] = ["The identity document has expired."];
        }

        if (request.PhoneNumber is { Length: > 32 })
        {
            errors["phoneNumber"] = ["A phone number cannot be longer than 32 characters."];
        }

        return errors;
    }

    /// <summary>
    /// Parses an MRZ the form posted with the registration and turns every difference from the typed fields
    /// into a warning: a name or number that disagrees is worth telling the applicant about, never worth
    /// refusing the sign-up over (the scan is a convenience, the typed form is the declaration).
    /// </summary>
    private Result<string?> ReadMrz(string? mrzText, ApplicantRegisterRequest request, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(mrzText))
        {
            return Result<string?>.Ok(null);
        }

        var parsed = PassportMrz.Parse(mrzText);

        if (parsed.IsFailure)
        {
            return Result<string?>.Fail(parsed.Error!);
        }

        var data = parsed.Value;

        if (!string.Equals(data.DocumentNumber, request.IdentityDocumentNumber?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add("The identity-document number does not match the machine-readable zone.");
        }

        if (request.DateOfBirth is { } dateOfBirth && dateOfBirth != data.DateOfBirth)
        {
            warnings.Add("The date of birth does not match the machine-readable zone.");
        }

        if (request.IdentityDocumentExpiry is { } expiry && expiry != data.ExpiryDate)
        {
            warnings.Add("The identity-document expiry date does not match the machine-readable zone.");
        }

        var declaredName = $"{request.FirstName} {request.LastName} {request.FullName}".ToUpperInvariant();

        if (!string.IsNullOrWhiteSpace(data.Surname)
            && !declaredName.Contains(data.Surname, StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add("The name does not match the machine-readable zone.");
        }

        return Result<string?>.Ok(string.Join('\n', data.Lines));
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

    private static bool IsNationality(string? nationality)
    {
        var trimmed = (nationality ?? string.Empty).Trim();

        return trimmed.Length is 2 or 3 && trimmed.All(char.IsAsciiLetter);
    }
}
