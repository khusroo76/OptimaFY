using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Lookups;

/// <summary>A country in the reference data, as the picker reads it.</summary>
public sealed record CountryResponse(
    string Code,
    string NameEn,
    string? NameAr,
    string? PhoneCode,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt);

/// <summary>A currency in the reference data, with the precision its amounts are rendered at.</summary>
public sealed record CurrencyResponse(
    string Code,
    string NameEn,
    string? NameAr,
    string? Symbol,
    byte DecimalPlaces,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt);

public sealed record CreateCountryRequest(
    string? Code,
    string? NameEn,
    string? NameAr = null,
    string? PhoneCode = null);

public sealed record UpdateCountryRequest(
    string? NameEn,
    string? NameAr = null,
    string? PhoneCode = null);

public sealed record CreateCurrencyRequest(
    string? Code,
    string? NameEn,
    int? DecimalPlaces = null,
    string? NameAr = null,
    string? Symbol = null);

public sealed record UpdateCurrencyRequest(
    string? NameEn,
    int? DecimalPlaces = null,
    string? NameAr = null,
    string? Symbol = null);

/// <summary>Turns a lookup row on or off. A row is never deleted: clients and prices point at it.</summary>
public sealed record SetLookupActiveRequest(bool IsActive);
