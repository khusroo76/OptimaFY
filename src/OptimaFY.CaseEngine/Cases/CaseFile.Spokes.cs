using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Domain.Spokes;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.StateMachine;

namespace OptimaFY.CaseEngine.Cases;

/// <summary>
/// Hub side of the hub-and-spoke figure: dispatch the three checks, project their events,
/// aggregate once all of them are terminal. The aggregation rule is never re-implemented here,
/// it is delegated to <see cref="CaseAggregation"/> so the workflow and the API cannot disagree.
/// </summary>
public sealed partial class CaseFile
{
    private static readonly SpokeType[] AllSpokes =
        [SpokeType.Education, SpokeType.Employment, SpokeType.Certification];

    /// <summary>Creates the three checks (idempotent) and asks the SpokeEngine to run them in parallel.</summary>
    public void StartChecks(DateTimeOffset now)
    {
        if (SpokeChecks.Count == 0)
        {
            foreach (var spoke in AllSpokes)
            {
                SpokeChecks.Add(new SpokeCheck(spoke, now) { CaseId = Id });
            }
        }

        ChecksStartedAt ??= now;

        Raise(Topics.CaseEvents, EventTypes.CaseChecksStarted,
            new CaseChecksStartedPayload(Id, AllSpokes, now));

        foreach (var spoke in AllSpokes)
        {
            Raise(Topics.SpokeCommands, EventTypes.SpokesStarted,
                new SpokeStartRequestedPayload(Id, ReferenceNumber, spoke, now));
        }
    }

    public Result RecordSpokeResult(SpokeType type, CheckResult result, DateTimeOffset now)
    {
        var check = Find(type);

        if (check is null)
        {
            return Result.Fail(OptimaFY.Core.Common.Errors.ErrorCodes.NotFound,
                $"No '{type}' check has been started for case {Id}.");
        }

        if (!check.Complete(result, now))
        {
            return Result.Fail(OptimaFY.Core.Common.Errors.ErrorCodes.ResultImmutable,
                $"The '{type}' check is already terminal; its result cannot change.");
        }

        Raise(Topics.CaseEvents, EventTypes.CaseSpokeUpdated,
            new CaseSpokeUpdatedPayload(Id, type, check.Stage, check.Status, result, now));

        return RecomputeAggregation(now);
    }

    public Result RecordSpokeMlrGap(SpokeType type, string reason, DateTimeOffset now)
    {
        var check = Find(type);

        if (check is null)
        {
            return Result.Fail(OptimaFY.Core.Common.Errors.ErrorCodes.NotFound,
                $"No '{type}' check has been started for case {Id}.");
        }

        if (!check.RecordMlrGap(reason, now))
        {
            return Result.Fail(OptimaFY.Core.Common.Errors.ErrorCodes.ResultImmutable,
                $"The '{type}' check is terminal and cannot report an MRL gap.");
        }

        Raise(Topics.CaseEvents, EventTypes.CaseSpokeUpdated,
            new CaseSpokeUpdatedPayload(Id, type, check.Stage, check.Status, CheckResult.None, now));

        return Result.Ok();
    }

    public Result RecordSpokeProgress(SpokeType type, SpokeStatusId status, DateTimeOffset now)
    {
        var check = Find(type);

        if (check is null)
        {
            return Result.Fail(OptimaFY.Core.Common.Errors.ErrorCodes.NotFound,
                $"No '{type}' check has been started for case {Id}.");
        }

        var applied = status switch
        {
            SpokeStatusId.MlrMet => check.RecordMlrMet(now),
            SpokeStatusId.AwaitingRevalidation => check.RecordCorrections(now),
            _ => false,
        };

        if (!applied)
        {
            return Result.Fail(OptimaFY.Core.Common.Errors.ErrorCodes.Conflict,
                $"Spoke status '{status}' is not a progress update.");
        }

        Raise(Topics.CaseEvents, EventTypes.CaseSpokeUpdated,
            new CaseSpokeUpdatedPayload(Id, type, check.Stage, check.Status, CheckResult.None, now));

        return Result.Ok();
    }

    /// <summary>Aggregates only when every check is terminal; never exits early (BRD §4).</summary>
    public Result RecomputeAggregation(DateTimeOffset now)
    {
        if (SpokeChecks.Count == 0 || !SpokeChecks.All(check => check.IsTerminal))
        {
            return Result.Ok();
        }

        ReportOutcome = CaseAggregation.Aggregate(SpokeChecks.Select(Project));

        if (Stage == CaseStage.InProgress)
        {
            Status = CaseStatusId.Aggregated;

            Raise(Topics.CaseEvents, EventTypes.CaseAggregationCompleted,
                new CaseAggregationPayload(Id, ReportOutcome, now));
        }

        return Result.Ok();
    }

    private SpokeCheck? Find(SpokeType type) => SpokeChecks.FirstOrDefault(check => check.Type == type);

    private static (SpokeType Type, CheckResult Result) Project(SpokeCheck check) =>
        (check.Type, check.Result);
}
