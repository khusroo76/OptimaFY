using System.Text.Json;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Lookups;

/// <summary>
/// The typed half of the module: countries and currencies keep master tables of their own, so this partial adapts
/// the one item contract onto <see cref="LookupAdmin"/>. Nothing is re-implemented here - the master validates the
/// ISO shape and the lookup service refuses a duplicate - so a row maintained through this route is the same row
/// the client form and the legacy lookup routes see.
/// </summary>
public sealed partial class ReferenceDataAdmin
{
    private async Task<Result<ReferenceDataItemResponse>> CreateTypedAsync(
        ReferenceDataSet set,
        CreateReferenceDataItemRequest request,
        CancellationToken cancellationToken)
    {
        if (set.Code == ReferenceDataSets.Countries)
        {
            var created = await _lookups.CreateCountryAsync(
                new CreateCountryRequest(
                    request.Code,
                    request.LabelEn,
                    request.LabelAr,
                    AttributeText(request.AttributesJson, "phoneCode")),
                cancellationToken);

            return created.Match(
                country => Result<ReferenceDataItemResponse>.Ok(ProjectCountry(country)),
                error => Result<ReferenceDataItemResponse>.Fail(error));
        }

        var currency = await _lookups.CreateCurrencyAsync(
            new CreateCurrencyRequest(
                request.Code,
                request.LabelEn,
                AttributeInt(request.AttributesJson, "decimalPlaces"),
                request.LabelAr,
                AttributeText(request.AttributesJson, "symbol")),
            cancellationToken);

        return currency.Match(
            row => Result<ReferenceDataItemResponse>.Ok(ProjectCurrency(row)),
            error => Result<ReferenceDataItemResponse>.Fail(error));
    }

    private async Task<Result<ReferenceDataItemResponse>> UpdateTypedAsync(
        ReferenceDataSet set,
        string code,
        UpdateReferenceDataItemRequest request,
        CancellationToken cancellationToken)
    {
        if (set.Code == ReferenceDataSets.Countries)
        {
            var country = await _lookups.UpdateCountryAsync(
                code,
                new UpdateCountryRequest(
                    request.LabelEn,
                    request.LabelAr,
                    AttributeText(request.AttributesJson, "phoneCode")),
                cancellationToken);

            return country.Match(
                row => Result<ReferenceDataItemResponse>.Ok(ProjectCountry(row)),
                error => Result<ReferenceDataItemResponse>.Fail(error));
        }

        var currency = await _lookups.UpdateCurrencyAsync(
            code,
            new UpdateCurrencyRequest(
                request.LabelEn,
                AttributeInt(request.AttributesJson, "decimalPlaces"),
                request.LabelAr,
                AttributeText(request.AttributesJson, "symbol")),
            cancellationToken);

        return currency.Match(
            row => Result<ReferenceDataItemResponse>.Ok(ProjectCurrency(row)),
            error => Result<ReferenceDataItemResponse>.Fail(error));
    }

    /// <summary>
    /// Switching a currency off is what an operator does when a market closes - and it is refused while a price
    /// still quotes it, because that price would then be unreadable. Countries follow the same rule: a client
    /// carries its country, so the country cannot vanish from under it.
    /// </summary>
    private async Task<Result<ReferenceDataItemResponse>> SetTypedActiveAsync(
        ReferenceDataSet set,
        string code,
        bool active,
        CancellationToken cancellationToken)
    {
        if (!active)
        {
            var holders = await _usage.ListAsync(set.Code, code, cancellationToken);

            if (holders.Count > 0)
            {
                return Result<ReferenceDataItemResponse>.Fail(
                    InUseError(ReferenceDataItem.NormalizeCode(code), holders));
            }
        }

        if (set.Code == ReferenceDataSets.Countries)
        {
            var country = await _lookups.SetCountryActiveAsync(code, active, cancellationToken);

            return country.Match(
                row => Result<ReferenceDataItemResponse>.Ok(ProjectCountry(row)),
                error => Result<ReferenceDataItemResponse>.Fail(error));
        }

        var currency = await _lookups.SetCurrencyActiveAsync(code, active, cancellationToken);

        return currency.Match(
            row => Result<ReferenceDataItemResponse>.Ok(ProjectCurrency(row)),
            error => Result<ReferenceDataItemResponse>.Fail(error));
    }

    private static ReferenceDataItemResponse ProjectCountry(CountryResponse country) => new(
        ReferenceDataSets.Countries,
        country.Code,
        country.NameEn,
        country.NameAr,
        null,
        0,
        JsonSerializer.Serialize(new { phoneCode = country.PhoneCode }, AttributeJson),
        country.IsActive,
        true,
        false,
        country.CreatedAt,
        country.UpdatedAt);

    private static ReferenceDataItemResponse ProjectCurrency(CurrencyResponse currency) => new(
        ReferenceDataSets.Currencies,
        currency.Code,
        currency.NameEn,
        currency.NameAr,
        null,
        0,
        JsonSerializer.Serialize(
            new { symbol = currency.Symbol, decimalPlaces = currency.DecimalPlaces },
            AttributeJson),
        currency.IsActive,
        true,
        false,
        currency.CreatedAt,
        currency.UpdatedAt);

    /// <summary>Reads one detail out of the item attributes, tolerating a document that is not valid JSON.</summary>
    private static string? AttributeText(string? json, string name)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);

            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty(name, out var value)
                ? value.ToString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static int? AttributeInt(string? json, string name) =>
        int.TryParse(AttributeText(json, name), out var value) ? value : null;
}
