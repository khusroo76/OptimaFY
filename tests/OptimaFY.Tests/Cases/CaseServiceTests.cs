using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OptimaFY.CaseEngine.Application;
using OptimaFY.CaseEngine.Clients;
using OptimaFY.CaseEngine.Contracts;
using OptimaFY.CaseEngine.Persistence;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Domain.Spokes;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.Core.Workflows;
using Xunit;

namespace OptimaFY.Tests.Cases;

/// <summary>
/// Exercises the application service against the real EF model (in-memory provider), which also
/// proves the aggregate maps: owned spoke checks, enum conversions and the outbox enqueue.
/// </summary>
public sealed class CaseServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);

    private sealed class StubDirectory : IAgentDirectoryClient
    {
        private readonly string? _agentId;

        public StubDirectory(string? agentId) => _agentId = agentId;

        public Task<string?> SelectAgentAsync(string role, CancellationToken cancellationToken) =>
            Task.FromResult(_agentId);
    }

    private static (CaseService Service, CaseDbContext Db) Create(string? directoryAgent = "agent-7")
    {
        var options = new DbContextOptionsBuilder<CaseDbContext>()
            .UseInMemoryDatabase($"case-engine-{Guid.NewGuid():N}")
            .Options;

        var db = new CaseDbContext(options);

        var service = new CaseService(
            db,
            new FixedSystemClock(Now),
            SystemCurrentUser.Instance,
            new NoOpWorkflowOrchestrator(),
            new StubDirectory(directoryAgent),
            Options.Create(new AssignmentOptions { AutoAssign = true, DefaultAgentId = "agent-fallback" }),
            NullLogger<CaseService>.Instance);

        return (service, db);
    }

    private static SubmitCaseRequest Request() =>
        new("applicant-42", "Katherine Johnson", "katherine@example.com", "Katherine Johnson");

    [Fact]
    public async Task Submit_persists_the_case_assigns_the_owner_and_writes_the_outbox()
    {
        var (service, db) = Create();

        var result = await service.SubmitAsync(Request());

        Assert.True(result.IsSuccess, result.Error?.Message);

        var response = result.Value;
        Assert.StartsWith("FY-260302-", response.ReferenceNumber);
        Assert.Equal("agent-7", response.OwnerAgentId);
        Assert.Equal(CaseStage.Submitted, response.Stage);

        var stored = await db.Cases.Include(file => file.SpokeChecks).SingleAsync();
        Assert.Equal(response.Id, stored.Id);
        Assert.Equal(2, db.OutboxMessages.Count()); // case.submitted + case.assigned
    }

    [Fact]
    public async Task Falls_back_to_the_configured_agent_when_identity_is_unreachable()
    {
        var (service, _) = Create(directoryAgent: null);

        var result = await service.SubmitAsync(Request());

        Assert.True(result.IsSuccess);
        Assert.Equal("agent-fallback", result.Value.OwnerAgentId);
    }

    [Fact]
    public async Task Activation_persists_the_three_checks_and_the_spoke_commands()
    {
        var (service, db) = Create();
        var submitted = await service.SubmitAsync(Request());

        var activated = await service.TransitionAsync(
            submitted.Value.Id, CaseTransitionTrigger.Activate, null, CaseActor.System);

        Assert.True(activated.IsSuccess, activated.Error?.Message);
        Assert.Equal(CaseStage.InProgress, activated.Value.Stage);
        Assert.Equal(3, activated.Value.SpokeChecks.Count);

        Assert.Equal(3, db.OutboxMessages.Count(message => message.Topic == Topics.SpokeCommands));
    }

    [Fact]
    public async Task Spoke_results_drive_the_aggregation_to_negative()
    {
        var (service, _) = Create();
        var submitted = await service.SubmitAsync(Request());
        await service.TransitionAsync(submitted.Value.Id, CaseTransitionTrigger.Activate, null, CaseActor.System);

        await service.RecordSpokeResultAsync(submitted.Value.Id, SpokeType.Education, CheckResult.Positive);
        await service.RecordSpokeResultAsync(submitted.Value.Id, SpokeType.Employment, CheckResult.Negative);
        var final = await service.RecordSpokeResultAsync(
            submitted.Value.Id, SpokeType.Certification, CheckResult.Positive);

        Assert.True(final.IsSuccess, final.Error?.Message);
        Assert.Equal(CaseReportOutcome.Negative, final.Value.ReportOutcome);
        Assert.Equal(CaseStatusId.Aggregated, final.Value.Status);
    }

    [Fact]
    public async Task The_api_cannot_close_a_case_before_its_checks_report()
    {
        var (service, _) = Create();
        var submitted = await service.SubmitAsync(Request());
        await service.TransitionAsync(submitted.Value.Id, CaseTransitionTrigger.Activate, null, CaseActor.System);

        var closed = await service.TransitionAsync(
            submitted.Value.Id, CaseTransitionTrigger.MarkSufficient, null, CaseActor.ValidationAgent);

        Assert.True(closed.IsFailure);
        Assert.Equal(ErrorCodes.ChecksNotTerminal, closed.Error!.Code);
    }

    [Fact]
    public async Task Unknown_cases_are_reported_as_not_found()
    {
        var (service, _) = Create();

        var result = await service.GetAsync(Guid.NewGuid());

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.NotFound, result.Error!.Code);
    }

    [Fact]
    public async Task Reference_numbers_increase_per_day()
    {
        var (service, _) = Create();

        var first = await service.SubmitAsync(Request());
        var second = await service.SubmitAsync(Request());

        Assert.Equal("FY-260302-00001", first.Value.ReferenceNumber);
        Assert.Equal("FY-260302-00002", second.Value.ReferenceNumber);
    }
}
