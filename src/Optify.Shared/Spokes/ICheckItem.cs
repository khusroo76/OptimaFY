namespace Optify.Shared.Spokes;

/// <summary>
/// Minimal contract the state machine needs from any check item.
/// Implemented by <c>EducationalDetail</c> and <c>ExperienceDetail</c>
/// so transition logic can be written once.
/// </summary>
public interface ICheckItem
{
    /// <summary>The owning case id.</summary>
    Guid CaseId { get; }

    /// <summary>Current pipeline stage.</summary>
    byte CurrentStageId { get; set; }

    /// <summary>Current operational status within the stage.</summary>
    short CurrentStatusId { get; set; }

    /// <summary>Current verification result (immutable once set).</summary>
    byte CurrentResultId { get; set; }

    /// <summary>Number of verification attempts made so far.</summary>
    int AttemptCount { get; set; }

    /// <summary>Last mutation timestamp (UTC).</summary>
    DateTime LastUpdated { get; set; }

    /// <summary>Returns the item's primary key.</summary>
    Guid GetItemId();
}