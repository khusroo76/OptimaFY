using OptimaFY.CaseEngine.Clients;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Security;
using Xunit;

namespace OptimaFY.Tests.Cases;

internal sealed class TestUser : ICurrentUser
{
    public TestUser(params string[] roles) => Roles = roles;

    public Guid SubjectId { get; } = Guid.Parse("22222222-2222-2222-2222-222222222222");

    public string SubjectName => "Test Caller";

    public CaseActor Actor => CaseActorRoles.ToActor(Roles);

    public IReadOnlyCollection<string> Roles { get; }

    public bool IsInRole(string role) => Roles.Contains(role, StringComparer.OrdinalIgnoreCase);

    public bool IsAuthenticated => true;
}

internal sealed class CountingKamDirectory : IKamClientDirectory
{
    private readonly string[]? _codes;

    public CountingKamDirectory(string[]? codes) => _codes = codes;

    public int Calls { get; private set; }

    public Task<string[]?> GetClientCodesAsync(Guid agentId, CancellationToken cancellationToken)
    {
        Calls++;

        return Task.FromResult(_codes);
    }
}

/// <summary>
/// The scoping rule: a key account manager sees only the cases of the clients it owns, and a desk user
/// keeps exactly the view it had before - with no call to OptimumCore at all.
/// </summary>
public sealed class CaseAccessScopeTests
{
    [Theory]
    [InlineData(Roles.Admin)]
    [InlineData(Roles.ValidationAgent)]
    [InlineData(Roles.ImtAgent)]
    [InlineData(Roles.TeamLeader)]
    [InlineData(Roles.Integration)]
    [InlineData(Roles.Applicant)]
    public async Task A_desk_user_is_unrestricted_and_costs_no_lookup(string role)
    {
        var directory = new CountingKamDirectory(["ACME"]);
        var scope = new CaseAccessScope(new TestUser(role), directory);

        var resolved = await scope.ResolveAsync(CancellationToken.None);

        Assert.False(resolved.IsRestricted);
        Assert.True(resolved.Allows("ANYTHING"));
        Assert.True(resolved.Allows(null));
        Assert.Equal(0, directory.Calls);
    }

    [Fact]
    public async Task A_key_account_manager_is_restricted_to_its_own_clients()
    {
        var directory = new CountingKamDirectory(["ACME"]);
        var scope = new CaseAccessScope(new TestUser(Roles.KeyAccountManager), directory);

        var resolved = await scope.ResolveAsync(CancellationToken.None);

        Assert.True(resolved.IsRestricted);
        Assert.True(resolved.Allows("ACME"));
        Assert.True(resolved.Allows("acme"));
        Assert.False(resolved.Allows("BETA"));
        Assert.False(resolved.Allows(null));
        Assert.Equal(1, directory.Calls);
    }

    [Fact]
    public async Task A_key_account_manager_of_no_clients_sees_nothing()
    {
        var scope = new CaseAccessScope(
            new TestUser(Roles.KeyAccountManager), new CountingKamDirectory([]));

        var resolved = await scope.ResolveAsync(CancellationToken.None);

        Assert.True(resolved.IsRestricted);
        Assert.False(resolved.Allows("ACME"));
    }

    [Fact]
    public async Task An_unreachable_directory_fails_closed()
    {
        var scope = new CaseAccessScope(
            new TestUser(Roles.KeyAccountManager), new CountingKamDirectory(null));

        var resolved = await scope.ResolveAsync(CancellationToken.None);

        Assert.True(resolved.IsRestricted);
        Assert.Empty(resolved.ClientCodes);
        Assert.False(resolved.Allows("ACME"));
    }

    [Fact]
    public async Task A_desk_agent_that_also_owns_clients_keeps_the_full_view()
    {
        var directory = new CountingKamDirectory(["ACME"]);
        var scope = new CaseAccessScope(
            new TestUser(Roles.KeyAccountManager, Roles.ValidationAgent), directory);

        var resolved = await scope.ResolveAsync(CancellationToken.None);

        Assert.False(resolved.IsRestricted);
        Assert.Equal(0, directory.Calls);
    }
}
