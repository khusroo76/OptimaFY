namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// The five levels the hierarchy is fixed to. Names describe the PSV reading of the BRD; only the
/// depth is contractual, so a deployment may rename levels without a schema change.
/// </summary>
public enum OrgUnitLevel
{
    Organization = 1,
    Region = 2,
    Department = 3,
    Section = 4,
    Team = 5,
}

/// <summary>
/// A node of the organisation hierarchy: exactly five levels, one root, materialised path.
/// The invariants are numbered in <c>docs/wiki/13-OptimumCore.md</c> and enforced by
/// <c>OrgUnitService</c>; this type rejects the ones that must never be representable at all.
/// </summary>
public sealed class OrgUnit
{
    public const int MaxDepth = (int)OrgUnitLevel.Team;

    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>Immutable business key; part of <see cref="Path"/>, so it can never change.</summary>
    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public OrgUnitLevel Level { get; private set; }

    public Guid? ParentId { get; private set; }

    /// <summary>Materialised path of codes, root included, trailing slash: <c>/HQ/RYD/VAL/</c>.</summary>
    public string Path { get; private set; } = string.Empty;

    public bool IsActive { get; private set; } = true;

    public Guid? LeaderAgentId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? DeactivatedAt { get; private set; }

    public bool IsRoot => Level == OrgUnitLevel.Organization;

    /// <summary>True when this unit is <paramref name="candidate"/> or sits above it.</summary>
    public bool Contains(OrgUnit candidate) =>
        candidate.Path.StartsWith(Path, StringComparison.Ordinal);

    public static OrgUnit CreateRoot(string code, string name, DateTimeOffset now) => new()
    {
        Code = NormaliseCode(code),
        Name = RequireName(name),
        Level = OrgUnitLevel.Organization,
        ParentId = null,
        Path = $"/{NormaliseCode(code)}/",
        IsActive = true,
        CreatedAt = now,
    };

    /// <summary>H1/H3/H4: the level is the parent's plus one, and level five has no children.</summary>
    public static OrgUnit CreateChild(string code, string name, OrgUnit parent, DateTimeOffset now)
    {
        if (parent.Level >= OrgUnitLevel.Team)
        {
            throw new InvalidOperationException(
                $"'{parent.Code}' is level {(int)parent.Level}; the hierarchy is {MaxDepth} levels deep.");
        }

        var normalised = NormaliseCode(code);

        return new OrgUnit
        {
            Code = normalised,
            Name = RequireName(name),
            Level = parent.Level + 1,
            ParentId = parent.Id,
            Path = $"{parent.Path}{normalised}/",
            IsActive = true,
            CreatedAt = now,
        };
    }

    public void Rename(string name) => Name = RequireName(name);

    /// <summary>H11: the caller has already proved the agent is an active member of this unit.</summary>
    public void SetLeader(Guid? leaderAgentId) => LeaderAgentId = leaderAgentId;

    public void Deactivate(DateTimeOffset now)
    {
        IsActive = false;
        DeactivatedAt = now;
    }

    public void Activate()
    {
        IsActive = true;
        DeactivatedAt = null;
    }

    /// <summary>H4/H7: re-parenting keeps the level, so only a same-level parent is accepted.</summary>
    public void AttachTo(OrgUnit parent)
    {
        if (parent.Level + 1 != Level)
        {
            throw new InvalidOperationException(
                $"'{Code}' is level {(int)Level}; it can only hang from a level {(int)Level - 1} unit.");
        }

        ParentId = parent.Id;
        Path = $"{parent.Path}{Code}/";
    }

    /// <summary>H8: a descendant follows its ancestor by swapping the old path prefix.</summary>
    internal void Rebase(string oldPrefix, string newPrefix)
    {
        if (!Path.StartsWith(oldPrefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"'{Code}' does not live under '{oldPrefix}'.");
        }

        Path = string.Concat(newPrefix, Path.AsSpan(oldPrefix.Length));
    }

    internal static string NormaliseCode(string code) =>
        (code ?? string.Empty).Trim().ToUpperInvariant();

    private static string RequireName(string name)
    {
        var trimmed = (name ?? string.Empty).Trim();

        return trimmed.Length == 0
            ? throw new ArgumentException("An organisation unit needs a name.", nameof(name))
            : trimmed;
    }
}
