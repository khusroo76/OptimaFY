namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// The reference data the platform ships with. It is seeded on start-up, idempotently, so a fresh
/// database can create a client on day one; everything else is maintained by an administrator through
/// the reference-data routes. A row that already exists is left alone, so an operator's rename is never
/// overwritten by a restart.
/// </summary>
public static class LookupSeed
{
    /// <summary>The Gulf markets the platform is sold in first, then the majors the applicant base comes from.</summary>
    public static readonly (string Code, string NameEn, string? NameAr, string? PhoneCode)[] Countries =
    [
        ("SA", "Saudi Arabia", "المملكة العربية السعودية", "966"),
        ("AE", "United Arab Emirates", "الإمارات العربية المتحدة", "971"),
        ("KW", "Kuwait", "الكويت", "965"),
        ("QA", "Qatar", "قطر", "974"),
        ("BH", "Bahrain", "البحرين", "973"),
        ("OM", "Oman", "عمان", "968"),
        ("EG", "Egypt", "مصر", "20"),
        ("JO", "Jordan", "الأردن", "962"),
        ("LB", "Lebanon", "لبنان", "961"),
        ("IQ", "Iraq", "العراق", "964"),
        ("PK", "Pakistan", "باكستان", "92"),
        ("IN", "India", "الهند", "91"),
        ("BD", "Bangladesh", "بنغلاديش", "880"),
        ("PH", "Philippines", "الفلبين", "63"),
        ("ID", "Indonesia", "إندونيسيا", "62"),
        ("LK", "Sri Lanka", "سريلانكا", "94"),
        ("NP", "Nepal", "نيبال", "977"),
        ("TR", "Türkiye", "تركيا", "90"),
        ("GB", "United Kingdom", "المملكة المتحدة", "44"),
        ("US", "United States", "الولايات المتحدة", "1"),
    ];

    /// <summary>
    /// The ISO 4217 currencies the region quotes in, with the precision each one is quoted at. The
    /// three-decimal Gulf currencies are why an amount is <c>decimal(19,4)</c> and not <c>decimal(18,2)</c>:
    /// KWD, BHD and OMR have no two-decimal representation.
    /// </summary>
    public static readonly (string Code, string NameEn, string? NameAr, string? Symbol, byte DecimalPlaces)[] Currencies =
    [
        ("SAR", "Saudi Riyal", "ريال سعودي", "ر.س", 2),
        ("AED", "UAE Dirham", "درهم إماراتي", "د.إ", 2),
        ("KWD", "Kuwaiti Dinar", "دينار كويتي", "د.ك", 3),
        ("QAR", "Qatari Riyal", "ريال قطري", "ر.ق", 2),
        ("BHD", "Bahraini Dinar", "دينار بحريني", "د.ب", 3),
        ("OMR", "Omani Rial", "ريال عماني", "ر.ع", 3),
        ("EGP", "Egyptian Pound", "جنيه مصري", "ج.م", 2),
        ("JOD", "Jordanian Dinar", "دينار أردني", "د.أ", 3),
        ("USD", "US Dollar", "دولار أمريكي", "$", 2),
        ("EUR", "Euro", "يورو", "€", 2),
        ("GBP", "Pound Sterling", "جنيه إسترليني", "£", 2),
        ("PKR", "Pakistani Rupee", "روبية باكستانية", "₨", 2),
        ("INR", "Indian Rupee", "روبية هندية", "₹", 2),
        ("BDT", "Bangladeshi Taka", "تاكا بنغلاديشي", "৳", 2),
        ("PHP", "Philippine Peso", "بيزو فلبيني", "₱", 2),
        ("IDR", "Indonesian Rupiah", "روبية إندونيسية", "Rp", 2),
        ("LKR", "Sri Lankan Rupee", "روبية سريلانكية", "Rs", 2),
        ("NPR", "Nepalese Rupee", "روبية نيبالية", "Rs", 2),
        ("TRY", "Turkish Lira", "ليرة تركية", "₺", 2),
        ("JPY", "Japanese Yen", "ين ياباني", "¥", 0),
    ];
}
