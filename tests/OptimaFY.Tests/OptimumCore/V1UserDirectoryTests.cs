using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application.V1;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The v1 roster as the SPA sees it: one joined row per user, a create that cannot overwrite, and the
/// two refusals that keep an administrator from locking the console (or themselves) out.
/// </summary>
public sealed class V1UserDirectoryTests
{
    /// <summary>A caller whose subject id a test can move onto the row it just created.</summary>
    private sealed class MutableActor : ICurrentUser
    {
        private const string Administrator = OptimaFY.Core.Security.Roles.Admin;

        public Guid SubjectId { get; set; } = Guid.Parse("33333333-3333-3333-3333-333333333333");

        public string SubjectName => "Test Administrator";

        public CaseActor Actor => CaseActor.Admin;

        public IReadOnlyCollection<string> Roles { get; } = new[] { Administrator };

        public bool IsInRole(string role) => role == Administrator;

        public bool IsAuthenticated => true;
    }

    private static Task<Result<V1UserItem>> CreateAsync(
        OptimumCoreHarness harness,
        Guid orgUnitId,
        string employeeCode = "EMP-6001",
        string? email = null,
        string[]? roles = null,
        string? password = "Optima#2026-dev",
        string? gender = "m") =>
        harness.WriteAsync(services => services.GetRequiredService<UserDirectory>().CreateAsync(
            new V1CreateUserRequest(
                employeeCode,
                "Huda Al-Zahrani",
                email ?? $"{employeeCode.ToLowerInvariant()}@optimafy.local",
                gender,
                orgUnitId,
                RoleCodes: roles ?? [OptimaFY.Core.Security.Roles.ValidationAgent],
                Password: password)));

    [Fact]
    public async Task Create_returns_the_row_the_list_shows()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var root = await harness.SeatUnitAsync();

        var created = await CreateAsync(harness, root.Id);

        Assert.True(created.IsSuccess, created.Error?.Message);

        var user = created.Value;

        Assert.Equal("EMP-6001", user.EmployeeCode);
        Assert.Equal("emp-6001@optimafy.local", user.Email);
        Assert.Equal("M", user.Gender);
        Assert.Equal("Active", user.Status);
        Assert.Equal([OptimaFY.Core.Security.Roles.ValidationAgent], user.RoleCodes);
        Assert.Equal(root.Id, user.OrgUnitId);
        Assert.Equal(root.Path, user.OrgUnitPath);
        Assert.True(user.PasswordSet);
        Assert.True(user.FirstLoginRequired);
        Assert.Null(user.LastSignInAt);
        Assert.Null(user.DeactivatedAt);
    }

    [Fact]
    public async Task Create_refuses_a_duplicate_employee_code_and_a_duplicate_email()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var root = await harness.SeatUnitAsync();

        var first = await CreateAsync(harness, root.Id, "EMP-6002");

        Assert.True(first.IsSuccess, first.Error?.Message);

        var sameCode = await CreateAsync(harness, root.Id, "EMP-6002", "other@optimafy.local");

        Assert.Equal(ErrorCodes.DuplicateEmployeeCode, sameCode.Error!.Code);
        Assert.Equal(409, ErrorCodes.ToStatusCode(sameCode.Error.Code));

        var sameEmail = await CreateAsync(harness, root.Id, "EMP-6003", "emp-6002@optimafy.local");

        Assert.Equal(ErrorCodes.DuplicateEmail, sameEmail.Error!.Code);
        Assert.Equal(409, ErrorCodes.ToStatusCode(sameEmail.Error.Code));
    }

    [Fact]
    public async Task Create_requires_an_existing_org_unit_and_a_known_role()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var root = await harness.SeatUnitAsync();

        var missingUnit = await CreateAsync(harness, Guid.NewGuid());

        Assert.Equal(ErrorCodes.OrgUnitNotFound, missingUnit.Error!.Code);

        var unknownRole = await CreateAsync(harness, root.Id, roles: ["not_a_role"]);

        Assert.Equal(ErrorCodes.ValidationFailed, unknownRole.Error!.Code);

        var machineRole = await CreateAsync(harness, root.Id, roles: [OptimaFY.Core.Security.Roles.Integration]);

        Assert.Equal(ErrorCodes.ValidationFailed, machineRole.Error!.Code);
    }

    [Fact]
    public async Task Create_refuses_a_gender_other_than_m_or_f()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var root = await harness.SeatUnitAsync();

        var rejected = await CreateAsync(harness, root.Id, gender: "X");

        Assert.Equal(ErrorCodes.ValidationFailed, rejected.Error!.Code);
    }

    [Fact]
    public async Task List_defaults_to_active_users_and_reports_pagination()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var root = await harness.SeatUnitAsync();

        await CreateAsync(harness, root.Id, "EMP-7001");
        var second = await CreateAsync(harness, root.Id, "EMP-7002");

        await harness.WriteAsync(services =>
            services.GetRequiredService<UserDirectory>().SetActiveAsync(second.Value.UserId, active: false));

        var active = await harness.WriteAsync(services =>
            services.GetRequiredService<UserDirectory>().ListAsync(new V1UserQuery()));

        Assert.True(active.IsSuccess, active.Error?.Message);
        Assert.Equal(["EMP-7001"], active.Value.Items.Select(user => user.EmployeeCode));
        Assert.Equal(1, active.Value.Pagination.TotalRecords);
        Assert.Equal(1, active.Value.Pagination.PageNumber);
        Assert.Equal(1, active.Value.Pagination.TotalPages);

        var all = await harness.WriteAsync(services =>
            services.GetRequiredService<UserDirectory>().ListAsync(new V1UserQuery(Status: "all")));

        Assert.Equal(2, all.Value.Pagination.TotalRecords);
        Assert.Equal("Inactive", all.Value.Items.Single(user => user.EmployeeCode == "EMP-7002").Status);
    }

    [Fact]
    public async Task List_filters_by_role_and_search_and_rejects_an_unknown_sort()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var root = await harness.SeatUnitAsync();

        await CreateAsync(harness, root.Id, "EMP-7101");
        await CreateAsync(harness, root.Id, "EMP-7102", roles: [OptimaFY.Core.Security.Roles.Admin]);

        var admins = await harness.WriteAsync(services =>
            services.GetRequiredService<UserDirectory>().ListAsync(
                new V1UserQuery(RoleCode: OptimaFY.Core.Security.Roles.Admin)));

        Assert.Equal(["EMP-7102"], admins.Value.Items.Select(user => user.EmployeeCode));

        var searched = await harness.WriteAsync(services =>
            services.GetRequiredService<UserDirectory>().ListAsync(new V1UserQuery(Search: "7101")));

        Assert.Equal(["EMP-7101"], searched.Value.Items.Select(user => user.EmployeeCode));

        var badSort = await harness.WriteAsync(services =>
            services.GetRequiredService<UserDirectory>().ListAsync(new V1UserQuery(SortBy: "caseload")));

        Assert.Equal(ErrorCodes.ValidationFailed, badSort.Error!.Code);

        var badStatus = await harness.WriteAsync(services =>
            services.GetRequiredService<UserDirectory>().ListAsync(new V1UserQuery(Status: "deleted")));

        Assert.Equal(ErrorCodes.ValidationFailed, badStatus.Error!.Code);
    }

    [Fact]
    public async Task Roles_are_replaced_wholesale()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var root = await harness.SeatUnitAsync();

        var created = await CreateAsync(harness, root.Id, "EMP-7201");

        var updated = await harness.WriteAsync(services =>
            services.GetRequiredService<UserDirectory>().SetRolesAsync(
                created.Value.UserId,
                new V1SetRolesRequest(
                    [OptimaFY.Core.Security.Roles.TeamLeader, OptimaFY.Core.Security.Roles.Admin])));

        Assert.True(updated.IsSuccess, updated.Error?.Message);
        Assert.Equal(
            [OptimaFY.Core.Security.Roles.Admin, OptimaFY.Core.Security.Roles.TeamLeader],
            updated.Value.RoleCodes);

        var rows = await harness.WriteAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .UserRoles.Where(row => row.AgentId == created.Value.UserId).Select(row => row.RoleCode).ToArrayAsync());

        Assert.Equal(
            [OptimaFY.Core.Security.Roles.Admin, OptimaFY.Core.Security.Roles.TeamLeader],
            rows.OrderBy(code => code, StringComparer.Ordinal).ToArray());
    }
    [Fact]
    public async Task Deactivating_your_own_account_is_refused()
    {
        var actor = new MutableActor();

        await using var harness = await OptimumCoreHarness.CreateAsync(actor: actor);

        var root = await harness.SeatUnitAsync();
        var created = await CreateAsync(harness, root.Id, "EMP-7301");

        actor.SubjectId = created.Value.UserId;

        var blocked = await harness.WriteAsync(services =>
            services.GetRequiredService<UserDirectory>().SetActiveAsync(created.Value.UserId, active: false));

        Assert.Equal(ErrorCodes.CannotDeactivateSelf, blocked.Error!.Code);
        Assert.Equal(409, ErrorCodes.ToStatusCode(blocked.Error.Code));
    }

    [Fact]
    public async Task The_last_active_administrator_cannot_be_deactivated()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var root = await harness.SeatUnitAsync();

        var onlyAdmin = await CreateAsync(harness, root.Id, "EMP-7401", roles: [OptimaFY.Core.Security.Roles.Admin]);

        var blocked = await harness.WriteAsync(services =>
            services.GetRequiredService<UserDirectory>().SetActiveAsync(onlyAdmin.Value.UserId, active: false));

        Assert.Equal(ErrorCodes.LastSuperAdmin, blocked.Error!.Code);

        await CreateAsync(harness, root.Id, "EMP-7402", roles: [OptimaFY.Core.Security.Roles.Admin]);

        var allowed = await harness.WriteAsync(services =>
            services.GetRequiredService<UserDirectory>().SetActiveAsync(onlyAdmin.Value.UserId, active: false));

        Assert.True(allowed.IsSuccess, allowed.Error?.Message);
        Assert.Equal("Inactive", allowed.Value.Status);
        Assert.NotNull(allowed.Value.DeactivatedAt);
    }

    [Fact]
    public async Task Activating_brings_a_deactivated_user_back_and_is_audited()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var root = await harness.SeatUnitAsync();
        var created = await CreateAsync(harness, root.Id, "EMP-7501");

        await harness.WriteAsync(services =>
            services.GetRequiredService<UserDirectory>().SetActiveAsync(created.Value.UserId, active: false));

        var reactivated = await harness.WriteAsync(services =>
            services.GetRequiredService<UserDirectory>().SetActiveAsync(created.Value.UserId, active: true));

        Assert.True(reactivated.IsSuccess, reactivated.Error?.Message);
        Assert.Equal("Active", reactivated.Value.Status);
        Assert.Null(reactivated.Value.DeactivatedAt);

        var actions = await harness.WriteAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .AuditEntries.Where(entry => entry.EntityId == created.Value.UserId)
            .Select(entry => entry.Action).ToArrayAsync());

        Assert.Contains(UserAuditActions.UserDeactivated, actions);
        Assert.Contains(UserAuditActions.UserActivated, actions);

        var alreadyActive = await harness.WriteAsync(services =>
            services.GetRequiredService<UserDirectory>().SetActiveAsync(created.Value.UserId, active: true));

        Assert.Equal(ErrorCodes.Conflict, alreadyActive.Error!.Code);
    }

    [Fact]
    public async Task Resetting_a_password_sets_the_credential_and_conflicts_on_a_borrowed_email()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var root = await harness.SeatUnitAsync();
        var created = await CreateAsync(harness, root.Id, "EMP-7601", password: null);

        Assert.False(created.Value.PasswordSet);

        var reset = await harness.WriteAsync(services =>
            services.GetRequiredService<UserDirectory>().ResetPasswordAsync(created.Value.UserId, "Optima#2026-new"));

        Assert.True(reset.IsSuccess, reset.Error?.Message);
        Assert.True(reset.Value.PasswordSet);
        Assert.NotNull(reset.Value.PasswordChangedAt);

        await CreateAsync(harness, root.Id, "EMP-7602");

        var borrowed = await harness.WriteAsync(services =>
            services.GetRequiredService<UserDirectory>().UpdateAsync(
                created.Value.UserId, new V1UpdateUserRequest(Email: "emp-7602@optimafy.local")));

        Assert.Equal(ErrorCodes.DuplicateEmail, borrowed.Error!.Code);

        var renamed = await harness.WriteAsync(services =>
            services.GetRequiredService<UserDirectory>().UpdateAsync(
                created.Value.UserId, new V1UpdateUserRequest(EmployeeName: "Huda A. Al-Zahrani")));

        Assert.True(renamed.IsSuccess, renamed.Error?.Message);
        Assert.Equal("Huda A. Al-Zahrani", renamed.Value.EmployeeName);
        Assert.Equal("EMP-7601", renamed.Value.EmployeeCode);
    }

}

