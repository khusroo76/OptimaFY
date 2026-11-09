using System.ComponentModel.DataAnnotations;

namespace Optify.Api.Contracts;

public class CreateCaseRequest
{
    [Required]
    public string LoaDocumentId { get; set; }

    [Required]
    public CaseContextDto CaseContext { get; set; } = default!;

    [Required]
    public IdentityDto Identity { get; set; } = default!;

    [Required]
    public MetaDataDto MetaData { get; set; } = default!;

    public List<DocumentDto> Documents { get; set; } = new();
}

public class CaseContextDto
{
    [Required]
    public string JoinRequestId { get; set; } = default!;
    [Required]
    public string RegulatoryName { get; set; } = default!;
}

public class IdentityDto
{
    public string? IdNo { get; set; }
    public string? PassportNo { get; set; }
    public DateTime? PassportExpiryDate { get; set; }
}

public class MetaDataDto
{
    [Required]
    public PersonalDataDto PersonalData { get; set; } = default!;
    public List<EducationalDetailDto> EducationalDetails { get; set; } = new();
    public List<ExperienceDetailDto> ExperienceDetails { get; set; } = new();
}

public class PersonalDataDto
{
    public string? ApplicantNameAr { get; set; }
    public string? ApplicantNameEn { get; set; }
    public DateTime? Birthday { get; set; }
    public int? GenderId { get; set; }
    public string? NationalityNameAr { get; set; }
    public string? NationalityNameEn { get; set; }
    public string? Alpha3 { get; set; }
}

public class EducationalDetailDto
{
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
}

public class ExperienceDetailDto
{
    public decimal? TotalYearsOfExperience { get; set; }
    public decimal? OfficialPositionYears { get; set; }
    public decimal? AdministratorPositionYears { get; set; }
    public string? SectoralExpertiseAr { get; set; }
    public string? SectoralExpertiseEn { get; set; }
    public string? JobRoleAr { get; set; }
    public string? JobRoleEn { get; set; }
    public string? ProjectsAr { get; set; }
    public string? ProjectsEn { get; set; }
    public string? MajorProjectsAr { get; set; }
    public string? MajorProjectsEn { get; set; }
}

public class DocumentDto
{
    public string? DocumentId { get; set; }
    public int DocumentTypeId { get; set; }
    public string FileName { get; set; } = default!;
    public bool Required { get; set; }
    public string? Description { get; set; }
}