using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>
/// The eight counters the IMS client screen shows (roadmap item 18). Each one is defined by what it counts:
/// <list type="bullet">
///   <item><c>Forms</c> - the checks the client has adopted (its active <see cref="ClientCheckDefinition"/> rows);</item>
///   <item><c>Applications</c> / <c>ApplicationsInProgress</c> - CaseEngine's count of the client's cases and of the in-flight ones;</item>
///   <item><c>BusinessPartners</c> - the corporates bound to the client;</item>
///   <item><c>ClientUsers</c> - the portal users (PRO rows) of those business partners: the only client-side users the solution has;</item>
///   <item><c>ReferenceCodes</c> - the client's live (not revoked) reference codes;</item>
///   <item><c>Feedback</c> - the feedback rows the partner portal collected for the client;</item>
///   <item><c>LastReferenceCodeUsedAt</c> - the most recent redemption of any of the client's codes.</item>
/// </list>
/// </summary>
public sealed record ClientCountersResponse(
    int Forms,
    int Applications,
    int ApplicationsInProgress,
    int BusinessPartners,
    int ClientUsers,
    int ReferenceCodes,
    int Feedback,
    DateTimeOffset? LastReferenceCodeUsedAt);

public sealed class ClientCounters
{
    private readonly OptimumCoreDbContext _db;
    private readonly IInFlightCaseGateway _cases;
    private readonly ILogger<ClientCounters> _logger;

    public ClientCounters(
        OptimumCoreDbContext db,
        IInFlightCaseGateway cases,
        ILogger<ClientCounters> logger)
    {
        _db = db;
        _cases = cases;
        _logger = logger;
    }

    public async Task<Result<ClientCountersResponse>> GetAsync(
        Guid clientId,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return Result<ClientCountersResponse>.Fail(ErrorCodes.ClientNotFound,
                $"Client {clientId} does not exist.");
        }

        var forms = await _db.ClientCheckDefinitions.AsNoTracking()
            .CountAsync(row => row.ClientId == clientId && row.Status == ConfigurationStatus.Active, cancellationToken);

        var corporateIds = await _db.Corporates.AsNoTracking()
            .Where(corporate => corporate.ClientId == clientId)
            .Select(corporate => corporate.Id)
            .ToArrayAsync(cancellationToken);

        var clientUsers = corporateIds.Length == 0
            ? 0
            : await _db.Pros.AsNoTracking()
                .CountAsync(pro => pro.CorporateId != null && corporateIds.Contains(pro.CorporateId.Value), cancellationToken);

        var codes = await _db.ClientReferenceCodes.AsNoTracking()
            .Where(row => row.ClientId == clientId)
            .Select(row => new { row.IsActive, row.LastUsedAt })
            .ToArrayAsync(cancellationToken);

        var feedback = await _db.ClientFeedback.AsNoTracking()
            .CountAsync(row => row.ClientId == clientId, cancellationToken);

        DateTimeOffset? lastUsedAt = null;

        foreach (var code in codes)
        {
            if (code.LastUsedAt is { } used && (lastUsedAt is null || used > lastUsedAt.Value))
            {
                lastUsedAt = used;
            }
        }

        var (applications, inProgress) = await CaseCountsAsync(client.ClientCode, cancellationToken);

        return Result<ClientCountersResponse>.Ok(new ClientCountersResponse(
            forms,
            applications,
            inProgress,
            corporateIds.Length,
            clientUsers,
            codes.Count(row => row.IsActive),
            feedback,
            lastUsedAt));
    }

    /// <summary>
    /// CaseEngine answers the two case counters; an unreachable engine answers zero, the same fail-soft the
    /// corporate list's application count takes, so the rest of the counters stay readable.
    /// </summary>
    private async Task<(int Total, int InFlight)> CaseCountsAsync(
        string clientCode,
        CancellationToken cancellationToken)
    {
        var counts = await _cases.CountAsync(clientCode, cancellationToken);

        if (counts.IsSuccess)
        {
            return (counts.Value.Total, counts.Value.InFlight);
        }

        _logger.LogWarning(
            "Client counters read 0 applications for {ClientCode}: {Reason}", clientCode, counts.Error?.Message);

        return (0, 0);
    }
}
