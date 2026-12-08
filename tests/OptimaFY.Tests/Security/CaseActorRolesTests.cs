using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Domain;
using Xunit;

namespace OptimaFY.Tests.Security;

/// <summary>
/// The key account manager is the first role that is neither a desk agent nor a machine, so it is the
/// first one that can fall through <see cref="CaseActorRoles.ToActor"/> to <c>CaseActor.System</c> -
/// the highest-privilege actor in the transition matrix. These tests exist to keep that from happening.
/// </summary>
public sealed class CaseActorRolesTests
{
    [Fact]
    public void A_key_account_manager_resolves_to_its_own_actor_and_never_to_system()
    {
        var actor = CaseActorRoles.ToActor([Roles.KeyAccountManager]);

        Assert.Equal(CaseActor.KeyAccountManager, actor);
        Assert.NotEqual(CaseActor.System, actor);
    }

    [Fact]
    public void An_unmapped_slug_falls_through_to_system_which_is_why_the_mapping_is_mandatory()
    {
        Assert.Equal(CaseActor.System, CaseActorRoles.ToActor(["some_future_role"]));
    }

    [Theory]
    [InlineData(Roles.Admin, CaseActor.Admin)]
    [InlineData(Roles.ValidationAgent, CaseActor.ValidationAgent)]
    [InlineData(Roles.ImtAgent, CaseActor.ImtAgent)]
    [InlineData(Roles.TeamLeader, CaseActor.TeamLeader)]
    [InlineData(Roles.Integration, CaseActor.Integration)]
    [InlineData(Roles.Applicant, CaseActor.Applicant)]
    public void Highest_privilege_wins_when_a_user_holds_several_roles(string deskRole, CaseActor expected)
    {
        Assert.Equal(expected, CaseActorRoles.ToActor([Roles.KeyAccountManager, deskRole]));
    }

    [Fact]
    public void The_actor_round_trips_back_to_its_role_slug()
    {
        Assert.Equal(Roles.KeyAccountManager, CaseActorRoles.ToRole(CaseActor.KeyAccountManager));
    }

    [Fact]
    public void A_key_account_manager_is_an_observer_not_staff()
    {
        Assert.False(CaseActorRoles.IsStaff(CaseActor.KeyAccountManager));
        Assert.True(CaseActorRoles.IsObserver(CaseActor.KeyAccountManager));
        Assert.False(CaseActorRoles.IsObserver(CaseActor.ValidationAgent));
    }

    [Fact]
    public void Every_role_slug_except_internal_maps_to_a_real_actor()
    {
        var unmapped = Roles.All
            .Where(role => role != Roles.Internal)
            .Where(role => CaseActorRoles.ToActor([role]) == CaseActor.System)
            .ToArray();

        Assert.Empty(unmapped);
    }

    [Fact]
    public void The_key_account_manager_authors_and_releases_but_never_administers()
    {
        var grants = AccessCatalog.PermissionsFor(Roles.KeyAccountManager);

        // The author of the record: configuration, prices and the three lifecycle steps.
        Assert.Contains(Permissions.ClientsRead, grants);
        Assert.Contains(Permissions.ClientsWrite, grants);
        Assert.Contains(Permissions.ClientsCaseflow, grants);
        Assert.Contains(Permissions.ClientsOnboardingSubmit, grants);
        Assert.Contains(Permissions.ClientsReview, grants);
        Assert.Contains(Permissions.ClientsPublish, grants);
        Assert.Contains(Permissions.PackagesWrite, grants);
        Assert.Contains(Permissions.PricesWrite, grants);
        Assert.Contains(Permissions.PersonalDataWrite, grants);
        Assert.Contains(Permissions.ClientAuditRead, grants);

        // Never ownership, deactivation or the global catalogues: those are other jobs.
        Assert.DoesNotContain(Permissions.ClientsKam, grants);
        Assert.DoesNotContain(Permissions.ClientsDeactivate, grants);
        Assert.DoesNotContain(Permissions.WorkflowsWrite, grants);
        Assert.DoesNotContain(Permissions.ChecksWrite, grants);
        Assert.DoesNotContain(Permissions.LookupsWrite, grants);
    }

    [Fact]
    public void The_client_permissions_are_part_of_the_catalogue_and_of_the_admin_bundle()
    {
        var defined = AccessCatalog.PermissionDefinitions.Select(row => row.Code).ToArray();

        Assert.Equal(Permissions.All.Length, defined.Length);
        Assert.Contains(Permissions.ClientsRead, defined);
        Assert.Contains(Permissions.WorkflowsWrite, defined);
        Assert.Contains(Permissions.ChecksWrite, defined);

        var adminGrants = AccessCatalog.PermissionsFor(Roles.Admin);

        Assert.Equal(Permissions.All.Length, adminGrants.Length);
    }
}
