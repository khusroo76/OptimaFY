namespace Optify.Modules.Case.Domain;

/// <summary>
/// One deficiency found during data validation. When any blocking deficiencies
/// exist, the case (or item) is moved to Insufficiency.
/// </summary>
public class CaseDeficiency
{
    /// <summary>Surrogate key.</summary>
    public long Id { get; set; }

    /// <summary>Owning case.</summary>
    public Guid CaseId { get; set; }

    /// <summary>Check type this deficiency belongs to; null for case-level.</summary>
    public string? SpokeType { get; set; }

    /// <summary>Offending field name.</summary>
    public string FieldName { get; set; } = default!;

    /// <summary>Human-readable reason.</summary>
    public string Reason { get; set; } = default!;

    /// <summary><c>Blocking</c> or <c>Warning</c>.</summary>
    public string Severity { get; set; } = "Blocking";

    /// <summary>Set when the client supplies corrected data.</summary>
    public DateTime? ResolvedAt { get; set; }
}