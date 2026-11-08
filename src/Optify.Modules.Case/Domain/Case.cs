using Optify.Shared.States;

namespace Optify.Modules.Case.Domain;

/// <summary>
/// The case header — the anchor for every hub record and every check item.
/// </summary>
public class Case
{
    /// <summary>Primary key.</summary>
    public Guid CaseId { get; set; } = Guid.NewGuid();

    /// <summary>Client-supplied request identifier.</summary>
    public string JoinRequestId { get; set; } = default!;

    /// <summary>Regulatory body / client id the case belongs to.</summary>
    public string RegulatoryName { get; set; } = default!;

    /// <summary>Current case stage. Only written via <c>CaseTransitionService</c>.</summary>
    public byte CurrentStateId { get; set; } = (byte)CaseStageId.DataValidation;

    /// <summary>
    /// Aggregated verification result. Denormalized from check items; only
    /// written by <c>CaseTransitionService.FinalizeVerificationAsync</c>.
    /// </summary>
    public byte CurrentResultId { get; set; } = (byte)CheckResultId.None;

    /// <summary>Creation timestamp (UTC).</summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Set when the case reaches Delivered.</summary>
    public DateTime? DeliveredAt { get; set; }

    /// <summary>Blob URL of the generated PDF, once available.</summary>
    public string? ReportUrl { get; set; }

    /// <summary>Optimistic concurrency token.</summary>
    public byte[] RowVersion { get; set; } = default!;

    /// <summary>Chronological history of stage transitions.</summary>
    public ICollection<CaseStateHistory> StateHistory { get; set; } = new List<CaseStateHistory>();
}