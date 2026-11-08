namespace Optify.Modules.Hub.Domain;

/// <summary>
/// Hub record holding the subject's demographic and identity data.
/// One row per case.
/// </summary>
public class PersonalData
{
    /// <summary>Primary key; matches the owning case id (1:1).</summary>
    public Guid CaseId { get; set; }

    /// <summary>Arabic full name.</summary>
    public string? ApplicantNameAr { get; set; }

    /// <summary>English full name.</summary>
    public string? ApplicantNameEn { get; set; }

    /// <summary>Date of birth.</summary>
    public DateOnly? Birthday { get; set; }

    /// <summary>Gender lookup id.</summary>
    public int? GenderId { get; set; }

    /// <summary>Arabic nationality name.</summary>
    public string? NationalityNameAr { get; set; }

    /// <summary>English nationality name.</summary>
    public string? NationalityNameEn { get; set; }

    /// <summary>ISO 3166-1 alpha-3 nationality code (e.g. <c>SAU</c>).</summary>
    public string? Alpha3 { get; set; }

    /// <summary>National ID number.</summary>
    public string? IdNo { get; set; }

    /// <summary>Passport number.</summary>
    public string? PassportNo { get; set; }

    /// <summary>Passport expiry date.</summary>
    public DateOnly? PassportExpiryDate { get; set; }
}