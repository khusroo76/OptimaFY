namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// A registration code a client issues to its business partners (roadmap item 18, the
/// <c>EnableReferenceBasedRegistration</c> portal switch). A partner who registers with the code is bound to
/// the client that issued it - the code names the client on the public registration form - and the redemption
/// is what <see cref="LastUsedAt"/> and <see cref="UseCount"/> record for the client's counters.
/// <para>
/// Codes are unique platform-wide: the code is what answers "which client?", so two clients cannot share one.
/// A revoked code is kept (not deleted) so the counters can still explain the codes a client issued.
/// </para>
/// </summary>
public sealed class ClientReferenceCode
{
    public const int MinCodeLength = 4;
    public const int MaxCodeLength = 40;
    public const int MaxLabelLength = 200;

    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid ClientId { get; private set; }

    /// <summary>The canonical form of the code (trimmed, upper case); every lookup goes through it.</summary>
    public string Code { get; private set; } = string.Empty;

    /// <summary>What the code is for, e.g. "Chamber of Commerce partners". Free text for the IMS list.</summary>
    public string? Label { get; private set; }

    public bool IsActive { get; private set; } = true;

    public int UseCount { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string CreatedBy { get; private set; } = string.Empty;

    public DateTimeOffset? RevokedAt { get; private set; }

    public DateTimeOffset? LastUsedAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static ClientReferenceCode Issue(
        Guid clientId,
        string? code,
        string? label,
        string createdBy,
        DateTimeOffset now) => new()
    {
        ClientId = clientId,
        Code = string.IsNullOrWhiteSpace(code) ? Generate() : Normalise(code),
        Label = string.IsNullOrWhiteSpace(label) ? null : label.Trim(),
        CreatedAt = now,
        CreatedBy = string.IsNullOrWhiteSpace(createdBy) ? "system" : createdBy,
    };

    /// <summary>Stops the code being accepted. A revoked code is kept: its redemptions stay explainable.</summary>
    public void Revoke(DateTimeOffset now)
    {
        if (!IsActive)
        {
            return;
        }

        IsActive = false;
        RevokedAt = now;
    }

    /// <summary>Records one registration that used the code; the counters read <see cref="LastUsedAt"/>.</summary>
    public void Redeem(DateTimeOffset now)
    {
        UseCount++;
        LastUsedAt = now;
    }

    /// <summary>The case-folded form the unique index and every lookup use.</summary>
    public static string Normalise(string? code) => (code ?? string.Empty).Trim().ToUpperInvariant();

    /// <summary>A generated code: <c>REF-</c> plus eight hexadecimal characters.</summary>
    public static string Generate() => $"REF-{Guid.NewGuid():N}"[..12].ToUpperInvariant();

    /// <summary>Letters, digits, <c>-</c> and <c>_</c>, 4 to 40 characters; a code is typed by a person.</summary>
    public static bool IsValidCode(string? code)
    {
        var normalised = Normalise(code);

        return normalised.Length is >= MinCodeLength and <= MaxCodeLength
            && normalised.All(character => char.IsLetterOrDigit(character) || character is '-' or '_');
    }
}
