using OptimaFY.Core.Common.Results;

namespace OptimaFY.OptimumCore.Application.V1;

/// <summary>Paging block the v1 contract returns instead of the v0 <c>page/pageSize/totalCount</c> trio.</summary>
public sealed record V1Pagination(int PageNumber, int PageSize, int TotalRecords, int TotalPages);

/// <summary>A v1 window: <c>{ items[], pagination{} }</c>.</summary>
public sealed record V1Page<T>(IReadOnlyList<T> Items, V1Pagination Pagination);

public static class V1Paging
{
    /// <summary>Reuses <see cref="PageRequest.Normalise"/> so v1 and v0 clamp identically.</summary>
    public static PageRequest Normalise(int? pageNumber, int? pageSize) =>
        PageRequest.Normalise(pageNumber, pageSize);

    public static V1Page<T> ToV1Page<T>(this PagedResponse<T> page) =>
        new(page.Items, new V1Pagination(page.Page, page.PageSize, page.TotalCount, page.TotalPages));
}

/// <summary>
/// The office a staff member sits in, resolved from their binding: a binding to a Team resolves to the
/// Unit above it, so the calendar always answers "which working week governs this person".
/// </summary>
public sealed record V1UserSeat(
    Guid? UnitId,
    string? UnitCode,
    string? UnitName,
    string? DepartmentCode,
    string? DepartmentName,
    string? CountryCode,
    string? CityName,
    IReadOnlyList<string> WorkingDays,
    TimeOnly? WorkdayStart,
    TimeOnly? WorkdayEnd,
    int? GmtOffsetMinutes);

/// <summary>One team the staff member works in, with the hierarchy role they hold there.</summary>
public sealed record V1UserTeam(
    Guid TeamId,
    string TeamCode,
    string TeamName,
    string TeamRole,
    Guid? ReportsToAgentId,
    string? ReportsToName,
    bool IsPrimary);

/// <summary>
/// One row of the v1 roster. Everything the SPA's list and edit screens need is here, including the
/// derived <c>status</c> and <c>firstLoginRequired</c>, so the client does not have to reconstruct
/// them from three endpoints.
/// </summary>
public sealed record V1UserItem(
    Guid UserId,
    string EmployeeCode,
    string EmployeeName,
    string Email,
    string? Gender,
    string Branch,
    IReadOnlyList<string> RoleCodes,
    Guid? OrgUnitId,
    string? OrgUnitPath,
    Guid? LeaderAgentId,
    string Status,
    int OpenCaseload,
    bool PasswordSet,
    bool FirstLoginRequired,
    DateTimeOffset? LastSignInAt,
    DateTimeOffset? PasswordChangedAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DeactivatedAt,
    V1UserSeat? Seat = null,
    IReadOnlyList<V1UserTeam>? Teams = null);

/// <summary>Filters for <c>GET /api/v1/core/users</c>. Every member is optional.</summary>
public sealed record V1UserQuery(
    string? Search = null,
    string? RoleCode = null,
    Guid? OrgUnitId = null,
    string? Status = null,
    string? SortBy = null,
    string? SortDirection = null,
    int? PageNumber = null,
    int? PageSize = null);

/// <summary>
/// The v1 create body. <c>roleCode</c> (single) and <c>roleCodes</c> (many) are both accepted because
/// the console starts with a one-role picker; <c>roleCodes</c> wins when both are sent.
/// </summary>
public sealed record V1CreateUserRequest(
    string? EmployeeCode,
    string? EmployeeName,
    string? Email,
    string? Gender,
    Guid? OrgUnitId,
    string? RoleCode = null,
    IReadOnlyList<string>? RoleCodes = null,
    string? Password = null);

public sealed record V1UpdateUserRequest(string? EmployeeName = null, string? Email = null, string? Branch = null);

public sealed record V1SetRolesRequest(IReadOnlyList<string>? RoleCodes);

/// <summary>
/// The password policy the set-password form advertises before the user types anything: the same six rules
/// <see cref="PasswordPolicy.Evaluate"/> applies, already clamped, so the screen and the check agree.
/// </summary>
public sealed record V1PasswordPolicyResponse(
    int MinLength,
    int MaxLength,
    bool RequireUpper,
    bool RequireLower,
    bool RequireDigit,
    bool RequireSpecial)
{
    public static V1PasswordPolicyResponse From(PasswordPolicyOptions options)
    {
        var (minLength, maxLength) = PasswordPolicy.Lengths(options);

        return new V1PasswordPolicyResponse(
            minLength,
            maxLength,
            options.RequireUpper,
            options.RequireLower,
            options.RequireDigit,
            options.RequireSpecial);
    }
}
