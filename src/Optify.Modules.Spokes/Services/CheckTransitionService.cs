

using Microsoft.EntityFrameworkCore;
using Optify.Modules.Spokes.Domain;
using Optify.Modules.Spokes.Infrastructure;
using Optify.Shared.Results;
using Optify.Shared.Spokes;
using Optify.Shared.States;

namespace Optify.Modules.Spokes.Services;

/// <summary>
/// Enforces the per-item stage/status/result machine and writes
/// <c>CheckStateHistory</c> atomically with each change. After every change
/// it notifies <see cref="VerificationOrchestrator"/> so the case can advance
/// when all items are terminal.
/// </summary>
public sealed class CheckTransitionService
{
    private readonly SpokeDbContext _db;
    private readonly CatalogHolder _catalog;
    private readonly VerificationOrchestrator _orchestrator;

    /// <summary>Initializes a new instance.</summary>
    public CheckTransitionService(
        SpokeDbContext db,
        CatalogHolder catalog,
        VerificationOrchestrator orchestrator)
    {
        _db = db;
        _catalog = catalog;
        _orchestrator = orchestrator;
    }

    /// <summary>
    /// Advances an education claim to the given stage/status, optionally setting its result.
    /// </summary>
    /// <param name="itemId">The education claim id.</param>
    /// <param name="newStageId">Destination stage.</param>
    /// <param name="newStatusId">Destination status (must belong to <paramref name="newStageId"/>).</param>
    /// <param name="newResultId">Optional result to set (only allowed at Verification/Completed).</param>
    /// <param name="changedBy">Actor identity.</param>
    /// <param name="reason">Optional reason for audit.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Success or a failure describing the rejection reason.</returns>
    public Task<Result> AdvanceEducationAsync(
        Guid itemId,
        byte newStageId,
        short newStatusId,
        byte? newResultId,
        string changedBy,
        string? reason = null,
        CancellationToken ct = default)
        => AdvanceAsync(
            itemId,
            _ => _db.EducationalDetails
                .FirstOrDefaultAsync(x => x.EducationalDetailId == itemId, ct)
                .ContinueWith(t => (ICheckItem?)t.Result, ct),
            "Education",
            newStageId, newStatusId, newResultId, changedBy, reason, ct);

    /// <summary>
    /// Advances an employment claim to the given stage/status, optionally setting its result.
    /// </summary>
    /// <param name="itemId">The employment claim id.</param>
    /// <param name="newStageId">Destination stage.</param>
    /// <param name="newStatusId">Destination status.</param>
    /// <param name="newResultId">Optional result to set.</param>
    /// <param name="changedBy">Actor identity.</param>
    /// <param name="reason">Optional reason for audit.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Success or a failure describing the rejection reason.</returns>
    public Task<Result> AdvanceExperienceAsync(
        Guid itemId,
        byte newStageId,
        short newStatusId,
        byte? newResultId,
        string changedBy,
        string? reason = null,
        CancellationToken ct = default)
        => AdvanceAsync(
            itemId,
            _ => _db.ExperienceDetails
                .FirstOrDefaultAsync(x => x.ExperienceDetailId == itemId, ct)
                .ContinueWith(t => (ICheckItem?)t.Result, ct),
            "Experience",
            newStageId, newStatusId, newResultId, changedBy, reason, ct);

    private async Task<Result> AdvanceAsync(
        Guid itemId,
        Func<Guid, Task<ICheckItem?>> loadItem,
        string checkType,
        byte newStageId,
        short newStatusId,
        byte? newResultId,
        string changedBy,
        string? reason,
        CancellationToken ct)
    {
        var item = await loadItem(itemId);
        if (item is null) return Result.Fail($"{checkType} item {itemId} not found");

        _catalog.Status.Validate(newStageId, newStatusId);

        if (newResultId.HasValue)
        {
            if (newStageId != (byte)CaseStageId.Verification &&
                newStageId != (byte)CaseStageId.SpokeCompleted)
                return Result.Fail("Result can only be set at Verification or Completed");

            if (item.CurrentResultId != (byte)CheckResultId.None)
                return Result.Fail("Result is immutable once set");
        }

        if (item.CurrentStageId != newStageId &&
            !_catalog.Stage.CanTransition(item.CurrentStageId, newStageId))
            return Result.Fail(
                $"Illegal stage transition {item.CurrentStageId} → {newStageId}");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var fromStage = item.CurrentStageId;
        var fromStatus = item.CurrentStatusId;
        var fromResult = item.CurrentResultId;
        var caseId = item.CaseId;

        item.CurrentStageId = newStageId;
        item.CurrentStatusId = newStatusId;
        if (newResultId.HasValue) item.CurrentResultId = newResultId.Value;
        item.LastUpdated = DateTime.UtcNow;

        _db.CheckStateHistory.Add(new CheckStateHistory
        {
            CaseId = caseId,
            CheckType = checkType,
            ItemId = itemId,
            FromStageId = fromStage,
            ToStageId = newStageId,
            FromStatusId = fromStatus,
            ToStatusId = newStatusId,
            FromResultId = fromResult,
            ToResultId = newResultId,
            ChangedBy = changedBy,
            ChangedAt = DateTime.UtcNow,
            Reason = reason
        });

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        if (newStageId == (byte)CaseStageId.SpokeCompleted ||
            newStageId == (byte)CaseStageId.SpokeFailed)
        {
            await _orchestrator.EvaluateAsync(caseId, changedBy, ct);
        }

        return Result.Ok();
    }
}