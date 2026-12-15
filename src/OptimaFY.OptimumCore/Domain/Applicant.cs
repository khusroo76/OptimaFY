namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// One identity document an applicant uploaded: the bytes themselves (CaseEngine is metadata-only by design,
/// so the store the applicant owns has to exist somewhere) plus the hash that proves which bytes were kept.
/// </summary>
public sealed class ApplicantDocument
{
    /// <summary>Same per-document cap the case intake enforces.</summary>
    public const long MaxBytes = 5 * 1024 * 1024;

    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid ApplicantId { get; private set; }

    /// <summary>Identity-document type code (<c>PASSPORT</c>, <c>NATIONAL_ID</c>, <c>RESIDENCE_PERMIT</c>).</summary>
    public string DocumentType { get; private set; } = string.Empty;

    public string FileName { get; private set; } = string.Empty;

    public string ContentType { get; private set; } = string.Empty;

    public long SizeBytes { get; private set; }

    /// <summary>Hex SHA-256 of <see cref="Content"/>; the same fingerprint CaseEngine records for a case document.</summary>
    public string Sha256 { get; private set; } = string.Empty;

    public byte[] Content { get; private set; } = [];

    public DateTimeOffset UploadedAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static ApplicantDocument Store(
        Guid applicantId,
        string documentType,
        string fileName,
        string contentType,
        byte[] content,
        string sha256,
        DateTimeOffset now) => new()
    {
        ApplicantId = applicantId,
        DocumentType = documentType.Trim().ToUpperInvariant(),
        FileName = fileName.Trim(),
        ContentType = contentType.Trim().ToLowerInvariant(),
        Content = content,
        SizeBytes = content.LongLength,
        Sha256 = sha256,
        UploadedAt = now,
    };
}
