using Optify.Shared.States;

namespace Optify.Modules.Case.Domain;

public class Case
{
    public Guid CaseId { get; set; } = Guid.NewGuid();
    public string JoinRequestId { get; set; } = default!;
    public string RegulatoryName { get; set; } = default!;   // Client-ID
    public byte CurrentStateId { get; set; } = (byte)CaseStateId.DataValidation;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? DeliveredAt { get; set; }
    public string? ReportUrl { get; set; }
    public byte[] RowVersion { get; set; } = default!;

    // navigation
    public ICollection<CaseStateHistory> StateHistory { get; set; } = new List<CaseStateHistory>();
}