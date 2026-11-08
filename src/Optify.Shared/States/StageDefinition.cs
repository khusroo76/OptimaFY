namespace Optify.Shared.States;

/// <summary>
/// Immutable representation of a stage row, loaded from the database lookup
/// table and cached in <see cref="StageCatalog"/>.
/// </summary>
public sealed class StageDefinition
{
    /// <summary>Numeric identifier — matches <c>CaseStates.StateId</c>.</summary>
    public byte StageId { get; init; }

    /// <summary>Stable string code, e.g. <c>VERIFICATION</c>.</summary>
    public string StageCode { get; init; } = default!;

    /// <summary>English display name for UI and reports.</summary>
    public string DisplayNameEn { get; init; } = default!;

    /// <summary>Arabic display name for UI and reports.</summary>
    public string DisplayNameAr { get; init; } = default!;

    /// <summary>True when no further transitions are allowed from this stage.</summary>
    public bool IsTerminal { get; init; }

    /// <summary>UI ordering hint.</summary>
    public short DisplayOrder { get; init; }

    /// <summary><c>CASE</c> or <c>SPOKE</c> — which level this stage belongs to.</summary>
    public string Level { get; init; } = "CASE";
}