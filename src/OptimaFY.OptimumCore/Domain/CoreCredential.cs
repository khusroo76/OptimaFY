namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// The identifier namespace a principal signs in with. Three live side by side, which is why the
/// v1 sign-in asks for the type explicitly instead of guessing from the shape of the identifier.
/// </summary>
public enum UserType
{
    /// <summary>OptimaFY staff: identifier is the employee code.</summary>
    Internal,
    /// <summary>External PRO: identifier is the PRO code.</summary>
    Pro,
    /// <summary>IMS applicant: identifier is the IMS external id.</summary>
    Applicant,
}

/// <summary>
/// One row per principal that may sign in with a password, keyed <c>{ userType, subjectId }</c>.
/// The hash is a <see cref="Security.PasswordHasher"/> string and never leaves this table; no
/// endpoint echoes it. Failed attempts and the lock window live here so a sign-in cannot be replayed
/// against a fresh process.
/// </summary>
public sealed class CoreCredential
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public UserType UserType { get; private set; }

    /// <summary>The staff agent, PRO or applicant this credential authenticates.</summary>
    public Guid SubjectId { get; private set; }

    /// <summary>Normalised (trimmed, lower case) identifier the caller types.</summary>
    public string Identifier { get; private set; } = string.Empty;

    /// <summary>PBKDF2 string: algorithm, iterations, salt and hash. Never returned by an endpoint.</summary>
    public string PasswordHash { get; private set; } = string.Empty;

    public bool IsActive { get; private set; } = true;

    /// <summary>Consecutive wrong passwords since the last success; reset when the account locks.</summary>
    public int FailedAttempts { get; private set; }

    public DateTimeOffset? LockedUntil { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? PasswordChangedAt { get; private set; }

    public DateTimeOffset? LastSignInAt { get; private set; }

    /// <summary>
    /// True until the principal sets a password of their own. An invited PRO or applicant gets a hash nobody
    /// knows, so the account can be listed and audited from the start but no password opens it: only
    /// <c>first-login</c> replaces the hash.
    /// </summary>
    public bool MustSetPassword { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    /// <summary>
    /// The single normalisation rule for identifiers: sign-in compares lower case and trimmed, so
    /// " EMP-3001 " and "emp-3001" are the same principal. Writes and reads must both use this.
    /// </summary>
    public static string Normalise(string identifier) => identifier.Trim().ToLowerInvariant();

    public static CoreCredential Create(
        UserType userType,
        Guid subjectId,
        string identifier,
        string passwordHash,
        DateTimeOffset now) => new()
        {
            UserType = userType,
            SubjectId = subjectId,
            Identifier = Normalise(identifier),
            PasswordHash = passwordHash,
            IsActive = true,
            CreatedAt = now,
            PasswordChangedAt = now,
        };

    /// <summary>An invitation: the row exists, the hash is unusable, and first-login is the only way in.</summary>
    public static CoreCredential CreateInvitation(
        UserType userType,
        Guid subjectId,
        string identifier,
        string unusableHash,
        DateTimeOffset now) => new()
        {
            UserType = userType,
            SubjectId = subjectId,
            Identifier = Normalise(identifier),
            PasswordHash = unusableHash,
            IsActive = true,
            CreatedAt = now,
            MustSetPassword = true,
        };

    public bool IsLocked(DateTimeOffset now) => LockedUntil is not null && LockedUntil > now;

    public void RecordSuccess(DateTimeOffset now)
    {
        FailedAttempts = 0;
        LockedUntil = null;
        LastSignInAt = now;
    }

    /// <summary>
    /// Counts a wrong password and locks the account once <paramref name="maxAttempts"/> is reached.
    /// The counter restarts at zero on lock so the next window gets the same allowance.
    /// </summary>
    public void RecordFailure(DateTimeOffset now, int maxAttempts, TimeSpan lockoutDuration)
    {
        FailedAttempts++;

        if (FailedAttempts < Math.Max(1, maxAttempts))
        {
            return;
        }

        FailedAttempts = 0;
        LockedUntil = now.Add(lockoutDuration);
    }

    public void SetPassword(string passwordHash, DateTimeOffset now)
    {
        PasswordHash = passwordHash;
        PasswordChangedAt = now;
        FailedAttempts = 0;
        LockedUntil = null;
        MustSetPassword = false;
    }

    /// <summary>
    /// Marks the password as one the principal did not choose (a temporary password issued by the platform),
    /// so the next sign-in carries <c>mustChangePassword</c> and the portal routes to the change flow.
    /// </summary>
    public void RequirePasswordChange(DateTimeOffset now)
    {
        MustSetPassword = true;
        PasswordChangedAt = now;
    }

    /// <summary>Follows an employee code / PRO code rename, so the sign-in identifier stays current.</summary>
    public void Rename(string identifier) => Identifier = Normalise(identifier);

    /// <summary>Rewrites the hash after a cost increase without touching the change timestamp.</summary>
    public void UpgradeHash(string passwordHash) => PasswordHash = passwordHash;

    public void Deactivate() => IsActive = false;

    public void Reactivate() => IsActive = true;
}
