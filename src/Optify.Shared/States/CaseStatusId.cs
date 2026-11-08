namespace Optify.Shared.States;

/// <summary>
/// Defines the pipeline stages a case or a check item can occupy.
/// Values are persisted as <c>TINYINT</c> and must never be renumbered.
/// </summary>
public enum CaseStageId : byte
{
    /// <summary>Input data is being validated.</summary>
    DataValidation = 1,

    /// <summary>Required data is missing or invalid; awaiting correction.</summary>
    Insufficiency = 2,

    /// <summary>Verification checks are executing.</summary>
    Verification = 3,

    /// <summary>Report is being generated.</summary>
    Reporting = 4,

    /// <summary>Quality assurance review is in progress.</summary>
    QA = 5,

    /// <summary>Case has been delivered to the client. Terminal for case level.</summary>
    Delivered = 6,

    /// <summary>A check item completed successfully. Terminal for spoke level.</summary>
    SpokeCompleted = 7,

    /// <summary>A check item failed. Terminal for spoke level.</summary>
    SpokeFailed = 8
}