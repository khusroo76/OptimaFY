using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application;

public sealed record AuditEntryResponse(
    Guid Id,
    DateTimeOffset OccurredAt,
    Guid ActorId,
    string ActorName,
    string Action,
    string EntityType,
    Guid? EntityId,
    string Summary)
{
    public static AuditEntryResponse From(UserAuditEntry entry) => new(
        entry.Id, entry.OccurredAt, entry.ActorId, entry.ActorName,
        entry.Action, entry.EntityType, entry.EntityId, entry.Summary);
}

/// <summary>
/// Append-only audit trail for privileged changes (BRD §17). Entries are added to the same
/// <see cref="OptimumCoreDbContext"/> as the change itself, so an audit row can never commit
/// without the change it describes.
/// </summary>
public sealed class UserAuditLog
{
    private readonly OptimumCoreDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly ISystemClock _clock;

    public UserAuditLog(OptimumCoreDbContext db, ICurrentUser currentUser, ISystemClock clock)
    {
        _db = db;
        _currentUser = currentUser;
        _clock = clock;
    }

    public void Record(string action, string entityType, Guid? entityId, string summary) =>
        _db.AuditEntries.Add(UserAuditEntry.Record(
            _clock.UtcNow,
            _currentUser.SubjectId,
            _currentUser.SubjectName,
            action,
            entityType,
            entityId,
            summary));

    /// <summary>
    /// An entry for a principal that is not the caller: a sign-in attempt, a logout or a password change
    /// has an actor but no bearer token yet, so <see cref="ICurrentUser"/> cannot name it.
    /// </summary>
    public void RecordFor(
        Guid actorId,
        string actorName,
        string action,
        string entityType,
        Guid? entityId,
        string summary) =>
        _db.AuditEntries.Add(UserAuditEntry.Record(
            _clock.UtcNow, actorId, actorName, action, entityType, entityId, summary));

    public async Task<PagedResponse<AuditEntryResponse>> ListAsync(
        string? entityType,
        Guid? entityId,
        string? action,
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        var query = _db.AuditEntries.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(entityType))
        {
            query = query.Where(entry => entry.EntityType == entityType);
        }

        if (entityId is not null)
        {
            query = query.Where(entry => entry.EntityId == entityId);
        }

        if (!string.IsNullOrWhiteSpace(action))
        {
            query = query.Where(entry => entry.Action == action);
        }

        var window = await query
            .OrderByDescending(entry => entry.OccurredAt)
            .ToPagedResponseAsync(page, cancellationToken);

        return new PagedResponse<AuditEntryResponse>(
            window.Items.Select(AuditEntryResponse.From).ToArray(), window.Page, window.PageSize, window.TotalCount);
    }
}
