using OptimaFY.Core.Domain.Cases;

namespace OptimaFY.Core.Security;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = "optimafy";

    public string Audience { get; set; } = "optimafy-clients";

    /// <summary>HMAC-SHA256 key; must be at least 32 bytes. Overridden per environment.</summary>
    public string SigningKey { get; set; } = "optimafy-development-signing-key-0123456789abcdef";

    /// <summary>
    /// Lifetime of an access token. v1 mints a 60-minute token and pairs it with a refresh token, so a
    /// stolen bearer credential is useless within the hour instead of within the workday v0 allowed.
    /// </summary>
    public int AccessTokenMinutes { get; set; } = 60;

    /// <summary>Lifetime of a refresh token, rotated on every use so it is usable at most once.</summary>
    public int RefreshTokenMinutes { get; set; } = 480;

    public bool Validate()
    {
        return !string.IsNullOrWhiteSpace(Issuer)
               && !string.IsNullOrWhiteSpace(Audience)
               && SigningKey.Length >= 32;
    }
}

/// <summary>Service-to-service credential used for internal, non user-scoped calls.</summary>
public sealed class InternalApiKeyOptions
{
    public const string SectionName = "InternalAuth";

    public string HeaderName { get; set; } = "X-Internal-Api-Key";

    public string ApiKey { get; set; } = "optimafy-development-internal-key";
}

/// <summary>
/// Roles carried by the access token. They mirror the BRD §9 permission matrix one-to-one so a
/// role maps onto exactly one business actor (<see cref="OptimaFY.Core.Domain.Cases.CaseActor"/>).
/// </summary>
public static class Roles
{
    public const string Applicant = "applicant";
    public const string ValidationAgent = "validation_agent";
    public const string ImtAgent = "imt_agent";
    public const string TeamLeader = "team_leader";

    /// <summary>Machine credential for the client-facing egress (OptimaQB); carries no case transition.</summary>
    public const string Integration = "integration";
    public const string Admin = "admin";

    /// <summary>
    /// The client-facing account owner. It is a <em>read-only</em> role: it may see the cases of the
    /// clients it is assigned to and nothing else, and it drives no case transition. It must stay
    /// mapped onto <c>CaseActor.KeyAccountManager</c>, because an unmapped slug falls through to
    /// <c>CaseActor.System</c> in <see cref="CaseActorRoles.ToActor"/> - the highest-privilege actor.
    /// </summary>
    public const string KeyAccountManager = "key_account_manager";

    /// <summary>Machine credential; grants service-to-service endpoints only.</summary>
    public const string Internal = "internal";

    /// <summary>
    /// The external PRO: a partner officer who holds a PRO code, not an employee code. It is a
    /// read-only external role and must stay mapped onto <c>CaseActor.Pro</c>, because an unmapped
    /// slug falls through to <c>CaseActor.System</c> - the highest-privilege actor.
    /// </summary>
    public const string Pro = "pro";

    /// <summary>
    /// Finance: an internal role that reviews a corporate's payment method and records wallet top-ups. It
    /// drives no case transition (<see cref="CaseActorRoles.ToActor"/> maps it onto the read-only
    /// observer), and it is the role the corporate review screens are wired to.
    /// </summary>
    public const string Finance = "finance";

    public static readonly string[] All =
    [
        Applicant, ValidationAgent, ImtAgent, TeamLeader, Integration, Admin, KeyAccountManager, Internal,
        Pro, Finance,
    ];
}

public static class Policies
{
    /// <summary>Any authenticated business user.</summary>
    public const string BusinessUser = "policy.business-user";

    /// <summary>Machine-to-machine callers only (internal key or internal role).</summary>
    public const string InternalService = "policy.internal-service";

    /// <summary>The IMS portal user: submits cases and corrections.</summary>
    public const string Applicant = "policy.applicant";

    /// <summary>Validation agents and admins: own cases, decide sufficiency, finalise the report.</summary>
    public const string ValidationAgent = "policy.validation-agent";

    /// <summary>IMT agents, team leaders and admins: QA desk.</summary>
    public const string QualityAssurance = "policy.quality-assurance";

    /// <summary>
    /// The case list and detail read path: the validation desk plus the key account manager, who
    /// reads the cases of its own clients. Scoping is applied in the endpoint, not here, because the
    /// mapping lives in OptimumCore (<c>Client.KamAgentId</c>) and not in the token.
    /// </summary>
    public const string CaseDeskRead = "policy.case-desk-read";

    /// <summary>Admins only (catalogue and configuration management).</summary>
    public const string Administrator = "policy.administrator";

    /// <summary>
    /// The corporate (PRO) portal: a member of an approved corporate, signed in on a <c>pro</c>
    /// token. The administrator passes every policy, so it is listed too.
    /// </summary>
    public const string Corporate = "policy.corporate";
}

public static class AuthSchemes
{
    public const string Jwt = "Bearer";

    public const string Internal = "InternalApiKey";
}

public static class CaseActorRoles
{
    /// <summary>Highest privilege wins when a token carries several roles.</summary>
    public static CaseActor ToActor(IEnumerable<string> roles)
    {
        var set = new HashSet<string>(roles, StringComparer.OrdinalIgnoreCase);

        if (set.Contains(Roles.Internal)) return CaseActor.System;
        if (set.Contains(Roles.Admin)) return CaseActor.Admin;
        if (set.Contains(Roles.TeamLeader)) return CaseActor.TeamLeader;
        if (set.Contains(Roles.ImtAgent)) return CaseActor.ImtAgent;
        if (set.Contains(Roles.ValidationAgent)) return CaseActor.ValidationAgent;
        if (set.Contains(Roles.Integration)) return CaseActor.Integration;
        // Must come before the fallback, like the KAM branch below: an unmapped external role would
        // resolve to CaseActor.System.
        if (set.Contains(Roles.Pro)) return CaseActor.Pro;

        if (set.Contains(Roles.Applicant)) return CaseActor.Applicant;

        // Must come before the fallback: without this branch a KAM token would resolve to
        // CaseActor.System, which outranks every desk actor in the transition matrix.
        if (set.Contains(Roles.KeyAccountManager)) return CaseActor.KeyAccountManager;

        // Finance is an internal role that reviews corporates and records top-ups; it never touches a
        // case, so it is mapped onto the read-only observer rather than falling through to System.
        if (set.Contains(Roles.Finance)) return CaseActor.KeyAccountManager;

        return CaseActor.System;
    }

    public static string ToRole(CaseActor actor) => actor switch
    {
        CaseActor.Applicant => Roles.Applicant,
        CaseActor.ValidationAgent => Roles.ValidationAgent,
        CaseActor.ImtAgent => Roles.ImtAgent,
        CaseActor.TeamLeader => Roles.TeamLeader,
        CaseActor.Integration => Roles.Integration,
        CaseActor.Pro => Roles.Pro,
        CaseActor.Admin => Roles.Admin,
        CaseActor.KeyAccountManager => Roles.KeyAccountManager,
        _ => Roles.Internal,
    };

    /// <summary>
    /// The desk: actors that are assigned cases and drive them. The key account manager is
    /// deliberately absent - it observes and must never be an assignment target.
    /// </summary>
    public static bool IsStaff(CaseActor actor) =>
        actor is CaseActor.ValidationAgent or CaseActor.ImtAgent or CaseActor.TeamLeader
            or CaseActor.Integration or CaseActor.Admin;

    /// <summary>Read-only observers: they may see a case but drive no transition.</summary>
    public static bool IsObserver(CaseActor actor) =>
        actor is CaseActor.KeyAccountManager or CaseActor.Pro;
}
