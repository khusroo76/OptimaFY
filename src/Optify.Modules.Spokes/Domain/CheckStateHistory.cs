namespace Optify.Modules.Spokes.Domain;

/// <summary>
/// Immutable audit row capturing one change to a check item's
/// stage/status/result tuple.
/// </summary>
public class CheckStateHistory
{
    /// <summary>Surrogate key.</summary>
    public long Id { get; set; }

    /// <summary>Owning case (denormalized for single-query audit).</summary>
    public Guid CaseId { get; set; }

    /// <summary>Type identifier, e.g. <c>Education</c> or <c>Experience</c>.</summary>
    public string CheckType { get; set; } = default!;

    /// <summary>Primary key of the affected item.</summary>
    public Guid ItemId { get; set; }

    /// <summary>Stage before the change.</summary>
    public byte? FromStageId { get; set; }

    /// <summary>Stage after the change.</summary>
    public byte ToStageId { get; set; }

    /// <summary>Status before the change.</summary>
    public short? FromStatusId { get; set; }

    /// <summary>Status after the change.</summary>
    public short ToStatusId { get; set; }

    /// <summary>Result before the change.</summary>
    public byte? FromResultId { get; set; }

    /// <summary>Result after the change (null if the result was not set in this transition).</summary>
    public byte? ToResultId { get; set; }

    /// <summary>Actor identity.</summary>
    public string ChangedBy { get; set; } = default!;

    /// <summary>Transition timestamp (UTC).</summary>
    public DateTime ChangedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Optional free-text reason.</summary>
    public string? Reason { get; set; }

    /// <summary>Optional JSON snapshot of the deficiency or result that drove the change.</summary>
    public string? SnapshotJson { get; set; }
}