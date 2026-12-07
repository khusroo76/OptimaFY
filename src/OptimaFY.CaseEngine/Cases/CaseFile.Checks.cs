using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Domain.Spokes;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.StateMachine;

namespace OptimaFY.CaseEngine.Cases;

/// <summary>
/// Hub side of the figure: dispatch the checks, project their events, aggregate once all of them are
/// terminal. Which checks exist is decided by the configuration the case was pinned to, never by a
/// constant, so one check and nine checks follow the same path. The aggregation rule is never
/// re-implemented here, it is delegated to <see cref="CaseAggregation"/> so the workflow and the API
/// cannot disagree.
/// </summary>
public sealed partial class CaseFile
{
    /// <summary>
    /// Creates the checks (idempotent) and asks the SpokeEngine to run them in parallel. Each check is
    /// dispatched by its code, which is its identity; the family travels with it for reporting only.
    /// </summary>
    public void StartChecks(DateTimeOffset now)
    {
        var plans = ChecksToRun;

        if (Checks.Count == 0)
        {
            foreach (var plan in plans)
            {
                Checks.Add(new CaseCheck(plan, now) { CaseId = Id });
            }
        }

        ChecksStartedAt ??= now;

        Raise(Topics.CaseEvents, EventTypes.CaseChecksStarted,
            new CaseChecksStartedPayload(
                Id,
                plans.Select(plan => new CaseCheckStarted(plan.CheckCode, plan.Family)).ToArray(),
                now));

        foreach (var plan in plans)
        {
            Raise(Topics.SpokeCommands, EventTypes.SpokesStarted,
                new SpokeStartRequestedPayload(Id, ReferenceNumber, plan.CheckCode, plan.Family, now));
        }
    }

    public Result RecordCheckResult(string checkCode, CheckResult result, DateTimeOffset now)
    {
        var check = Find(checkCode);

        if (check is null)
        {
            return Result.Fail(ErrorCodes.NotFound,
                $"No '{checkCode}' check has been started for case {Id}.");
        }

        if (!check.Complete(result, now))
        {
            return Result.Fail(ErrorCodes.ResultImmutable,
                $"The '{check.CheckCode}' check is already terminal; its result cannot change.");
        }

        Raise(Topics.CaseEvents, EventTypes.CaseSpokeUpdated,
            new CaseCheckUpdatedPayload(Id, check.CheckCode, check.Family, check.Stage, check.Status, result, now));

        return RecomputeAggregation(now);
    }

    public Result RecordCheckMlrGap(string checkCode, string reason, DateTimeOffset now)
    {
        var check = Find(checkCode);

        if (check is null)
        {
            return Result.Fail(ErrorCodes.NotFound,
                $"No '{checkCode}' check has been started for case {Id}.");
        }

        if (!check.RecordMlrGap(reason, now))
        {
            return Result.Fail(ErrorCodes.ResultImmutable,
                $"The '{check.CheckCode}' check is terminal and cannot report an MRL gap.");
        }

        Raise(Topics.CaseEvents, EventTypes.CaseSpokeUpdated,
            new CaseCheckUpdatedPayload(
                Id, check.CheckCode, check.Family, check.Stage, check.Status, CheckResult.None, now));

        return Result.Ok();
    }

    public Result RecordCheckProgress(string checkCode, SpokeStatusId status, DateTimeOffset now)
    {
        var check = Find(checkCode);

        if (check is null)
        {
            return Result.Fail(ErrorCodes.NotFound,
                $"No '{checkCode}' check has been started for case {Id}.");
        }

        var applied = status switch
        {
            SpokeStatusId.MlrMet => check.RecordMlrMet(now),
            SpokeStatusId.AwaitingRevalidation => check.RecordCorrections(now),
            _ => false,
        };

        if (!applied)
        {
            return Result.Fail(ErrorCodes.Conflict,
                $"Spoke status '{status}' is not a progress update.");
        }

        Raise(Topics.CaseEvents, EventTypes.CaseSpokeUpdated,
            new CaseCheckUpdatedPayload(
                Id, check.CheckCode, check.Family, check.Stage, check.Status, CheckResult.None, now));

        return Result.Ok();
    }

    /// <summary>Aggregates only when every check is terminal; never exits early (BRD §4).</summary>
    public Result RecomputeAggregation(DateTimeOffset now)
    {
        if (Checks.Count == 0 || !Checks.All(check => check.IsTerminal))
        {
            return Result.Ok();
        }

        ReportOutcome = CaseAggregation.Aggregate(Checks.Select(Project));

        if (Stage == CaseStage.InProgress)
        {
            Status = CaseStatusId.Aggregated;

            Raise(Topics.CaseEvents, EventTypes.CaseAggregationCompleted,
                new CaseAggregationPayload(Id, ReportOutcome, now));
        }

        return Result.Ok();
    }

    private CaseCheck? Find(string checkCode) => Checks.FirstOrDefault(
        check => string.Equals(check.CheckCode, (checkCode ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase));

    private static (string CheckCode, CheckResult Result) Project(CaseCheck check) =>
        (check.CheckCode, check.Result);
}
