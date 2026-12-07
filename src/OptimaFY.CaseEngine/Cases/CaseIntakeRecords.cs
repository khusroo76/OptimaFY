namespace OptimaFY.CaseEngine.Cases;

/// <summary>
/// A document an applicant attached to a check at intake. Only the metadata and the content hash are kept:
/// the bytes are validated, counted and hashed, and the object store is a later phase. Keeping the hash
/// now means "which document was this?" stays answerable once the bytes are stored somewhere else.
/// </summary>
public sealed class CaseDocument
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid CaseId { get; set; }

    /// <summary>The check the document is evidence for.</summary>
    public string CheckCode { get; private set; } = string.Empty;

    public string FileName { get; private set; } = string.Empty;

    public string ContentType { get; private set; } = string.Empty;

    public long SizeBytes { get; private set; }

    /// <summary>SHA-256 of the decoded bytes, lower-case hex.</summary>
    public string Sha256 { get; private set; } = string.Empty;

    public DateTimeOffset SubmittedAt { get; private set; }

    public static CaseDocument Record(
        Guid caseId,
        string checkCode,
        string fileName,
        string contentType,
        long sizeBytes,
        string sha256,
        DateTimeOffset now) => new()
    {
        CaseId = caseId,
        CheckCode = (checkCode ?? string.Empty).Trim().ToUpperInvariant(),
        FileName = (fileName ?? string.Empty).Trim(),
        ContentType = (contentType ?? string.Empty).Trim(),
        SizeBytes = sizeBytes,
        Sha256 = (sha256 ?? string.Empty).Trim().ToLowerInvariant(),
        SubmittedAt = now,
    };
}

/// <summary>
/// The values an applicant submitted for one check, already normalised by the shared validator. The case
/// keeps them so the check that runs can be explained without re-reading the application form.
/// </summary>
public sealed class CaseCheckSubmission
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid CaseId { get; set; }

    public string CheckCode { get; private set; } = string.Empty;

    /// <summary>The frozen definition version the values were validated against.</summary>
    public int CheckVersion { get; private set; }

    /// <summary>The normalised value map, as JSON.</summary>
    public string ValuesJson { get; private set; } = string.Empty;

    public DateTimeOffset SubmittedAt { get; private set; }

    public static CaseCheckSubmission Record(
        Guid caseId,
        string checkCode,
        int checkVersion,
        string valuesJson,
        DateTimeOffset now) => new()
    {
        CaseId = caseId,
        CheckCode = (checkCode ?? string.Empty).Trim().ToUpperInvariant(),
        CheckVersion = checkVersion,
        ValuesJson = valuesJson,
        SubmittedAt = now,
    };
}
