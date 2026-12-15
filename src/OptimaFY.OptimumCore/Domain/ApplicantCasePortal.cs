using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace OptimaFY.OptimumCore.Domain;

public static class PaymentTypes
{
    public const string B2B = "B2B";
    public const string B2C = "B2C";

    public static bool IsValid(string? value) =>
        string.Equals(value, B2B, StringComparison.OrdinalIgnoreCase)
        || string.Equals(value, B2C, StringComparison.OrdinalIgnoreCase);

    public static string Normalize(string? value) =>
        string.Equals(value?.Trim(), B2C, StringComparison.OrdinalIgnoreCase) ? B2C : B2B;
}

public enum ApplicantDraftStatus : byte
{
    Draft = 1,
    Submitted = 2,
}

/// <summary>
/// One applicant application before it becomes a case. The draft owns the per-check references the
/// document store and the validation use, the signature and the signed LOA, and the reminder window.
/// The case itself is only created when the draft is submitted and CaseEngine accepts it.
/// </summary>
public sealed class ApplicantDraft
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary><c>DRF-MMYYYY-{SHORT}-000001</c>, from the year-scoped draft counter.</summary>
    public string DraftNumber { get; private set; } = string.Empty;

    public Guid ApplicantId { get; private set; }

    /// <summary>The applicant's client code; the case is always pinned to it.</summary>
    public string CustomerId { get; private set; } = string.Empty;

    public string PackageCode { get; private set; } = string.Empty;

    public string SelectedOptionalChecksJson { get; private set; } = "[]";

    /// <summary><c>{ persona, identity, checks: [{ checkReference, checkCode, values, documentIds }] }</c>.</summary>
    public string DataJson { get; private set; } = "{}";

    public ApplicantDraftStatus Status { get; private set; } = ApplicantDraftStatus.Draft;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? SubmittedAt { get; private set; }

    public Guid? CaseId { get; private set; }

    public string? CaseReference { get; private set; }

    public int ReminderCount { get; private set; }

    public DateTimeOffset? LastReminderAt { get; private set; }

    public string? SignerName { get; private set; }

    public DateTimeOffset? SignedAt { get; private set; }

    public string? SignatureContentType { get; private set; }

    public byte[]? SignatureImage { get; private set; }

    public string? LoaHtml { get; private set; }

    public byte[]? LoaPdf { get; private set; }

    public string? LoaPdfSha256 { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static ApplicantDraft Open(
        string draftNumber,
        Guid applicantId,
        string customerId,
        DateTimeOffset now) => new()
    {
        DraftNumber = draftNumber,
        ApplicantId = applicantId,
        CustomerId = customerId,
        CreatedAt = now,
        UpdatedAt = now,
    };

    public void Save(string packageCode, string selectedOptionalChecksJson, string dataJson, DateTimeOffset now)
    {
        PackageCode = packageCode;
        SelectedOptionalChecksJson = selectedOptionalChecksJson;
        DataJson = dataJson;
        UpdatedAt = now;
        ReminderCount = 0;
        LastReminderAt = null;
    }

    public void MarkReminder(DateTimeOffset now)
    {
        ReminderCount++;
        LastReminderAt = now;
    }

    public void RecordSignature(
        string signerName,
        byte[]? signatureImage,
        string? signatureContentType,
        string loaHtml,
        byte[] loaPdf,
        string loaPdfSha256,
        DateTimeOffset now)
    {
        SignerName = signerName;
        SignatureImage = signatureImage;
        SignatureContentType = signatureContentType;
        SignedAt = now;
        LoaHtml = loaHtml;
        LoaPdf = loaPdf;
        LoaPdfSha256 = loaPdfSha256;
        UpdatedAt = now;
    }

    public void MarkSubmitted(Guid caseId, string caseReference, DateTimeOffset now)
    {
        Status = ApplicantDraftStatus.Submitted;
        CaseId = caseId;
        CaseReference = caseReference;
        SubmittedAt = now;
        UpdatedAt = now;
    }
}

public enum ApplicantCaseDocumentPurpose : byte
{
    Application = 1,
    Insufficiency = 2,
}

/// <summary>
/// The bytes of one document attached to a check of an application (or to an insufficiency of a case).
/// CaseEngine stays metadata-only: it receives the hash and never the blob. The OCR answer is stored
/// with the document so a flagged type can be reviewed without re-reading the file.
/// </summary>
public sealed class ApplicantCaseDocument
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid ApplicantId { get; private set; }

    /// <summary>The draft number while the application is open, or the case reference after submission.</summary>
    public string ApplicationNumber { get; private set; } = string.Empty;

    /// <summary>The per-check reference the draft assigned (for example <c>CHK-0001</c>).</summary>
    public string CheckReference { get; private set; } = string.Empty;

    public string CheckCode { get; private set; } = string.Empty;

    public string FileName { get; private set; } = string.Empty;

    public string ContentType { get; private set; } = string.Empty;

    public long SizeBytes { get; private set; }

    public string Sha256 { get; private set; } = string.Empty;

    public byte[] Content { get; private set; } = [];

    public DateTimeOffset UploadedAt { get; private set; }

    public ApplicantCaseDocumentPurpose Purpose { get; private set; } = ApplicantCaseDocumentPurpose.Application;

    /// <summary>Set once the document belongs to a created case; the application number is then the reference.</summary>
    public string? CaseReference { get; private set; }

    public string? DetectedDocumentType { get; private set; }

    public string? ExpectedDocumentType { get; private set; }

    public bool DocumentTypeFlagged { get; private set; }

    public string? OcrJson { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static ApplicantCaseDocument Store(
        Guid applicantId,
        string applicationNumber,
        string checkReference,
        string checkCode,
        string fileName,
        string contentType,
        byte[] content,
        string sha256,
        DateTimeOffset now,
        ApplicantCaseDocumentPurpose purpose = ApplicantCaseDocumentPurpose.Application,
        string? caseReference = null) => new()
    {
        ApplicantId = applicantId,
        ApplicationNumber = applicationNumber.Trim(),
        CheckReference = checkReference.Trim(),
        CheckCode = checkCode.Trim().ToUpperInvariant(),
        FileName = fileName.Trim(),
        ContentType = contentType.Trim().ToLowerInvariant(),
        Content = content,
        SizeBytes = content.LongLength,
        Sha256 = sha256,
        UploadedAt = now,
        Purpose = purpose,
        CaseReference = caseReference,
    };

    public void ApplyOcr(string? detectedType, string? expectedType, bool flagged, string? ocrJson)
    {
        DetectedDocumentType = detectedType;
        ExpectedDocumentType = expectedType;
        DocumentTypeFlagged = flagged;
        OcrJson = ocrJson;
    }

    /// <summary>Re-label the stored documents when the application becomes the case they belong to.</summary>
    public void AttachToCase(string caseReference)
    {
        ApplicationNumber = caseReference;
        CaseReference = caseReference;
    }
}

public enum ApplicantPaymentStatus : byte
{
    Recorded = 1,
    Rejected = 2,
}

/// <summary>
/// Proof of a payment the applicant already completed on the frontend's payment page: the backend
/// records and validates it, it never calls a gateway. A rejected record stays for the audit trail and
/// the same payment reference may be retried against a new application.
/// </summary>
public sealed class ApplicantPayment
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid ApplicantId { get; private set; }

    public string CustomerId { get; private set; } = string.Empty;

    public string DraftNumber { get; private set; } = string.Empty;

    public string? CaseReference { get; private set; }

    public string PaymentType { get; private set; } = PaymentTypes.B2C;

    public string PaymentReference { get; private set; } = string.Empty;

    public DateTimeOffset PaidAt { get; private set; }

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    public string? PackageCode { get; private set; }

    public decimal? PackageCost { get; private set; }

    public string? AdditionalChecksJson { get; private set; }

    public int? CheckCount { get; private set; }

    public decimal? Total { get; private set; }

    public ApplicantPaymentStatus Status { get; private set; } = ApplicantPaymentStatus.Recorded;

    public DateTimeOffset RecordedAt { get; private set; }

    public DateTimeOffset? RejectedAt { get; private set; }

    public string? RejectionReason { get; private set; }

    public string Actor { get; private set; } = string.Empty;

    public string? CorrelationId { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static ApplicantPayment Record(
        Guid applicantId,
        string customerId,
        string draftNumber,
        string paymentType,
        string paymentReference,
        DateTimeOffset paidAt,
        decimal amount,
        string currency,
        string? packageCode,
        decimal? packageCost,
        string? additionalChecksJson,
        int? checkCount,
        decimal? total,
        string actor,
        string? correlationId,
        DateTimeOffset now) => new()
    {
        ApplicantId = applicantId,
        CustomerId = customerId,
        DraftNumber = draftNumber,
        PaymentType = paymentType,
        PaymentReference = paymentReference,
        PaidAt = paidAt,
        Amount = amount,
        Currency = currency,
        PackageCode = packageCode,
        PackageCost = packageCost,
        AdditionalChecksJson = additionalChecksJson,
        CheckCount = checkCount,
        Total = total,
        Actor = actor,
        CorrelationId = correlationId,
        RecordedAt = now,
        Status = ApplicantPaymentStatus.Recorded,
    };

    public void AttachCase(string caseReference) => CaseReference = caseReference;

    public void MarkRejected(string reason, DateTimeOffset now)
    {
        Status = ApplicantPaymentStatus.Rejected;
        RejectionReason = reason.Length > 1000 ? reason[..1000] : reason;
        RejectedAt = now;
    }

    /// <summary>
    /// Retries a previously rejected payment reference: the same row becomes <c>Recorded</c> again with
    /// the new attempt's data, so the unique reference stays satisfied and the audit keeps one chain.
    /// </summary>
    public void ReRecord(
        string draftNumber,
        DateTimeOffset paidAt,
        decimal amount,
        string currency,
        string? packageCode,
        decimal? packageCost,
        string? additionalChecksJson,
        int? checkCount,
        decimal? total,
        string actor,
        string? correlationId,
        DateTimeOffset now)
    {
        DraftNumber = draftNumber;
        PaidAt = paidAt;
        Amount = amount;
        Currency = currency;
        PackageCode = packageCode;
        PackageCost = packageCost;
        AdditionalChecksJson = additionalChecksJson;
        CheckCount = checkCount;
        Total = total;
        Actor = actor;
        CorrelationId = correlationId;
        RecordedAt = now;
        Status = ApplicantPaymentStatus.Recorded;
        RejectedAt = null;
        RejectionReason = null;
    }
}

/// <summary>
/// Append-only activity record for an applicant: ALCOA+ attributes are carried on every row - who
/// (actor), when (server UTC timestamp), what (action/summary), which record (entity), plus the
/// correlation id and a hash chain over the applicant's own sequence so a gap or rewrite is detectable.
/// </summary>
public sealed class ApplicantActivity
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid ApplicantId { get; private set; }

    /// <summary>Per-applicant, gap-free sequence starting at 1.</summary>
    public long Sequence { get; private set; }

    public string Action { get; private set; } = string.Empty;

    public string EntityType { get; private set; } = string.Empty;

    public string EntityId { get; private set; } = string.Empty;

    public string? ApplicationNumber { get; private set; }

    public string? CaseReference { get; private set; }

    public string Summary { get; private set; } = string.Empty;

    public string? DetailsJson { get; private set; }

    public string Actor { get; private set; } = string.Empty;

    public DateTimeOffset OccurredAt { get; private set; }

    public string? CorrelationId { get; private set; }

    public string PreviousHash { get; private set; } = string.Empty;

    public string Hash { get; private set; } = string.Empty;

    public static ApplicantActivity Append(
        Guid applicantId,
        long sequence,
        string action,
        string entityType,
        string entityId,
        string? applicationNumber,
        string? caseReference,
        string summary,
        string? detailsJson,
        string actor,
        string? correlationId,
        string previousHash,
        DateTimeOffset now)
    {
        var activity = new ApplicantActivity
        {
            ApplicantId = applicantId,
            Sequence = sequence,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            ApplicationNumber = applicationNumber,
            CaseReference = caseReference,
            Summary = summary,
            DetailsJson = detailsJson,
            Actor = actor,
            OccurredAt = now,
            CorrelationId = correlationId,
            PreviousHash = previousHash,
        };

        activity.Hash = ComputeHash(activity);

        return activity;
    }

    public static string ComputeHash(ApplicantActivity activity)
    {
        var canonical = string.Join('|',
            activity.PreviousHash,
            activity.Sequence.ToString(CultureInfo.InvariantCulture),
            activity.ApplicantId.ToString("D"),
            activity.Action,
            activity.EntityType,
            activity.EntityId,
            activity.ApplicationNumber ?? string.Empty,
            activity.CaseReference ?? string.Empty,
            activity.Summary,
            activity.DetailsJson ?? string.Empty,
            activity.Actor,
            activity.OccurredAt.ToString("O", CultureInfo.InvariantCulture),
            activity.CorrelationId ?? string.Empty);

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }
}

/// <summary>Year-scoped counter behind <c>DRF-MMYYYY-{SHORT}-000001</c>; resets on 1 January.</summary>
public sealed class ApplicantDraftCounter
{
    public int Year { get; private set; }

    public int LastNumber { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static ApplicantDraftCounter Open(int year, DateTimeOffset now) => new()
    {
        Year = year,
        LastNumber = 0,
        UpdatedAt = now,
    };

    public int Advance(DateTimeOffset now)
    {
        LastNumber++;
        UpdatedAt = now;

        return LastNumber;
    }
}
