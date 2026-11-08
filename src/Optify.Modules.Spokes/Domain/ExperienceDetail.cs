using Optify.Shared.States;

namespace Optify.Modules.Spokes.Domain;

public class ExperienceDetail
{
    public Guid ExperienceDetailId { get; set; } = Guid.NewGuid();
    public Guid CaseId { get; set; }

    // input fields (from payload)
    public string? EmployerName { get; set; }        // likely needed even if absent in current payload
    public string? JobRoleAr { get; set; }
    public string? JobRoleEn { get; set; }
    public int? TotalYearsOfExperience { get; set; }
    public int? OfficialPositionYears { get; set; }
    public int? AdministratorPositionYears { get; set; }
    public string? SectoralExpertiseAr { get; set; }
    public string? SectoralExpertiseEn { get; set; }
    public string? ProjectsAr { get; set; }
    public string? ProjectsEn { get; set; }
    public string? MajorProjectsAr { get; set; }
    public string? MajorProjectsEn { get; set; }

    // lifecycle (per item)
    public byte CurrentStateId { get; set; } = (byte)CaseStateId.DataValidation;
    public int AttemptCount { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime LastUpdated { get; set; } = DateTime.UtcNow;
}