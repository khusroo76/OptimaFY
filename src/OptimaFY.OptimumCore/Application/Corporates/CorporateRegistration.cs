using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Corporates;

/// <summary>
/// The corporate registration form. Every member is nullable so a missing field answers 400 with the field
/// named, never a 500 from model binding. <c>ClientCode</c> is the client the partner registers against
/// (roadmap item 18): the client must be active, published and accepting business partners.
/// <para>
/// <c>ReferenceCode</c> is the alternative way to name the client: a code the client issued for
/// reference-based registration (roadmap item 18, slice 3). When it is supplied the client is resolved from
/// the code, and a <c>ClientCode</c> sent alongside it must name the same client.
/// </para>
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
    string? Address = null,
    string? ClientCode = null,
    string? TradeName = null,
    string? BusinessActivity = null,
    string? Website = null,
    string? CountryOfRegistration = null,
    string? CountryOfOperation = null,
    string? City = null,
    string? ReferenceCode = null);

public sealed record CorporateRegisterResponse(
    Guid CorporateId,
    string CorporateCode,
    string ClientCode,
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

        var referenceCode = string.IsNullOrWhiteSpace(request.ReferenceCode)
            ? null
            : ClientReferenceCode.Normalise(request.ReferenceCode);

        Client? client;
        ClientReferenceCode? issuedCode = null;

        if (referenceCode is not null)
        {
            // The code names the client: an unknown or revoked code answers reference_code_invalid before the
            // client's switches are looked at, so a caller cannot probe which clients exist.
            issuedCode = await _db.ClientReferenceCodes
                .FirstOrDefaultAsync(row => row.Code == referenceCode, cancellationToken);

            if (issuedCode is null || !issuedCode.IsActive)
            {
                return Result<CorporateRegisterResponse>.Fail(ErrorCodes.ReferenceCodeInvalid,
                    $"The reference code '{request.ReferenceCode!.Trim()}' is not valid. Ask the client for a current code.");
            }

            client = await _db.Clients.AsNoTracking().FirstOrDefaultAsync(
                item => item.Id == issuedCode.ClientId, cancellationToken);

            if (client is null)
            {
                return Result<CorporateRegisterResponse>.Fail(ErrorCodes.ReferenceCodeInvalid,
                    $"The reference code '{request.ReferenceCode!.Trim()}' is not valid. Ask the client for a current code.");
            }

            if (!client.EnableReferenceBasedRegistration)
            {
                return Result<CorporateRegisterResponse>.Fail(
                    ErrorCodes.CorporateRegistrationClosed,
                    $"'{client.ClientCode}' does not accept reference-based registrations.");
            }

            if (!string.IsNullOrWhiteSpace(request.ClientCode)
                && !string.Equals(Client.Normalize(request.ClientCode), client.ClientCodeNormalized, StringComparison.Ordinal))
            {
                return Result<CorporateRegisterResponse>.Fail(AppError.Validation(
                    "referenceCode", "The reference code belongs to a different client."));
            }
        }
        else
        {
            client = await _db.Clients.AsNoTracking().FirstOrDefaultAsync(
                item => item.ClientCodeNormalized == Client.Normalize(request.ClientCode), cancellationToken);

            if (client is null)
            {
                return Result<CorporateRegisterResponse>.Fail(
                    AppError.Validation("clientCode", "Choose a client from the list."));
            }
        }

        if (!client.IsActive || !client.IsPublished || !client.EnableBusinessPartners)
        {
            return Result<CorporateRegisterResponse>.Fail(
                ErrorCodes.CorporateRegistrationClosed,
                $"'{client.ClientCode}' does not accept business-partner registrations.");
        }

        var now = _clock.UtcNow;
        var corporate = Corporate.Register(
            Corporate.GenerateCode(),
            client.Id,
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
            now,
            request.TradeName,
            request.BusinessActivity,
            request.Website,
            request.CountryOfRegistration,
            request.CountryOfOperation,
            request.City);

        if (client.AutoApproveBusinessPartners)
        {
            corporate.AutoApprove(
                $"Auto-approved on registration: client {client.ClientCode} accepts business partners with auto-approval.",
                now);
        }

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

        // The code is redeemed on the same save as the corporate it admitted, so a failed registration never
        // burns a redemption the client's "last used at" counter would report.
        issuedCode?.Redeem(now);

        await _credentials.SetPasswordAsync(owner, request.Password!, cancellationToken);

        _audit.RecordFor(
            owner.Id,
            owner.FullName,
            UserAuditActions.CorporateRegistered,
            AuditEntityTypes.Corporate,
            corporate.Id,
            $"Corporate {corporate.CorporateName} ({corporate.CorporateCode}) registered against client " +
            $"{client.ClientCode} by {email}" +
            (issuedCode is null ? "." : $" with reference code {issuedCode.Code}."));

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CorporateRegisterResponse>.Ok(new CorporateRegisterResponse(
            corporate.Id,
            corporate.CorporateCode,
            client.ClientCode,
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

        if (string.IsNullOrWhiteSpace(request.ClientCode) && string.IsNullOrWhiteSpace(request.ReferenceCode))
        {
            errors["clientCode"] = ["A client is required: pick a client or enter a reference code."];
        }

        if (request.TradeName is { Length: > 255 })
        {
            errors["tradeName"] = ["A trade name cannot be longer than 255 characters."];
        }

        if (request.BusinessActivity is { Length: > 100 })
        {
            errors["businessActivity"] = ["A business activity cannot be longer than 100 characters."];
        }

        if (request.Website is { Length: > 500 })
        {
            errors["website"] = ["A website cannot be longer than 500 characters."];
        }

        if (request.CountryOfRegistration is { Length: > 100 })
        {
            errors["countryOfRegistration"] = ["A country of registration cannot be longer than 100 characters."];
        }

        if (request.CountryOfOperation is { Length: > 100 })
        {
            errors["countryOfOperation"] = ["A country of operation cannot be longer than 100 characters."];
        }

        if (request.City is { Length: > 100 })
        {
            errors["city"] = ["A city cannot be longer than 100 characters."];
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
