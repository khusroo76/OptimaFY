namespace Optify.Modules.Case.Domain;

public class CaseStateHistory
{
    public long Id { get; set; }
    public Guid CaseId { get; set; }
    public byte? FromStateId { get; set; }     // null for initial insert
    public byte ToStateId { get; set; }
    public string ChangedBy { get; set; } = default!;
    public DateTime ChangedAt { get; set; } = DateTime.UtcNow;
    public string? Reason { get; set; }

    public Case Case { get; set; } = default!;
}