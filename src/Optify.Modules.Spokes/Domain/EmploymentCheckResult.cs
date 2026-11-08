namespace Optify.Modules.Spokes.Domain;

public class EmploymentCheckResult
{
    public Guid EmploymentCheckResultId { get; set; } = Guid.NewGuid();
    public Guid CaseId { get; set; }
    public Guid ExperienceDetailId { get; set; }

    public string? EmployerName { get; set; }
    public bool? EmploymentConfirmed { get; set; }
    public string ResultJson { get; set; } = "{}";
    public DateTime CompletedAt { get; set; } = DateTime.UtcNow;

    public ExperienceDetail ExperienceDetail { get; set; } = default!;
}