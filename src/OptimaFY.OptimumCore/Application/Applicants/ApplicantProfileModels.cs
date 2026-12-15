using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed record ApplicantProfileResponse(
    Guid Id,
    string? CustomerId,
    string Email,
    string FullName,
    string? FirstName,
    string? LastName,
    string? FatherName,
    string? PhoneNumber,
    DateOnly? DateOfBirth,
    string? Gender,
    string? Nationality,
    string? IdentityDocumentType,
    string? IdentityDocumentNumber,
    DateOnly? IdentityDocumentExpiry,
    bool IsActive,
    DateTimeOffset RegisteredAt,
    DateTimeOffset? UpdatedAt)
{
    public static ApplicantProfileResponse From(Applicant applicant) => new(
        applicant.Id,
        applicant.CustomerId,
        applicant.Email,
        applicant.FullName,
        applicant.FirstName,
        applicant.LastName,
        applicant.FatherName,
        applicant.PhoneNumber,
        applicant.DateOfBirth,
        applicant.Gender,
        applicant.Nationality,
        applicant.IdentityDocumentType,
        applicant.IdentityDocumentNumber,
        applicant.IdentityDocumentExpiry,
        applicant.IsActive,
        applicant.CreatedAt,
        applicant.UpdatedAt);
}

/// <summary>
/// Profile edit: an omitted member keeps its value. Email, customer and the identity document are not
/// editable here - the document is what the case validated, so it changes by upload, not by typing.
/// </summary>
public sealed record ApplicantProfileUpdateRequest(
    string? FullName = null,
    string? FirstName = null,
    string? LastName = null,
    string? FatherName = null,
    string? PhoneNumber = null,
    DateOnly? DateOfBirth = null,
    string? Gender = null,
    string? Nationality = null);

public sealed record ApplicantDocumentUploadRequest(
    string? DocumentType = null,
    string? FileName = null,
    string? ContentType = null,
    string? ContentBase64 = null);

public sealed record ApplicantDocumentResponse(
    Guid Id,
    string DocumentType,
    string FileName,
    string ContentType,
    long SizeBytes,
    string Sha256,
    DateTimeOffset UploadedAt)
{
    public static ApplicantDocumentResponse From(ApplicantDocument document) => new(
        document.Id,
        document.DocumentType,
        document.FileName,
        document.ContentType,
        document.SizeBytes,
        document.Sha256,
        document.UploadedAt);
}

/// <summary>One case of the applicant, as the dashboard lists it (current status only - G14).</summary>
public sealed record ApplicantCaseSummary(
    Guid CaseId,
    string ReferenceNumber,
    string Stage,
    string Status,
    string PortalStatus,
    string? PackageCode,
    DateTimeOffset SubmittedAt,
    DateTimeOffset LastTransitionAt,
    DateTimeOffset? ClosedAt,
    bool IsOpen);

/// <summary>
/// The applicant's landing page: who they are, whether a case is in flight (the profile lock), the cases and
/// the uploaded documents. <c>CasesUnavailable</c> is true when CaseEngine could not be read: the dashboard
/// still answers, but it does not pretend the applicant has no cases.
/// </summary>
public sealed record ApplicantDashboardResponse(
    ApplicantProfileResponse Profile,
    bool HasCaseInProgress,
    bool CasesUnavailable,
    IReadOnlyList<ApplicantCaseSummary> Cases,
    IReadOnlyList<ApplicantDocumentResponse> Documents,
    string PaymentType = Domain.PaymentTypes.B2B);
