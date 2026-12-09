using System.Text.Json;
using System.Text.Json.Serialization;

namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// One row saying "this client, price, check or field holds this reference-data value". It is written the
/// moment something takes a value, and it is what answers the two questions a reference-data screen asks:
/// <em>may this row be deleted?</em> (no, these rows hold it) and <em>what did it say back then?</em> (read
/// <see cref="SnapshotJson"/>).
/// <para>
/// The row is a snapshot, not a pointer: it survives the value being renamed, deactivated or removed from the
/// picker, which is exactly the case an audit is asked about.
/// </para>
/// </summary>
public sealed class ReferenceDataUsage
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public string SetCode { get; private set; } = string.Empty;

    public string ItemCode { get; private set; } = string.Empty;

    /// <summary>What kind of row holds the value, from <see cref="ReferenceDataUsedBy"/>.</summary>
    public string UsedByType { get; private set; } = string.Empty;

    /// <summary>The id of the row that holds the value: a client, a price row, a check copy, a field.</summary>
    public Guid UsedById { get; private set; }

    /// <summary>What that row was called when it took the value, so a later rename does not rewrite history.</summary>
    public string UsedByLabel { get; private set; } = string.Empty;

    /// <summary>The value as it read on the day it was taken.</summary>
    public string SnapshotJson { get; private set; } = string.Empty;

    public DateTimeOffset RecordedAt { get; private set; }

    public string RecordedBy { get; private set; } = string.Empty;

    public static ReferenceDataUsage Record(
        string setCode,
        string itemCode,
        string usedByType,
        Guid usedById,
        string usedByLabel,
        string snapshotJson,
        DateTimeOffset now,
        string? recordedBy = null) => new()
    {
        SetCode = ReferenceDataSets.Normalize(setCode),
        ItemCode = ReferenceDataItem.NormalizeCode(itemCode),
        UsedByType = (usedByType ?? string.Empty).Trim(),
        UsedById = usedById,
        UsedByLabel = Blank(usedByLabel) ?? string.Empty,
        SnapshotJson = snapshotJson,
        RecordedAt = now,
        RecordedBy = Blank(recordedBy) ?? "system",
    };

    /// <summary>The same row taking the same value again: the snapshot is refreshed, the row is not duplicated.</summary>
    public void Refresh(string snapshotJson, string usedByLabel, DateTimeOffset now, string? recordedBy = null)
    {
        SnapshotJson = snapshotJson;
        UsedByLabel = Blank(usedByLabel) ?? UsedByLabel;
        RecordedAt = now;
        RecordedBy = Blank(recordedBy) ?? RecordedBy;
    }

    private static string? Blank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// The value of one reference-data row, frozen as JSON the moment a caller took it. Written into the owning
/// row (a client carries the snapshot of its country) and into <see cref="ReferenceDataUsage"/>, so a screen
/// never has to join back to a master that may since have been renamed.
/// </summary>
public sealed record LookupSnapshot(
    string SetCode,
    string Code,
    string LabelEn,
    string? LabelAr,
    string? Description,
    string? AttributesJson,
    DateTimeOffset CapturedAt)
{

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>Reads a snapshot back; a document written by an older build still parses.</summary>
    public static LookupSnapshot? FromJson(string? json) => string.IsNullOrWhiteSpace(json)
        ? null
        : JsonSerializer.Deserialize<LookupSnapshot>(json, JsonOptions);
}
