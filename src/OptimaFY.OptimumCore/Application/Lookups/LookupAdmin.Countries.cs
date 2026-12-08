using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Lookups;


/// <summary>
/// The reference data an administrator maintains (decision 11). Countries and currencies are platform
/// vocabulary, not client configuration: a client points at a country, a price points at a currency, and
/// neither may be invented by the client's author. That is why they have their own routes, their own
/// grants and their own master tables.
/// <para>
/// A row is deactivated rather than deleted. A retired country still explains an old client, and a
/// retired currency still explains an amount that was quoted in it.
/// </para>
/// </summary>
public sealed partial class LookupAdmin
{
    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;

    public LookupAdmin(OptimumCoreDbContext db, ISystemClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<Result<IReadOnlyList<CountryResponse>>> ListCountriesAsync(
        bool includeInactive,
        CancellationToken cancellationToken = default)
    {
        var countries = _db.Countries.AsNoTracking();

        if (!includeInactive)
        {
            countries = countries.Where(country => country.IsActive);
        }

        var rows = await countries.OrderBy(country => country.NameEn).ToArrayAsync(cancellationToken);

        return Result<IReadOnlyList<CountryResponse>>.Ok(rows.Select(Project).ToArray());
    }

    /// <summary>Adds a country. The code is the business key, so it is validated and never reused.</summary>
    public async Task<Result<CountryResponse>> CreateCountryAsync(
        CreateCountryRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!Country.IsValidCode(request.Code))
        {
            return Result<CountryResponse>.Fail(ErrorCodes.ValidationFailed,
                "A country code is two letters (ISO 3166-1 alpha-2).");
        }

        var code = Country.Normalize(request.Code);

        if (await _db.Countries.AnyAsync(country => country.Code == code, cancellationToken))
        {
            return Result<CountryResponse>.Fail(ErrorCodes.CountryCodeExists,
                $"Country '{code}' already exists.");
        }

        Country created;

        try
        {
            created = Country.Create(code, request.NameEn ?? string.Empty, _clock.UtcNow,
                request.NameAr, request.PhoneCode);
        }
        catch (ArgumentException exception)
        {
            return Result<CountryResponse>.Fail(ErrorCodes.ValidationFailed, exception.Message);
        }

        _db.Countries.Add(created);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CountryResponse>.Ok(Project(created));
    }

    public async Task<Result<CountryResponse>> UpdateCountryAsync(
        string countryCode,
        UpdateCountryRequest request,
        CancellationToken cancellationToken = default)
    {
        var code = Country.Normalize(countryCode);

        var country = await _db.Countries
            .FirstOrDefaultAsync(row => row.Code == code, cancellationToken);

        if (country is null)
        {
            return Result<CountryResponse>.Fail(ErrorCodes.CountryNotFound,
                $"Country '{code}' does not exist.");
        }

        try
        {
            country.Describe(
                string.IsNullOrWhiteSpace(request.NameEn) ? country.NameEn : request.NameEn,
                _clock.UtcNow,
                request.NameAr ?? country.NameAr,
                request.PhoneCode ?? country.PhoneCode);
        }
        catch (ArgumentException exception)
        {
            return Result<CountryResponse>.Fail(ErrorCodes.ValidationFailed, exception.Message);
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CountryResponse>.Ok(Project(country));
    }

    public async Task<Result<CountryResponse>> SetCountryActiveAsync(
        string countryCode,
        bool active,
        CancellationToken cancellationToken = default)
    {
        var code = Country.Normalize(countryCode);

        var country = await _db.Countries
            .FirstOrDefaultAsync(row => row.Code == code, cancellationToken);

        if (country is null)
        {
            return Result<CountryResponse>.Fail(ErrorCodes.CountryNotFound,
                $"Country '{code}' does not exist.");
        }

        country.SetActive(active, _clock.UtcNow);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CountryResponse>.Ok(Project(country));
    }

    private static CountryResponse Project(Country country) => new(
        country.Code,
        country.NameEn,
        country.NameAr,
        country.PhoneCode,
        country.IsActive,
        country.CreatedAt,
        country.UpdatedAt);
}
