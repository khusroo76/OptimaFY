using Optify.Shared.Results;

namespace Optify.Api.Contracts;

/// <summary>
/// The standard response format returned by the Create Case endpoint.
/// </summary>
public class CreateCaseResponse
{
    public string? ReceiptId { get; set; }
    public required StatusDto Status { get; set; }
    public CaseAcknowledgementDto? CaseAcknowledgement { get; set; }
}

/// <summary>
/// Contains the details of the created case and its required documents.
/// </summary>
public class CaseAcknowledgementDto
{
    public Guid CaseReferenceId { get; set; }
    public required string JoinRequestId { get; set; }
    public List<RequiredDocumentDto> RequiredDocuments { get; set; } = new();
}

/// <summary>
/// Represents a single document required for the case.
/// </summary>
public class RequiredDocumentDto
{
    public Guid DocumentId { get; set; }
    public int DocumentTypeId { get; set; }
    public required string DocumentTypeCode { get; set; }
    public bool Required { get; set; }
    public bool Received { get; set; }
    public DateTime? UploadedAtUtc { get; set; }
}