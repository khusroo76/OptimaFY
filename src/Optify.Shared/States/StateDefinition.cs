namespace Optify.Shared.States;

public sealed class StateDefinition
{
    public byte StateId { get; init; }
    public string StateCode { get; init; } = default!;
    public string DisplayNameEn { get; init; } = default!;
    public string DisplayNameAr { get; init; } = default!;
    public bool IsTerminal { get; init; }
    public short DisplayOrder { get; init; }
    public StateLevel Level { get; init; }
}