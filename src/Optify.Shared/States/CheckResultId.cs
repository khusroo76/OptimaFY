namespace Optify.Shared.States;

/// <summary>
/// Defines the outcome of a verification check. Used identically at the
/// check-item level and (via aggregation) at the case level.
/// </summary>
public enum CheckResultId : byte
{
    /// <summary>No result yet — initial value.</summary>
    None = 1,

    /// <summary>The claim was verified.</summary>
    Positive = 2,

    /// <summary>The claim was disproven.</summary>
    Negative = 3,

    /// <summary>Verification was attempted but inconclusive.</summary>
    UnableToVerify = 4
}