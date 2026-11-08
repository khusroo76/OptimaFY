namespace Optify.Shared.States;

/// <summary>
/// In-memory lookup of stages and legal stage-to-stage transitions.
/// Loaded once at application startup via <c>CatalogLoader</c> and registered
/// as a singleton. Never mutated at runtime.
/// </summary>
public sealed class StageCatalog
{
    private readonly Dictionary<byte, StageDefinition> _stages;
    private readonly HashSet<(byte From, byte To)> _transitions;

    /// <summary>
    /// Creates a catalog from pre-loaded stage definitions and transitions.
    /// </summary>
    /// <param name="stages">All active stage definitions.</param>
    /// <param name="transitions">Allowed <c>(from, to)</c> stage id pairs.</param>
    /// <exception cref="ArgumentException">Thrown if duplicate stage ids are supplied.</exception>
    public StageCatalog(
        IEnumerable<StageDefinition> stages,
        IEnumerable<(byte From, byte To)> transitions)
    {
        _stages = stages.ToDictionary(s => s.StageId);
        _transitions = transitions.ToHashSet();
    }

    /// <summary>
    /// Returns the stage definition for the given id.
    /// </summary>
    /// <param name="id">Stage id.</param>
    /// <returns>The matching <see cref="StageDefinition"/>.</returns>
    /// <exception cref="KeyNotFoundException">If the id is unknown.</exception>
    public StageDefinition Get(byte id) =>
        _stages.TryGetValue(id, out var s)
            ? s
            : throw new KeyNotFoundException($"Stage {id} not found");

    /// <summary>
    /// Determines whether a stage transition is permitted.
    /// </summary>
    /// <param name="from">Current stage id.</param>
    /// <param name="to">Proposed next stage id.</param>
    /// <returns><c>true</c> if the transition is legal; otherwise <c>false</c>.</returns>
    public bool CanTransition(byte from, byte to) => _transitions.Contains((from, to));

    /// <summary>
    /// Returns every stage reachable from <paramref name="from"/> in one step.
    /// Useful for building UI action lists without hard-coding transitions.
    /// </summary>
    /// <param name="from">Current stage id.</param>
    /// <returns>Read-only collection of allowed next stages.</returns>
    public IReadOnlyCollection<StageDefinition> AllowedNext(byte from) =>
        _transitions
            .Where(t => t.From == from)
            .Select(t => _stages[t.To])
            .ToList();
}