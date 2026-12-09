using System.Text.Json;
using System.Text.Json.Serialization;

namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// One exchange rate, quoted against a base currency and effective from a date. Rows are append-only: a move
/// in the market is a new row, never an edit, so a figure printed last quarter can be reproduced exactly as
/// it was printed. Resolution is "latest row as of the date in question", which is what a report needs and
/// what a plain single-value column could never answer.
/// </summary>
public sealed class CurrencyRate
{
    public const int MaxRateDecimals = 8;

    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>The currency being priced, ISO 4217 upper case.</summary>
    public string CurrencyCode { get; private set; } = string.Empty;

    /// <summary>The currency the rate is expressed in, ISO 4217 upper case, e.g. <c>SAR</c>.</summary>
    public string BaseCurrencyCode { get; private set; } = string.Empty;

    /// <summary>How many units of <see cref="CurrencyCode"/> one unit of the base is worth.</summary>
    public decimal Rate { get; private set; }

    /// <summary>From when the rate applies. A rate is known before it is entered, so this is not the wall clock.</summary>
    public DateTimeOffset EffectiveFrom { get; private set; }

    /// <summary>When the operator entered it. Kept so a late entry is visible as a late entry.</summary>
    public DateTimeOffset RecordedAt { get; private set; }

    public string RecordedBy { get; private set; } = string.Empty;

    public byte[] RowVersion { get; set; } = [];

    public static CurrencyRate Record(
        string currencyCode,
        string baseCurrencyCode,
        decimal rate,
        DateTimeOffset effectiveFrom,
        DateTimeOffset now,
        string? recordedBy = null)
    {
        var code = Currency.Normalize(currencyCode);
        var baseCode = Currency.Normalize(baseCurrencyCode);

        if (code == baseCode)
        {
            throw new ArgumentException("A currency is worth one of itself; no rate row is needed.", nameof(baseCurrencyCode));
        }

        if (rate <= 0m)
        {
            throw new ArgumentException("A rate must be greater than zero.", nameof(rate));
        }

        return new CurrencyRate
        {
            CurrencyCode = code,
            BaseCurrencyCode = baseCode,
            Rate = decimal.Round(rate, MaxRateDecimals, MidpointRounding.AwayFromZero),
            EffectiveFrom = effectiveFrom,
            RecordedAt = now,
            RecordedBy = string.IsNullOrWhiteSpace(recordedBy) ? "system" : recordedBy.Trim(),
        };
    }
}

/// <summary>
/// The currency a price was quoted in, frozen: its code, the label and precision it had at the time, and the
/// rate to the base currency that was in force on that day. Stored on the price row itself, so a quote stays
/// readable even after the currency is renamed, its precision changes or the rate table is rewritten.
/// </summary>
public sealed record CurrencySnapshot(
    string Code,
    string LabelEn,
    string? LabelAr,
    byte DecimalPlaces,
    string? BaseCurrencyCode,
    decimal? RateToBase,
    DateTimeOffset? RateEffectiveFrom,
    DateTimeOffset CapturedAt)
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static CurrencySnapshot? FromJson(string? json) => string.IsNullOrWhiteSpace(json)
        ? null
        : JsonSerializer.Deserialize<CurrencySnapshot>(json, JsonOptions);
}
