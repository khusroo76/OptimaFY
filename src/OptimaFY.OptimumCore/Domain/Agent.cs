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

/// <summary>
/// An applicant. Two ways in produce the same row: an IMS portal projection keyed by the IMS subject id, and
/// self sign-up against a published client. The self sign-up half carries the identity the applicant typed
/// (and the MRZ read), which is why <see cref="CustomerId"/> exists: one email may be an applicant of two
/// clients, so uniqueness is per client, never global.
/// </summary>
public sealed class Applicant
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>
    /// Key the credential is addressed by: the IMS subject id for a projected applicant, and
    /// <c>{CLIENTCODE}:{email}</c> for one that signed up here (<see cref="ComposeExternalId"/>). Unique, so it
    /// is also what makes "one email per client" real in the database.
    /// </summary>
    public string ExternalId { get; private set; } = string.Empty;

    public string Email { get; private set; } = string.Empty;

    public string FullName { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>The client (customer) the applicant signed up against; null for an IMS projection.</summary>
    public string? CustomerId { get; private set; }

    public string? PhoneNumber { get; private set; }

    public string? FirstName { get; private set; }

    public string? LastName { get; private set; }

    public string? FatherName { get; private set; }

    public DateOnly? DateOfBirth { get; private set; }

    /// <summary><c>M</c>, <c>F</c> or null when not stated (the MRZ leaves it blank on some documents).</summary>
    public string? Gender { get; private set; }

    /// <summary>ISO 3166-1 alpha-2 nationality, as the MRZ (or the form) states it.</summary>
    public string? Nationality { get; private set; }

    /// <summary>Identity-document type code from the <c>identity-document-types</c> reference-data set.</summary>
    public string? IdentityDocumentType { get; private set; }

    public string? IdentityDocumentNumber { get; private set; }

    public DateOnly? IdentityDocumentExpiry { get; private set; }

    /// <summary>The raw zone as read, kept so a dispute can be answered from what was actually presented.</summary>
    public string? MrzText { get; private set; }

    public bool IsActive { get; private set; } = true;

    public DateTimeOffset? DeactivatedAt { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    /// <summary>
    /// The credential identifier of a self-registered applicant: <c>{CLIENTCODE}:{email}</c>, lower case. The
    /// client half is what keeps two clients' applicants apart on the unique <c>(UserType, Identifier)</c> index.
    /// </summary>
    public static string ComposeExternalId(string customerId, string email) =>
        $"{customerId.Trim().ToUpperInvariant()}:{NormaliseEmail(email)}";

    public static string NormaliseEmail(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();

    public static Applicant Register(string externalId, string email, string fullName, DateTimeOffset now) => new()
    {
        ExternalId = externalId,
        Email = email,
        FullName = fullName,
        CreatedAt = now,
    };

    /// <summary>
    /// An applicant a corporate user submitted a case on behalf of (roadmap item 19, slice 5): the row exists
    /// so the person owns the case and can be given a password later through the forgot-password flow. It is
    /// addressed like any self-registered applicant - <c>{CLIENTCODE}:{email}</c> - and belongs to the
    /// corporate's client.
    /// </summary>
    public static Applicant RegisterOnBehalf(
        string clientCode,
        string email,
        string fullName,
        string? phoneNumber,
        DateTimeOffset now)
    {
        var normalisedEmail = NormaliseEmail(email);

        return new Applicant
        {
            ExternalId = ComposeExternalId(clientCode, normalisedEmail),
            Email = normalisedEmail,
            FullName = fullName.Trim(),
            CustomerId = clientCode.Trim().ToUpperInvariant(),
            PhoneNumber = Blank(phoneNumber),
            IsActive = true,
            CreatedAt = now,
        };
    }

    /// <summary>
    /// Self sign-up against a published client. The applicant is active from the start: ownership of the
    /// mailbox is proven by the one-time code at sign-in, not by a second confirmation link.
    /// </summary>
    public static Applicant SignUp(
        string customerId,
        string email,
        string fullName,
        string firstName,
        string lastName,
        string? fatherName,
        DateOnly? dateOfBirth,
        string? gender,
        string? nationality,
        string identityDocumentType,
        string identityDocumentNumber,
        DateOnly? identityDocumentExpiry,
        string? phoneNumber,
        string? mrzText,
        DateTimeOffset now)
    {
        var normalisedEmail = NormaliseEmail(email);

        return new Applicant
        {
            ExternalId = ComposeExternalId(customerId, normalisedEmail),
            Email = normalisedEmail,
            FullName = fullName.Trim(),
            CustomerId = customerId.Trim().ToUpperInvariant(),
            FirstName = Blank(firstName),
            LastName = Blank(lastName),
            FatherName = Blank(fatherName),
            DateOfBirth = dateOfBirth,
            Gender = Blank(gender)?.ToUpperInvariant(),
            Nationality = Blank(nationality)?.ToUpperInvariant(),
            IdentityDocumentType = Blank(identityDocumentType)?.ToUpperInvariant(),
            IdentityDocumentNumber = Blank(identityDocumentNumber)?.ToUpperInvariant(),
            IdentityDocumentExpiry = identityDocumentExpiry,
            PhoneNumber = Blank(phoneNumber),
            MrzText = Blank(mrzText),
            IsActive = true,
            CreatedAt = now,
        };
    }

    /// <summary>An omitted member keeps its value, so a partial profile edit never blanks a field by accident.</summary>
    public void UpdateProfile(
        DateTimeOffset now,
        string? fullName = null,
        string? firstName = null,
        string? lastName = null,
        string? fatherName = null,
        string? phoneNumber = null,
        DateOnly? dateOfBirth = null,
        string? gender = null,
        string? nationality = null)
    {
        var normalisedFullName = Blank(fullName);
        var normalisedFirstName = Blank(firstName)?.ToUpperInvariant();
        var normalisedLastName = Blank(lastName)?.ToUpperInvariant();

        if (normalisedFullName is not null)
        {
            FullName = normalisedFullName;
        }
        else if (normalisedFirstName is not null || normalisedLastName is not null)
        {
            FullName = string.Join(' ', new[] { normalisedFirstName ?? FirstName, normalisedLastName ?? LastName }
                .Where(part => !string.IsNullOrWhiteSpace(part)));
        }

        FirstName = normalisedFirstName ?? FirstName;
        LastName = normalisedLastName ?? LastName;
        FatherName = Blank(fatherName)?.ToUpperInvariant() ?? FatherName;
        PhoneNumber = Blank(phoneNumber) ?? PhoneNumber;
        DateOfBirth = dateOfBirth ?? DateOfBirth;
        Gender = Blank(gender)?.ToUpperInvariant() ?? Gender;
        Nationality = Blank(nationality)?.ToUpperInvariant() ?? Nationality;
        UpdatedAt = now;
    }

    public void Deactivate(DateTimeOffset now)
    {
        IsActive = false;
        DeactivatedAt = now;
        UpdatedAt = now;
    }

    public void Reactivate(DateTimeOffset now)
    {
        IsActive = true;
        DeactivatedAt = null;
        UpdatedAt = now;
    }

    private static string? Blank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
