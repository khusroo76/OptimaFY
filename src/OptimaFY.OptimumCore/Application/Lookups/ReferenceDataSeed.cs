namespace OptimaFY.OptimumCore.Application.Lookups;

/// <summary>
/// What the platform ships in the flat reference-data sets on a fresh database. Like <c>LookupSeed</c>, these rows
/// are inserted only when missing: an administrators rename, a reordering or a deactivation is never undone by a
/// restart.
/// <para>
/// They are seeds, not enums. A market that needs another document type adds one through the admin route, which is
/// why this list is short and why nothing in the code branches on these codes.
/// </para>
/// </summary>
public static class ReferenceDataSeed
{
    /// <summary>What a case document may be. The label is what an inspector reads; the code is what intake stores.</summary>
    public static readonly (string Code, string LabelEn, string? LabelAr, int Order)[] DocumentTypes =
    [
        ("PASSPORT", "Passport", "جواز السفر", 10),
        ("NATIONAL_ID", "National ID", "الهوية الوطنية", 20),
        ("RESIDENCE_PERMIT", "Residence permit", "الإقامة", 30),
        ("DRIVING_LICENSE", "Driving licence", "رخصة القيادة", 40),
        ("PAY_SLIP", "Pay slip", "مسير الراتب", 50),
        ("BANK_STATEMENT", "Bank statement", "كشف الحساب البنكي", 60),
        ("EMPLOYMENT_LETTER", "Employment letter", "خطاب تعريف بالراتب", 70),
        ("CONTRACT", "Contract", "العقد", 80),
        ("MEDICAL_REPORT", "Medical report", "تقرير طبي", 90),
        ("OTHER", "Other", "أخرى", 100),
    ];

    /// <summary>
    /// What an applicant may present as proof of identity. Separate from <see cref="DocumentTypes"/> on purpose:
    /// a case document may be a pay slip or a bank statement, an identity document may not.
    /// </summary>
    public static readonly (string Code, string LabelEn, string? LabelAr, int Order)[] IdentityDocumentTypes =
    [
        ("PASSPORT", "Passport", "جواز السفر", 10),
        ("NATIONAL_ID", "National ID", "الهوية الوطنية", 20),
        ("RESIDENCE_PERMIT", "Residence permit (Iqama)", "الإقامة (إقامة)", 30),
    ];

    public static readonly (string Code, string LabelEn, string? LabelAr, int Order)[] Genders =
    [
        ("MALE", "Male", "ذكر", 10),
        ("FEMALE", "Female", "أنثى", 20),
    ];

    public static readonly (string Code, string LabelEn, string? LabelAr, int Order)[] MaritalStatuses =
    [
        ("SINGLE", "Single", "أعزب", 10),
        ("MARRIED", "Married", "متزوج", 20),
        ("DIVORCED", "Divorced", "مطلق", 30),
        ("WIDOWED", "Widowed", "أرمل", 40),
    ];

    public static readonly (string Code, string LabelEn, string? LabelAr, int Order)[] Languages =
    [
        ("EN", "English", "الإنجليزية", 10),
        ("AR", "Arabic", "العربية", 20),
    ];
}
