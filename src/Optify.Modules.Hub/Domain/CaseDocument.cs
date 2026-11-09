namespace Optify.Modules.Hub.Domain;

/// <summary>
/// A document attached to a case. Uploaded to blob storage; only metadata
/// is stored here.
/// </summary>

public enum DocumentType
{
    Unknown = 0,
    LetterOfAuthority = 1, // <-- Mandatory gatekeeper
    PassportCopy = 2,
    NationalIdCopy = 3,
    EducationCertificate = 4,
    ExperienceLetter = 5
}


public class CaseDocument
{
    /// <summary>Primary key.</summary>
    public Guid DocumentId { get; set; } = Guid.NewGuid();

    /// <summary>Owning case.</summary>
    public Guid CaseId { get; set; }

    /// <summary>Document type lookup id.</summary>
    public int DocumentTypeId { get; set; }

    /// <summary>Original file name.</summary>
    public string FileName { get; set; } = default!;

    /// <summary>Blob storage path once uploaded.</summary>
    public string? StoragePath { get; set; }

    /// <summary>True when the document is mandatory for the case.</summary>
    public bool Required { get; set; }

    /// <summary>Optional description.</summary>
    public string? Description { get; set; }

    /// <summary>Upload timestamp (UTC).</summary>
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
}