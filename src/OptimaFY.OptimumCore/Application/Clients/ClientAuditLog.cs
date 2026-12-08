using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>One line of a client's onboarding log, as the client's own history screen reads it.</summary>
public sealed record ClientAuditResponse(
    Guid Id,
    string Action,
    string EntityType,
    string? EntityId,
    string? EntityLabel,
    int ConfigurationVersion,
    string Summary,
    string? DetailJson,
    string ActorName,
    DateTimeOffset OccurredAt);

/// <summary>Filters for <c>GET /api/v1/core/clients/{id}/audit</c>. Every member is optional.</summary>
public sealed record ClientAuditQuery(string? Action = null, string? EntityType = null);

/// <summary>
/// The client onboarding log (decision 7). It is deliberately separate from <see cref="UserAuditLog"/>:
/// that one answers "what did this member of staff do?" and is filtered by actor; this one answers "what
/// happened to this client?" and is filtered by client, survives the actor leaving, and is the history a
/// key account manager is allowed to read.
/// <para>
/// Writes are fire-and-forget against the current unit of work: the caller records the line and saves once,
/// so a configuration change and the line that explains it are committed together or not at all.
/// </para>
/// </summary>
public sealed class ClientAuditLog
{
    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;
    private readonly ICurrentUser _currentUser;

    public ClientAuditLog(OptimumCoreDbContext db, ISystemClock clock, ICurrentUser currentUser)
    {
        _db = db;
        _clock = clock;
        _currentUser = currentUser;
    }

    /// <summary>Stages a line; the caller's next <c>SaveChangesAsync</c> commits it.</summary>
    public ClientAuditEntry Record(
        Guid clientId,
        string action,
        string entityType,
        string summary,
        int configurationVersion = 0,
        string? entityId = null,
        string? entityLabel = null,
        string? detailJson = null)
    {
        var entry = ClientAuditEntry.Record(
            clientId,
            action,
            entityType,
            summary,
            _currentUser.SubjectName,
            _clock.UtcNow,
            configurationVersion,
            entityId,
            entityLabel,
            detailJson);

        _db.ClientAudit.Add(entry);

        return entry;
    }

    public async Task<PagedResponse<ClientAuditResponse>> ListAsync(
        Guid clientId,
        ClientAuditQuery query,
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        var entries = _db.ClientAudit.AsNoTracking().Where(entry => entry.ClientId == clientId);

        if (!string.IsNullOrWhiteSpace(query.Action))
        {
            var action = query.Action.Trim();
            entries = entries.Where(entry => entry.Action == action);
        }

        if (!string.IsNullOrWhiteSpace(query.EntityType))
        {
            var entityType = query.EntityType.Trim();
            entries = entries.Where(entry => entry.EntityType == entityType);
        }

        var window = await entries
            .OrderByDescending(entry => entry.OccurredAt)
            .ThenBy(entry => entry.Action)
            .ToPagedResponseAsync(page, cancellationToken);

        return new PagedResponse<ClientAuditResponse>(
            window.Items.Select(entry => new ClientAuditResponse(
                entry.Id,
                entry.Action,
                entry.EntityType,
                entry.EntityId,
                entry.EntityLabel,
                entry.ConfigurationVersion,
                entry.Summary,
                entry.DetailJson,
                entry.ActorName,
                entry.OccurredAt)).ToArray(),
            window.Page,
            window.PageSize,
            window.TotalCount);
    }
}
