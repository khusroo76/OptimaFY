using OptimaFY.Core.Domain.Spokes;

namespace OptimaFY.Core.StateMachine;

/// <summary>
/// "Final Aggregation &amp; Closure" of the hub-and-spoke figure:
/// wait until every check is terminal, then
///   ANY Negative  =&gt; NEGATIVE
///   no Negative and ANY UTV =&gt; UTV
///   ALL Positive  =&gt; POSITIVE.
/// No early exit: a single Negative wins even if another check is still running, but the report
/// is only composed once all checks are terminal (BRD: closure waits for all checks).
/// </summary>
public static class CaseAggregation
{
    public const string Rule =
        "Any Negative => Negative; otherwise any UTV => UTV; otherwise all Positive => Positive; " +
        "the report is composed only when every check is terminal.";

    public static bool AllTerminal(IEnumerable<CheckResult> results) =>
        results.All(SpokeStatusCatalog.IsTerminal);

    public static CaseReportOutcome Aggregate(IEnumerable<CheckResult> results)
    {
        var list = results as IReadOnlyCollection<CheckResult> ?? results.ToArray();

        if (list.Count == 0 || !AllTerminal(list))
        {
            return CaseReportOutcome.Pending;
        }

        if (list.Any(result => result == CheckResult.Negative))
        {
            return CaseReportOutcome.Negative;
        }

        if (list.Any(result => result == CheckResult.Utv))
        {
            return CaseReportOutcome.Utv;
        }

        return CaseReportOutcome.Positive;
    }

    /// <summary>Aggregates the projection kept by CaseEngine from the SpokeEngine events.</summary>
    public static CaseReportOutcome Aggregate(IEnumerable<(string CheckCode, CheckResult Result)> checks) =>
        Aggregate(checks.Select(check => check.Result));

    public static bool IsComplete(IEnumerable<(string CheckCode, CheckResult Result)> checks) =>
        AllTerminal(checks.Select(check => check.Result));
}
