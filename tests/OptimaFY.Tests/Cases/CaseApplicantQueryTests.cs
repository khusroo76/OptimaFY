using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OptimaFY.CaseEngine.Application;
using OptimaFY.CaseEngine.Clients;
using OptimaFY.CaseEngine.Contracts;
using OptimaFY.CaseEngine.Persistence;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.Core.Workflows;
using Xunit;

namespace OptimaFY.Tests.Cases;

/// <summary>
/// The applicant's own read: one applicant's cases, newest first, and nothing else. The filter is the only thing
/// keeping one applicant out of another's list, so an empty id answers an empty list rather than everything.
/// </summary>
public sealed class CaseApplicantQueryTests
{
    private static readonly DateTimeOffset Now = new(2026, 4, 8, 10, 0, 0, TimeSpan.Zero);

    private sealed class StubAgents : IAgentDirectoryClient
    {
        public Task<string?> SelectAgentAsync(string role, CancellationToken cancellationToken) =>
            Task.FromResult<string?>("agent-7");
    }

    private sealed class StubConfigurations : IClientConfigurationSource
    {
        public Task<ClientConfigurationLookup> LookupAsync(
            string clientCode,
            CancellationToken cancellationToken) =>
            Task.FromResult(ClientConfigurationLookup.Found(new ClientConfiguration(
                clientCode,
                IsActive: true,
                IsReady: true,
                Missing: [],
                Caseflow: new AdoptedCaseflow("optimafy-case-lifecycle", 3, "fp-workflow-3"),
                Checks: [])));
    }

    private static (CaseService Service, FixedSystemClock Clock) Create()
    {
        var options = new DbContextOptionsBuilder<CaseDbContext>()
            .UseInMemoryDatabase($"case-applicant-{Guid.NewGuid():N}")
            .Options;

        var clock = new FixedSystemClock(Now);

        var service = new CaseService(
            new CaseDbContext(options),
            clock,
            SystemCurrentUser.Instance,
            new NoOpWorkflowOrchestrator(),
            new StubAgents(),
            new StubConfigurations(),
            Options.Create(new AssignmentOptions { AutoAssign = false }),
            NullLogger<CaseService>.Instance);

        return (service, clock);
    }

    private static SubmitCaseRequest Request(string applicantId) =>
        new(applicantId, "Sara Ali", "sara@example.com", CustomerId: "ACM001");

    [Fact]
    public async Task Cases_are_listed_for_one_applicant_only_newest_first()
    {
        var (service, clock) = Create();

        var first = await service.SubmitAsync(Request("applicant-a"));

        Assert.True(first.IsSuccess, first.Error?.Message);

        clock.Advance(TimeSpan.FromMinutes(5));

        var second = await service.SubmitAsync(Request("applicant-a"));

        Assert.True(second.IsSuccess, second.Error?.Message);

        var other = await service.SubmitAsync(Request("applicant-b"));

        Assert.True(other.IsSuccess, other.Error?.Message);

        var result = await service.GetForApplicantAsync("applicant-a");

        Assert.Equal("applicant-a", result.ApplicantId);
        Assert.Equal(2, result.Count);
        Assert.Equal(
            [second.Value.ReferenceNumber, first.Value.ReferenceNumber],
            result.Cases.Select(item => item.ReferenceNumber).ToArray());
        Assert.All(result.Cases, item => Assert.Equal("ACM001", item.ClientCode));
        Assert.Equal(Now.AddMinutes(5), result.Cases[0].SubmittedAt);
        Assert.Equal(Now, result.Cases[1].SubmittedAt);
    }

    [Fact]
    public async Task An_empty_applicant_id_answers_an_empty_list()
    {
        var (service, _) = Create();

        await service.SubmitAsync(Request("applicant-a"));

        var result = await service.GetForApplicantAsync("  ");

        Assert.Equal(0, result.Count);
        Assert.Empty(result.Cases);
    }

    [Fact]
    public async Task An_applicant_with_no_cases_gets_an_empty_answer()
    {
        var (service, _) = Create();

        await service.SubmitAsync(Request("applicant-a"));

        var result = await service.GetForApplicantAsync("applicant-elsewhere");

        Assert.Equal(0, result.Count);
    }
}
