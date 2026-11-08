namespace Optify.Shared.States;

/// <summary>
/// Immutable representation of a status row. A status refines "what is
/// happening" within a stage and is always scoped to exactly one stage.
/// </summary>
public sealed class StatusDefinition
{
    /// <summary>Numeric identifier — matches <c>CheckStatuses.StatusId</c>.</summary>
    public short StatusId { get; init; }

    /// <summary>Stable string code, e.g. <c>VER_IN_PROGRESS</c>.</summary>
    public string StatusCode { get; init; } = default!;

    /// <summary>English display name.</summary>
    public string DisplayNameEn { get; init; } = default!;

    /// <summary>Arabic display name.</summary>
    public string DisplayNameAr { get; init; } = default!;

    /// <summary>The stage this status belongs to. Enforced by <see cref="StatusCatalog.Validate"/>.</summary>
    public byte StageId { get; init; }

    /// <summary>True when this is the final status within its stage.</summary>
    public bool IsTerminalForStage { get; init; }
}