using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Spokes;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Time;
using OptimaFY.SpokeEngine.Domain;
using OptimaFY.SpokeEngine.Persistence;

namespace OptimaFY.SpokeEngine.Application;

/// <summary>
/// Runs the three checks. Every state change is committed together with its outbox event,
/// so CaseEngine's projection can never miss or repeat a transition.
/// </summary>
public sealed class SpokeCheckService
{
    private readonly SpokeDbContext _db;
    private readonly ISystemClock _clock;
    private readonly IVerificationGateway _gateway;

    public SpokeCheckService(SpokeDbContext db, ISystemClock clock, IVerificationGateway gateway)
    {
        _db = db;
        _clock = clock;
        _gateway = gateway;
    }

    public async Task<Result<SpokeCheckResponse>> StartAsync(
        SpokeStartCommand command,
        CancellationToken cancellationToken = default)
    {
        var plan = command.ResolvePlan();

        if (plan is null)
        {
            return Result<SpokeCheckResponse>.Fail(
                ErrorCodes.ValidationFailed, "The command names no check to run.");
        }

        var existing = await FindAsync(command.CaseId, plan.CheckCode, cancellationToken);

        if (existing is not null)
        {
            return Result<SpokeCheckResponse>.Ok(SpokeCheckResponse.From(existing));
        }

        var record = SpokeCheckRecord.Start(
            command.CaseId, command.ReferenceNumber, plan, _clock.UtcNow);

        _db.Checks.Add(record);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<SpokeCheckResponse>.Ok(SpokeCheckResponse.From(record));
    }

    public async Task<Result<SpokeCheckResponse>> RecordMlrGapAsync(
        Guid caseId,
        string checkCode,
        string reason,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return Result<SpokeCheckResponse>.Fail(
                AppError.Validation(nameof(reason), "An MRL gap reason is required."));
        }

        var (record, error) = await LoadAsync(caseId, checkCode, cancellationToken);

        if (record is null)
        {
            return Result<SpokeCheckResponse>.Fail(error!);
        }

        return record.RecordMlrGap(reason, _clock.UtcNow)
            ? await CommitAsync(record, EventTypes.SpokeMlrGap, reason, cancellationToken)
            : Immutable(checkCode);
    }

    public async Task<Result<SpokeCheckResponse>> RecordMlrMetAsync(
        Guid caseId,
        string checkCode,
        CancellationToken cancellationToken = default)
    {
        var (record, error) = await LoadAsync(caseId, checkCode, cancellationToken);

        if (record is null)
        {
            return Result<SpokeCheckResponse>.Fail(error!);
        }

        return record.RecordMlrMet(_clock.UtcNow)
            ? await CommitAsync(record, EventTypes.SpokeMlrMet, null, cancellationToken)
            : Immutable(checkCode);
    }

    public async Task<Result<SpokeCheckResponse>> ApplyCorrectionsAsync(
        Guid caseId,
        string checkCode,
        CancellationToken cancellationToken = default)
    {
        var (record, error) = await LoadAsync(caseId, checkCode, cancellationToken);

        if (record is null)
        {
            return Result<SpokeCheckResponse>.Fail(error!);
        }

        return record.ApplyCorrections(_clock.UtcNow)
            ? await CommitAsync(record, EventTypes.SpokeCorrectionsApplied, null, cancellationToken)
            : Immutable(checkCode);
    }

    public async Task<Result<SpokeCheckResponse>> CompleteAsync(
        Guid caseId,
        string checkCode,
        CheckResult result,
        CancellationToken cancellationToken = default)
    {
        if (result == CheckResult.None)
        {
            return Result<SpokeCheckResponse>.Fail(
                ErrorCodes.ResultRequired, "A terminal result (Positive, Negative or UTV) is required.");
        }

        var (record, error) = await LoadAsync(caseId, checkCode, cancellationToken);

        if (record is null)
        {
            return Result<SpokeCheckResponse>.Fail(error!);
        }

        return record.Complete(result, _clock.UtcNow)
            ? await CommitAsync(record, EventTypes.SpokeCompleted, null, cancellationToken)
            : Immutable(checkCode);
    }

    /// <summary>Calls the verification gateway and closes the check with its result.</summary>
    public async Task<Result<SpokeCheckResponse>> VerifyAsync(
        Guid caseId,
        string checkCode,
        CancellationToken cancellationToken = default)
    {
        var (record, error) = await LoadAsync(caseId, checkCode, cancellationToken);

        if (record is null)
        {
            return Result<SpokeCheckResponse>.Fail(error!);
        }

        if (record.IsTerminal)
        {
            return Immutable(checkCode);
        }

        record.ForceVerificationStage(_clock.UtcNow);

        var result = await _gateway.VerifyAsync(
            caseId, new CheckPlan(record.CheckCode, record.Family), cancellationToken);

        return record.Complete(result, _clock.UtcNow)
            ? await CommitAsync(record, EventTypes.SpokeCompleted, null, cancellationToken)
            : Immutable(checkCode);
    }

    public async Task<IReadOnlyList<SpokeCheckResponse>> ListAsync(
        Guid caseId,
        CancellationToken cancellationToken = default)
    {
        var records = await _db.Checks
            .AsNoTracking()
            .Where(check => check.CaseId == caseId)
            .OrderBy(check => check.Family)
            .ThenBy(check => check.CheckCode)
            .ToArrayAsync(cancellationToken);

        return records.Select(SpokeCheckResponse.From).ToArray();
    }

    private async Task<SpokeCheckRecord?> FindAsync(
        Guid caseId,
        string checkCode,
        CancellationToken cancellationToken) =>
        await _db.Checks.FirstOrDefaultAsync(
            check => check.CaseId == caseId && check.CheckCode == checkCode, cancellationToken);

    private async Task<(SpokeCheckRecord? Record, AppError? Error)> LoadAsync(
        Guid caseId,
        string checkCode,
        CancellationToken cancellationToken)
    {
        var record = await FindAsync(caseId, checkCode, cancellationToken);

        return record is null
            ? (null, AppError.Create(ErrorCodes.NotFound,
                $"The '{checkCode}' check for case {caseId} has not been started."))
            : (record, null);
    }

    private async Task<Result<SpokeCheckResponse>> CommitAsync(
        SpokeCheckRecord record,
        string eventType,
        string? reason,
        CancellationToken cancellationToken)
    {
        var payload = new SpokeEventPayload(
            record.CaseId, record.CheckCode, record.Family,
            record.Stage, record.Status, record.Result, reason);

        // The status change and its event share one SaveChanges: exactly-once by construction.
        _db.Enqueue(Topics.SpokeEvents, eventType, payload, _clock.UtcNow, EventContext.System, record.CaseId);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<SpokeCheckResponse>.Ok(SpokeCheckResponse.From(record));
    }

    private static Result<SpokeCheckResponse> Immutable(string checkCode) =>
        Result<SpokeCheckResponse>.Fail(ErrorCodes.ResultImmutable,
            $"The '{checkCode}' check is already complete; its result cannot change.");
}
