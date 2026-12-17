namespace OptimaFY.OptimumCore.Domain;

/// <summary>Lifecycle of the client master row. Clients are deactivated, never deleted.</summary>
public enum ClientStatus
{
    Active = 1,
    Inactive = 2,
}

/// <summary>
/// Lifecycle of a client-owned configuration row. A copy is created <see cref="Draft"/> only when it
/// is authored in place; adopting a published global version lands directly on <see cref="Active"/>.
/// <see cref="Retired"/> rows are kept: a case that started under them must still be explainable.
/// </summary>
public enum ConfigurationStatus
{
    Draft = 1,
    Active = 2,
    Retired = 3,
}

/// <summary>Why a client's configuration moved. Drives the history timeline the UI renders.</summary>
public enum ConfigurationChangeType
{
    /// <summary>The client took a global definition for the first time (copy-on-adopt).</summary>
    Adopted = 1,

    /// <summary>The client moved to a newer global version of a definition it already held.</summary>
    Migrated = 2,

    /// <summary>The configuration was superseded or switched off.</summary>
    Retired = 3,

    /// <summary>The client master row itself changed (name, address, owner).</summary>
    ClientUpdated = 4,

    /// <summary>An amount of a client package moved, or a currency joined or left its price list.</summary>
    Repriced = 5,

    /// <summary>The client wrote a check of its own; there is no catalogue row behind it.</summary>
    Authored = 6,

    /// <summary>An authored check was revised: the previous body is retired and a new version takes over.</summary>
    Revised = 7,
}

/// <summary>
/// A client (customer) of the platform. The business key is <see cref="ClientCode"/>, 2-10 characters,
/// upper case; <see cref="ClientCodeNormalized"/> carries the case-folded copy every lookup uses.
/// The code is conformed at construction, so no caller can store a lower-case code, and the same shape
/// rule holds on SQL Server and on the InMemory provider the tests run on.
/// </summary>
public sealed class Client
{
    public const int MinCodeLength = 2;
    public const int MaxCodeLength = 10;

    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>Conformed business key: upper case, letters/digits/dashes. Immutable once created.</summary>
    public string ClientCode { get; private set; } = string.Empty;

    /// <summary>Case-folded copy of <see cref="ClientCode"/>; every lookup goes through this column.</summary>
    public string ClientCodeNormalized { get; private set; } = string.Empty;

    public string ClientNameEn { get; private set; } = string.Empty;

    public string? ClientNameAr { get; private set; }

    public string ClientAddressEn { get; private set; } = string.Empty;

    public string? ClientAddressAr { get; private set; }

    /// <summary>The key account manager: an <see cref="Agent"/> holding the <c>key_account_manager</c> role.</summary>
    public Guid? KamAgentId { get; private set; }

    public ClientStatus Status { get; private set; } = ClientStatus.Active;

    /// <summary>
    /// B2B (default) or B2C. A B2C client's applicants pay before the case is created; a B2B client's
    /// applicants submit without a payment step. Configurable per client, existing clients stay B2B.
    /// </summary>
    public string PaymentType { get; private set; } = PaymentTypes.B2B;

    /// <summary>
    /// The business-partner portal switch (roadmap item 18): when on, a business partner (PRO) may register
    /// against this client. A corporate registration that names a client with this off is refused.
    /// </summary>
    public bool EnableBusinessPartners { get; private set; }

    /// <summary>
    /// When on, a business partner that registers against this client is approved on the spot instead of
    /// queued Pending for the IMS review. Only meaningful with <see cref="EnableBusinessPartners"/>.
    /// </summary>
    public bool AutoApproveBusinessPartners { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public DateTimeOffset? DeactivatedAt { get; private set; }

    /// <summary>Set when the platform started assigning cases to the client; exposed as <c>activated</c>.</summary>
    public DateTimeOffset? ActivatedAt { get; private set; }

    /// <summary>ISO 3166-1 alpha-2, from the country master. Optional at registration, required to publish.</summary>
    public string? CountryCode { get; private set; }

    /// <summary>
    /// The master row as it read when the country was chosen - see <see cref="CountrySnapshot"/>. The code is what
    /// the platform groups on; this is what the screen prints, frozen so a rename in the master cannot rewrite the
    /// address block of a client that was registered under the old label.
    /// </summary>
    public string? CountrySnapshotJson { get; private set; }

    /// <summary>
    /// Where the client sits in onboarding - a second axis next to <see cref="Status"/>. It is what
    /// publication keys on; <see cref="Status"/> stays the load-bearing "may we do business with it" flag.
    /// </summary>
    public ClientOnboardingStatus OnboardingStatus { get; private set; } = ClientOnboardingStatus.Draft;

    /// <summary>
    /// Bumped by every configuration change (workflow, checks, packages, prices, personal-data fields).
    /// A review decision and a publication both name the version they were taken on, which is how
    /// "approve what I saw" stays true after the record moves on.
    /// </summary>
    public int ConfigurationVersion { get; private set; }

    /// <summary>The configuration version that was released. Differs from the live one after a later edit.</summary>
    public int PublishedVersion { get; private set; }

    public DateTimeOffset? SubmittedAt { get; private set; }

    public DateTimeOffset? ApprovedAt { get; private set; }

    public DateTimeOffset? RejectedAt { get; private set; }

    /// <summary>The reviewer's reason for the last rejection. Cleared when the client is resubmitted.</summary>
    public string? RejectionReason { get; private set; }

    public DateTimeOffset? PublishedAt { get; private set; }

    public bool IsPublished => OnboardingStatus == ClientOnboardingStatus.Published;

    /// <summary>True when the record was edited after it was released, so the release no longer describes it.</summary>
    public bool HasUnpublishedChanges => ConfigurationVersion != PublishedVersion;

    public byte[] RowVersion { get; set; } = [];

    public bool IsActive => Status == ClientStatus.Active;

    public static Client Register(
        string code,
        string nameEn,
        string addressEn,
        Guid? kamAgentId,
        DateTimeOffset now,
        string? nameAr = null,
        string? addressAr = null,
        string? countryCode = null)
    {
        var conformed = ConformCode(code);

        return new Client
        {
            ClientCode = conformed,
            ClientCodeNormalized = Normalize(conformed),
            ClientNameEn = RequireText(nameEn, 200, "A client name is required."),
            ClientNameAr = OptionalText(nameAr, 200),
            ClientAddressEn = RequireText(addressEn, 400, "A client address is required."),
            ClientAddressAr = OptionalText(addressAr, 400),
            KamAgentId = kamAgentId,
            Status = ClientStatus.Active,
            CountryCode = string.IsNullOrWhiteSpace(countryCode) ? null : Country.Normalize(countryCode),
            OnboardingStatus = ClientOnboardingStatus.Draft,
            ConfigurationVersion = 0,
            PublishedVersion = 0,
            CreatedAt = now,
            ActivatedAt = now,
        };
    }

    /// <summary>Omitted members keep their value, so a partial edit never blanks a field by accident.</summary>
    public void Update(
        string? nameEn,
        string? addressEn,
        DateTimeOffset now,
        string? nameAr = null,
        string? addressAr = null)
    {
        if (!string.IsNullOrWhiteSpace(nameEn))
        {
            ClientNameEn = RequireText(nameEn, 200, "A client name is required.");
        }

        if (!string.IsNullOrWhiteSpace(addressEn))
        {
            ClientAddressEn = RequireText(addressEn, 400, "A client address is required.");
        }

        if (nameAr is not null)
        {
            ClientNameAr = OptionalText(nameAr, 200);
        }

        if (addressAr is not null)
        {
            ClientAddressAr = OptionalText(addressAr, 400);
        }

        UpdatedAt = now;
    }

    public void AssignKam(Guid? kamAgentId, DateTimeOffset now)
    {
        KamAgentId = kamAgentId;
        UpdatedAt = now;
    }

    /// <summary>Switches how this client's applicants pay: <c>B2B</c> (no upfront payment) or <c>B2C</c>.</summary>
    public void ConfigurePaymentType(string paymentType, DateTimeOffset now)
    {
        if (!PaymentTypes.IsValid(paymentType))
        {
            throw new ArgumentException("Payment type must be B2B or B2C.", nameof(paymentType));
        }

        PaymentType = PaymentTypes.Normalize(paymentType);
        UpdatedAt = now;
    }

    /// <summary>
    /// The two business-partner portal switches. Auto-approval is meaningless without registration, so
    /// turning registration off turns auto-approval off with it.
    /// </summary>
    public void ConfigurePortalFeatures(
        bool enableBusinessPartners,
        bool autoApproveBusinessPartners,
        DateTimeOffset now)
    {
        EnableBusinessPartners = enableBusinessPartners;
        AutoApproveBusinessPartners = enableBusinessPartners && autoApproveBusinessPartners;
        UpdatedAt = now;
    }

    public void Deactivate(DateTimeOffset now)
    {
        Status = ClientStatus.Inactive;
        DeactivatedAt = now;
        UpdatedAt = now;
    }

    public void Activate(DateTimeOffset now)
    {
        Status = ClientStatus.Active;
        DeactivatedAt = null;
        ActivatedAt ??= now;
        UpdatedAt = now;
    }

    /// <summary>Moves the client to another country. The code is conformed; the master validates it.</summary>
    /// <summary>
    /// Moves the client to another country. The code is conformed; the master validates it. The caller passes the
    /// snapshot it read from the master, which is frozen here: moving to the same country again refreshes it, and
    /// clearing the country clears both.
    /// </summary>
    public void SetCountry(string? countryCode, DateTimeOffset now, string? snapshotJson = null)
    {
        var code = string.IsNullOrWhiteSpace(countryCode) ? null : Country.Normalize(countryCode);

        CountryCode = code;
        CountrySnapshotJson = code is null ? null : snapshotJson ?? CountrySnapshotJson;
        UpdatedAt = now;
    }

    /// <summary>
    /// Records that the client's configuration moved on. Every change to what a client runs bumps this,
    /// and a released record that is edited falls back to <see cref="ClientOnboardingStatus.Draft"/>: the
    /// approval covered the version that was reviewed, not the one that replaced it. The previous
    /// release is remembered in <see cref="PublishedVersion"/> so live cases stay explainable.
    /// </summary>
    public int BumpConfiguration(DateTimeOffset now)
    {
        ConfigurationVersion++;
        UpdatedAt = now;

        if (OnboardingStatus is ClientOnboardingStatus.Submitted
            or ClientOnboardingStatus.Approved
            or ClientOnboardingStatus.Published)
        {
            OnboardingStatus = ClientOnboardingStatus.Draft;
            SubmittedAt = null;
            ApprovedAt = null;
        }

        return ConfigurationVersion;
    }

    /// <summary>Hands the record to review, or hands it back after a rejection.</summary>
    public void Submit(DateTimeOffset now)
    {
        if (OnboardingStatus is not (ClientOnboardingStatus.Draft or ClientOnboardingStatus.Rejected))
        {
            throw new InvalidOperationException(
                $"A client in status '{OnboardingStatus}' cannot be submitted.");
        }

        OnboardingStatus = ClientOnboardingStatus.Submitted;
        SubmittedAt = now;
        RejectedAt = null;
        RejectionReason = null;
        UpdatedAt = now;
    }

    public void Approve(DateTimeOffset now)
    {
        if (OnboardingStatus != ClientOnboardingStatus.Submitted)
        {
            throw new InvalidOperationException(
                $"A client in status '{OnboardingStatus}' cannot be approved.");
        }

        OnboardingStatus = ClientOnboardingStatus.Approved;
        ApprovedAt = now;
        UpdatedAt = now;
    }

    /// <summary>A rejection carries a reason and nothing else; it is what the author has to answer.</summary>
    public void Reject(string reason, DateTimeOffset now)
    {
        if (OnboardingStatus != ClientOnboardingStatus.Submitted)
        {
            throw new InvalidOperationException(
                $"A client in status '{OnboardingStatus}' cannot be rejected.");
        }

        OnboardingStatus = ClientOnboardingStatus.Rejected;
        RejectedAt = now;
        RejectionReason = RequireText(reason, 1000, "A rejection reason is required.");
        UpdatedAt = now;
    }

    public void Publish(DateTimeOffset now)
    {
        if (OnboardingStatus != ClientOnboardingStatus.Approved)
        {
            throw new InvalidOperationException(
                $"A client in status '{OnboardingStatus}' cannot be published.");
        }

        OnboardingStatus = ClientOnboardingStatus.Published;
        PublishedVersion = ConfigurationVersion;
        PublishedAt = now;
        UpdatedAt = now;
    }

    /// <summary>Entity equivalence folded for the database: SQL Server is case-insensitive, InMemory is not.</summary>
    public static string Normalize(string? code) => (code ?? string.Empty).Trim().ToUpperInvariant();

    /// <summary>Conforms a code or throws: the only way to reach the constructor, so the shape is guaranteed.</summary>
    public static string ConformCode(string code)
    {
        var conformed = Normalize(code);

        if (!IsValidCode(conformed))
        {
            throw new ArgumentException(
                $"A client code is {MinCodeLength}-{MaxCodeLength} letters, digits or dashes and cannot start or end with a dash.",
                nameof(code));
        }

        return conformed;
    }

    /// <summary>Non-throwing form the service uses to answer <c>client_code_invalid</c> instead of a 500.</summary>
    public static bool IsValidCode(string? code)
    {
        var value = (code ?? string.Empty).Trim();

        return value.Length is >= MinCodeLength and <= MaxCodeLength
            && value.All(character => char.IsAsciiLetterOrDigit(character) || character == '-')
            && !value.StartsWith('-')
            && !value.EndsWith('-');
    }

    private static string RequireText(string? value, int maxLength, string message)
    {
        var trimmed = (value ?? string.Empty).Trim();

        if (trimmed.Length == 0)
        {
            throw new ArgumentException(message, nameof(value));
        }

        return trimmed.Length > maxLength
            ? throw new ArgumentException($"Value cannot exceed {maxLength} characters.", nameof(value))
            : trimmed;
    }

    private static string? OptionalText(string? value, int maxLength)
    {
        var trimmed = (value ?? string.Empty).Trim();

        if (trimmed.Length == 0)
        {
            return null;
        }

        return trimmed.Length > maxLength
            ? throw new ArgumentException($"Value cannot exceed {maxLength} characters.", nameof(value))
            : trimmed;
    }
}
