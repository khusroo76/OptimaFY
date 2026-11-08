namespace Optify.Modules.Case.Domain;

public class CaseDeficiency
{
    public long Id { get; set; }
    public Guid CaseId { get; set; }
    public string? SpokeType { get; set; }        // null = case-level validation
    public string FieldName { get; set; } = default!;
    public string Reason { get; set; } = default!;
    public string Severity { get; set; } = "Blocking";  // Blocking | Warning
    public DateTime? ResolvedAt { get; set; }
}