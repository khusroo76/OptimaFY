namespace OptimaFY.Core.Domain.Spokes;

/// <summary>
/// One check a case will run: the identity of the check and the family it reports under. A case dispatches
/// a list of these, so "two education checks on one case" is two entries with two codes, not a conflict.
/// </summary>
public sealed record CheckPlan(string CheckCode, string Family)
{
    public static CheckPlan Create(string checkCode, string? family) =>
        new((checkCode ?? string.Empty).Trim(), CheckFamily.Normalise(family ?? CheckFamily.FromCheckCode(checkCode)));
}

/// <summary>
/// The platform's own checks. Used only when a case could not be pinned to a client configuration, which
/// is what every case ran before pinning existed: a named default, not an identity.
/// </summary>
public static class PlatformCheckCatalog
{
    public static readonly IReadOnlyList<CheckPlan> Defaults =
    [
        new("EDUCATION", CheckFamily.Education),
        new("EMPLOYMENT", CheckFamily.Employment),
        new("CERTIFICATION", CheckFamily.Certification),
    ];
}
