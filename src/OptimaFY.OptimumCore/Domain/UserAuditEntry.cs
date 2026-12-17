namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// Audit trail for user, role and organisation changes. Append-only: there is no update or delete
/// path, and the API only exposes reads (BRD §17 audit trails).
/// </summary>
public sealed class UserAuditEntry
{
    /// <summary>
    /// What the <c>Summary</c> column holds. A caller that writes a longer sentence would lose the insert to
    /// SQL Server, so the clamp lives here instead of asking every call site to remember it (G12).
    /// </summary>
    public const int MaxSummaryLength = 1000;

    public Guid Id { get; private set; } = Guid.NewGuid();

    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>Subject id of the caller; <see cref="Guid.Empty"/> for the platform itself.</summary>
    public Guid ActorId { get; private set; }

    public string ActorName { get; private set; } = string.Empty;

    public string Action { get; private set; } = string.Empty;

    public string EntityType { get; private set; } = string.Empty;

    public Guid? EntityId { get; private set; }

    public string Summary { get; private set; } = string.Empty;

    public static UserAuditEntry Record(
        DateTimeOffset at,
        Guid actorId,
        string actorName,
        string action,
        string entityType,
        Guid? entityId,
        string summary) => new()
    {
        OccurredAt = at,
        ActorId = actorId,
        ActorName = string.IsNullOrWhiteSpace(actorName) ? "system" : actorName,
        Action = action,
        EntityType = entityType,
        EntityId = entityId,
        Summary = Clamp(summary),
    };

    /// <summary>
    /// Truncates a summary to <see cref="MaxSummaryLength"/>. The column is <c>nvarchar(1000)</c>; a summary
    /// built from user input (a name, a reason) can exceed it, and an audit row is worth more than the tail
    /// of the sentence.
    /// </summary>
    public static string Clamp(string? summary)
    {
        var value = (summary ?? string.Empty).Trim();

        return value.Length <= MaxSummaryLength ? value : value[..MaxSummaryLength];
    }
}

/// <summary>Stable audit action names; clients and reports branch on these.</summary>
public static class UserAuditActions
{
    public const string UserRegistered = "user.registered";
    public const string UserUpdated = "user.updated";
    public const string UserDeactivated = "user.deactivated";
    public const string UserActivated = "user.activated";
    public const string UserRolesChanged = "user.roles-changed";
    public const string UserOrgUnitChanged = "user.org-unit-changed";
    public const string UserTeamsChanged = "user.teams-changed";
    public const string UserPasswordChanged = "user.password-changed";
    public const string RoleCreated = "role.created";
    public const string RoleUpdated = "role.updated";
    public const string OrgUnitCreated = "org-unit.created";
    public const string OrgUnitRenamed = "org-unit.renamed";
    public const string OrgUnitMoved = "org-unit.moved";
    public const string OrgUnitLeaderChanged = "org-unit.leader-changed";
    public const string OrgUnitCalendarChanged = "org-unit.calendar-changed";
    public const string OrgUnitDeactivated = "org-unit.deactivated";
    public const string OrgUnitActivated = "org-unit.activated";

    // Client master and its configuration
    public const string ClientRegistered = "client.registered";
    public const string ClientUpdated = "client.updated";
    public const string ClientDeactivated = "client.deactivated";
    public const string ClientActivated = "client.activated";
    public const string ClientKamChanged = "client.kam-changed";
    public const string ClientCaseflowAdopted = "client.caseflow-adopted";
    public const string ClientCaseflowMigrated = "client.caseflow-migrated";
    public const string ClientCheckAdopted = "client.check-adopted";
    public const string ClientCheckMigrated = "client.check-migrated";
    public const string ClientCheckRetired = "client.check-retired";

    // A check the client wrote for itself, instead of adopting one from the global catalogue
    public const string ClientCheckAuthored = "client.check-authored";
    public const string ClientCheckRevised = "client.check-revised";

    // Global design catalogues
    public const string WorkflowDefinitionCreated = "workflow-definition.created";
    public const string WorkflowDefinitionPublished = "workflow-definition.published";
    public const string WorkflowDefinitionRetired = "workflow-definition.retired";
    public const string CheckDefinitionCreated = "check-definition.created";
    public const string CheckDefinitionPublished = "check-definition.published";
    public const string CheckDefinitionRetired = "check-definition.retired";

    // Package catalogue and the client copies taken from it
    public const string CheckPackageCreated = "check-package.created";
    public const string CheckPackagePublished = "check-package.published";
    public const string CheckPackageRetired = "check-package.retired";
    public const string ClientPackageAdopted = "client.package-adopted";
    public const string ClientPackageMigrated = "client.package-migrated";
    public const string ClientPackageRetired = "client.package-retired";

    // Client-scoped check keywords (D5)
    public const string CheckKeywordAdded = "client.check-keyword-added";
    public const string CheckKeywordRemoved = "client.check-keyword-removed";

    // Client reference codes: issued to business partners for reference-based registration (roadmap item 18)
    public const string ClientReferenceCodeIssued = "client.reference-code-issued";
    public const string ClientReferenceCodeRevoked = "client.reference-code-revoked";

    // Applicant self-service. The applicant is the actor of its own rows, so these are written through
    // UserAuditLog.RecordFor rather than Record.
    public const string ApplicantRegistered = "applicant.registered";
    public const string ApplicantProfileUpdated = "applicant.profile-updated";
    public const string ApplicantPasswordChanged = "applicant.password-changed";
    public const string ApplicantDocumentUploaded = "applicant.document-uploaded";

    // Corporates: the PRO / business-partner portal and the IMS corporate surface (roadmap item 19)
    public const string CorporateRegistered = "corporate.registered";
    public const string CorporateUpdated = "corporate.updated";
    public const string CorporateReviewed = "corporate.reviewed";
    public const string CorporateWalletToppedUp = "corporate.wallet-topped-up";
    public const string CorporateMemberAdded = "corporate.member-added";
    public const string CorporateMemberUpdated = "corporate.member-updated";
    public const string CorporateMemberRemoved = "corporate.member-removed";
    public const string CorporateMemberInvited = "corporate.member-invited";
    public const string CorporatePasswordChanged = "corporate.password-changed";
    public const string CorporateCaseSubmitted = "corporate.case-submitted";
    public const string CorporateInsufficiencyDocumentUploaded = "corporate.insufficiency-document-uploaded";
    public const string CorporateInvoiceIssued = "corporate.invoice-issued";
    public const string CorporateInvoicePaid = "corporate.invoice-paid";
    public const string CorporateFeedbackSubmitted = "corporate.feedback-submitted";
}

/// <summary>Entity type discriminator used by the audit queries.</summary>
public static class AuditEntityTypes
{
    public const string User = "user";
    public const string Role = "role";
    public const string OrgUnit = "org-unit";
    public const string TeamMembership = "team-membership";
    public const string Client = "client";
    public const string WorkflowDefinition = "workflow-definition";
    public const string CheckDefinition = "check-definition";
    public const string CheckPackage = "check-package";
    public const string Applicant = "applicant";
    public const string Corporate = "corporate";
}
