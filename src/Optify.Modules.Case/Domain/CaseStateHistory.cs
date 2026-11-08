namespace Optify.Modules.Case.Domain;

/// <summary>
/// Immutable audit row capturing one case-level stage transition.
/// </summary>
public class CaseStateHistory
{
    /// <summary>Surrogate key.</summary>
    public long Id { get; set; }

    /// <summary>Owning case.</summary>
    public Guid CaseId { get; set; }

    /// <summary>Stage before the transition; null for the initial insert.</summary>
    public byte? FromStateId { get; set; }

    /// <summary>Stage after the transition.</summary>
    public byte ToStateId { get; set; }

    /// <summary>Identity of the actor who triggered the transition.</summary>
    public string ChangedBy { get; set; } = default!;

    /// <summary>Transition timestamp (UTC).</summary>
    public DateTime ChangedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Optional free-text reason.</summary>
    public string? Reason { get; set; }

    /// <summary>Navigation to the owning case.</summary>
    public Case Case { get; set; } = default!;
}