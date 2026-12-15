using System.Text.Json;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>The applicant part of a draft: who the application is about.</summary>
public sealed record ApplicantDraftPersona(
    string? FullName = null,
    string? Email = null,
    string? PhoneNumber = null,
    string? DateOfBirth = null,
    string? Nationality = null,
    string? Gender = null);

/// <summary>One check in the draft data: the per-check reference, the values and the uploaded document ids.</summary>
public sealed record ApplicantDraftCheck(
    string CheckReference,
    string CheckCode,
    Dictionary<string, JsonElement>? Values = null,
    IReadOnlyList<Guid>? DocumentIds = null);

/// <summary>The draft body stored as JSON: persona, identity and the checks the applicant filled in.</summary>
public sealed record ApplicantDraftData(
    ApplicantDraftPersona? Persona = null,
    Dictionary<string, JsonElement>? Identity = null,
    IReadOnlyList<ApplicantDraftCheck>? Checks = null);

public sealed record SaveApplicantDraftRequest(
    string? DraftNumber = null,
    string? PackageCode = null,
    IReadOnlyList<string>? SelectedOptionalChecks = null,
    ApplicantDraftData? Data = null);

public sealed record ApplicantDraftResponse(
    Guid Id,
    string DraftNumber,
    string PackageCode,
    IReadOnlyList<string> SelectedOptionalChecks,
    ApplicantDraftData Data,
    string Status,
    Guid? CaseId,
    string? CaseReference,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? SubmittedAt,
    int ReminderCount,
    DateTimeOffset? LastReminderAt,
    string? SignerName,
    DateTimeOffset? SignedAt,
    bool LoaSigned,
    string? LoaPdfSha256);

public sealed record ApplicantDraftSummary(
    Guid Id,
    string DraftNumber,
    string PackageCode,
    string Status,
    string? CaseReference,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? SubmittedAt,
    int ReminderCount,
    bool LoaSigned);

public sealed record ApplicantDraftCheckValidation(
    string CheckCode,
    string CheckNameEn,
    bool IsOptional,
    bool HasDocument,
    int DocumentCount,
    bool ValuesValid);

public sealed record ApplicantDraftValidationResponse(
    bool IsValid,
    string DraftNumber,
    string PackageCode,
    decimal QuoteTotal,
    string Currency,
    IReadOnlyDictionary<string, string[]> Errors,
    IReadOnlyList<ApplicantDraftCheckValidation> Checks,
    string? SignerName = null,
    DateTimeOffset? SignedAt = null);

public sealed record ApplicantDraftAcknowledgmentResponse(
    string DraftNumber,
    string ApplicantName,
    string ClientCode,
    string PackageCode,
    IReadOnlyList<string> Checks,
    decimal QuoteTotal,
    string Currency,
    DateTimeOffset GeneratedAt,
    string Declaration,
    string AcknowledgmentText);

public sealed record ApplicantLoaHtmlResponse(
    string DraftNumber,
    string Html,
    bool Signed,
    DateTimeOffset? SignedAt);

public sealed record ApplicantSignatureRequest(
    string? SignerName = null,
    string? SignatureImageBase64 = null,
    string? SignatureContentType = null);

public sealed record ApplicantSignatureResponse(
    string DraftNumber,
    string SignerName,
    DateTimeOffset SignedAt,
    string LoaPdfSha256,
    string LoaPdfBase64);

public sealed record ApplicantLoaPdfResponse(
    string DraftNumber,
    string LoaPdfSha256,
    string LoaPdfBase64,
    DateTimeOffset? SignedAt);
