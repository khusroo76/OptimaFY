using System.Text.Json.Serialization;
using OptimaFY.Core.Domain.Identity;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>What the sign-up form's client picker lists: an active, published client.</summary>
public sealed record ApplicantClientOption(
    string ClientCode,
    string ClientNameEn,
    string? ClientNameAr,
    string? CountryCode);

/// <summary>One row of the sign-up form's identity-document picker.</summary>
public sealed record ApplicantIdentityDocumentType(string Code, string LabelEn, string? LabelAr);

/// <summary>
/// The scan body. <c>ContentBase64</c> carries the document (or the zone text when the client already read
/// it); <c>MrzText</c> lets a caller post the two/three zone lines directly.
/// </summary>
public sealed record MrzScanRequest(string? ContentBase64 = null, string? ContentType = null, string? MrzText = null);

/// <summary>The fields read from the zone, as the form fills them in.</summary>
public sealed record MrzScanResponse(
    string Format,
    string DocumentNumber,
    string? PersonalNumber,
    string Nationality,
    DateOnly DateOfBirth,
    string? Sex,
    DateOnly ExpiryDate,
    string Surname,
    string GivenNames,
    string FullName,
    bool Expired)
{
    public static MrzScanResponse From(PassportMrzData data, DateOnly today) => new(
        data.Format.ToString(),
        data.DocumentNumber,
        data.PersonalNumber,
        data.Nationality,
        data.DateOfBirth,
        data.Sex,
        data.ExpiryDate,
        data.Surname,
        data.GivenNames,
        data.FullName,
        data.IsExpired(today));
}

/// <summary>
/// Self sign-up. Every member is nullable so a missing field answers 400 with the field named instead of a
/// binding failure; <c>Password</c> is optional because the platform can issue a temporary one.
/// </summary>
public sealed record ApplicantRegisterRequest(
    string? CustomerId = null,
    string? Email = null,
    string? Password = null,
    string? FullName = null,
    string? FirstName = null,
    string? LastName = null,
    string? FatherName = null,
    string? PhoneNumber = null,
    DateOnly? DateOfBirth = null,
    string? Gender = null,
    string? Nationality = null,
    string? IdentityDocumentType = null,
    string? IdentityDocumentNumber = null,
    DateOnly? IdentityDocumentExpiry = null,
    string? MrzText = null,
    int? IsDev = null);

public sealed record ApplicantRegisterResponse(
    Guid ApplicantId,
    string CustomerId,
    string Email,
    string FullName,
    bool MustChangePassword,
    IReadOnlyList<string> Warnings)
{
    /// <summary>
    /// Echoed only when the caller sent <c>isDev: 1</c> on a host that allows it - the same gate the one-time
    /// code uses, so a production host cannot be talked into returning a working password.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TemporaryPassword { get; init; }
}

/// <summary>The first step of applicant sign-in: the composite identifier plus the password.</summary>
public sealed record ApplicantSignInRequest(
    string? CustomerId = null,
    string? Email = null,
    string? Password = null,
    int? IsDev = null);

/// <summary>
/// A challenge the applicant answers with a code. <c>Purpose</c> is a stable slug (<c>sign-in</c>,
/// <c>password-change</c>, <c>password-reset</c>) so the portal can tell the flows apart.
/// </summary>
public sealed record ApplicantChallengeResponse(
    string ChallengeId,
    DateTimeOffset ExpiresAt,
    int ExpiresInSeconds,
    string Purpose,
    bool MustChangePassword = false)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IssuedOtp? Otp { get; init; }
}

/// <summary>Who the applicant token was minted for; the shape the portal reads from <c>data.user</c>.</summary>
public sealed record ApplicantSessionUser(
    Guid ApplicantId,
    string CustomerId,
    string Email,
    string FullName,
    IReadOnlyList<string> Roles);

public sealed record ApplicantSessionResponse(
    string AccessToken,
    string TokenType,
    DateTimeOffset ExpiresAt,
    ApplicantSessionUser User,
    string SessionId,
    string RefreshToken,
    DateTimeOffset RefreshExpiresAt,
    bool MustChangePassword,
    ApplicantDashboardResponse Dashboard);

/// <summary>Change password while signed in: the current password is proven before a code is issued.</summary>
public sealed record ApplicantPasswordChangeRequest(string? CurrentPassword = null, int? IsDev = null);

/// <summary>Forgotten password: the customer and email name the account, and a code goes to its mailbox.</summary>
public sealed record ApplicantForgotPasswordRequest(
    string? CustomerId = null,
    string? Email = null,
    int? IsDev = null);

public sealed record ApplicantPasswordConfirmRequest(
    string? ChallengeId = null,
    string? Otp = null,
    string? NewPassword = null,
    string? ConfirmPassword = null);

public sealed record ApplicantPasswordChangedResponse(Guid ApplicantId, DateTimeOffset ChangedAt, int SessionsRevoked);
