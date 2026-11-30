using Microsoft.EntityFrameworkCore;
using OptimaFY.CaseEngine.Persistence;
using OptimaFY.CaseEngine.Workflows;
using OptimaFY.Core.Time;
using OptimaFY.Core.Workflows;
using Xunit;

namespace OptimaFY.Tests.Workflows;

/// <summary>
/// The client → definition binding is the only workflow fact CaseEngine owns: the definitions, their
/// versions and the publish flag stay in OptimaWF_DB. These tests pin the two behaviours dispatch and
/// the designer depend on — one row per client, and a rebind that never grows the table.
/// </summary>
public sealed class WorkflowBindingStoreTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 9, 0, 0, TimeSpan.Zero);

    private static (WorkflowBindingStore Store, CaseDbContext Db, FixedSystemClock Clock) Create()
    {
        var options = new DbContextOptionsBuilder<CaseDbContext>()
            .UseInMemoryDatabase($"workflow-bindings-{Guid.NewGuid():N}")
            .Options;

        var db = new CaseDbContext(options);
        var clock = new FixedSystemClock(Now);

        return (new WorkflowBindingStore(db, clock), db, clock);
    }

    [Fact]
    public async Task A_binding_round_trips_with_its_version_and_effective_date()
    {
        var (store, _, _) = Create();

        await store.BindAsync("client-northwind", OptimaFyDefinitions.CaseLifecycle, 3, Now);

        var binding = await store.GetAsync("client-northwind");

        Assert.NotNull(binding);
        Assert.Equal("client-northwind", binding.ClientId);
        Assert.Equal(OptimaFyDefinitions.CaseLifecycle, binding.DefinitionId);
        Assert.Equal(3, binding.Version);
        Assert.Equal(Now, binding.EffectiveFrom);
        Assert.Equal(Now, binding.UpdatedAt);
    }

    [Fact]
    public async Task An_unknown_client_has_no_binding()
    {
        var (store, _, _) = Create();

        Assert.Null(await store.GetAsync("client-nobody"));
    }

    [Fact]
    public async Task Rebinding_replaces_the_version_in_place()
    {
        var (store, db, clock) = Create();

        await store.BindAsync("client-northwind", OptimaFyDefinitions.CaseLifecycle, 3, Now);
        clock.Advance(TimeSpan.FromDays(1));
        await store.BindAsync("client-northwind", OptimaFyDefinitions.CaseLifecycle, 4, clock.UtcNow);

        var binding = await store.GetAsync("client-northwind");

        Assert.NotNull(binding);
        Assert.Equal(4, binding.Version);
        Assert.Equal(clock.UtcNow, binding.EffectiveFrom);
        Assert.Equal(clock.UtcNow, binding.UpdatedAt);
        Assert.Equal(1, await db.WorkflowBindings.CountAsync());
    }

    [Fact]
    public async Task A_client_can_be_pointed_at_a_different_definition()
    {
        var (store, _, _) = Create();

        await store.BindAsync("client-northwind", OptimaFyDefinitions.CaseLifecycle, 1, Now);
        await store.BindAsync("client-northwind", "client-northwind-case-lifecycle", 2, Now);

        var binding = await store.GetAsync("client-northwind");

        Assert.NotNull(binding);
        Assert.Equal("client-northwind-case-lifecycle", binding.DefinitionId);
        Assert.Equal(2, binding.Version);
    }

    [Fact]
    public async Task The_list_is_ordered_by_client_so_the_designer_shows_a_stable_page()
    {
        var (store, _, _) = Create();

        await store.BindAsync("client-contoso", OptimaFyDefinitions.CaseLifecycle, 1, Now);
        await store.BindAsync("client-acme", OptimaFyDefinitions.CaseLifecycle, 1, Now);

        var bindings = await store.ListAsync();

        Assert.Equal(new[] { "client-acme", "client-contoso" }, bindings.Select(binding => binding.ClientId));
    }

    [Fact]
    public async Task Ids_are_trimmed_before_they_are_stored()
    {
        var (store, _, _) = Create();

        await store.BindAsync("  client-northwind  ", $"  {OptimaFyDefinitions.CaseLifecycle} ", 1, Now);

        Assert.NotNull(await store.GetAsync("client-northwind"));
        Assert.Single(await store.ListAsync());
    }

    [Theory]
    [InlineData("", OptimaFyDefinitions.CaseLifecycle)]
    [InlineData("   ", OptimaFyDefinitions.CaseLifecycle)]
    [InlineData("client-northwind", "")]
    [InlineData("client-northwind", "  ")]
    public async Task A_binding_needs_both_a_client_and_a_definition(string clientId, string definitionId)
    {
        var (store, _, _) = Create();

        await Assert.ThrowsAnyAsync<ArgumentException>(
            () => store.BindAsync(clientId, definitionId, 1, Now));
    }

    [Fact]
    public async Task A_version_starts_at_one()
    {
        var (store, _, _) = Create();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => store.BindAsync("client-northwind", OptimaFyDefinitions.CaseLifecycle, 0, Now));
    }
}
