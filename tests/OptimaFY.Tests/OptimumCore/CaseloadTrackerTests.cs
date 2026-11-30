using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The caseload ledger: assignment opens a case, reassignment moves it, finalisation closes it, and
/// the counter on the roster is always recomputed from the open rows rather than incremented.
/// </summary>
public sealed class CaseloadTrackerTests
{
    private static async Task<Guid> RegisterAsync(IServiceProvider services, string employeeCode)
    {
        var result = await services.GetRequiredService<UserAdmin>().RegisterAsync(new RegisterUserRequest(
            employeeCode, $"{employeeCode.ToLowerInvariant()}@optimafy.local", employeeCode, "HQ",
            [Roles.ValidationAgent]));

        Assert.True(result.IsSuccess, result.Error?.Message);

        return result.Value.Id;
    }

    private static Task<int> CaseloadAsync(IServiceProvider services, Guid agentId) =>
        services.GetRequiredService<OptimumCoreDbContext>().Agents
            .Where(agent => agent.Id == agentId)
            .Select(agent => agent.OpenCaseload)
            .SingleAsync();

    [Fact]
    public async Task Assignment_opens_a_case()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var caseId = Guid.NewGuid();

        var (agentId, caseload) = await harness.WriteAsync(async services =>
        {
            var agentId = await RegisterAsync(services, "EMP-7001");

            await services.GetRequiredService<CaseloadTracker>()
                .AssignAsync(caseId, null, agentId.ToString(), OptimumCoreHarness.Now);

            return (agentId, await CaseloadAsync(services, agentId));
        });

        Assert.Equal(1, caseload);

        var entry = await harness.ReadAsync(services =>
            services.GetRequiredService<OptimumCoreDbContext>().CaseloadEntries.SingleAsync(
                item => item.CaseId == caseId));

        Assert.Equal(agentId.ToString(), entry.AgentId);
        Assert.True(entry.IsOpen);
    }

    [Fact]
    public async Task Reassignment_moves_the_case_between_agents()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var caseId = Guid.NewGuid();

        var (first, second, firstCaseload, secondCaseload) = await harness.WriteAsync(async services =>
        {
            var tracker = services.GetRequiredService<CaseloadTracker>();
            var first = await RegisterAsync(services, "EMP-7101");
            var second = await RegisterAsync(services, "EMP-7202");

            await tracker.AssignAsync(caseId, null, first.ToString(), OptimumCoreHarness.Now);
            await tracker.AssignAsync(caseId, first.ToString(), second.ToString(), OptimumCoreHarness.Now);

            return (first, second, await CaseloadAsync(services, first), await CaseloadAsync(services, second));
        });

        Assert.Equal(0, firstCaseload);
        Assert.Equal(1, secondCaseload);

        var entry = await harness.ReadAsync(services =>
            services.GetRequiredService<OptimumCoreDbContext>().CaseloadEntries
                .SingleAsync(item => item.CaseId == caseId));

        Assert.Equal(second.ToString(), entry.AgentId);
    }

    [Fact]
    public async Task Closing_a_case_frees_the_slot()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var caseId = Guid.NewGuid();

        var caseload = await harness.WriteAsync(async services =>
        {
            var tracker = services.GetRequiredService<CaseloadTracker>();
            var agentId = await RegisterAsync(services, "EMP-7303");

            await tracker.AssignAsync(caseId, null, agentId.ToString(), OptimumCoreHarness.Now);
            await tracker.CloseAsync(caseId, OptimumCoreHarness.Now);

            return await CaseloadAsync(services, agentId);
        });

        Assert.Equal(0, caseload);
    }

    [Fact]
    public async Task Unknown_agent_ids_are_ignored_and_a_full_recount_restores_the_totals()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var caseload = await harness.WriteAsync(async services =>
        {
            var tracker = services.GetRequiredService<CaseloadTracker>();
            var agentId = await RegisterAsync(services, "EMP-7404");

            await tracker.AssignAsync(Guid.NewGuid(), null, "agent.unassigned", OptimumCoreHarness.Now);
            await tracker.AssignAsync(Guid.NewGuid(), null, agentId.ToString(), OptimumCoreHarness.Now);

            Assert.Equal(1, await CaseloadAsync(services, agentId));

            var db = services.GetRequiredService<OptimumCoreDbContext>();
            var agent = await db.Agents.SingleAsync(item => item.Id == agentId);

            agent.SetOpenCaseload(99);
            await db.SaveChangesAsync();

            await tracker.RecomputeAllAsync();

            return await CaseloadAsync(services, agentId);
        });

        Assert.Equal(1, caseload);
    }

    [Fact]
    public async Task A_page_of_the_roster_carries_the_recomputed_caseload()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var page = await harness.WriteAsync(async services =>
        {
            var tracker = services.GetRequiredService<CaseloadTracker>();
            var agentId = await RegisterAsync(services, "EMP-7505");

            await tracker.AssignAsync(Guid.NewGuid(), null, agentId.ToString(), OptimumCoreHarness.Now);

            return await services.GetRequiredService<UserAdmin>()
                .ListAsync(null, Roles.ValidationAgent, null, false, new PageRequest(1, 10));
        });

        Assert.Equal(1, Assert.Single(page.Items).OpenCaseload);
    }
}
