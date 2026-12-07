using Microsoft.Extensions.Logging;
using OptimaFY.Core.Domain.Spokes;
using OptimaFY.SpokeEngine.Domain;

namespace OptimaFY.SpokeEngine.Application;

/// <summary>
/// Command published by CaseEngine on fy.spoke.commands: run one check for one case.
/// <para>
/// The check code is the identity. <c>Spoke</c> is only the legacy three-value enum, still accepted so a
/// command published before check codes existed is not lost on a rolling deploy.
/// </para>
/// </summary>
public sealed record SpokeStartCommand(
    Guid CaseId,
    string ReferenceNumber,
    DateTimeOffset RequestedAt,
    string? CheckCode = null,
    string? Family = null,
    SpokeType? Spoke = null)
{
    /// <summary>The check to run, or null when the command names none.</summary>
    public CheckPlan? ResolvePlan()
    {
        if (!string.IsNullOrWhiteSpace(CheckCode))
        {
            return CheckPlan.Create(CheckCode, Family);
        }

        return Spoke is { } legacy
            ? new CheckPlan(
                CheckFamily.FromSpokeType(legacy).ToUpperInvariant(),
                CheckFamily.FromSpokeType(legacy))
            : null;
    }
}

/// <summary>Payload published on fy.spoke.events; CaseEngine projects it onto the case.</summary>
public sealed record SpokeEventPayload(
    Guid CaseId,
    string CheckCode,
    string Family,
    SpokeStage Stage,
    SpokeStatusId Status,
    CheckResult Result,
    string? Reason);

public sealed record SpokeCheckResponse(
    Guid CaseId,
    string ReferenceNumber,
    string CheckCode,
    string Family,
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
        record.CaseId, record.ReferenceNumber, record.CheckCode, record.Family, record.Stage, record.Status,
        record.Result, record.MlrGapReason, record.Attempt, record.StartedAt,
        record.LastUpdatedAt, record.CompletedAt);
}

/// <summary>The external verification engine (a provider per check code).</summary>
public interface IVerificationGateway
{
    Task<CheckResult> VerifyAsync(Guid caseId, CheckPlan plan, CancellationToken cancellationToken);
}

/// <summary>Deterministic stand-in until the provider contracts are signed.</summary>
public sealed class SimulatedVerificationGateway : IVerificationGateway
{
    private readonly ILogger<SimulatedVerificationGateway> _logger;

    public SimulatedVerificationGateway(ILogger<SimulatedVerificationGateway> logger) => _logger = logger;

    public Task<CheckResult> VerifyAsync(Guid caseId, CheckPlan plan, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Simulated verification for {CheckCode} ({Family}) of case {CaseId} returned Positive",
            plan.CheckCode, plan.Family, caseId);

        return Task.FromResult(CheckResult.Positive);
    }
}
