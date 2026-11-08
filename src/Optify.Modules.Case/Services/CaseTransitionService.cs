using Microsoft.EntityFrameworkCore;
using Optify.Modules.Case.Domain;
using Optify.Modules.Case.Infrastructure;
using Optify.Shared.Results;
using Optify.Shared.States;

namespace Optify.Modules.Case.Services;

/// <summary>
/// Enforces the case-level stage machine. All writes to <c>Cases.CurrentStateId</c>
/// or <c>Cases.CurrentResultId</c> must flow through this service.
/// </summary>
public sealed class CaseTransitionService
{
    private readonly CaseDbContext _db;
    private readonly CatalogHolder _catalog;

    /// <summary>Initializes a new instance.</summary>
    public CaseTransitionService(CaseDbContext db, CatalogHolder catalog)
    {
        _db = db;
        _catalog = catalog;
    }

    /// <summary>
    /// Performs a case-level stage transition, recording history atomically.
    /// </summary>
    /// <param name="caseId">The case to transition.</param>
    /// <param name="toStageId">Destination stage.</param>
    /// <param name="changedBy">Actor identity.</param>
    /// <param name="reason">Optional reason for audit.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Success or a failure describing why the transition was rejected.</returns>
    public async Task<Result> TransitionAsync(
        Guid caseId,
        byte toStageId,
        string changedBy,
        string? reason = null,
        CancellationToken ct = default)
    {
        var caseRow = await _db.Cases.FirstOrDefaultAsync(x => x.CaseId == caseId, ct);
        if (caseRow is null)
            return Result.Fail($"Case {caseId} not found");

        if (!_catalog.Stage.CanTransition(caseRow.CurrentStateId, toStageId))
            return Result.Fail($"Illegal transition {caseRow.CurrentStateId} → {toStageId}");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var from = caseRow.CurrentStateId;
        caseRow.CurrentStateId = toStageId;

        _db.CaseStateHistory.Add(new CaseStateHistory
        {
            CaseId = caseId,
            FromStateId = from,
            ToStateId = toStageId,
            ChangedBy = changedBy,
            ChangedAt = DateTime.UtcNow,
            Reason = reason
        });

        if (toStageId == (byte)CaseStageId.Delivered)
            caseRow.DeliveredAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result.Ok();
    }

    /// <summary>
    /// Sets the aggregated case result and advances the case from Verification
    /// to Reporting. This is the only method allowed to write <c>CurrentResultId</c>.
    /// </summary>
    /// <param name="caseId">The case to finalize.</param>
    /// <param name="aggregateResultId">Aggregated result across all checks.</param>
    /// <param name="changedBy">Actor identity.</param>
    /// <param name="reason">Optional reason for audit.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Success or a failure describing why the transition was rejected.</returns>
    public async Task<Result> FinalizeVerificationAsync(
        Guid caseId,
        byte aggregateResultId,
        string changedBy,
        string? reason = null,
        CancellationToken ct = default)
    {
        var caseRow = await _db.Cases.FirstOrDefaultAsync(x => x.CaseId == caseId, ct);
        if (caseRow is null)
            return Result.Fail($"Case {caseId} not found");

        if (!_catalog.Stage.CanTransition(
                caseRow.CurrentStateId, (byte)CaseStageId.Reporting))
            return Result.Fail(
                $"Cannot move case from {caseRow.CurrentStateId} to Reporting");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var fromStage = caseRow.CurrentStateId;
        caseRow.CurrentStateId = (byte)CaseStageId.Reporting;
        caseRow.CurrentResultId = aggregateResultId;

        _db.CaseStateHistory.Add(new CaseStateHistory
        {
            CaseId = caseId,
            FromStateId = fromStage,
            ToStateId = (byte)CaseStageId.Reporting,
            ChangedBy = changedBy,
            ChangedAt = DateTime.UtcNow,
            Reason = reason
        });

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result.Ok();
    }

    /// <summary>
    /// Resets the case's aggregated result to <c>None</c>. Used when QA
    /// sends the case back to Verification and checks must be recomputed.
    /// </summary>
    /// <param name="caseId">The case to reset.</param>
    /// <param name="changedBy">Actor identity.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Success or a failure describing why the reset was rejected.</returns>
    public async Task<Result> ResetResultAsync(
        Guid caseId,
        string changedBy,
        CancellationToken ct = default)
    {
        var caseRow = await _db.Cases.FirstOrDefaultAsync(x => x.CaseId == caseId, ct);
        if (caseRow is null) return Result.Fail($"Case {caseId} not found");

        caseRow.CurrentResultId = (byte)CheckResultId.None;
        _db.CaseStateHistory.Add(new CaseStateHistory
        {
            CaseId = caseId,
            FromStateId = caseRow.CurrentStateId,
            ToStateId = caseRow.CurrentStateId,
            ChangedBy = changedBy,
            ChangedAt = DateTime.UtcNow,
            Reason = "Result reset for re-verification"
        });

        await _db.SaveChangesAsync(ct);
        return Result.Ok();
    }
}