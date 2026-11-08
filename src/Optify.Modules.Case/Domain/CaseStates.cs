namespace Optify.Modules.Case.Domain;

/// <summary>
/// Lookup entity for stages. Mapped to table <c>CaseStates</c>.
/// Kept as an entity (rather than an enum) so transitions are data-driven.
/// </summary>
public class CaseStates
{
    /// <summary>Primary key (stable, never renumbered).</summary>
    public byte StateId { get; set; }

    /// <summary>Stable string code.</summary>
    public string StateCode { get; set; } = default!;

    /// <summary>English display name.</summary>
    public string DisplayNameEn { get; set; } = default!;

    /// <summary>Arabic display name.</summary>
    public string DisplayNameAr { get; set; } = default!;

    /// <summary>True when no transitions out are allowed.</summary>
    public bool IsTerminal { get; set; }

    /// <summary>UI ordering hint.</summary>
    public short DisplayOrder { get; set; }

    /// <summary>Whether this row is active.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary><c>CASE</c> or <c>SPOKE</c>.</summary>
    public string Level { get; set; } = "CASE";
}