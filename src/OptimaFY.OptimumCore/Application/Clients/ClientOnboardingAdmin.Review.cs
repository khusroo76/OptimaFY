using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Application.Definitions;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>
/// The release half of the onboarding service: validation, the review screen and the publication snapshot.
/// </summary>
public sealed partial class ClientOnboardingAdmin
{
    private static readonly JsonSerializerOptions SnapshotOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
    };

    /// <summary>
    /// Releases an approved configuration. Publication is the only step that makes a client eligible for
    /// cases, and it is refused - with the blockers named - when the record is not actually runnable.
    /// </summary>
    public async Task<Result<ClientPublicationResponse>> PublishAsync(
        Guid clientId,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return Result<ClientPublicationResponse>.Fail(ErrorCodes.ClientNotFound,
                $"Client {clientId} does not exist.");
        }

        if (client.OnboardingStatus != ClientOnboardingStatus.Approved)
        {
            return Result<ClientPublicationResponse>.Fail(ErrorCodes.ClientOnboardingStateInvalid,
                $"Client '{client.ClientCode}' is '{client.OnboardingStatus}'; only an approved record can " +
                "be published.");
        }

        var blockers = await BlockersAsync(client, cancellationToken);

        if (blockers.Count > 0)
        {
            return Result<ClientPublicationResponse>.Fail(ErrorCodes.ClientPublishBlocked,
                $"Client '{client.ClientCode}' cannot be published: {string.Join(", ", blockers)}.");
        }

        var (snapshotJson, fingerprint) = await BuildSnapshotAsync(client, cancellationToken);

        var now = _clock.UtcNow;
        var publicationNumber = (await _db.ClientPublications
            .Where(publication => publication.ClientId == clientId)
            .Select(publication => (int?)publication.PublicationNumber)
            .MaxAsync(cancellationToken) ?? 0) + 1;

        var publication = ClientPublication.Capture(
            clientId,
            publicationNumber,
            client.ConfigurationVersion,
            snapshotJson,
            fingerprint,
            _currentUser.SubjectName,
            now);

        _db.ClientPublications.Add(publication);

        client.Publish(now);

        _db.ClientApprovals.Add(ClientApproval.Record(
            clientId,
            ClientApprovalAction.Published,
            client.ConfigurationVersion,
            _currentUser.SubjectName,
            now));

        _audit.Record(clientId, ClientAuditActions.OnboardingPublished, ClientAuditEntityTypes.Onboarding,
            $"{client.ClientCode} published as release {publicationNumber} at configuration " +
            $"v{client.ConfigurationVersion} ({fingerprint[..12]}).",
            client.ConfigurationVersion,
            entityId: publication.Id.ToString(),
            entityLabel: $"release {publicationNumber}");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientPublicationResponse>.Ok(new ClientPublicationResponse(
            clientId,
            client.ClientCode,
            publicationNumber,
            client.ConfigurationVersion,
            fingerprint,
            publication.PublishedBy,
            now,
            snapshotJson));
    }

    /// <summary>The decision history, newest first. It is what the review screen renders as a timeline.</summary>
    public async Task<Result<IReadOnlyList<ClientApprovalResponse>>> HistoryAsync(
        Guid clientId,
        CancellationToken cancellationToken = default)
    {
        if (!await _db.Clients.AnyAsync(client => client.Id == clientId, cancellationToken))
        {
            return Result<IReadOnlyList<ClientApprovalResponse>>.Fail(ErrorCodes.ClientNotFound,
                $"Client {clientId} does not exist.");
        }

        var rows = await _db.ClientApprovals.AsNoTracking()
            .Where(approval => approval.ClientId == clientId)
            .OrderByDescending(approval => approval.OccurredAt)
            // Two decisions can share a timestamp (a review decides and a release follows inside the same
            // request). The ladder's own order is the tiebreak, so the timeline never renders at random.
            .ThenByDescending(approval => (int)approval.Action)
            .ToArrayAsync(cancellationToken);

        return Result<IReadOnlyList<ClientApprovalResponse>>.Ok(rows.Select(Project).ToArray());
    }

    /// <summary>
    /// The current state of one onboarding record. It is the same projection every write returns, so the
    /// builder screen and the write responses can never disagree.
    /// </summary>
    public async Task<Result<ClientOnboardingResponse>> GetAsync(
        Guid clientId,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        return client is null
            ? Result<ClientOnboardingResponse>.Fail(ErrorCodes.ClientNotFound,
                $"Client {clientId} does not exist.")
            : Result<ClientOnboardingResponse>.Ok(Project(client));
    }

    /// <summary>
    /// The release that is currently live, with the bytes that were approved. A client that was never
    /// published answers <c>client_not_published</c> rather than an empty snapshot.
    /// </summary>
    public async Task<Result<ClientPublicationResponse>> PublicationAsync(
        Guid clientId,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return Result<ClientPublicationResponse>.Fail(ErrorCodes.ClientNotFound,
                $"Client {clientId} does not exist.");
        }

        var publication = await _db.ClientPublications.AsNoTracking()
            .Where(row => row.ClientId == clientId)
            .OrderByDescending(row => row.PublicationNumber)
            .FirstOrDefaultAsync(cancellationToken);

        return publication is null
            ? Result<ClientPublicationResponse>.Fail(ErrorCodes.ClientNotPublished,
                $"Client '{client.ClientCode}' has not been published yet.")
            : Result<ClientPublicationResponse>.Ok(new ClientPublicationResponse(
                clientId,
                client.ClientCode,
                publication.PublicationNumber,
                publication.ConfigurationVersion,
                publication.Fingerprint,
                publication.PublishedBy,
                publication.PublishedAt,
                publication.SnapshotJson));
    }

    private static ClientApprovalResponse Project(ClientApproval approval) => new(
        approval.Id,
        approval.Action.ToString(),
        approval.ConfigurationVersion,
        approval.Reason,
        approval.ActorName,
        approval.OccurredAt);

    private static string Fingerprint(string snapshotJson) =>
        WorkflowDefinitionRules.Fingerprint(snapshotJson);
}
