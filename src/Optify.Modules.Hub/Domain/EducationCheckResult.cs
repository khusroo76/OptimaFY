namespace Optify.Modules.Spokes.Domain;

public class EducationCheckResult
{
    public long Id { get; set; }
    public Guid CaseId { get; set; }
    public long SpokeExecutionId { get; set; }

    public string? InstitutionName { get; set; }
    public int? GraduationYear { get; set; }
    public string ResultJson { get; set; } = "{}";   // full result payload
    public DateTime CompletedAt { get; set; } = DateTime.UtcNow;
}