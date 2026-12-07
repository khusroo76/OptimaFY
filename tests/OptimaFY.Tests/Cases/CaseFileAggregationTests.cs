using OptimaFY.CaseEngine.Cases;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Domain.Spokes;
using OptimaFY.Core.Messaging;
using Xunit;

namespace OptimaFY.Tests.Cases;

/// <summary>The hub must agree with <see cref="OptimaFY.Core.StateMachine.CaseAggregation"/> exactly.</summary>
public sealed class CaseFileAggregationTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);

    private static CaseFile Active()
    {
        var file = CaseFile.Submit(
            "FY-260302-00002", "applicant-2", "Grace Hopper", "grace@example.com", null, Now);

        file.Assign("agent-1", Now);
        file.Activate(Now);
        file.ClearPendingEvents();

        return file;
    }

    [Fact]
    public void Aggregation_is_pending_until_every_check_reports()
    {
        var file = Active();

        Assert.True(file.RecordCheckResult("EDUCATION", CheckResult.Positive, Now).IsSuccess);
        Assert.True(file.RecordCheckResult("EMPLOYMENT", CheckResult.Positive, Now).IsSuccess);

        Assert.Equal(CaseReportOutcome.Pending, file.ReportOutcome);
        Assert.Equal(CaseStatusId.ParallelChecksRunning, file.Status);
    }

    [Fact]
    public void Closing_before_the_checks_are_terminal_is_rejected()
    {
        var file = Active();
        file.RecordCheckResult("EDUCATION", CheckResult.Positive, Now);

        var result = file.MarkSufficient(CaseActor.ValidationAgent, Now);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.ChecksNotTerminal, result.Error!.Code);
    }

    [Fact]
    public void All_positive_checks_compose_a_positive_report()
    {
        var file = Active();

        Complete(file, CheckResult.Positive);

        Assert.Equal(CaseReportOutcome.Positive, file.ReportOutcome);
        Assert.Equal(CaseStatusId.Aggregated, file.Status);
        Assert.Contains(file.PendingEvents, e => e.EventType == EventTypes.CaseAggregationCompleted);
    }

    [Fact]
    public void A_single_negative_check_wins()
    {
        var file = Active();

        file.RecordCheckResult("EDUCATION", CheckResult.Positive, Now);
        file.RecordCheckResult("EMPLOYMENT", CheckResult.Negative, Now);
        file.RecordCheckResult("CERTIFICATION", CheckResult.Positive, Now);

        Assert.Equal(CaseReportOutcome.Negative, file.ReportOutcome);
    }

    [Fact]
    public void Utv_outranks_positive_when_no_negative_exists()
    {
        var file = Active();

        file.RecordCheckResult("EDUCATION", CheckResult.Positive, Now);
        file.RecordCheckResult("EMPLOYMENT", CheckResult.Utv, Now);
        file.RecordCheckResult("CERTIFICATION", CheckResult.Positive, Now);

        Assert.Equal(CaseReportOutcome.Utv, file.ReportOutcome);
    }

    [Fact]
    public void A_terminal_check_cannot_be_overwritten()
    {
        var file = Active();
        file.RecordCheckResult("EDUCATION", CheckResult.Positive, Now);

        var again = file.RecordCheckResult("EDUCATION", CheckResult.Negative, Now);

        Assert.True(again.IsFailure);
        Assert.Equal(ErrorCodes.ResultImmutable, again.Error!.Code);
        Assert.Equal(CheckResult.Positive, file.Checks.First(c => c.CheckCode == "EDUCATION").Result);
    }

    [Fact]
    public void Reporting_a_result_for_an_unknown_check_is_a_not_found_error()
    {
        var file = CaseFile.Submit("FY-260302-00003", "applicant-3", "Alan Turing", "alan@example.com", null, Now);

        var result = file.RecordCheckResult("EDUCATION", CheckResult.Positive, Now);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.NotFound, result.Error!.Code);
    }

    [Fact]
    public void An_mrl_gap_keeps_the_check_open_and_projects_the_reason()
    {
        var file = Active();

        Assert.True(file.RecordCheckMlrGap("CERTIFICATION", "Certificate not legible", Now).IsSuccess);

        var check = file.Checks.First(c => c.CheckCode == "CERTIFICATION");

        Assert.False(check.IsTerminal);
        Assert.Equal(SpokeStatusId.MlrGap, check.Status);
        Assert.Equal("Certificate not legible", check.MlrGapReason);
        Assert.Contains(file.PendingEvents, e => e.EventType == EventTypes.CaseSpokeUpdated);
    }

    private static void Complete(CaseFile file, CheckResult result)
    {
        foreach (var checkCode in new[] { "EDUCATION", "EMPLOYMENT", "CERTIFICATION" })
        {
            Assert.True(file.RecordCheckResult(checkCode, result, Now).IsSuccess);
        }
    }
}
