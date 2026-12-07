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

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public DateTimeOffset? DeactivatedAt { get; private set; }

    /// <summary>Set when the platform started assigning cases to the client; exposed as <c>activated</c>.</summary>
    public DateTimeOffset? ActivatedAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public bool IsActive => Status == ClientStatus.Active;

    public static Client Register(
        string code,
        string nameEn,
        string addressEn,
        Guid? kamAgentId,
        DateTimeOffset now,
        string? nameAr = null,
        string? addressAr = null)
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
