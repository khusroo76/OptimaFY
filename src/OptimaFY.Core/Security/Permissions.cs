namespace OptimaFY.Core.Security;

/// <summary>
/// Permission codes. A role is a named bundle of these (OptimumCore stores the bundle as data), and
/// the access token carries one <c>permission</c> claim per grant, so every service can authorize on
/// the capability rather than on the role slug. Codes are part of the API contract: add, never rename.
/// </summary>
public static class Permissions
{
    // Staff roster
    public const string UsersRead = "users.read";
    public const string UsersWrite = "users.write";
    public const string UsersDeactivate = "users.deactivate";

    // Role catalogue
    public const string RolesRead = "roles.read";
    public const string RolesWrite = "roles.write";

    // Organisation hierarchy
    public const string OrgRead = "org.read";
    public const string OrgWrite = "org.write";

    /// <summary>Maintains an office's calendar: country, city, working week, working day and GMT offset.</summary>
    public const string OrgCalendarWrite = "org.calendar";

    // Team membership: who works in which team, in what hierarchy role, reporting to whom
    public const string TeamsRead = "teams.read";
    public const string TeamsWrite = "teams.write";

    // Audit trail
    public const string AuditRead = "audit.read";

    // External PRO register: the partner officer who signs in with a PRO code, not an employee code
    /// <summary>Reads the external PRO register (<c>/api/v1/core/pros</c>).</summary>
    public const string ProsRead = "pros.read";

    /// <summary>Registers a PRO and activates or deactivates one.</summary>
    public const string ProsWrite = "pros.write";

    // Corporates: the PRO / business-partner organisations that submit cases on behalf of applicants
    /// <summary>Reads corporates, their members, their wallets and the demo-request list.</summary>
    public const string CorporatesRead = "corporates.read";

    /// <summary>Registers, edits and deactivates a corporate and manages its member users.</summary>
    public const string CorporatesWrite = "corporates.write";

    /// <summary>Decides a corporate's review: status, payment method and remarks.</summary>
    public const string CorporatesReview = "corporates.review";

    /// <summary>Records a manual wallet top-up for a corporate.</summary>
    public const string CorporatesWallet = "corporates.wallet";

    // Client master (OptimumCore, `docs/wiki/13-OptimumCore.md` §C)
    public const string ClientsRead = "clients.read";
    public const string ClientsWrite = "clients.write";
    public const string ClientsDeactivate = "clients.deactivate";

    /// <summary>Moves a client to another key account manager and reads the KAM lookup.</summary>
    public const string ClientsKam = "clients.kam";

    /// <summary>Binds a client to a workflow definition and migrates it to a newer global version.</summary>
    public const string ClientsCaseflow = "clients.caseflow";

    /// <summary>
    /// Maintains a client's TAT agreement: the case and insufficiency targets, their unit (working or
    /// calendar hours/days), the working week they are measured on, the traffic-light bands, the stages each
    /// clock pauses on and the follow-up plan (attempt count, delays, channels). This is the key account
    /// manager's commercial decision, so it is a grant of its own - reading a client does not let you promise
    /// a turn-around time on its behalf.
    /// </summary>
    public const string ClientsTat = "clients.tat";

    // Global design catalogues. Authoring a workflow is authoring executable logic, so it is kept
    // separate from `clients.caseflow` on purpose: an operator may bind a published definition
    // without being able to publish a new one.
    public const string WorkflowsRead = "workflows.read";
    public const string WorkflowsWrite = "workflows.write";
    public const string ChecksRead = "checks.read";
    public const string ChecksWrite = "checks.write";

    // Client onboarding (Stage 1). The lifecycle is split into three grants on purpose: the key account
    // manager who authors a client (`clients.onboarding.submit`) is not automatically allowed to drive
    // the review decision (`clients.review`) or the publication (`clients.publish`), even though the
    // seeded KAM bundle holds all three today - widening or narrowing that is a migration, not a code
    // change in an endpoint.
    /// <summary>Moves a client's onboarding record from draft to submitted, and again after a rejection.</summary>
    public const string ClientsOnboardingSubmit = "clients.onboarding.submit";

    /// <summary>Approves or rejects a submitted client configuration, and reads the review screen.</summary>
    public const string ClientsReview = "clients.review";

    /// <summary>Publishes an approved configuration: the step that makes a client eligible for cases.</summary>
    public const string ClientsPublish = "clients.publish";

    /// <summary>Authors, revises and prices a client-owned package (the offer the client sells on).</summary>
    public const string PackagesWrite = "packages.write";

    /// <summary>Reads and maintains a client package's prices, in any currency it is offered in.</summary>
    public const string PricesWrite = "prices.write";

    /// <summary>Maintains the personal-data fields pinned to a case and their per-client versions.</summary>
    public const string PersonalDataWrite = "personaldata.write";

    /// <summary>The admin-maintained reference data: countries and currencies (with their precision).</summary>
    public const string LookupsRead = "lookups.read";

    /// <summary>Maintains the country and currency masters: add a market, adjust a currency's precision.</summary>
    public const string LookupsWrite = "lookups.write";

    /// <summary>Dashboard counters and the publication overview.</summary>
    public const string ClientsReportsRead = "clients.reports.read";

    /// <summary>The client onboarding audit trail (distinct from the platform user audit).</summary>
    public const string ClientAuditRead = "clientaudit.read";

    public static readonly string[] All =
    [
        UsersRead, UsersWrite, UsersDeactivate, RolesRead, RolesWrite, OrgRead, OrgWrite, AuditRead,
        OrgCalendarWrite, TeamsRead, TeamsWrite, ProsRead, ProsWrite,
        CorporatesRead, CorporatesWrite, CorporatesReview, CorporatesWallet,
        ClientsRead, ClientsWrite, ClientsDeactivate, ClientsKam, ClientsCaseflow, ClientsTat,
        WorkflowsRead, WorkflowsWrite, ChecksRead, ChecksWrite,
        ClientsOnboardingSubmit, ClientsReview, ClientsPublish,
        PackagesWrite, PricesWrite, PersonalDataWrite,
        LookupsRead, LookupsWrite, ClientsReportsRead, ClientAuditRead,
    ];

    /// <summary>Policy name registered for a permission by <see cref="PermissionPolicies"/>.</summary>
    public static string Policy(string permission) => $"policy.permission.{permission}";
}
