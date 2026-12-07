using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>
/// "Can this client receive a case?" - one rule, used by the client list, the configuration read and the
/// internal surface CaseEngine calls before it starts a case. A client is ready when it is active, it has
/// adopted a workflow and it has adopted at least one check: a case with no checks has nothing to run and
/// a case with no workflow has no route through the desk.
/// </summary>
public static class ClientReadiness
{
    public const string Inactive = "client-inactive";
    public const string Caseflow = "caseflow";
    public const string Checks = "checks";

    public static string[] Missing(
        Client client,
        ClientCaseflow? caseflow,
        IReadOnlyCollection<ClientCheckDefinition> checks)
    {
        var missing = new List<string>(3);

        if (!client.IsActive)
        {
            missing.Add(Inactive);
        }

        if (caseflow is null)
        {
            missing.Add(Caseflow);
        }

        if (checks.Count == 0)
        {
            missing.Add(Checks);
        }

        return missing.ToArray();
    }
}
