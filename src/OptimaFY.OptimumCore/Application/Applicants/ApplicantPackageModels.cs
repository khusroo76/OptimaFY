namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed record ApplicantPackageMemberResponse(
    string CheckCode,
    string CheckNameEn,
    string? CheckNameAr,
    string Family,
    bool IsOptional,
    decimal? UnitCost,
    string? DescriptionEn);

public sealed record ApplicantFieldOptionResponse(string Value, string? LabelEn, string? LabelAr);

public sealed record ApplicantFieldResponse(
    string Code,
    string Label,
    string? LabelAr,
    string DataType,
    bool Required,
    IReadOnlyList<ApplicantFieldOptionResponse>? Options,
    string? Pattern,
    int? MinLength,
    int? MaxLength,
    decimal? Min,
    decimal? Max,
    string? OptionsFrom);

public sealed record ApplicantCheckDetailResponse(
    string CheckCode,
    string CheckNameEn,
    string? CheckNameAr,
    string Family,
    bool IsOptional,
    decimal? UnitCost,
    int Version,
    string DefinitionJson,
    IReadOnlyList<ApplicantFieldResponse> Fields,
    IReadOnlyList<string> DocumentTypes);

public sealed record ApplicantPackageResponse(
    string PackageCode,
    string PackageNameEn,
    string? PackageNameAr,
    string? DescriptionEn,
    string? DescriptionAr,
    decimal Price,
    string Currency,
    bool IsPriceInclusiveWithTax,
    int Version,
    IReadOnlyList<ApplicantPackageMemberResponse> Checks);

public sealed record ApplicantPackageDetailResponse(
    ApplicantPackageResponse Package,
    IReadOnlyList<ApplicantCheckDetailResponse> Checks);
