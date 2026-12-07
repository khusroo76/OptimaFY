using OptimaFY.Core.Security;

namespace OptimaFY.CaseEngine.Clients;

/// <summary>
/// How much of the case set a caller may see. <see cref="IsRestricted"/> false means "the desk", which
/// keeps today's behaviour byte for byte; true means "only these client codes".
/// </summary>
public sealed record CaseScope(bool IsRestricted, IReadOnlyCollection<string> ClientCodes)
{
    public static readonly CaseScope Unrestricted = new(false, []);

    /// <summary>Restricted to nothing: what a KAM gets when the directory cannot be reached.</summary>
    public static readonly CaseScope None = new(true, []);

    public bool Allows(string? customerId) =>
        !IsRestricted
        || (customerId is not null
            && ClientCodes.Contains(customerId, StringComparer.OrdinalIgnoreCase));
}

/// <summary>
/// Decides, per request, whether the caller sees every case or only the clients it owns.
/// <para>
/// It is not an authorization policy because the answer is data, not a token claim: the mapping lives
/// in OptimumCore's client master. The policy on the route only proves the caller is allowed to ask.
/// </para>
/// <para>
/// Highest privilege wins: a user who is both a desk agent and an account manager is treated as a desk
/// agent, which mirrors <c>CaseActorRoles.ToActor</c>.
/// </para>
/// </summary>
public sealed class CaseAccessScope
{
    private static readonly string[] DeskRoles =
    [
        Roles.Admin, Roles.ValidationAgent, Roles.ImtAgent, Roles.TeamLeader, Roles.Integration,
    ];

    private readonly ICurrentUser _currentUser;
    private readonly IKamClientDirectory _directory;

    public CaseAccessScope(ICurrentUser currentUser, IKamClientDirectory directory)
    {
        _currentUser = currentUser;
        _directory = directory;
    }

    public async Task<CaseScope> ResolveAsync(CancellationToken cancellationToken)
    {
        if (!_currentUser.IsInRole(Roles.KeyAccountManager))
        {
            return CaseScope.Unrestricted;
        }

        if (DeskRoles.Any(_currentUser.IsInRole))
        {
            return CaseScope.Unrestricted;
        }

        var codes = await _directory.GetClientCodesAsync(_currentUser.SubjectId, cancellationToken);

        return codes is null
            ? CaseScope.None
            : new CaseScope(true, codes);
    }
}
