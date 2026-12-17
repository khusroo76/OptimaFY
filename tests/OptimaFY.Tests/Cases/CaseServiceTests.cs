using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OptimaFY.CaseEngine.Application;
using OptimaFY.CaseEngine.Cases;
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

    /// <summary>Stands in for OptimumCore's client configuration read.</summary>
    private sealed class StubConfigurations : IClientConfigurationSource
    {
        private readonly ClientConfigurationLookup _lookup;

        public StubConfigurations(ClientConfigurationLookup? lookup = null) =>
            _lookup = lookup ?? ClientConfigurationLookup.NotFound("No client master in this test.");

        public Task<ClientConfigurationLookup> LookupAsync(
            string clientCode,
            CancellationToken cancellationToken) => Task.FromResult(_lookup);
    }

    private static ClientConfigurationLookup ReadyClient(
        string clientCode = "ACM001",
        params (string Code, int Version)[] checks) =>
        ClientConfigurationLookup.Found(new ClientConfiguration(
            clientCode,
            IsActive: true,
            IsReady: true,
            Missing: [],
            Caseflow: new AdoptedCaseflow("optimafy-case-lifecycle", 2, "fp-workflow-2"),
            Checks: (checks.Length == 0 ? [("EDUCATION", 1), ("EMPLOYMENT", 1)] : checks)
                .Select(check => new AdoptedCheck(check.Code, check.Version, $"fp-{check.Code}-{check.Version}"))
                .ToArray()));

    private static (CaseService Service, CaseDbContext Db) Create(
        string? directoryAgent = "agent-7",
        ClientConfigurationLookup? configuration = null)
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
            new StubConfigurations(configuration),
            Options.Create(new AssignmentOptions { AutoAssign = true, DefaultAgentId = "agent-fallback" }),
            NullLogger<CaseService>.Instance);

        return (service, db);
    }

    private static SubmitCaseRequest Request(string? customerId = null) =>
        new("applicant-42", "Katherine Johnson", "katherine@example.com", "Katherine Johnson",
            CustomerId: customerId);

    [Fact]
    public async Task Submit_persists_the_case_assigns_the_owner_and_writes_the_outbox()
    {
        var (service, db) = Create();

        var result = await service.SubmitAsync(Request());

        Assert.True(result.IsSuccess, result.Error?.Message);

        var response = result.Value;
        Assert.StartsWith("032026-GEN-", response.ReferenceNumber);
        Assert.Equal("agent-7", response.OwnerAgentId);
        Assert.Equal(CaseStage.Submitted, response.Stage);

        var stored = await db.Cases.Include(file => file.Checks).SingleAsync();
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
    public async Task Activation_persists_the_checks_and_the_check_commands()
    {
        var (service, db) = Create();
        var submitted = await service.SubmitAsync(Request());

        var activated = await service.TransitionAsync(
            submitted.Value.Id, CaseTransitionTrigger.Activate, null, CaseActor.System);

        Assert.True(activated.IsSuccess, activated.Error?.Message);
        Assert.Equal(CaseStage.InProgress, activated.Value.Stage);
        Assert.Equal(3, activated.Value.Checks.Count);

        Assert.Equal(3, db.OutboxMessages.Count(message => message.Topic == Topics.SpokeCommands));
    }

    [Fact]
    public async Task Check_results_drive_the_aggregation_to_negative()
    {
        var (service, _) = Create();
        var submitted = await service.SubmitAsync(Request());
        await service.TransitionAsync(submitted.Value.Id, CaseTransitionTrigger.Activate, null, CaseActor.System);

        await service.RecordCheckResultAsync(submitted.Value.Id, "EDUCATION", CheckResult.Positive);
        await service.RecordCheckResultAsync(submitted.Value.Id, "EMPLOYMENT", CheckResult.Negative);
        var final = await service.RecordCheckResultAsync(
            submitted.Value.Id, "CERTIFICATION", CheckResult.Positive);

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
    public async Task Reference_numbers_increase_per_year_and_carry_the_customer_short_name()
    {
        var (service, _) = Create();

        var first = await service.SubmitAsync(Request());
        var second = await service.SubmitAsync(Request(customerId: "ACM001"));

        Assert.Equal("032026-GEN-000001", first.Value.ReferenceNumber);
        Assert.Equal("032026-ACM001-000002", second.Value.ReferenceNumber);
    }

    [Fact]
    public async Task The_reference_counter_resets_on_a_new_calendar_year()
    {
        var clock = new FixedSystemClock(Now);
        var options = new DbContextOptionsBuilder<CaseDbContext>()
            .UseInMemoryDatabase($"case-engine-{Guid.NewGuid():N}")
            .Options;
        var service = new CaseService(
            new CaseDbContext(options),
            clock,
            SystemCurrentUser.Instance,
            new NoOpWorkflowOrchestrator(),
            new StubDirectory("agent-7"),
            new StubConfigurations(),
            Options.Create(new AssignmentOptions { AutoAssign = true }),
            NullLogger<CaseService>.Instance);

        var first = await service.SubmitAsync(Request());

        clock.UtcNow = new DateTimeOffset(2027, 1, 2, 9, 0, 0, TimeSpan.Zero);

        var second = await service.SubmitAsync(Request());

        Assert.Equal("032026-GEN-000001", first.Value.ReferenceNumber);
        Assert.Equal("012027-GEN-000001", second.Value.ReferenceNumber);
    }

    [Fact]
    public async Task Activation_pins_the_configuration_and_dispatches_only_the_adopted_checks()
    {
        var (service, db) = Create(configuration: ReadyClient(checks: [("EDUCATION", 3), ("EMPLOYMENT", 1)]));
        var submitted = await service.SubmitAsync(Request(customerId: "ACM001"));

        var activated = await service.TransitionAsync(
            submitted.Value.Id, CaseTransitionTrigger.Activate, null, CaseActor.System);

        Assert.True(activated.IsSuccess, activated.Error?.Message);

        // Two adopted checks, not the platform's three defaults.
        Assert.Equal(2, activated.Value.Checks.Count);
        Assert.Equal(2, db.OutboxMessages.Count(message => message.Topic == Topics.SpokeCommands));

        Assert.Equal("optimafy-case-lifecycle", activated.Value.ConfigurationDefinitionId);
        Assert.Equal(2, activated.Value.ConfigurationVersion);
        Assert.Equal("fp-workflow-2", activated.Value.ConfigurationFingerprint);
        Assert.NotNull(activated.Value.ConfigurationPinnedAt);
        Assert.Equal(["EDUCATION", "EMPLOYMENT"], activated.Value.ConfigurationCheckCodes);

        var stored = await db.Cases.SingleAsync(file => file.Id == submitted.Value.Id);
        Assert.True(stored.IsConfigurationPinned);
        Assert.Equal("fp-EDUCATION-3", stored.Configuration!.Checks[0].Fingerprint);
    }

    [Fact]
    public async Task A_newer_configuration_cannot_move_a_case_that_is_already_running()
    {
        var (service, db) = Create(configuration: ReadyClient(checks: [("EDUCATION", 1)]));
        var submitted = await service.SubmitAsync(Request(customerId: "ACM001"));

        await service.TransitionAsync(submitted.Value.Id, CaseTransitionTrigger.Activate, null, CaseActor.System);

        var file = await db.Cases.Include(item => item.Checks).SingleAsync();
        var pinned = new CaseConfigurationSnapshot(
            "ACM001", "optimafy-case-lifecycle", 9, "fp-workflow-9",
            [new CaseCheckSnapshot("EDUCATION", 9, "fp-EDUCATION-9")], Now.AddDays(1));

        file.PinConfiguration(pinned, Now.AddDays(1));

        Assert.Equal(2, file.ConfigurationVersion);
        Assert.Equal("fp-EDUCATION-1", file.Configuration!.Checks[0].Fingerprint);
    }

    [Fact]
    public async Task Activation_refuses_a_client_that_is_not_ready()
    {
        var (service, db) = Create(configuration: ClientConfigurationLookup.Found(new ClientConfiguration(
            "ACM001", IsActive: true, IsReady: false, Missing: ["checks"], Caseflow: null, Checks: [])));

        var submitted = await service.SubmitAsync(Request(customerId: "ACM001"));

        var activated = await service.TransitionAsync(
            submitted.Value.Id, CaseTransitionTrigger.Activate, null, CaseActor.System);

        Assert.True(activated.IsFailure);
        Assert.Equal(ErrorCodes.ClientNotReady, activated.Error!.Code);
        Assert.Equal(CaseStage.Submitted, (await db.Cases.SingleAsync()).Stage);
    }

    [Fact]
    public async Task Activation_refuses_a_deactivated_client()
    {
        var (service, _) = Create(configuration: ClientConfigurationLookup.Found(new ClientConfiguration(
            "ACM001", IsActive: false, IsReady: false, Missing: ["client-inactive"], Caseflow: null, Checks: [])));

        var submitted = await service.SubmitAsync(Request(customerId: "ACM001"));

        var activated = await service.TransitionAsync(
            submitted.Value.Id, CaseTransitionTrigger.Activate, null, CaseActor.System);

        Assert.True(activated.IsFailure);
        Assert.Equal(ErrorCodes.ClientInactive, activated.Error!.Code);
    }

    [Fact]
    public async Task Activation_fails_closed_when_the_client_master_cannot_be_read()
    {
        var (service, _) = Create(
            configuration: ClientConfigurationLookup.Unavailable("OptimumCore is down."));

        var submitted = await service.SubmitAsync(Request(customerId: "ACM001"));

        var activated = await service.TransitionAsync(
            submitted.Value.Id, CaseTransitionTrigger.Activate, null, CaseActor.System);

        Assert.True(activated.IsFailure);
        Assert.Equal(ErrorCodes.DependencyUnavailable, activated.Error!.Code);
    }

    [Fact]
    public async Task A_case_without_a_client_keeps_running_the_platform_defaults()
    {
        var (service, _) = Create(configuration: ReadyClient());

        var submitted = await service.SubmitAsync(Request());
        var activated = await service.TransitionAsync(
            submitted.Value.Id, CaseTransitionTrigger.Activate, null, CaseActor.System);

        Assert.True(activated.IsSuccess, activated.Error?.Message);
        Assert.Equal(3, activated.Value.Checks.Count);
        Assert.Null(activated.Value.ConfigurationDefinitionId);
    }

    [Fact]
    public async Task Deactivating_a_client_cancels_the_cases_it_had_in_flight()
    {
        var (service, db) = Create(configuration: ReadyClient());

        var first = await service.SubmitAsync(Request(customerId: "ACM001"));
        var second = await service.SubmitAsync(Request(customerId: "ACM001"));

        await service.TransitionAsync(first.Value.Id, CaseTransitionTrigger.Activate, null, CaseActor.System);
        await service.TransitionAsync(second.Value.Id, CaseTransitionTrigger.Activate, null, CaseActor.System);

        var inFlight = await service.GetInFlightAsync(new InFlightCaseQuery(ClientCode: "acm001"));

        Assert.Equal(2, inFlight.Count);

        var cancelled = await service.DeactivateClientAsync("ACM001", "Client ACM001 was deactivated.", default);

        Assert.True(cancelled.IsSuccess, cancelled.Error?.Message);
        Assert.Equal(2, cancelled.Value.Cancelled);

        var stages = await db.Cases.Select(file => file.Stage).ToArrayAsync();

        Assert.All(stages, stage => Assert.Equal(CaseStage.Cancelled, stage));

        var remaining = await service.GetInFlightAsync(new InFlightCaseQuery(ClientCode: "ACM001"));

        Assert.Equal(0, remaining.Count);
        Assert.Contains(db.OutboxMessages, message => message.EventType == EventTypes.CaseCancelled);
    }

    [Fact]
    public async Task In_flight_counting_matches_a_pinned_case_only_on_its_own_configuration()
    {
        var (service, _) = Create(configuration: ReadyClient(checks: [("EDUCATION", 1)]));

        var submitted = await service.SubmitAsync(Request(customerId: "ACM001"));

        await service.TransitionAsync(submitted.Value.Id, CaseTransitionTrigger.Activate, null, CaseActor.System);

        Assert.Equal(1, (await service.GetInFlightAsync(
            new InFlightCaseQuery(DefinitionId: "optimafy-case-lifecycle"))).Count);

        Assert.Equal(1, (await service.GetInFlightAsync(
            new InFlightCaseQuery(CheckCode: "education"))).Count);

        Assert.Equal(0, (await service.GetInFlightAsync(
            new InFlightCaseQuery(DefinitionId: "some-other-definition"))).Count);

        Assert.Equal(0, (await service.GetInFlightAsync(
            new InFlightCaseQuery(CheckCode: "CERTIFICATION"))).Count);
    }

    [Fact]
    public async Task An_unpinned_case_blocks_every_definition_because_it_cannot_prove_what_it_runs()
    {
        var (service, _) = Create();

        var submitted = await service.SubmitAsync(Request());

        await service.TransitionAsync(submitted.Value.Id, CaseTransitionTrigger.Activate, null, CaseActor.System);

        Assert.Equal(1, (await service.GetInFlightAsync(
            new InFlightCaseQuery(DefinitionId: "some-other-definition"))).Count);

        Assert.Equal(1, (await service.GetInFlightAsync(
            new InFlightCaseQuery(CheckCode: "CERTIFICATION"))).Count);
    }

    [Fact]
    public async Task The_client_case_counts_report_every_case_and_the_ones_still_in_flight()
    {
        var (service, _) = Create(configuration: ReadyClient());

        var first = await service.SubmitAsync(Request(customerId: "ACM001"));
        var second = await service.SubmitAsync(Request(customerId: "ACM001"));
        await service.SubmitAsync(Request(customerId: "OTHER1"));

        await service.TransitionAsync(first.Value.Id, CaseTransitionTrigger.Activate, null, CaseActor.System);
        await service.TransitionAsync(second.Value.Id, CaseTransitionTrigger.Activate, null, CaseActor.System);

        // The client code is matched without regard to case, the same fold the in-flight read applies.
        var open = await service.GetClientCaseCountsAsync("acm001");

        Assert.Equal(2, open.Total);
        Assert.Equal(2, open.InFlight);

        var deactivated = await service.DeactivateClientAsync(
            "ACM001", "Client ACM001 was deactivated.", default);

        Assert.True(deactivated.IsSuccess, deactivated.Error?.Message);

        // A cancelled case still exists, so it stays in the total and leaves only the in-flight count.
        var afterDeactivation = await service.GetClientCaseCountsAsync("ACM001");

        Assert.Equal(2, afterDeactivation.Total);
        Assert.Equal(0, afterDeactivation.InFlight);

        await service.SubmitAsync(Request(customerId: "ACM001"));

        var reopened = await service.GetClientCaseCountsAsync("ACM001");

        Assert.Equal(3, reopened.Total);
        Assert.Equal(1, reopened.InFlight);

        var unknown = await service.GetClientCaseCountsAsync("NOPE");

        Assert.Equal(0, unknown.Total);
        Assert.Equal(0, unknown.InFlight);
    }
}
