using Microsoft.Extensions.Logging;
using OptimaFY.Core.Domain.Spokes;
using OptimaFY.SpokeEngine.Domain;

namespace OptimaFY.SpokeEngine.Application;

/// <summary>Command published by CaseEngine on fy.spoke.commands.</summary>
public sealed record SpokeStartCommand(
    Guid CaseId, string ReferenceNumber, SpokeType Spoke, DateTimeOffset RequestedAt);

/// <summary>Payload published on fy.spoke.events; CaseEngine projects it onto the case.</summary>
public sealed record SpokeEventPayload(
    Guid CaseId,
    SpokeType Spoke,
    SpokeStage Stage,
    SpokeStatusId Status,
    CheckResult Result,
    string? Reason);

public sealed record SpokeCheckResponse(
    Guid CaseId,
    string ReferenceNumber,
    SpokeType Spoke,
    SpokeStage Stage,
    SpokeStatusId Status,
    CheckResult Result,
    string? MlrGapReason,
    int Attempt,
    DateTimeOffset StartedAt,
    DateTimeOffset LastUpdatedAt,
    DateTimeOffset? CompletedAt)
{
    public static SpokeCheckResponse From(SpokeCheckRecord record) => new(
        record.CaseId, record.ReferenceNumber, record.Spoke, record.Stage, record.Status,
        record.Result, record.MlrGapReason, record.Attempt, record.StartedAt,
        record.LastUpdatedAt, record.CompletedAt);
}

/// <summary>The external verification engine (Education/Employment/Certification providers).</summary>
public interface IVerificationGateway
{
    Task<CheckResult> VerifyAsync(Guid caseId, SpokeType spoke, CancellationToken cancellationToken);
}

/// <summary>Deterministic stand-in until the provider contracts are signed.</summary>
public sealed class SimulatedVerificationGateway : IVerificationGateway
{
    private readonly ILogger<SimulatedVerificationGateway> _logger;

    public SimulatedVerificationGateway(ILogger<SimulatedVerificationGateway> logger) => _logger = logger;

    public Task<CheckResult> VerifyAsync(Guid caseId, SpokeType spoke, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Simulated verification for {Spoke} of case {CaseId} returned Positive",
            spoke, caseId);

        return Task.FromResult(CheckResult.Positive);
    }
}
