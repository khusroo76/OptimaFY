namespace Optify.Shared.States;

/// <summary>
/// In-memory lookup of check statuses. Each status belongs to exactly one
/// stage; <see cref="Validate"/> enforces that invariant at write time.
/// </summary>
public sealed class StatusCatalog
{
    private readonly Dictionary<short, StatusDefinition> _statuses;

    /// <summary>
    /// Creates a catalog from pre-loaded status definitions.
    /// </summary>
    /// <param name="statuses">All active status definitions.</param>
    public StatusCatalog(IEnumerable<StatusDefinition> statuses)
        => _statuses = statuses.ToDictionary(s => s.StatusId);

    /// <summary>
    /// Returns the status definition for the given id.
    /// </summary>
    /// <param name="id">Status id.</param>
    /// <returns>The matching <see cref="StatusDefinition"/>.</returns>
    /// <exception cref="KeyNotFoundException">If the id is unknown.</exception>
    public StatusDefinition Get(short id) =>
        _statuses.TryGetValue(id, out var s)
            ? s
            : throw new KeyNotFoundException($"Status {id} not found");

    /// <summary>
    /// Validates that the given status belongs to the given stage.
    /// </summary>
    /// <param name="stageId">Proposed stage id.</param>
    /// <param name="statusId">Proposed status id.</param>
    /// <exception cref="InvalidOperationException">
    /// Thrown if the status is not scoped to the stage.
    /// </exception>
    public void Validate(byte stageId, short statusId)
    {
        var s = Get(statusId);
        if (s.StageId != stageId)
            throw new InvalidOperationException(
                $"Status {statusId} ({s.StatusCode}) does not belong to stage {stageId}");
    }
}