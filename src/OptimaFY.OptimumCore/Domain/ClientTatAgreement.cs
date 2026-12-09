using System.Security.Cryptography;
using System.Text;
using OptimaFY.Core.Domain.Sla;

namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// The TAT agreement a key account manager authored for one client, stored as the document the clocks read.
/// </summary>
/// <remarks>
/// <para>
/// It lives here, next to the rest of the client configuration, and not in the clock: the agreement is a
/// commercial promise made by the key account manager, and the engine that measures against it is a
/// consumer. Because it is part of the client configuration it takes part in the same lifecycle - a change
/// bumps <see cref="Client.ConfigurationVersion"/>, un-publishes the record until it is reviewed again,
/// leaves an audit line and is captured in the publication snapshot - which is what makes "which TAT did this
/// case run under?" answerable.
/// </para>
/// <para>
/// The document is stored verbatim with a SHA-256 fingerprint, so two edits that produce the same promise
/// are byte-identical and a diff between two publications is meaningful.
/// </para>
/// </remarks>
public sealed class ClientTatAgreement
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid ClientId { get; private set; }

    /// <summary>The serialised <see cref="TatAgreement"/> - the exact bytes the engines are served.</summary>
    public string AgreementJson { get; private set; } = string.Empty;

    /// <summary>SHA-256 of <see cref="AgreementJson"/>.</summary>
    public string Fingerprint { get; private set; } = string.Empty;

    /// <summary>The client configuration version this agreement was authored at.</summary>
    public int ConfigurationVersion { get; private set; }

    public string UpdatedBy { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    /// <summary>The agreement as the clocks expect it. Falls back to the house default on unreadable data.</summary>
    public TatAgreement ToAgreement() => TatAgreement.FromJson(AgreementJson) ?? TatAgreement.Default();

    public static ClientTatAgreement Create(
        Guid clientId,
        TatAgreement agreement,
        int configurationVersion,
        string updatedBy,
        DateTimeOffset now)
    {
        var json = agreement.ToJson();

        return new ClientTatAgreement
        {
            ClientId = clientId,
            AgreementJson = json,
            Fingerprint = FingerprintOf(json),
            ConfigurationVersion = configurationVersion,
            UpdatedBy = Normalize(updatedBy),
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    public void Update(TatAgreement agreement, int configurationVersion, string updatedBy, DateTimeOffset now)
    {
        var json = agreement.ToJson();

        AgreementJson = json;
        Fingerprint = FingerprintOf(json);
        ConfigurationVersion = configurationVersion;
        UpdatedBy = Normalize(updatedBy);
        UpdatedAt = now;
    }

    public static string FingerprintOf(string json) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant();

    private static string Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "system" : value.Trim();
}
