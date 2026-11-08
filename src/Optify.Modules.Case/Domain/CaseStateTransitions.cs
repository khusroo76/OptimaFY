namespace Optify.Modules.Case.Domain;

/// <summary>
/// Lookup entity for allowed stage transitions. Mapped to
/// table <c>CaseStateTransitions</c>.
/// </summary>
public class CaseStateTransitions
{
    /// <summary>Source stage id.</summary>
    public byte FromStateId { get; set; }

    /// <summary>Destination stage id.</summary>
    public byte ToStateId { get; set; }
}