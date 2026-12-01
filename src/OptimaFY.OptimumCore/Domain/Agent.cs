namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// A staff member that can log in to the agent workspace. Roles are the BRD §9 role slugs and map
/// one-to-one onto <c>CaseActor</c>; passwords live with the identity provider, never here.
/// </summary>
public sealed class Agent
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public string EmployeeCode { get; private set; } = string.Empty;

    public string Email { get; private set; } = string.Empty;

    public string FullName { get; private set; } = string.Empty;

    public string Branch { get; private set; } = string.Empty;

    /// <summary>
    /// Optional roster attribute carried from the HR feed. Kept as a single character (<c>M</c>/<c>F</c>)
    /// because that is what the v1 create form collects and what IMS exports; null means "not stated".
    /// </summary>
    public string? Gender { get; private set; }

    /// <summary>Comma separated role slugs (validation_agent, team_leader, ...).</summary>
    public string RolesCsv { get; private set; } = string.Empty;

    public bool IsActive { get; private set; } = true;

    public int OpenCaseload { get; private set; }

    /// <summary>Owning organisation unit (H12: at most one). Set through <c>OrgUnitService</c>.</summary>
    public Guid? OrgUnitId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? DeactivatedAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public IReadOnlyList<string> Roles =>
        RolesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static Agent Register(
        string employeeCode,
        string email,
        string fullName,
        string branch,
        IEnumerable<string> roles,
        DateTimeOffset now,
        string? gender = null) => new()
        {
            EmployeeCode = employeeCode,
            Email = email,
            FullName = fullName,
            Branch = branch,
            Gender = gender,
            RolesCsv = string.Join(',', roles.Distinct(StringComparer.OrdinalIgnoreCase)),
            IsActive = true,
            CreatedAt = now,
        };

    public void Update(string email, string fullName, string branch, IEnumerable<string> roles)
    {
        Email = email;
        FullName = fullName;
        Branch = branch;
        RolesCsv = string.Join(',', roles.Distinct(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Rewrites the denormalised role list; <see cref="UserRole"/> rows are the record of truth.</summary>
    public void SetRoles(IEnumerable<string> roles) =>
        RolesCsv = string.Join(',', roles.Distinct(StringComparer.OrdinalIgnoreCase));

    public void SetOrgUnit(Guid? orgUnitId) => OrgUnitId = orgUnitId;

    public void SetGender(string? gender) => Gender = gender;

    public void Deactivate(DateTimeOffset now)
    {
        IsActive = false;
        DeactivatedAt = now;
    }

    /// <summary>Reverses <see cref="Deactivate"/>; the audit trail keeps both events.</summary>
    public void Reactivate()
    {
        IsActive = true;
        DeactivatedAt = null;
    }

    public void SetOpenCaseload(int caseload) => OpenCaseload = caseload < 0 ? 0 : caseload;
}

/// <summary>An IMS applicant. OptimaFY keeps a projection only; IMS remains the system of record.</summary>
public sealed class Applicant
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>Key used by the IMS portal to identify the applicant (their IMS subject id).</summary>
    public string ExternalId { get; private set; } = string.Empty;

    public string Email { get; private set; } = string.Empty;

    public string FullName { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public static Applicant Register(string externalId, string email, string fullName, DateTimeOffset now) => new()
    {
        ExternalId = externalId,
        Email = email,
        FullName = fullName,
        CreatedAt = now,
    };
}
