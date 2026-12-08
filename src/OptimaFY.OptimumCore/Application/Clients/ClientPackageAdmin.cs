using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Application.Definitions;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>One currency a package is offered in, with the precision its currency master renders at.</summary>
public sealed record ClientPackagePriceResponse(
    string CurrencyCode,
    decimal Amount,
    bool IsPriceInclusiveWithTax,
    byte DecimalPlaces,
    DateTimeOffset UpdatedAt);

/// <summary>A price to set. <c>IsPriceInclusiveWithTax</c> falls back to the package flag when omitted.</summary>
public sealed record ClientPackagePriceRequest(
    string? CurrencyCode,
    decimal Amount,
    bool? IsPriceInclusiveWithTax = null);

/// <summary>
/// A package a client sells on, as the offer screen reads it: the frozen body, its member checks and one
/// amount per currency (decision 13). <c>Price</c>/<c>Currency</c> are the headline of the frozen body;
/// <c>Prices</c> is what a quote actually reads.
/// </summary>
public sealed record ClientPackageDetailResponse(
    Guid Id,
    string PackageCode,
    string PackageNameEn,
    string? PackageNameAr,
    int Version,
    string Origin,
    string Status,
    decimal Price,
    string Currency,
    bool IsPriceInclusiveWithTax,
    IReadOnlyList<string> CheckCodes,
    IReadOnlyList<ClientPackagePriceResponse> Prices,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt);

/// <summary>Authoring a client-owned package: its members and the currencies it is quoted in.</summary>
public sealed record AuthorClientPackageRequest(
    string? PackageCode,
    string? PackageNameEn,
    IReadOnlyList<string>? CheckCodes,
    IReadOnlyList<ClientPackagePriceRequest>? Prices,
    string? PackageNameAr = null,
    string? DescriptionEn = null,
    string? DescriptionAr = null,
    bool IsPriceInclusiveWithTax = false);

/// <summary>A revision of an authored package. The row is replaced; the previous version stays on disk.</summary>
public sealed record ReviseClientPackageRequest(
    string? PackageNameEn,
    IReadOnlyList<string>? CheckCodes,
    string? PackageNameAr = null,
    string? DescriptionEn = null,
    string? DescriptionAr = null,
    bool? IsPriceInclusiveWithTax = null);
