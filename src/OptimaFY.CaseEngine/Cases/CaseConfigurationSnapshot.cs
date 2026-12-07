using System.Text.Json;
using OptimaFY.Core.Domain.Spokes;
using OptimaFY.Core.Messaging;

namespace OptimaFY.CaseEngine.Cases;

/// <summary>One check as it was adopted when the case started.</summary>
/// <remarks>
/// <see cref="Family"/> is optional so a snapshot pinned before families existed still deserialises;
/// <see cref="FamilyName"/> then derives the family from the check code instead of losing the grouping.
/// </remarks>
public sealed record CaseCheckSnapshot(
    string CheckCode,
    int Version,
    string Fingerprint,
    string? Family = null,
    bool IsOptional = false,
    decimal? UnitCost = null)
{
    /// <summary>The family to report under. Never null: an unlabelled check falls back to its code prefix.</summary>
    public string FamilyName => CheckFamily.Normalise(Family ?? CheckFamily.FromCheckCode(CheckCode));
}

/// <summary>
/// The package a case ran under (D6): the sold unit, frozen at the version the client had adopted. A case
/// always has one when it came in through the intake; a legacy case pinned before packages existed has none.
/// </summary>
public sealed record CasePackageSnapshot(
    string PackageCode,
    int Version,
    string Fingerprint,
    decimal Price,
    string Currency)
{
    /// <summary>Only the fields a snapshot comparison cares about.</summary>
    public bool Matches(CasePackageSnapshot other) =>
        other is not null
        && string.Equals(PackageCode, other.PackageCode, StringComparison.OrdinalIgnoreCase)
        && Version == other.Version
        && string.Equals(Fingerprint, other.Fingerprint, StringComparison.Ordinal);
}

/// <summary>
/// The configuration a case was started under: the case flow definition and version, the checks the
/// client had adopted at that moment, and the fingerprints of the exact bytes OptimumCore served.
/// <para>
/// It is captured once, at activation, and never rewritten. Adopting a newer definition for the client
/// changes what the <em>next</em> case runs; it cannot reach back into a case that is already in flight.
/// That is what makes "migrate a client" a safe operation and it is the reason the retire guard has
/// something to count.
/// </para>
/// </summary>
public sealed record CaseConfigurationSnapshot(
    string ClientCode,
    string DefinitionId,
    int DefinitionVersion,
    string DefinitionFingerprint,
    IReadOnlyList<CaseCheckSnapshot> Checks,
    DateTimeOffset PinnedAt)
{
    /// <summary>The package the case runs under, when it came in through the package pipeline (D6).</summary>
    public CasePackageSnapshot? Package { get; init; }

    /// <summary>The checks this configuration dispatches, in the order the client adopted them. The list is the
    /// case's check set: one entry per check, whatever its family, so two education checks are two entries.</summary>
    public IReadOnlyList<CheckPlan> CheckPlans => (Checks ?? [])
        .Where(check => !string.IsNullOrWhiteSpace(check.CheckCode))
        .Select(check => new CheckPlan(check.CheckCode.Trim(), check.FamilyName))
        .ToArray();

    /// <summary>
    /// What the applicant is quoted: the package price plus the unit cost of every optional member that was
    /// actually dispatched (D4). A case with no package quotes nothing.
    /// </summary>
    public decimal QuoteTotal => (Package?.Price ?? 0m) + (Checks ?? [])
        .Where(check => check.IsOptional && check.UnitCost is not null)
        .Sum(check => check.UnitCost!.Value);

    /// <summary>The families this configuration runs, deduplicated. Reporting groups on this, never on a code.</summary>
    public IReadOnlyList<string> Families => CheckPlans
        .Select(plan => plan.Family)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public IReadOnlyList<string> CheckCodes => (Checks ?? []).Select(check => check.CheckCode).ToArray();

    /// <summary>The JSON stored on the case row; its shape is the audit trail of what ran.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, EventSerializer.Options);

    public static CaseConfigurationSnapshot? FromJson(string? json) =>
        string.IsNullOrWhiteSpace(json)
            ? null
            : JsonSerializer.Deserialize<CaseConfigurationSnapshot>(json, EventSerializer.Options);
}
