using Optify.Shared.States;

namespace Optify.Modules.Spokes.Domain;

public class EducationalDetail
{
    public Guid EducationalDetailId { get; set; } = Guid.NewGuid();
    public Guid CaseId { get; set; }

    // input fields (from payload)
    public string? StudyCountryNameAr { get; set; }
    public string? StudyCountryNameEn { get; set; }
    public string? InstitutionName { get; set; }
    public string? UniversityNameAr { get; set; }
    public string? UniversityName { get; set; }
    public int? DegreeId { get; set; }
    public string? DegreeNameAr { get; set; }
    public string? DegreeNameEn { get; set; }
    public string? MajorNameAr { get; set; }
    public string? MajorNameEn { get; set; }
    public string? AcademicProgramAr { get; set; }
    public string? AcademicProgramEn { get; set; }
    public int? GraduationYear { get; set; }
    public bool? IsLastQualification { get; set; }
    public bool? IsEntityRecognizedByState { get; set; }
    public bool? IsProgramInternationallyAccredited { get; set; }
    public int? StudyDurationMonths { get; set; }
    public string? StudyMethodAr { get; set; }
    public string? StudyMethodEn { get; set; }

    // lifecycle (per item)
    public byte CurrentStateId { get; set; } = (byte)CaseStateId.DataValidation;
    public int AttemptCount { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime LastUpdated { get; set; } = DateTime.UtcNow;
}