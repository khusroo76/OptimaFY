namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>One optional check line on the payment receipt: the check code and what it cost.</summary>
public sealed record ApplicantPaymentCheckItem(string? Code = null, decimal? UnitCost = null);

/// <summary>
/// Payment details the frontend submits after the applicant has already paid. Required for B2C:
/// <c>PaidAt</c>, <c>PaymentReference</c> and <c>Amount</c>; everything else is optional itemisation.
/// </summary>
public sealed record ApplicantPaymentDetailsRequest(
    string? PaymentReference = null,
    DateTimeOffset? PaidAt = null,
    decimal? Amount = null,
    string? Currency = null,
    string? PackageCode = null,
    decimal? PackageCost = null,
    IReadOnlyList<ApplicantPaymentCheckItem>? AdditionalChecks = null,
    int? CheckCount = null,
    decimal? Total = null);

public sealed record ApplicantPaymentResponse(
    Guid PaymentId,
    string PaymentType,
    string PaymentReference,
    DateTimeOffset PaidAt,
    decimal Amount,
    string Currency,
    string Status,
    string? CaseReference,
    string? PackageCode,
    decimal? PackageCost,
    IReadOnlyList<ApplicantPaymentCheckItem>? AdditionalChecks,
    int? CheckCount,
    decimal? Total,
    DateTimeOffset RecordedAt,
    DateTimeOffset? RejectedAt,
    string? RejectionReason);

/// <summary>The resolved quote a payment is validated against.</summary>
public sealed record ApplicantPaymentQuote(
    string PackageCode,
    decimal PackageCost,
    string Currency,
    decimal Total,
    int CheckCount,
    IReadOnlyList<string> OptionalCheckCodes,
    IReadOnlyList<ApplicantPaymentCheckItem> OptionalCheckItems);

public sealed class PaymentOptions
{
    public const string SectionName = "Payments";

    /// <summary>How far back a completed payment is accepted; older receipts are refused.</summary>
    public int CaptureWindowDays { get; set; } = 7;

    /// <summary>Clock skew tolerated when comparing <c>paidAt</c> with server time.</summary>
    public int AllowedFutureSkewMinutes { get; set; } = 5;
}

public sealed record SubmitApplicantCaseRequest(
    string? DraftNumber = null,
    string? SubjectName = null,
    ApplicantPaymentDetailsRequest? Payment = null);

public sealed record ApplicantCaseCreatedResponse(
    Guid CaseId,
    string ReferenceNumber,
    string DraftNumber,
    string ClientCode,
    string ApplicantId,
    string ApplicantName,
    string Stage,
    string Status,
    string PortalStatus,
    string PackageCode,
    decimal QuoteTotal,
    string Currency,
    string PaymentType,
    string? PaymentReference,
    string? PaymentStatus,
    DateTimeOffset SubmittedAt,
    bool NotificationQueued);
