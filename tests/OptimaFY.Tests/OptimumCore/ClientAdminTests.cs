using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The client master's write path. Two invariants carry the module and are asserted here rather than
/// trusted: a code is unique regardless of case, and only an active key account manager may own a client.
/// </summary>
public sealed class ClientAdminTests
{
    private static readonly PageRequest FirstPage = new(1, 10);

    [Fact]
    public async Task Registering_a_client_conforms_the_code_and_records_it()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var client = await harness.CreateClientAsync("acme");

        Assert.Equal("ACME", client.ClientCode);
        Assert.Equal("ACME", client.ClientCodeNormalized);
        Assert.True(client.IsActive);

        var audit = await harness.ReadAsync(services => services.GetRequiredService<UserAuditLog>()
            .ListAsync(AuditEntityTypes.Client, client.Id, null, FirstPage));

        Assert.Contains(audit.Items, entry => entry.Action == UserAuditActions.ClientRegistered);
    }

    [Fact]
    public async Task A_duplicate_code_is_rejected_regardless_of_case()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await harness.CreateClientAsync("ACME");

        var result = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .CreateAsync(new CreateClientRequest("acme", "Acme again", "Riyadh")));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.ClientCodeExists, result.Error!.Code);
        Assert.Equal(409, ErrorCodes.ToStatusCode(result.Error.Code));
    }

    [Theory]
    [InlineData("A")]
    [InlineData("-ACME")]
    [InlineData("ACME-")]
    [InlineData("ACME LTD")]
    [InlineData("ACME_LTD")]
    public async Task A_malformed_code_answers_a_validation_error_not_a_crash(string code)
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var result = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .CreateAsync(new CreateClientRequest(code, "Acme", "Riyadh")));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, result.Error!.Code);
        Assert.Equal(400, ErrorCodes.ToStatusCode(result.Error.Code));
    }

    [Fact]
    public async Task A_blank_name_or_address_is_rejected()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var noName = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .CreateAsync(new CreateClientRequest("ACME", " ", "Riyadh")));

        var noAddress = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .CreateAsync(new CreateClientRequest("BETA", "Beta", "")));

        Assert.Equal(ErrorCodes.ValidationFailed, noName.Error!.Code);
        Assert.Equal(ErrorCodes.ValidationFailed, noAddress.Error!.Code);
    }

    [Fact]
    public async Task A_key_account_manager_must_hold_the_role()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var plainAgent = await harness.SeedAgentAsync("E100", [Roles.ValidationAgent]);

        var result = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .CreateAsync(new CreateClientRequest("ACME", "Acme", "Riyadh", plainAgent.Id)));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.KamIneligible, result.Error!.Code);
    }

    [Fact]
    public async Task An_unknown_key_account_manager_is_a_not_found()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var result = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .CreateAsync(new CreateClientRequest("ACME", "Acme", "Riyadh", Guid.NewGuid())));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.KamNotFound, result.Error!.Code);
        Assert.Equal(404, ErrorCodes.ToStatusCode(result.Error.Code));
    }

    [Fact]
    public async Task A_deactivated_key_account_manager_cannot_be_assigned()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var kam = await harness.SeedAgentAsync("KAM-1", [Roles.KeyAccountManager]);

        await harness.WriteAsync(async services =>
        {
            var db = services.GetRequiredService<OptimumCoreDbContext>();
            var stored = await db.Agents.SingleAsync(agent => agent.Id == kam.Id);

            stored.Deactivate(OptimumCoreHarness.Now);
            await db.SaveChangesAsync();
        });

        var result = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .CreateAsync(new CreateClientRequest("ACME", "Acme", "Riyadh", kam.Id)));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.KamInactive, result.Error!.Code);
    }

    [Fact]
    public async Task A_kam_move_is_audited_and_reversible()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var first = await harness.SeedAgentAsync("KAM-1", [Roles.KeyAccountManager]);
        var second = await harness.SeedAgentAsync("KAM-2", [Roles.KeyAccountManager]);
        var client = await harness.CreateClientAsync("ACME", first.Id);

        var moved = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .AssignKamAsync(client.Id, second.Id));

        Assert.True(moved.IsSuccess, moved.Error?.Message);
        Assert.Equal(second.Id, moved.Value.KamAgentId);
        Assert.Equal("User KAM-2", moved.Value.KamName);

        var audit = await harness.ReadAsync(services => services.GetRequiredService<UserAuditLog>()
            .ListAsync(AuditEntityTypes.Client, client.Id, UserAuditActions.ClientKamChanged, FirstPage));

        Assert.Single(audit.Items);

        var cleared = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .AssignKamAsync(client.Id, null));

        Assert.True(cleared.IsSuccess, cleared.Error?.Message);
        Assert.Null(cleared.Value.KamAgentId);
    }

    [Fact]
    public async Task The_kam_lookup_counts_only_active_clients()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var kam = await harness.SeedAgentAsync("KAM-1", [Roles.KeyAccountManager]);
        var first = await harness.CreateClientAsync("ACME", kam.Id);
        await harness.CreateClientAsync("BETA", kam.Id);

        await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetActiveAsync(first.Id, active: false));

        var page = await harness.ReadAsync(services => services.GetRequiredService<KamDirectory>()
            .ListAsync(null, false, FirstPage));

        var row = Assert.Single(page.Items);
        Assert.Equal(1, row.AssignedClients);
        Assert.True(row.IsActive);
    }

    [Fact]
    public async Task The_client_list_filters_by_owner_and_reports_status()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var kam = await harness.SeedAgentAsync("KAM-1", [Roles.KeyAccountManager]);
        await harness.CreateClientAsync("ACME", kam.Id);
        await harness.CreateClientAsync("BETA");

        var byOwner = await harness.ReadAsync(services => services.GetRequiredService<ClientDirectory>()
            .ListAsync(new ClientQuery(KamAgentId: kam.Id), FirstPage));

        Assert.Single(byOwner.Items);
        Assert.Equal("ACME", byOwner.Items[0].ClientCode);
        Assert.Equal("Active", byOwner.Items[0].Status);
        Assert.Equal(1, byOwner.TotalCount);
    }

    [Fact]
    public async Task Deactivating_a_client_is_idempotent_and_audited_once()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var client = await harness.CreateClientAsync("ACME");

        await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetActiveAsync(client.Id, active: false));

        var again = await harness.WriteAsync(services => services.GetRequiredService<ClientAdmin>()
            .SetActiveAsync(client.Id, active: false));

        Assert.True(again.IsSuccess);
        Assert.Equal("Inactive", again.Value.Status);

        var audit = await harness.ReadAsync(services => services.GetRequiredService<UserAuditLog>()
            .ListAsync(AuditEntityTypes.Client, client.Id, UserAuditActions.ClientDeactivated, FirstPage));

        Assert.Single(audit.Items);
    }
}
