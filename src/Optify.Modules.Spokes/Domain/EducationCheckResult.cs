namespace Optify.Modules.Spokes.Domain;

public class EducationCheckResult
{
    public Guid EducationCheckResultId { get; set; } = Guid.NewGuid();
    public Guid CaseId { get; set; }                             // for fast case-level queries
    public Guid EducationalDetailId { get; set; }                // the item this result verifies

    public string? InstitutionName { get; set; }
    public int? GraduationYear { get; set; }
    public string ResultJson { get; set; } = "{}";               // full vendor/checker payload
    public DateTime CompletedAt { get; set; } = DateTime.UtcNow;

    public EducationalDetail EducationalDetail { get; set; } = default!;
}