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
        var existing = await FindAsync(command.CaseId, command.Spoke, cancellationToken);

        if (existing is not null)
        {
            return Result<SpokeCheckResponse>.Ok(SpokeCheckResponse.From(existing));
        }

        var record = SpokeCheckRecord.Start(
            command.CaseId, command.ReferenceNumber, command.Spoke, _clock.UtcNow);

        _db.Checks.Add(record);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<SpokeCheckResponse>.Ok(SpokeCheckResponse.From(record));
    }

    public async Task<Result<SpokeCheckResponse>> RecordMlrGapAsync(
        Guid caseId,
        SpokeType spoke,
        string reason,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return Result<SpokeCheckResponse>.Fail(
                AppError.Validation(nameof(reason), "An MRL gap reason is required."));
        }

        var (record, error) = await LoadAsync(caseId, spoke, cancellationToken);

        if (record is null)
        {
            return Result<SpokeCheckResponse>.Fail(error!);
        }

        return record.RecordMlrGap(reason, _clock.UtcNow)
            ? await CommitAsync(record, EventTypes.SpokeMlrGap, reason, cancellationToken)
            : Immutable(spoke);
    }

    public async Task<Result<SpokeCheckResponse>> RecordMlrMetAsync(
        Guid caseId,
        SpokeType spoke,
        CancellationToken cancellationToken = default)
    {
        var (record, error) = await LoadAsync(caseId, spoke, cancellationToken);

        if (record is null)
        {
            return Result<SpokeCheckResponse>.Fail(error!);
        }

        return record.RecordMlrMet(_clock.UtcNow)
            ? await CommitAsync(record, EventTypes.SpokeMlrMet, null, cancellationToken)
            : Immutable(spoke);
    }

    public async Task<Result<SpokeCheckResponse>> ApplyCorrectionsAsync(
        Guid caseId,
        SpokeType spoke,
        CancellationToken cancellationToken = default)
    {
        var (record, error) = await LoadAsync(caseId, spoke, cancellationToken);

        if (record is null)
        {
            return Result<SpokeCheckResponse>.Fail(error!);
        }

        return record.ApplyCorrections(_clock.UtcNow)
            ? await CommitAsync(record, EventTypes.SpokeCorrectionsApplied, null, cancellationToken)
            : Immutable(spoke);
    }

    public async Task<Result<SpokeCheckResponse>> CompleteAsync(
        Guid caseId,
        SpokeType spoke,
        CheckResult result,
        CancellationToken cancellationToken = default)
    {
        if (result == CheckResult.None)
        {
            return Result<SpokeCheckResponse>.Fail(
                ErrorCodes.ResultRequired, "A terminal result (Positive, Negative or UTV) is required.");
        }

        var (record, error) = await LoadAsync(caseId, spoke, cancellationToken);

        if (record is null)
        {
            return Result<SpokeCheckResponse>.Fail(error!);
        }

        return record.Complete(result, _clock.UtcNow)
            ? await CommitAsync(record, EventTypes.SpokeCompleted, null, cancellationToken)
            : Immutable(spoke);
    }

    /// <summary>Calls the verification gateway and closes the check with its result.</summary>
    public async Task<Result<SpokeCheckResponse>> VerifyAsync(
        Guid caseId,
        SpokeType spoke,
        CancellationToken cancellationToken = default)
    {
        var (record, error) = await LoadAsync(caseId, spoke, cancellationToken);

        if (record is null)
        {
            return Result<SpokeCheckResponse>.Fail(error!);
        }

        if (record.IsTerminal)
        {
            return Immutable(spoke);
        }

        record.ForceVerificationStage(_clock.UtcNow);

        var result = await _gateway.VerifyAsync(caseId, spoke, cancellationToken);

        return record.Complete(result, _clock.UtcNow)
            ? await CommitAsync(record, EventTypes.SpokeCompleted, null, cancellationToken)
            : Immutable(spoke);
    }

    public async Task<IReadOnlyList<SpokeCheckResponse>> ListAsync(
        Guid caseId,
        CancellationToken cancellationToken = default)
    {
        var records = await _db.Checks
            .AsNoTracking()
            .Where(check => check.CaseId == caseId)
            .OrderBy(check => check.Spoke)
            .ToArrayAsync(cancellationToken);

        return records.Select(SpokeCheckResponse.From).ToArray();
    }

    private async Task<SpokeCheckRecord?> FindAsync(
        Guid caseId,
        SpokeType spoke,
        CancellationToken cancellationToken) =>
        await _db.Checks.FirstOrDefaultAsync(
            check => check.CaseId == caseId && check.Spoke == spoke, cancellationToken);

    private async Task<(SpokeCheckRecord? Record, AppError? Error)> LoadAsync(
        Guid caseId,
        SpokeType spoke,
        CancellationToken cancellationToken)
    {
        var record = await FindAsync(caseId, spoke, cancellationToken);

        return record is null
            ? (null, AppError.Create(ErrorCodes.NotFound,
                $"The '{spoke}' check for case {caseId} has not been started."))
            : (record, null);
    }

    private async Task<Result<SpokeCheckResponse>> CommitAsync(
        SpokeCheckRecord record,
        string eventType,
        string? reason,
        CancellationToken cancellationToken)
    {
        var payload = new SpokeEventPayload(
            record.CaseId, record.Spoke, record.Stage, record.Status, record.Result, reason);

        // The status change and its event share one SaveChanges: exactly-once by construction.
        _db.Enqueue(Topics.SpokeEvents, eventType, payload, _clock.UtcNow, EventContext.System, record.CaseId);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<SpokeCheckResponse>.Ok(SpokeCheckResponse.From(record));
    }

    private static Result<SpokeCheckResponse> Immutable(SpokeType spoke) =>
        Result<SpokeCheckResponse>.Fail(ErrorCodes.ResultImmutable,
            $"The '{spoke}' check is already complete; its result cannot change.");
}
