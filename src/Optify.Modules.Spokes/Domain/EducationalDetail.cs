using Optify.Shared.Spokes;
using Optify.Shared.States;

namespace Optify.Modules.Spokes.Domain;

/// <summary>
/// One education claim belonging to a case (0..* per case). Carries the
/// verbatim input JSON and its own lifecycle.
/// </summary>
public class EducationalDetail : ICheckItem
{
    /// <summary>Primary key.</summary>
    public Guid EducationalDetailId { get; set; } = Guid.NewGuid();

    /// <summary>Owning case.</summary>
    public Guid CaseId { get; set; }

    /// <summary>Verbatim input payload for this claim.</summary>
    public string InputJson { get; set; } = "{}";

    /// <summary>Current pipeline stage.</summary>
    public byte CurrentStageId { get; set; } = (byte)CaseStageId.DataValidation;

    /// <summary>Current operational status within the stage.</summary>
    public short CurrentStatusId { get; set; } = 1;

    /// <summary>Current verification result; immutable once set.</summary>
    public byte CurrentResultId { get; set; } = (byte)CheckResultId.None;

    /// <summary>Number of verification attempts so far.</summary>
    public int AttemptCount { get; set; }

    /// <summary>Creation timestamp (UTC).</summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Last mutation timestamp (UTC).</summary>
    public DateTime LastUpdated { get; set; } = DateTime.UtcNow;

    /// <inheritdoc/>
    public Guid GetItemId() => EducationalDetailId;
}