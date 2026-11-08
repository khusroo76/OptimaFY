namespace Optify.Shared.States;

public sealed class StateCatalog
{
    private readonly Dictionary<byte, StateDefinition> _states;
    private readonly HashSet<(byte From, byte To)> _transitions;

    public StateCatalog(IEnumerable<StateDefinition> states,
                        IEnumerable<(byte From, byte To)> transitions)
    {
        _states = states.ToDictionary(s => s.StateId);
        _transitions = transitions.ToHashSet();
    }
 //
    public StateDefinition Get(byte id) =>
        _states.TryGetValue(id, out var s) ? s : throw new KeyNotFoundException($"State {id} not found");

    public bool CanTransition(byte from, byte to) => _transitions.Contains((from, to));

    public IReadOnlyCollection<StateDefinition> AllowedNext(byte from) =>
        _transitions.Where(t => t.From == from).Select(t => _states[t.To]).ToList();
}