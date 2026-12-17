using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>The workflow binding as the UI needs it: what runs, and whether a newer source exists.</summary>
public sealed record CaseflowSummary(
    string DefinitionId,
    int Version,
    string Description,
    DateTimeOffset EffectiveFrom,
    bool UpdateAvailable);

/// <summary>One row of the client list. Everything the dashboard renders is derived here.</summary>
public sealed record ClientResponse(
    Guid Id,
    string ClientCode,
    string ClientNameEn,
    string? ClientNameAr,
    string ClientAddressEn,
    string? ClientAddressAr,
    Guid? KamAgentId,
    string? KamName,
    string Status,
    int CheckCount,
    CaseflowSummary? Caseflow,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt,
    DateTimeOffset? DeactivatedAt,
    bool Ready = false,
    IReadOnlyList<string>? Missing = null,
    string? CountryCode = null,
    string? CountrySnapshotJson = null,
    string PaymentType = Domain.PaymentTypes.B2B,
    bool EnableBusinessPartners = false,
    bool AutoApproveBusinessPartners = false,
    string? AliasName = null,
    string? UrlName = null,
    string? ServiceProvider = null,
    string? ServiceType = null,
    string? PaymentGateway = null,
    string? SmsGateway = null,
    string? AuthenticationMethod = null,
    bool EnableReferenceBasedRegistration = false,
    bool EnableFeedback = false,
    string? DescriptionEn = null,
    string? DescriptionAr = null,
    string? BaseUrl = null,
    string? HomePageUrl = null,
    string? SupportUrl = null,
    string? AboutUsUrl = null,
    string? PrivacyPolicyUrl = null,
    string? TermsOfUseUrl = null,
    string? PricingUrl = null,
    string? YouTubeUrl = null);

/// <summary>
/// Filters and sort for <c>GET /api/v1/core/clients</c> and its CSV export (roadmap item 18). Every member is
/// optional; <c>Sort</c> is one of <c>clientCode</c> (the default), <c>clientName</c>, <c>createdAt</c>,
/// <c>updatedAt</c>, <c>serviceProvider</c> or <c>paymentGateway</c>, and <c>Direction</c> is <c>asc</c> (the
/// default) or <c>desc</c>.
/// </summary>
public sealed record ClientQuery(
    string? Search = null,
    Guid? KamAgentId = null,
    string? Status = null,
    string? ServiceProvider = null,
    string? ServiceType = null,
    string? PaymentGateway = null,
    string? SmsGateway = null,
    string? AuthenticationMethod = null,
    bool? EnableBusinessPartners = null,
    bool? AutoApproveBusinessPartners = null,
    bool? EnableReferenceBasedRegistration = null,
    bool? EnableFeedback = null,
    string? Sort = null,
    string? Direction = null);

/// <summary>
/// The read model for the client master. The KAM lookup lives here too because it is the same
/// question from the other side: "which clients does this account manager own?" - which is exactly
/// what CaseEngine needs to scope a KAM's case list.
/// </summary>
public sealed class ClientDirectory
{
    private readonly OptimumCoreDbContext _db;

    public ClientDirectory(OptimumCoreDbContext db) => _db = db;

    public async Task<PagedResponse<ClientResponse>> ListAsync(
        ClientQuery query,
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        var window = await Ordered(Filtered(_db.Clients.AsNoTracking(), query), query)
            .ToPagedResponseAsync(page, cancellationToken);

        return new PagedResponse<ClientResponse>(
            await ProjectAsync(window.Items, cancellationToken),
            window.Page,
            window.PageSize,
            window.TotalCount);
    }

    /// <summary>
    /// Every client the filters match, in the list's order, for the CSV export: the same filter and sort rules
    /// as <see cref="ListAsync"/> without paging.
    /// </summary>
    public async Task<ClientResponse[]> ExportAsync(
        ClientQuery query,
        CancellationToken cancellationToken = default)
    {
        var clients = await Ordered(Filtered(_db.Clients.AsNoTracking(), query), query)
            .ToArrayAsync(cancellationToken);

        return await ProjectAsync(clients, cancellationToken);
    }

    private static IQueryable<Client> Filtered(IQueryable<Client> clients, ClientQuery query)
    {
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            var folded = Client.Normalize(term);

            clients = clients.Where(client =>
                client.ClientCodeNormalized.Contains(folded)
                || client.ClientNameEn.Contains(term)
                || (client.ClientNameAr != null && client.ClientNameAr.Contains(term)));
        }

        if (query.KamAgentId is { } kamAgentId)
        {
            clients = clients.Where(client => client.KamAgentId == kamAgentId);
        }

        if (!string.IsNullOrWhiteSpace(query.Status)
            && Enum.TryParse<ClientStatus>(query.Status, ignoreCase: true, out var status))
        {
            clients = clients.Where(client => client.Status == status);
        }

        // The five service-configuration fields of the item-18 list filter, folded so the match is
        // case-insensitive on every provider, as SQL Server's collation makes it.
        if (Fold(query.ServiceProvider) is { } serviceProvider)
        {
            clients = clients.Where(client =>
                client.ServiceProvider != null && client.ServiceProvider.ToUpper() == serviceProvider);
        }

        if (Fold(query.ServiceType) is { } serviceType)
        {
            clients = clients.Where(client =>
                client.ServiceType != null && client.ServiceType.ToUpper() == serviceType);
        }

        if (Fold(query.PaymentGateway) is { } paymentGateway)
        {
            clients = clients.Where(client =>
                client.PaymentGateway != null && client.PaymentGateway.ToUpper() == paymentGateway);
        }

        if (Fold(query.SmsGateway) is { } smsGateway)
        {
            clients = clients.Where(client =>
                client.SmsGateway != null && client.SmsGateway.ToUpper() == smsGateway);
        }

        if (Fold(query.AuthenticationMethod) is { } authenticationMethod)
        {
            clients = clients.Where(client =>
                client.AuthenticationMethod != null && client.AuthenticationMethod.ToUpper() == authenticationMethod);
        }

        if (query.EnableBusinessPartners is { } enableBusinessPartners)
        {
            clients = clients.Where(client => client.EnableBusinessPartners == enableBusinessPartners);
        }

        if (query.AutoApproveBusinessPartners is { } autoApproveBusinessPartners)
        {
            clients = clients.Where(client => client.AutoApproveBusinessPartners == autoApproveBusinessPartners);
        }

        if (query.EnableReferenceBasedRegistration is { } enableReferenceBasedRegistration)
        {
            clients = clients.Where(client =>
                client.EnableReferenceBasedRegistration == enableReferenceBasedRegistration);
        }

        if (query.EnableFeedback is { } enableFeedback)
        {
            clients = clients.Where(client => client.EnableFeedback == enableFeedback);
        }

        return clients;
    }

    /// <summary>
    /// The list's ordering. An unknown sort key falls back to the client code rather than refusing the
    /// request, and every ordering ends on the client code so the paging is stable.
    /// </summary>
    private static IQueryable<Client> Ordered(IQueryable<Client> clients, ClientQuery query)
    {
        var descending = string.Equals(query.Direction?.Trim(), "desc", StringComparison.OrdinalIgnoreCase);

        IOrderedQueryable<Client> ordered = (query.Sort?.Trim().ToLowerInvariant()) switch
        {
            "clientname" => Order(clients, client => client.ClientNameEn, descending),
            "createdat" => Order(clients, client => client.CreatedAt, descending),
            "updatedat" => Order(clients, client => client.UpdatedAt, descending),
            "serviceprovider" => Order(clients, client => client.ServiceProvider, descending),
            "paymentgateway" => Order(clients, client => client.PaymentGateway, descending),
            _ => Order(clients, client => client.ClientCode, descending),
        };

        return ordered.ThenBy(client => client.ClientCode);
    }

    private static IOrderedQueryable<Client> Order<TKey>(
        IQueryable<Client> clients,
        System.Linq.Expressions.Expression<Func<Client, TKey>> selector,
        bool descending) =>
        descending ? clients.OrderByDescending(selector) : clients.OrderBy(selector);

    private static string? Fold(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToUpperInvariant();

    public async Task<Result<ClientResponse>> GetAsync(Guid clientId, CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return NotFound(clientId);
        }

        var rows = await ProjectAsync([client], cancellationToken);

        return Result<ClientResponse>.Ok(rows[0]);
    }

    /// <summary>
    /// Resolves a client code to a client. Codes are matched on the folded column, so <c>acme</c> and
    /// <c>ACME</c> are the same client on both SQL Server and the InMemory provider.
    /// </summary>
    public async Task<Client?> FindByCodeAsync(string code, CancellationToken cancellationToken = default)
    {
        var folded = Client.Normalize(code);

        return await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(client => client.ClientCodeNormalized == folded, cancellationToken);
    }

    /// <summary>
    /// The codes of the clients a key account manager owns. This is the scoping answer CaseEngine
    /// consumes: an empty array means "see nothing", never "see everything".
    /// </summary>
    public async Task<string[]> ClientCodesForKamAsync(
        Guid kamAgentId,
        CancellationToken cancellationToken = default)
    {
        return await _db.Clients.AsNoTracking()
            .Where(client => client.KamAgentId == kamAgentId && client.Status == ClientStatus.Active)
            .OrderBy(client => client.ClientCode)
            .Select(client => client.ClientCode)
            .ToArrayAsync(cancellationToken);
    }

    internal static Result<ClientResponse> NotFound(Guid clientId) =>
        Result<ClientResponse>.Fail(ErrorCodes.ClientNotFound, $"Client {clientId} does not exist.");

    internal async Task<ClientResponse[]> ProjectAsync(
        IReadOnlyList<Client> clients,
        CancellationToken cancellationToken)
    {
        if (clients.Count == 0)
        {
            return [];
        }

        var clientIds = clients.Select(client => client.Id).ToArray();
        var kamIds = clients.Where(client => client.KamAgentId is not null)
            .Select(client => client.KamAgentId!.Value).Distinct().ToArray();

        var kamNames = kamIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await _db.Agents.AsNoTracking()
                .Where(agent => kamIds.Contains(agent.Id))
                .ToDictionaryAsync(agent => agent.Id, agent => agent.FullName, cancellationToken);

        var caseflows = await _db.ClientCaseflows.AsNoTracking()
            .Where(row => clientIds.Contains(row.ClientId) && row.Status == ConfigurationStatus.Active)
            .ToDictionaryAsync(row => row.ClientId, row => row, cancellationToken);

        var checkCounts = await _db.ClientCheckDefinitions.AsNoTracking()
            .Where(row => clientIds.Contains(row.ClientId) && row.Status == ConfigurationStatus.Active)
            .GroupBy(row => row.ClientId)
            .Select(group => new { ClientId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.ClientId, row => row.Count, cancellationToken);

        var sourceVersions = await CurrentSourceVersionsAsync(caseflows.Values, cancellationToken);

        return clients.Select(client =>
        {
            var kamName = client.KamAgentId is { } id ? kamNames.GetValueOrDefault(id) : null;
            var checkCount = checkCounts.GetValueOrDefault(client.Id);

            CaseflowSummary? caseflow = null;

            if (caseflows.TryGetValue(client.Id, out var row))
            {
                var current = sourceVersions.GetValueOrDefault(row.SourceDefinitionId);

                caseflow = new CaseflowSummary(
                    row.SourceDefinitionId,
                    row.SourceVersion,
                    row.Description,
                    row.EffectiveFrom,
                    UpdateAvailable: current > row.SourceVersion);
            }

            // Same rule ClientConfigurationReader serves CaseEngine, so a client the list calls "ready" is
            // exactly one the case engine will accept a case for.
            var missing = new List<string>(3);

            if (!client.IsActive)
            {
                missing.Add(ClientReadiness.Inactive);
            }

            if (caseflow is null)
            {
                missing.Add(ClientReadiness.Caseflow);
            }

            if (checkCount == 0)
            {
                missing.Add(ClientReadiness.Checks);
            }

            return new ClientResponse(
                client.Id,
                client.ClientCode,
                client.ClientNameEn,
                client.ClientNameAr,
                client.ClientAddressEn,
                client.ClientAddressAr,
                client.KamAgentId,
                kamName,
                client.Status.ToString(),
                checkCount,
                caseflow,
                client.CreatedAt,
                client.UpdatedAt,
                client.DeactivatedAt,
                Ready: missing.Count == 0,
                Missing: missing,
                CountryCode: client.CountryCode,
                CountrySnapshotJson: client.CountrySnapshotJson,
                PaymentType: client.PaymentType,
                EnableBusinessPartners: client.EnableBusinessPartners,
                AutoApproveBusinessPartners: client.AutoApproveBusinessPartners,
                AliasName: client.AliasName,
                UrlName: client.UrlName,
                ServiceProvider: client.ServiceProvider,
                ServiceType: client.ServiceType,
                PaymentGateway: client.PaymentGateway,
                SmsGateway: client.SmsGateway,
                AuthenticationMethod: client.AuthenticationMethod,
                EnableReferenceBasedRegistration: client.EnableReferenceBasedRegistration,
                EnableFeedback: client.EnableFeedback,
                DescriptionEn: client.DescriptionEn,
                DescriptionAr: client.DescriptionAr,
                BaseUrl: client.BaseUrl,
                HomePageUrl: client.HomePageUrl,
                SupportUrl: client.SupportUrl,
                AboutUsUrl: client.AboutUsUrl,
                PrivacyPolicyUrl: client.PrivacyPolicyUrl,
                TermsOfUseUrl: client.TermsOfUseUrl,
                PricingUrl: client.PricingUrl,
                YouTubeUrl: client.YouTubeUrl);
        }).ToArray();
    }

    /// <summary>
    /// The newest published version of each source definition, in one query. <c>updateAvailable</c> is
    /// derived from this rather than stored, so it can never go stale.
    /// </summary>
    private async Task<Dictionary<string, int>> CurrentSourceVersionsAsync(
        IEnumerable<ClientCaseflow> caseflows,
        CancellationToken cancellationToken)
    {
        var definitionIds = caseflows.Select(row => row.SourceDefinitionId)
            .Distinct(StringComparer.Ordinal).ToArray();

        if (definitionIds.Length == 0)
        {
            return [];
        }

        return await _db.WorkflowDefinitions.AsNoTracking()
            .Where(definition => definitionIds.Contains(definition.DefinitionId))
            .ToDictionaryAsync(
                definition => definition.DefinitionId,
                definition => definition.CurrentVersion,
                cancellationToken);
    }
}
