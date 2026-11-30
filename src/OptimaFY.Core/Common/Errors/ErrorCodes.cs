namespace OptimaFY.Core.Common.Errors;

/// <summary>
/// Stable error codes. Clients must branch on these, never on the message text.
/// </summary>
public static class ErrorCodes
{
    public const string ValidationFailed = "validation_failed";
    public const string NotFound = "not_found";
    public const string Conflict = "conflict";
    public const string Forbidden = "forbidden";
    public const string Unauthorized = "unauthorized";
    public const string Unexpected = "unexpected_error";
    public const string DependencyUnavailable = "dependency_unavailable";

    // Case state machine
    public const string InvalidTransition = "invalid_case_transition";
    public const string ReasonRequired = "reason_required";
    public const string OwnerRequired = "owner_required";
    public const string CaseReadOnly = "case_read_only";
    public const string ChecksNotStarted = "checks_not_started";
    public const string ChecksNotTerminal = "checks_not_terminal";
    public const string ReportNotComposed = "case_report_not_composed";

    // Assignment
    public const string OwnerUnchanged = "owner_unchanged";
    public const string NoAgentAvailable = "no_agent_available";

    // Documents
    public const string DocumentTooLarge = "document_too_large";
    public const string DocumentTypeNotAllowed = "document_type_not_allowed";
    public const string DocumentLimitExceeded = "document_limit_exceeded";

    // Insufficiency
    public const string InsufficiencyNotFound = "insufficiency_not_found";
    public const string InsufficiencyAlreadyOpen = "insufficiency_already_open";
    public const string InsufficiencyClosed = "insufficiency_closed";
    public const string InsufficiencyNotDue = "insufficiency_not_due";
    public const string AttemptOutOfSequence = "attempt_out_of_sequence";
    public const string AttemptAlreadyPerformed = "attempt_already_performed";
    public const string BackDatingNotAllowed = "back_dating_not_allowed";
    public const string SlaExpired = "sla_expired";
    public const string StatusNotAllowed = "insufficiency_status_not_allowed";

    // Service levels (per customer)
    public const string SlaProfileNotFound = "sla_profile_not_found";
    public const string SlaProfileInvalid = "sla_profile_invalid";

    // Spokes
    public const string SpokeAlreadyStarted = "spoke_already_started";
    public const string SpokeNotTerminal = "spoke_not_terminal";
    public const string ResultImmutable = "spoke_result_immutable";
    public const string ResultRequired = "spoke_result_required";

    // Integration
    public const string DeliveryNotFound = "delivery_not_found";
    public const string InvalidSignature = "invalid_signature";

    // Notifications
    public const string NotificationNotFound = "notification_not_found";
    public const string NotificationNotRetryable = "notification_not_retryable";
    public const string NotificationTemplateNotFound = "notification_template_not_found";
    public const string NotificationTemplateExists = "notification_template_exists";
    public const string NotificationTemplateMissing = "notification_template_missing";

    // OptimumCore: users, roles and the organisation hierarchy
    public const string UserNotFound = "user_not_found";
    public const string UserLeadsOrgUnit = "user_leads_org_unit";
    public const string RoleNotFound = "role_not_found";
    public const string RoleImmutable = "role_immutable";
    public const string RoleInUse = "role_in_use";
    public const string OrgUnitNotFound = "org_unit_not_found";
    public const string OrgUnitCodeExists = "org_unit_code_exists";
    public const string OrgUnitLevelInvalid = "org_unit_level_invalid";
    public const string OrgUnitCycle = "org_unit_cycle";
    public const string OrgUnitHasChildren = "org_unit_has_children";
    public const string OrgUnitHasMembers = "org_unit_has_members";
    public const string OrgUnitInactive = "org_unit_inactive";
    public const string OrgUnitLeaderNotMember = "org_unit_leader_not_member";
    public const string OrgUnitRootExists = "org_unit_root_exists";

    /// <summary>Maps a domain error code onto the HTTP status code returned by the API.</summary>
    public static int ToStatusCode(string code) => code switch
    {
        ValidationFailed or ReasonRequired or BackDatingNotAllowed or ResultRequired
            or SlaProfileInvalid or InsufficiencyNotDue or OrgUnitLevelInvalid => 400,
        Unauthorized => 401,
        Forbidden or InvalidSignature => 403,
        NotFound or InsufficiencyNotFound or DeliveryNotFound or SpokeAlreadyStarted
            or NotificationNotFound or NotificationTemplateNotFound or SlaProfileNotFound
            or UserNotFound or RoleNotFound or OrgUnitNotFound => 404,
        OwnerUnchanged or InsufficiencyAlreadyOpen or AttemptAlreadyPerformed
            or AttemptOutOfSequence or ResultImmutable or SpokeNotTerminal
            or NotificationNotRetryable or NotificationTemplateExists
            or UserLeadsOrgUnit or RoleImmutable or RoleInUse or OrgUnitCodeExists
            or OrgUnitCycle or OrgUnitHasChildren or OrgUnitHasMembers or OrgUnitInactive
            or OrgUnitLeaderNotMember or OrgUnitRootExists => 409,
        // "conflict" means the item is not in the state the request assumes (nothing marked to clear,
        // a duplicate handover…), so it answers 409 like the concurrency path in ApiExceptionMiddleware.
        Conflict => 409,
        NoAgentAvailable or DependencyUnavailable => 503,
        _ => 422,
    };
}
