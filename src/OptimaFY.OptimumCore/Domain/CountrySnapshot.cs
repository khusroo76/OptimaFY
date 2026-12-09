using System.Text.Json;
using System.Text.Json.Serialization;

namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// What the country master said at the moment a client picked its country: the label, the dialling code and when it
/// was read. The master is data an administrator may rename or translate again tomorrow; the address block of a
/// client registered in 2024 must not quietly change under it, so the client keeps this frozen copy next to the
/// code and the screen renders the copy.
/// <para>
/// The code stays the key - it is what reports group on and what a picker re-selects - and this snapshot is the
/// presentation of that key on the day it was chosen.
/// </para>
/// </summary>
public sealed record CountrySnapshot(
    string Code,
    string LabelEn,
    string? LabelAr,
    string? PhoneCode,
    DateTimeOffset CapturedAt)
{
    public static readonly JsonSerializerOptions JsonOptions = new(
        JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static CountrySnapshot? FromJson(string? json) => string.IsNullOrWhiteSpace(json)
        ? null
        : JsonSerializer.Deserialize<CountrySnapshot>(json, JsonOptions);

    public static CountrySnapshot From(Country country, DateTimeOffset capturedAt) => new(
        country.Code,
        country.NameEn,
        country.NameAr,
        country.PhoneCode,
        capturedAt);
}
