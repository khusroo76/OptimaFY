namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// The external PRO: the partner officer who signs in with a ProCode and owns no caseload. Deliberately
/// not an Agent - it holds no employee code, sits in no organisation unit and carries no permission
/// claim. The password lives in CoreCredentials under userType = Pro, so this register never grows a
/// password column and a PRO can never be read as a member of staff.
/// </summary>
public sealed class Pro
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>The sign-in identifier: unique case-insensitively and immutable once created.</summary>
    public string ProCode { get; private set; } = string.Empty;

    public string FullName { get; private set; } = string.Empty;

    public string Email { get; private set; } = string.Empty;

    public string? PhoneNumber { get; private set; }

    /// <summary>M or F, the vocabulary Agent.Gender uses. Null when unknown.</summary>
    public string? Gender { get; private set; }

    public bool IsActive { get; private set; } = true;

    /// <summary>
    /// The corporate this user belongs to, or null for a standalone PRO. A corporate's users sign in with
    /// their email (<see cref="Email"/>), not with <see cref="ProCode"/>, and the corporate's review status
    /// gates what they may do (Q20).
    /// </summary>
    public Guid? CorporateId { get; private set; }

    /// <summary>True for the user who registered the corporate; the profile edits and invitations hang off it.</summary>
    public bool IsPrimaryOwner { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Staff sub that registered the PRO: the register is maintained from the inside.</summary>
    public Guid? CreatedBy { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public DateTimeOffset? DeactivatedAt { get; private set; }

    public static Pro Register(
        string proCode,
        string fullName,
        string email,
        string? phoneNumber,
        string? gender,
        Guid? createdBy,
        DateTimeOffset at) => new()
    {
        ProCode = NormaliseCode(proCode),
        FullName = fullName.Trim(),
        Email = NormaliseEmail(email),
        PhoneNumber = NormaliseOptional(phoneNumber),
        Gender = NormaliseOptional(gender),
        CreatedBy = createdBy,
        CreatedAt = at,
        IsActive = true,
    };

    public void Update(
        string? fullName,
        string? email,
        string? phoneNumber,
        string? gender,
        DateTimeOffset at)
    {
        if (!string.IsNullOrWhiteSpace(fullName))
        {
            FullName = fullName.Trim();
        }

        if (!string.IsNullOrWhiteSpace(email))
        {
            Email = NormaliseEmail(email);
        }

        if (phoneNumber is not null)
        {
            PhoneNumber = NormaliseOptional(phoneNumber);
        }

        if (gender is not null)
        {
            Gender = NormaliseOptional(gender);
        }

        UpdatedAt = at;
    }

    /// <summary>Reactivation keeps the code and the credential, so the same person signs back in.</summary>
    public void Activate(DateTimeOffset at)
    {
        IsActive = true;
        DeactivatedAt = null;
        UpdatedAt = at;
    }

    public void Deactivate(DateTimeOffset at)
    {
        IsActive = false;
        DeactivatedAt = at;
        UpdatedAt = at;
    }

    /// <summary>Places the PRO inside a corporate. Called once at registration or when the corporate invites a user.</summary>
    public void JoinCorporate(Guid corporateId, bool primaryOwner, DateTimeOffset at)
    {
        CorporateId = corporateId;
        IsPrimaryOwner = primaryOwner;
        UpdatedAt = at;
    }

    /// <summary>Removes the PRO from its corporate; the row stays for the audit trail and the person keeps no access.</summary>
    public void DetachFromCorporate(DateTimeOffset at)
    {
        CorporateId = null;
        IsPrimaryOwner = false;
        IsActive = false;
        DeactivatedAt = at;
        UpdatedAt = at;
    }

    /// <summary>Upper-cased: PRO-1001 and pro-1001 are the same person, so the unique index is not fooled.</summary>
    public static string NormaliseCode(string? code) => (code ?? string.Empty).Trim().ToUpperInvariant();

    public static string NormaliseEmail(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();

    private static string? NormaliseOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
