using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Lookups;

/// <summary>
/// The reference-data module: the one place an administrator maintains the vocabulary the rest of the platform
/// points at - countries, currencies and their rates, document types, genders, marital statuses and languages.
/// <para>
/// Two storage shapes answer one contract. Countries and currencies keep their own master tables, because they
/// carry invariants a generic row cannot police (an ISO shape, a decimal precision); the flat sets share
/// <see cref="ReferenceDataItem"/>. Both are read through this class, so the screen sees one shape and the
/// contract never leaks which half a set lives in.
/// </para>
/// <para>
/// Removal is the interesting part. A value is never deleted on a guess: <see cref="ReferenceDataUsageLog"/> says
/// who holds it, and a held value answers <c>lookup_in_use</c> with the holders rather than a bare refusal.
/// </para>
/// </summary>
public sealed partial class ReferenceDataAdmin
{
    /// <summary>Set-specific detail is written into <c>attributesJson</c>; a null member is left out.</summary>
    private static readonly JsonSerializerOptions AttributeJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly OptimumCoreDbContext _db;
    private readonly LookupAdmin _lookups;
    private readonly ReferenceDataUsageLog _usage;
    private readonly ISystemClock _clock;
    private readonly ICurrentUser _currentUser;

    public ReferenceDataAdmin(
        OptimumCoreDbContext db,
        LookupAdmin lookups,
        ReferenceDataUsageLog usage,
        ISystemClock clock,
        ICurrentUser currentUser)
    {
        _db = db;
        _lookups = lookups;
        _usage = usage;
        _clock = clock;
        _currentUser = currentUser;
    }

    /// <summary>Every set the module maintains, with how many rows each holds: the landing screen of the module.</summary>
    public async Task<Result<IReadOnlyList<ReferenceDataSetResponse>>> ListSetsAsync(
        CancellationToken cancellationToken = default)
    {
        var countries = await _db.Countries.AsNoTracking().CountAsync(cancellationToken);
        var activeCountries = await _db.Countries.AsNoTracking().CountAsync(row => row.IsActive, cancellationToken);
        var currencies = await _db.Currencies.AsNoTracking().CountAsync(cancellationToken);
        var activeCurrencies = await _db.Currencies.AsNoTracking().CountAsync(row => row.IsActive, cancellationToken);

        var generic = await _db.ReferenceDataItems.AsNoTracking()
            .GroupBy(item => new { item.SetCode, item.IsActive })
            .Select(group => new { group.Key.SetCode, group.Key.IsActive, Count = group.Count() })
            .ToArrayAsync(cancellationToken);

        var sets = ReferenceDataSets.All.Select(set =>
        {
            if (set.Code == ReferenceDataSets.Countries)
            {
                return Describe(set, countries, activeCountries);
            }

            if (set.Code == ReferenceDataSets.Currencies)
            {
                return Describe(set, currencies, activeCurrencies);
            }

            var rows = generic.Where(row => row.SetCode == set.Code).ToArray();

            return Describe(
                set,
                rows.Sum(row => row.Count),
                rows.Where(row => row.IsActive).Sum(row => row.Count));
        }).ToArray();

        return Result<IReadOnlyList<ReferenceDataSetResponse>>.Ok(sets);
    }

    /// <summary>The rows of one set, in picker order. An unknown set is refused, never invented.</summary>
    public async Task<Result<IReadOnlyList<ReferenceDataItemResponse>>> ListItemsAsync(
        string setCode,
        bool includeInactive,
        CancellationToken cancellationToken = default)
    {
        var set = ReferenceDataSets.Find(setCode);

        if (set is null)
        {
            return Result<IReadOnlyList<ReferenceDataItemResponse>>.Fail(UnknownSet(setCode));
        }

        return Result<IReadOnlyList<ReferenceDataItemResponse>>.Ok(set.IsTyped
            ? await ListTypedAsync(set, includeInactive, cancellationToken)
            : await ListGenericAsync(set, includeInactive, cancellationToken));
    }

    /// <summary>One row by code, so a screen can refresh a line without re-reading the set.</summary>
    public async Task<Result<ReferenceDataItemResponse>> GetItemAsync(
        string setCode,
        string code,
        CancellationToken cancellationToken = default)
    {
        var set = ReferenceDataSets.Find(setCode);

        if (set is null)
        {
            return Result<ReferenceDataItemResponse>.Fail(UnknownSet(setCode));
        }

        var rows = await (set.IsTyped
            ? ListTypedAsync(set, includeInactive: true, cancellationToken)
            : ListGenericAsync(set, includeInactive: true, cancellationToken));

        var normalized = ReferenceDataItem.NormalizeCode(code);
        var row = rows.FirstOrDefault(item => item.Code == normalized);

        return row is null
            ? Result<ReferenceDataItemResponse>.Fail(ErrorCodes.LookupItemNotFound,
                $"Set '{set.Code}' holds no row '{normalized}'.")
            : Result<ReferenceDataItemResponse>.Ok(row);
    }

    /// <summary>
    /// A typed set reads its own master. Nothing is projected twice: the same row answers the legacy lookup routes
    /// and this one, so a deactivation made here is the deactivation the client form sees.
    /// </summary>
    private async Task<ReferenceDataItemResponse[]> ListTypedAsync(
        ReferenceDataSet set,
        bool includeInactive,
        CancellationToken cancellationToken)
    {
        if (set.Code == ReferenceDataSets.Countries)
        {
            var countries = await _db.Countries.AsNoTracking()
                .Where(country => includeInactive || country.IsActive)
                .OrderBy(country => country.NameEn)
                .ToArrayAsync(cancellationToken);

            return countries.Select(ProjectCountry).ToArray();
        }

        var currencies = await _db.Currencies.AsNoTracking()
            .Where(currency => includeInactive || currency.IsActive)
            .OrderBy(currency => currency.NameEn)
            .ToArrayAsync(cancellationToken);

        return currencies.Select(ProjectCurrency).ToArray();
    }

    private async Task<ReferenceDataItemResponse[]> ListGenericAsync(
        ReferenceDataSet set,
        bool includeInactive,
        CancellationToken cancellationToken)
    {
        var items = await _db.ReferenceDataItems.AsNoTracking()
            .Where(item => item.SetCode == set.Code && (includeInactive || item.IsActive))
            .OrderBy(item => item.DisplayOrder)
            .ThenBy(item => item.LabelEn)
            .ToArrayAsync(cancellationToken);

        // One query answers may-I-delete for the whole screen, instead of one round trip per row.
        var held = await _usage.UsedCodesAsync(set.Code, cancellationToken);

        return items
            .Select(item => Project(item, set, held.Contains(item.Code, StringComparer.OrdinalIgnoreCase)))
            .ToArray();
    }

    /// <summary>Adds a row to a set. The code is the business key: unique inside its set and never reused.</summary>
    public async Task<Result<ReferenceDataItemResponse>> CreateItemAsync(
        string setCode,
        CreateReferenceDataItemRequest request,
        CancellationToken cancellationToken = default)
    {
        var set = ReferenceDataSets.Find(setCode);

        if (set is null)
        {
            return Result<ReferenceDataItemResponse>.Fail(UnknownSet(setCode));
        }

        if (set.IsTyped)
        {
            return await CreateTypedAsync(set, request, cancellationToken);
        }

        if (!ReferenceDataItem.IsValidCode(request.Code))
        {
            return Result<ReferenceDataItemResponse>.Fail(ErrorCodes.ValidationFailed,
                "A code starts with a letter and holds up to 50 letters, digits, dashes or underscores.");
        }

        var code = ReferenceDataItem.NormalizeCode(request.Code);

        if (await _db.ReferenceDataItems.AnyAsync(
                item => item.SetCode == set.Code && item.CodeNormalized == code, cancellationToken))
        {
            return Result<ReferenceDataItemResponse>.Fail(ErrorCodes.LookupItemExists,
                $"Set {set.Code} already holds {code}.");
        }

        ReferenceDataItem created;

        try
        {
            created = ReferenceDataItem.Create(
                set.Code,
                code,
                request.LabelEn ?? string.Empty,
                _clock.UtcNow,
                request.LabelAr,
                request.Description,
                request.DisplayOrder ?? 0,
                request.AttributesJson,
                isSeeded: false,
                _currentUser.SubjectName);
        }
        catch (ArgumentException exception)
        {
            return Result<ReferenceDataItemResponse>.Fail(ErrorCodes.ValidationFailed, exception.Message);
        }

        _db.ReferenceDataItems.Add(created);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ReferenceDataItemResponse>.Ok(Project(created, set, held: false));
    }

    /// <summary>Renames a row or reorders it. An omitted member keeps its value; the code never changes.</summary>
    public async Task<Result<ReferenceDataItemResponse>> UpdateItemAsync(
        string setCode,
        string code,
        UpdateReferenceDataItemRequest request,
        CancellationToken cancellationToken = default)
    {
        var set = ReferenceDataSets.Find(setCode);

        if (set is null)
        {
            return Result<ReferenceDataItemResponse>.Fail(UnknownSet(setCode));
        }

        if (set.IsTyped)
        {
            return await UpdateTypedAsync(set, code, request, cancellationToken);
        }

        var item = await _db.ReferenceDataItems.FirstOrDefaultAsync(
            row => row.SetCode == set.Code && row.CodeNormalized == ReferenceDataItem.NormalizeCode(code),
            cancellationToken);

        if (item is null)
        {
            return Result<ReferenceDataItemResponse>.Fail(Missing(set, code));
        }

        try
        {
            item.Describe(
                _clock.UtcNow,
                request.LabelEn,
                request.LabelAr,
                request.Description,
                request.DisplayOrder,
                request.AttributesJson);
        }
        catch (ArgumentException exception)
        {
            return Result<ReferenceDataItemResponse>.Fail(ErrorCodes.ValidationFailed, exception.Message);
        }

        await _db.SaveChangesAsync(cancellationToken);

        var held = await _usage.UsedCodesAsync(set.Code, cancellationToken);

        return Result<ReferenceDataItemResponse>.Ok(
            Project(item, set, held.Contains(item.Code, StringComparer.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// Turns a row on or off. Switching it off is refused while something holds the value: a picker that no longer
    /// offers a currency the price list still quotes is a screen that cannot explain itself. The refusal names the
    /// holders, so the screen can say who to fix first.
    /// </summary>
    public async Task<Result<ReferenceDataItemResponse>> SetActiveAsync(
        string setCode,
        string code,
        bool active,
        CancellationToken cancellationToken = default)
    {
        var set = ReferenceDataSets.Find(setCode);

        if (set is null)
        {
            return Result<ReferenceDataItemResponse>.Fail(UnknownSet(setCode));
        }

        if (set.IsTyped)
        {
            return await SetTypedActiveAsync(set, code, active, cancellationToken);
        }

        var item = await LoadGenericAsync(set, code, cancellationToken);

        if (item is null)
        {
            return Result<ReferenceDataItemResponse>.Fail(Missing(set, code));
        }

        var holders = await _usage.ListAsync(set.Code, item.Code, cancellationToken);

        if (!active && holders.Count > 0)
        {
            return Result<ReferenceDataItemResponse>.Fail(InUseError(item.Code, holders));
        }

        if (item.IsActive != active)
        {
            item.SetActive(active, _clock.UtcNow);

            await _db.SaveChangesAsync(cancellationToken);
        }

        return Result<ReferenceDataItemResponse>.Ok(Project(item, set, holders.Count > 0));
    }

    /// <summary>
    /// Removes a row for good. Only a flat set allows it, and only while nothing holds the value: a row a case still
    /// points at is a hole in an audit, so the answer there is deactivate, never delete.
    /// </summary>
    public async Task<Result<ReferenceDataDeleteResponse>> DeleteAsync(
        string setCode,
        string code,
        CancellationToken cancellationToken = default)
    {
        var set = ReferenceDataSets.Find(setCode);

        if (set is null)
        {
            return Result<ReferenceDataDeleteResponse>.Fail(UnknownSet(setCode));
        }

        if (set.IsTyped || !set.AllowsDelete)
        {
            return Result<ReferenceDataDeleteResponse>.Fail(ErrorCodes.LookupDeleteNotSupported,
                $"{set.NameEn} live in a master table of their own: deactivate the row instead of deleting it.");
        }

        var item = await LoadGenericAsync(set, code, cancellationToken);

        if (item is null)
        {
            return Result<ReferenceDataDeleteResponse>.Fail(Missing(set, code));
        }

        var holders = await _usage.ListAsync(set.Code, item.Code, cancellationToken);

        if (holders.Count > 0)
        {
            return Result<ReferenceDataDeleteResponse>.Fail(InUseError(item.Code, holders));
        }

        _db.ReferenceDataItems.Remove(item);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ReferenceDataDeleteResponse>.Ok(
            new ReferenceDataDeleteResponse(set.Code, item.Code, Deleted: true));
    }

    /// <summary>Who holds a value right now: what the refusal dialog reads, and what an audit replays.</summary>
    public async Task<Result<IReadOnlyList<ReferenceDataUsageResponse>>> ListUsageAsync(
        string setCode,
        string code,
        CancellationToken cancellationToken = default)
    {
        var set = ReferenceDataSets.Find(setCode);

        if (set is null)
        {
            return Result<IReadOnlyList<ReferenceDataUsageResponse>>.Fail(UnknownSet(setCode));
        }

        return Result<IReadOnlyList<ReferenceDataUsageResponse>>.Ok(
            await _usage.ListAsync(set.Code, code, cancellationToken));
    }

    private async Task<ReferenceDataItem?> LoadGenericAsync(
        ReferenceDataSet set,
        string? code,
        CancellationToken cancellationToken) =>
        await _db.ReferenceDataItems.FirstOrDefaultAsync(
            row => row.SetCode == set.Code && row.CodeNormalized == ReferenceDataItem.NormalizeCode(code),
            cancellationToken);

    private static string UnknownSetMessage(string? setCode) =>
        $"Unknown reference-data set {ReferenceDataSets.Normalize(setCode)}. " +
        $"Use one of: {string.Join(", ", ReferenceDataSets.All.Select(set => set.Code))}.";

    private static AppError UnknownSet(string? setCode) =>
        new(ErrorCodes.LookupSetUnknown, UnknownSetMessage(setCode));

    private static AppError Missing(ReferenceDataSet set, string? code) =>
        new(ErrorCodes.LookupItemNotFound,
            $"Set {set.Code} holds no row {ReferenceDataItem.NormalizeCode(code)}.");

    /// <summary>
    /// The refusal, with one entry per holder - so the screen can say who to fix first instead of "in use". The
    /// snapshot rides along in the entry, which is how an audit answers what the value read on that day.
    /// </summary>
    private static AppError InUseError(
        string code,
        IReadOnlyList<ReferenceDataUsageResponse> holders) =>
        new(
            ErrorCodes.LookupInUse,
            $"{code} is held by {holders.Count} row(s); deactivate it, or move those first.",
            holders.ToDictionary(
                holder => $"{holder.UsedByType}:{holder.UsedById}",
                holder => new[] { holder.UsedByLabel },
                StringComparer.Ordinal));

    private static ReferenceDataSetResponse Describe(ReferenceDataSet set, int total, int active) => new(
        set.Code,
        set.NameEn,
        set.NameAr,
        set.Description,
        set.IsTyped,
        set.IsSystem,
        set.AllowsDelete,
        total,
        active);

    /// <summary>
    /// A typed master as the one item shape. The set-specific detail travels in <c>attributesJson</c>, which is
    /// where the screen edits a currency precision or a dialling code - the master table keeps the invariant.
    /// </summary>
    private static ReferenceDataItemResponse ProjectCountry(Country country) => new(
        ReferenceDataSets.Countries,
        country.Code,
        country.NameEn,
        country.NameAr,
        Description: null,
        DisplayOrder: 0,
        AttributesJson: JsonSerializer.Serialize(new { phoneCode = country.PhoneCode }, AttributeJson),
        country.IsActive,
        IsSystem: true,
        CanDelete: false,
        country.CreatedAt,
        country.UpdatedAt);

    private static ReferenceDataItemResponse ProjectCurrency(Currency currency) => new(
        ReferenceDataSets.Currencies,
        currency.Code,
        currency.NameEn,
        currency.NameAr,
        Description: null,
        DisplayOrder: 0,
        AttributesJson: JsonSerializer.Serialize(
            new { symbol = currency.Symbol, decimalPlaces = currency.DecimalPlaces },
            AttributeJson),
        currency.IsActive,
        IsSystem: true,
        CanDelete: false,
        currency.CreatedAt,
        currency.UpdatedAt);

    private static ReferenceDataItemResponse Project(ReferenceDataItem item, ReferenceDataSet set, bool held) => new(
        item.SetCode,
        item.Code,
        item.LabelEn,
        item.LabelAr,
        item.Description,
        item.DisplayOrder,
        item.AttributesJson,
        item.IsActive,
        IsSystem: set.IsSystem,
        CanDelete: set.AllowsDelete && !held,
        item.CreatedAt,
        item.UpdatedAt);
}
