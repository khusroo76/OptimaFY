using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Spokes;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Time;
using OptimaFY.IntegrationEngine.Clients;
using OptimaFY.IntegrationEngine.Domain;
using OptimaFY.IntegrationEngine.Persistence;

namespace OptimaFY.IntegrationEngine.Application;

/// <summary>Command published by CaseEngine on fy.integration.commands.</summary>
public sealed record CsgHandoverRequestedCommand(
    Guid CaseId, string ReferenceNumber, CaseReportOutcome Outcome, DateTimeOffset RequestedAt);

public sealed record CsgHandoverEventPayload(
    Guid CaseId,
    string ReferenceNumber,
    HandoverStatus Status,
    CaseReportOutcome Outcome,
    string? ExternalId,
    string? Error);

public sealed record HandoverResponse(
    Guid Id,
    Guid CaseId,
    string ReferenceNumber,
    CaseReportOutcome Outcome,
    HandoverStatus Status,
    int Attempts,
    string? ExternalId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SentAt,
    DateTimeOffset? AcknowledgedAt,
    string? LastError)
{
    public static HandoverResponse From(CsgHandover handover) => new(
        handover.Id, handover.CaseId, handover.ReferenceNumber, handover.Outcome, handover.Status,
        handover.Attempts, handover.ExternalId, handover.CreatedAt, handover.SentAt,
        handover.AcknowledgedAt, handover.LastError);
}

/// <summary>Hands case reports over to CSG and tracks the acknowledgement that closes the case.</summary>
public sealed class HandoverService
{
    private readonly IntegrationDbContext _db;
    private readonly ISystemClock _clock;
    private readonly ICsgGateway _gateway;
    private readonly ILogger<HandoverService> _logger;

    public HandoverService(
        IntegrationDbContext db,
        ISystemClock clock,
        ICsgGateway gateway,
        ILogger<HandoverService> logger)
    {
        _db = db;
        _clock = clock;
        _gateway = gateway;
        _logger = logger;
    }

    public async Task<Result<HandoverResponse>> HandleRequestAsync(
        CsgHandoverRequestedCommand command,
        CancellationToken cancellationToken = default)
    {
        var handover = await _db.Handovers
            .FirstOrDefaultAsync(item => item.CaseId == command.CaseId, cancellationToken);

        if (handover is null)
        {
            handover = CsgHandover.Create(
                command.CaseId, command.ReferenceNumber, command.Outcome, _clock.UtcNow);

            _db.Handovers.Add(handover);
        }
        else if (!handover.CanRetry)
        {
            // Already sent or acknowledged: a redelivered command must not create a second record.
            return Result<HandoverResponse>.Ok(HandoverResponse.From(handover));
        }

        await SendAsync(handover, cancellationToken);

        return Result<HandoverResponse>.Ok(HandoverResponse.From(handover));
    }

    public async Task<Result<HandoverResponse>> RetryAsync(
        Guid caseId,
        CancellationToken cancellationToken = default)
    {
        var handover = await _db.Handovers
            .FirstOrDefaultAsync(item => item.CaseId == caseId, cancellationToken);

        if (handover is null)
        {
            return Result<HandoverResponse>.Fail(ErrorCodes.DeliveryNotFound,
                $"No CSG handover exists for case {caseId}.");
        }

        if (!handover.CanRetry)
        {
            return Result<HandoverResponse>.Fail(ErrorCodes.Conflict,
                $"Handover is '{handover.Status}' and cannot be retried.");
        }

        await SendAsync(handover, cancellationToken);

        return Result<HandoverResponse>.Ok(HandoverResponse.From(handover));
    }

    /// <summary>Called by the CSG webhook once the counterpart accepted the report.</summary>
    public async Task<Result<HandoverResponse>> AcknowledgeAsync(
        Guid caseId,
        string? externalId,
        CancellationToken cancellationToken = default)
    {
        var handover = await _db.Handovers
            .FirstOrDefaultAsync(item => item.CaseId == caseId, cancellationToken);

        if (handover is null)
        {
            return Result<HandoverResponse>.Fail(ErrorCodes.DeliveryNotFound,
                $"No CSG handover exists for case {caseId}.");
        }

        var now = _clock.UtcNow;

        handover.MarkAcknowledged(externalId, now);

        _db.Enqueue(Topics.IntegrationEvents, EventTypes.IntegrationCsgAcknowledged,
            Payload(handover), now, EventContext.System, handover.CaseId);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<HandoverResponse>.Ok(HandoverResponse.From(handover));
    }

    public async Task<Result<HandoverResponse>> GetByCaseAsync(
        Guid caseId,
        CancellationToken cancellationToken = default)
    {
        var handover = await _db.Handovers
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.CaseId == caseId, cancellationToken);

        return handover is null
            ? Result<HandoverResponse>.Fail(ErrorCodes.DeliveryNotFound,
                $"No CSG handover exists for case {caseId}.")
            : Result<HandoverResponse>.Ok(HandoverResponse.From(handover));
    }

    public async Task<IReadOnlyList<HandoverResponse>> ListAsync(
        HandoverStatus? status,
        CancellationToken cancellationToken = default)
    {
        var query = _db.Handovers.AsNoTracking();

        if (status is { } filter)
        {
            query = query.Where(handover => handover.Status == filter);
        }

        var handovers = await query
            .OrderByDescending(handover => handover.CreatedAt)
            .Take(200)
            .ToArrayAsync(cancellationToken);

        return handovers.Select(HandoverResponse.From).ToArray();
    }

    private async Task SendAsync(CsgHandover handover, CancellationToken cancellationToken)
    {
        var now = _clock.UtcNow;

        try
        {
            var result = await _gateway.SendAsync(
                handover.CaseId, handover.ReferenceNumber, handover.Outcome, cancellationToken);

            handover.MarkSent(result.ExternalId, now);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "CSG handover for case {CaseId} failed", handover.CaseId);
            handover.MarkFailed(exception.Message, now);
        }

        var eventType = handover.Status == HandoverStatus.Sent
            ? EventTypes.IntegrationCsgHandoverRequested
            : EventTypes.IntegrationCsgFailed;

        _db.Enqueue(Topics.IntegrationEvents, eventType,
            Payload(handover), now, EventContext.System, handover.CaseId);

        await _db.SaveChangesAsync(cancellationToken);
    }

    private static CsgHandoverEventPayload Payload(CsgHandover handover) => new(
        handover.CaseId,
        handover.ReferenceNumber,
        handover.Status,
        handover.Outcome,
        handover.ExternalId,
        handover.LastError);
}
