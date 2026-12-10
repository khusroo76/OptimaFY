using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Domain;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// H14-H16 / U6'-U7: a person sits in one office but works in 1..N teams, each membership carries its own
/// hierarchy role and reporting edge, and the reporting line stays acyclic and inside the team.
/// </summary>
public sealed class TeamMembershipTests
{
    private const string ValidationTeam = "Validation";

    /// <summary>Seats an agent in the chain's office so it can join that office's teams.</summary>
    private static async Task<Agent> SeatAsync(OptimumCoreHarness harness, string code, Guid officeId)
    {
        var agent = await harness.SeedAgentAsync(code, [Roles.ValidationAgent]);

        await harness.WriteAsync(async services =>
        {
            var seated = await services.GetRequiredService<UserAdmin>().AssignOrgUnitAsync(agent.Id, officeId);

            Assert.True(seated.IsSuccess, seated.Error?.Message);
        });

        return agent;
    }

    [Fact]
    public async Task A_member_can_hold_a_different_role_in_each_team()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var chain = await harness.ChainAsync();
        var office = chain[2];
        var team = chain[3];

        var agent = await SeatAsync(harness, "EMP-8001", office.Id);

        var manager = await SeatAsync(harness, "EMP-8002", office.Id);

        // The manager leads the team before anyone reports to them.
        var seed = await harness.WriteAsync(services => services.GetRequiredService<TeamAdmin>()
            .SetTeamsAsync(manager.Id, [new TeamAssignment(team.Id, TeamRoles.TeamLead)]));

        Assert.True(seed.IsSuccess, seed.Error?.Message);

        var joined = await harness.WriteAsync(services => services.GetRequiredService<TeamAdmin>()
            .SetTeamsAsync(
                agent.Id,
                [
                    new TeamAssignment(team.Id, TeamRoles.Agent, manager.Id, IsPrimary: true),
                ]));

        Assert.True(joined.IsSuccess, joined.Error?.Message);

        var membership = Assert.Single(joined.Value);

        Assert.Equal(team.Code, membership.TeamCode);
        Assert.Equal(TeamRoles.Agent, membership.TeamRole);
        Assert.Equal(manager.Id, membership.ReportsToAgentId);
        Assert.Equal("User EMP-8002", membership.ReportsToName);
        Assert.True(membership.IsPrimary);
    }

    [Fact]
    public async Task Membership_is_replace_all()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var chain = await harness.ChainAsync();
        var office = chain[2];
        var validation = chain[3];

        var verification = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>()
                .CreateAsync(new CreateOrgUnitRequest("VER", "Verification", office.Id)));

        Assert.True(verification.IsSuccess, verification.Error?.Message);

        var agent = await SeatAsync(harness, "EMP-8101", office.Id);

        await harness.WriteAsync(services => services.GetRequiredService<TeamAdmin>()
            .SetTeamsAsync(agent.Id, [new TeamAssignment(validation.Id, TeamRoles.Agent)]));

        var replaced = await harness.WriteAsync(services => services.GetRequiredService<TeamAdmin>()
            .SetTeamsAsync(
                agent.Id,
                [
                    new TeamAssignment(validation.Id, TeamRoles.Agent),
                    new TeamAssignment(verification.Value.Id, TeamRoles.SeniorAgent),
                ]));

        Assert.True(replaced.IsSuccess, replaced.Error?.Message);
        Assert.Equal(2, replaced.Value.Count);

        var shrunk = await harness.WriteAsync(services => services.GetRequiredService<TeamAdmin>()
            .SetTeamsAsync(agent.Id, [new TeamAssignment(verification.Value.Id, TeamRoles.SeniorAgent)]));

        Assert.True(shrunk.IsSuccess, shrunk.Error?.Message);

        var only = Assert.Single(shrunk.Value);

        Assert.Equal(verification.Value.Id, only.TeamId);
        Assert.Equal(TeamRoles.SeniorAgent, only.TeamRole);
        Assert.True(only.IsPrimary);
    }

    [Fact]
    public async Task A_member_must_belong_to_at_least_one_team()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var chain = await harness.ChainAsync();
        var agent = await SeatAsync(harness, "EMP-8201", chain[2].Id);

        var result = await harness.WriteAsync(services => services.GetRequiredService<TeamAdmin>()
            .SetTeamsAsync(agent.Id, []));

        Assert.Equal(ErrorCodes.TeamMembershipRequired, result.Error!.Code);
    }

    [Fact]
    public async Task Only_a_team_can_be_joined()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var chain = await harness.ChainAsync();
        var office = chain[2];
        var agent = await SeatAsync(harness, "EMP-8301", office.Id);

        var result = await harness.WriteAsync(services => services.GetRequiredService<TeamAdmin>()
            .SetTeamsAsync(agent.Id, [new TeamAssignment(office.Id, TeamRoles.Agent)]));

        Assert.Equal(ErrorCodes.OrgUnitLevelInvalid, result.Error!.Code);
    }

    [Fact]
    public async Task A_team_from_another_office_is_refused()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var chain = await harness.ChainAsync();
        var office = chain[2];

        var agent = await SeatAsync(harness, "EMP-8401", office.Id);

        var second = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>()
                .CreateAsync(new CreateOrgUnitRequest("AE", "United Arab Emirates", chain[1].Id,
                    new UnitCalendarRequest(
                        "AE",
                        "Dubai",
                        ["monday", "tuesday", "wednesday", "thursday", "friday"],
                        new TimeOnly(9, 0),
                        new TimeOnly(18, 0),
                        240))));

        Assert.True(second.IsSuccess, second.Error?.Message);

        var foreign = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>()
                .CreateAsync(new CreateOrgUnitRequest("DATA-AE", "Data Entry", second.Value.Id)));

        Assert.True(foreign.IsSuccess, foreign.Error?.Message);

        var result = await harness.WriteAsync(services => services.GetRequiredService<TeamAdmin>()
            .SetTeamsAsync(agent.Id, [new TeamAssignment(foreign.Value.Id, TeamRoles.Agent)]));

        Assert.Equal(ErrorCodes.TeamNotInAgentUnit, result.Error!.Code);
    }

    [Fact]
    public async Task An_unknown_hierarchy_role_is_refused()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var chain = await harness.ChainAsync();
        var agent = await SeatAsync(harness, "EMP-8501", chain[2].Id);

        var result = await harness.WriteAsync(services => services.GetRequiredService<TeamAdmin>()
            .SetTeamsAsync(agent.Id, [new TeamAssignment(chain[3].Id, "supervisor")]));

        Assert.Equal(ErrorCodes.TeamRoleInvalid, result.Error!.Code);
    }

    [Fact]
    public async Task A_member_cannot_report_to_themselves()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var chain = await harness.ChainAsync();
        var team = chain[3];
        var agent = await SeatAsync(harness, "EMP-8601", chain[2].Id);

        var result = await harness.WriteAsync(services => services.GetRequiredService<TeamAdmin>()
            .SetTeamsAsync(agent.Id, [new TeamAssignment(team.Id, TeamRoles.TeamLead, agent.Id)]));

        Assert.Equal(ErrorCodes.TeamReportsToInvalid, result.Error!.Code);
    }

    [Fact]
    public async Task The_reporting_line_must_point_at_a_colleague_in_the_same_team()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var chain = await harness.ChainAsync();
        var office = chain[2];
        var validation = chain[3];

        var agent = await SeatAsync(harness, "EMP-8701", office.Id);
        var outsider = await SeatAsync(harness, "EMP-8702", office.Id);

        var result = await harness.WriteAsync(services => services.GetRequiredService<TeamAdmin>()
            .SetTeamsAsync(agent.Id, [new TeamAssignment(validation.Id, TeamRoles.Agent, outsider.Id)]));

        Assert.Equal(ErrorCodes.TeamReportsToInvalid, result.Error!.Code);
    }

    [Fact]
    public async Task A_reporting_cycle_is_refused()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var chain = await harness.ChainAsync();
        var office = chain[2];
        var team = chain[3];

        var lead = await SeatAsync(harness, "EMP-8801", office.Id);
        var agent = await SeatAsync(harness, "EMP-8802", office.Id);

        await harness.WriteAsync(services => services.GetRequiredService<TeamAdmin>()
            .SetTeamsAsync(lead.Id, [new TeamAssignment(team.Id, TeamRoles.TeamLead)]));

        await harness.WriteAsync(services => services.GetRequiredService<TeamAdmin>()
            .SetTeamsAsync(agent.Id, [new TeamAssignment(team.Id, TeamRoles.Agent, lead.Id)]));

        // The agent reports to the lead, so the lead cannot start reporting back to the agent.
        var closing = await harness.WriteAsync(services => services.GetRequiredService<TeamAdmin>()
            .SetTeamsAsync(lead.Id, [new TeamAssignment(team.Id, TeamRoles.TeamLead, agent.Id)]));

        Assert.Equal(ErrorCodes.TeamCycle, closing.Error!.Code);
    }

    [Fact]
    public async Task A_team_with_members_cannot_be_deactivated()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var chain = await harness.ChainAsync();
        var office = chain[2];
        var team = chain[3];

        var agent = await SeatAsync(harness, "EMP-8901", office.Id);

        await harness.WriteAsync(services => services.GetRequiredService<TeamAdmin>()
            .SetTeamsAsync(agent.Id, [new TeamAssignment(team.Id, TeamRoles.Agent)]));

        // Nobody is *seated* in the team node, but it is still someone's working group (H16).
        var blocked = await harness.WriteAsync(services =>
            services.GetRequiredService<OrgUnitService>().SetActiveAsync(team.Id, false));

        Assert.Equal(ErrorCodes.OrgUnitHasMembers, blocked.Error!.Code);
    }

    [Fact]
    public async Task The_team_roster_names_each_member_with_their_role()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var chain = await harness.ChainAsync();
        var office = chain[2];
        var team = chain[3];

        var lead = await SeatAsync(harness, "EMP-9001", office.Id);
        var agent = await SeatAsync(harness, "EMP-9002", office.Id);

        await harness.WriteAsync(services => services.GetRequiredService<TeamAdmin>()
            .SetTeamsAsync(lead.Id, [new TeamAssignment(team.Id, TeamRoles.TeamLead)]));

        await harness.WriteAsync(services => services.GetRequiredService<TeamAdmin>()
            .SetTeamsAsync(agent.Id, [new TeamAssignment(team.Id, TeamRoles.Agent, lead.Id)]));

        var roster = await harness.WriteAsync(services =>
            services.GetRequiredService<TeamAdmin>().MembersAsync(team.Id));

        Assert.True(roster.IsSuccess, roster.Error?.Message);
        Assert.Equal(2, roster.Value.Count);

        // The role rank orders the roster: a team lead is listed before a plain agent.
        Assert.Equal(lead.Id, roster.Value[0].AgentId);
        Assert.Equal(TeamRoles.TeamLead, roster.Value[0].TeamRole);
        Assert.Equal(TeamRoles.Agent, roster.Value[1].TeamRole);
        Assert.Equal(lead.Id, roster.Value[1].ReportsToAgentId);
    }
}
