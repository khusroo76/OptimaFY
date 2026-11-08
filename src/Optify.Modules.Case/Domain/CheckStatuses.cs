namespace Optify.Modules.Case.Domain;

/// <summary>
/// Lookup entity for check statuses. Mapped to table <c>CheckStatuses</c>.
/// Each row belongs to exactly one stage (via <see cref="StageId"/>).
/// </summary>
public class CheckStatuses
{
    /// <summary>Primary key.</summary>
    public short StatusId { get; set; }

    /// <summary>Stable string code.</summary>
    public string StatusCode { get; set; } = default!;

    /// <summary>English display name.</summary>
    public string DisplayNameEn { get; set; } = default!;

    /// <summary>Arabic display name.</summary>
    public string DisplayNameAr { get; set; } = default!;

    /// <summary>Stage this status belongs to.</summary>
    public byte StageId { get; set; }

    /// <summary>True when this is the final status within its stage.</summary>
    public bool IsTerminalForStage { get; set; }

    /// <summary>UI ordering hint.</summary>
    public short DisplayOrder { get; set; }

    /// <summary>Whether this row is active.</summary>
    public bool IsActive { get; set; } = true;
}