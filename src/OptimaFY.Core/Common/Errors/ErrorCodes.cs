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

    // Office calendar (U1-U4) and team membership (H14-H16)
    public const string OrgUnitCalendarRequired = "org_unit_calendar_required";
    public const string OrgUnitCalendarNotAllowed = "org_unit_calendar_not_allowed";
    public const string OrgUnitCalendarInvalid = "org_unit_calendar_invalid";
    public const string OrgUnitNotSeat = "org_unit_not_seat";
    public const string TeamMembershipRequired = "team_membership_required";
    public const string TeamRoleInvalid = "team_role_invalid";
    public const string TeamReportsToInvalid = "team_reports_to_invalid";
    public const string TeamNotInAgentUnit = "team_not_in_agent_unit";
    public const string TeamCycle = "team_cycle";

    // Sign-in (`POST /api/v1/core/auth/login` and the legacy token routes)
    /// <summary>Unknown identifier and wrong password answer with this one code, on purpose.</summary>
    public const string InvalidCredentials = "invalid_credentials";
    public const string AccountInactive = "account_inactive";
    public const string AccountLocked = "account_locked";
    public const string PasswordAlreadySet = "password_already_set";
    /// <summary>A route whose contract exists on paper but is not built in this release.</summary>
    public const string NotImplemented = "not_implemented";

    // The external PRO register (/api/v1/core/pros)
    public const string ProNotFound = "pro_not_found";
    public const string DuplicateProCode = "duplicate_pro_code";

    /// <summary>A role code that is not in the catalogue: a validation answer, never a 404.</summary>
    public const string InvalidRole = "invalid_role";

    // Password management (first-login, change-password). Each unmet rule carries its own code.
    public const string PasswordPolicy = "password_policy";
    public const string PasswordMismatch = "password_mismatch";
    public const string CurrentPasswordInvalid = "current_password_invalid";

    // Token lifecycle: logout, refresh and the shared JWT validation
    public const string TokenRevoked = "token_revoked";
    public const string RefreshTokenInvalid = "refresh_token_invalid";

    // The v1 second factor (`POST /api/v1/core/auth/verify-otp`)
    public const string OtpInvalid = "otp_invalid";
    public const string OtpExpired = "otp_expired";
    public const string OtpAlreadyUsed = "otp_already_used";
    public const string OtpAttemptsExceeded = "otp_attempts_exceeded";
    /// <summary><c>isDev: 1</c> on a host that does not expose one-time codes.</summary>
    public const string DevOtpNotEnabled = "dev_otp_not_enabled";

    // v1 user management (`/api/v1/core/users`): the roster is keyed on employee code and email
    public const string DuplicateEmployeeCode = "duplicate_employee_code";
    public const string DuplicateEmail = "duplicate_email";
    public const string CannotDeactivateSelf = "cannot_deactivate_self";
    public const string LastSuperAdmin = "last_super_admin";

    // Client master (`/api/v1/core/clients`)
    public const string ClientNotFound = "client_not_found";
    public const string ClientCodeExists = "duplicate_client_code";
    public const string ClientInactive = "client_inactive";
    public const string KamNotFound = "kam_not_found";
    public const string KamIneligible = "kam_not_eligible";
    public const string KamInactive = "kam_inactive";

    /// <summary>A client keeps its key account manager while any of its cases is in flight.</summary>
    public const string ClientHasOpenCases = "client_has_open_cases";

    /// <summary>A global definition cannot be retired while an in-flight case still runs it.</summary>
    public const string DefinitionInUse = "definition_in_use";

    /// <summary>The client exists but is not configured well enough to run a case (no workflow or no checks).</summary>
    public const string ClientNotReady = "client_not_ready";

    // Client -> workflow definition binding
    public const string CaseflowNotFound = "caseflow_not_found";

    // Global workflow design catalogue (`/api/v1/core/workflow-definitions`)
    public const string WorkflowDefinitionNotFound = "workflow_definition_not_found";
    public const string WorkflowDefinitionExists = "workflow_definition_exists";
    public const string WorkflowNotAssignable = "workflow_not_assignable";
    public const string WorkflowVersionUnknown = "workflow_version_unknown";
    public const string UnsupportedActivityType = "unsupported_activity_type";

    // Global check design catalogue (`/api/v1/core/check-definitions`)
    public const string CheckDefinitionNotFound = "check_definition_not_found";
    public const string CheckCodeExists = "check_code_exists";
    public const string CheckDefinitionInvalid = "check_definition_invalid";
    public const string CheckDefinitionVersionUnknown = "check_definition_version_unknown";
    public const string CheckNotConfigured = "check_not_configured_for_client";

    /// <summary>Families are data (D1), but a check with no family cannot be reported on, so publishing needs one.</summary>
    public const string CheckFamilyMissing = "check_family_missing";

    /// <summary>A client may only adopt or package a check that has at least one published version.</summary>
    public const string CheckNotPublished = "check_not_published";

    // Check packages (global catalogue `/api/v1/core/check-packages`, per-client copies)
    public const string PackageDefinitionNotFound = "check_package_not_found";
    public const string PackageCodeExists = "check_package_exists";
    public const string PackageInvalid = "check_package_invalid";
    public const string PackageVersionUnknown = "check_package_version_unknown";
    public const string PackageHasNoChecks = "package_has_no_checks";
    public const string PackageInUse = "check_package_in_use";
    public const string DuplicateCheckInPackage = "duplicate_check_in_package";
    public const string OptionalCheckNeedsPrice = "optional_check_needs_price";
    public const string PackageNotConfigured = "package_not_configured_for_client";

    // Client-scoped check keywords (D5)
    public const string CheckKeywordExists = "check_keyword_exists";
    public const string CheckKeywordNotFound = "check_keyword_not_found";

    // Client reference codes (roadmap item 18, reference-based registration)
    /// <summary>No live reference code answers to the value given on the registration form.</summary>
    public const string ReferenceCodeInvalid = "reference_code_invalid";

    /// <summary>The reference code is already issued; codes are unique platform-wide.</summary>
    public const string ReferenceCodeExists = "reference_code_exists";

    /// <summary>No reference code with that id belongs to the client.</summary>
    public const string ReferenceCodeNotFound = "reference_code_not_found";

    // Client onboarding (Stage 1): draft -> submitted -> approved/rejected -> published
    /// <summary>The action does not apply to the client's current onboarding status.</summary>
    public const string ClientOnboardingStateInvalid = "client_onboarding_state_invalid";
    public const string ClientPublishBlocked = "client_publish_blocked";
    public const string ClientRejectionReasonRequired = "client_rejection_reason_required";
    public const string ClientNotPublished = "client_not_published";

    // Client-owned packages, their member checks and their prices
    public const string ClientPackageNotFound = "client_package_not_found";
    public const string ClientPackageCodeExists = "client_package_code_exists";
    public const string ClientPackageInvalid = "client_package_invalid";
    public const string ClientPackageVersionUnknown = "client_package_version_unknown";
    public const string ClientPackagePriceMissing = "client_package_price_missing";
    public const string ClientPackageCurrencyNotPriced = "client_package_currency_not_priced";
    public const string ClientCheckNotFound = "client_check_not_found";
    public const string ClientCheckCodeExists = "client_check_code_exists";
    public const string ClientCheckInvalid = "client_check_invalid";
    public const string ClientCheckNotAuthored = "client_check_not_authored";

    // Personal-data fields pinned to a case
    public const string PersonalDataFieldNotFound = "personal_data_field_not_found";
    public const string PersonalDataFieldExists = "personal_data_field_exists";
    public const string PersonalDataFieldInvalid = "personal_data_field_invalid";

    // Admin-maintained reference data (countries, currencies)
    public const string CountryNotFound = "country_not_found";
    public const string CountryCodeExists = "country_code_exists";
    public const string CountryInactive = "country_inactive";
    public const string CurrencyNotFound = "currency_not_found";
    public const string CurrencyCodeExists = "currency_code_exists";
    public const string CurrencyInactive = "currency_inactive";
    public const string CurrencyPrecisionInvalid = "currency_precision_invalid";

    // Reference data (`/api/v1/core/reference-data`): one module, one set of answers, whatever the set holds
    public const string LookupSetUnknown = "lookup_set_unknown";
    public const string LookupItemNotFound = "lookup_item_not_found";
    public const string LookupItemExists = "lookup_item_exists";

    /// <summary>Something holds the value, so the row may not be removed or switched off. The holders ride along.</summary>
    public const string LookupInUse = "lookup_in_use";

    /// <summary>The rows live in a master table of their own: deactivate, never delete.</summary>
    public const string LookupDeleteNotSupported = "lookup_delete_not_supported";
    public const string CurrencyRateExists = "currency_rate_exists";
    public const string CurrencyRateMissing = "currency_rate_missing";

    // Intake (`POST /internal/intake/resolve` and `/api/cases/intake`)
    public const string IntakeDuplicateCheck = "intake_duplicate_check";
    public const string IntakeCheckUnresolved = "intake_check_unresolved";
    public const string IntakeDocumentMissing = "intake_document_missing";

    // Applicant self-service (`/api/v1/core/applicant`): sign-up, sign-in, password, profile, documents
    /// <summary>The email or identity document is already registered against this customer (client).</summary>
    public const string DuplicateApplicant = "duplicate_applicant";
    public const string ApplicantNotFound = "applicant_not_found";
    public const string ApplicantInactive = "applicant_inactive";

    /// <summary>
    /// The applicant has a case in flight, so the profile details the case was opened with are locked until
    /// it is finalised (the case is the record of what was validated).
    /// </summary>
    public const string CaseInProgress = "case_in_progress";

    /// <summary>The submitted payload carries no machine-readable zone (MRZ) the parser can recognise.</summary>
    public const string MrzUnreadable = "mrz_unreadable";

    /// <summary>An MRZ line was found but a check digit or a date fails, so the read is not trusted.</summary>
    public const string MrzInvalid = "mrz_invalid";

    /// <summary>The payload is an image and this host has no OCR engine configured to read it.</summary>
    public const string MrzOcrUnavailable = "mrz_ocr_unavailable";

    /// <summary>The identity-document type is not in the <c>identity-document-types</c> reference-data set.</summary>
    public const string IdentityDocumentTypeNotAllowed = "identity_document_type_not_allowed";
    public const string IdentityDocumentNotFound = "identity_document_not_found";

    // Corporates: the PRO / business-partner portal and the IMS corporate surface
    /// <summary>The email already belongs to a staff member, another PRO or another corporate's user.</summary>
    public const string DuplicateCorporateEmail = "duplicate_corporate_email";
    public const string CorporateNotFound = "corporate_not_found";
    public const string CorporateMemberNotFound = "corporate_member_not_found";

    /// <summary>No corporate user has that mailbox, so a forgotten-password request has nothing to reset.</summary>
    public const string CorporateUserNotFound = "corporate_user_not_found";

    /// <summary>The corporate is pending review, suspended or rejected, so the portal refuses the action.</summary>
    public const string CorporateNotActive = "corporate_not_active";

    /// <summary>The client a corporate named does not accept business-partner registrations (roadmap item 18).</summary>
    public const string CorporateRegistrationClosed = "corporate_registration_closed";

    /// <summary>The review status or payment method is not one of the values the corporate review accepts.</summary>
    public const string CorporateReviewInvalid = "corporate_review_invalid";

    /// <summary>A wallet draw-down would take the balance below zero.</summary>
    public const string CorporateWalletInsufficient = "corporate_wallet_insufficient";

    /// <summary>A wallet movement is recorded in a different currency than the corporate's wallet.</summary>
    public const string CorporateWalletCurrencyMismatch = "corporate_wallet_currency_mismatch";
    public const string CorporateDemoRequestNotFound = "corporate_demo_request_not_found";

    /// <summary>The corporate user's permissions do not include the one the action needs (roadmap item 19, slice 4).</summary>
    public const string CorporatePermissionDenied = "corporate_permission_denied";

    /// <summary>The corporate is not bound to a client yet, so it has no packages to submit against (slice 5).</summary>
    public const string CorporateClientMissing = "corporate_client_missing";

    /// <summary>An Active corporate with no payment method cannot submit a case until Finance sets one (slice 6).</summary>
    public const string CorporatePaymentMethodRequired = "corporate_payment_method_required";

    /// <summary>No held pay-on-submit submission with that id belongs to this corporate (slice 6).</summary>
    public const string CorporatePendingSubmissionNotFound = "corporate_pending_submission_not_found";

    /// <summary>The payment reference is missing, already used, or the amount does not cover the price (slice 6).</summary>
    public const string CorporatePaymentReferenceInvalid = "corporate_payment_reference_invalid";

    /// <summary>The client has the feedback switch off, so the portal does not collect feedback for it (item 18).</summary>
    public const string CorporateFeedbackClosed = "corporate_feedback_closed";

    /// <summary>Maps a domain error code onto the HTTP status code returned by the API.</summary>
    public static int ToStatusCode(string code) => code switch
    {
        ValidationFailed or ReasonRequired or BackDatingNotAllowed or ResultRequired
            or SlaProfileInvalid or InsufficiencyNotDue or OrgUnitLevelInvalid
            or OtpInvalid or OtpExpired or OtpAlreadyUsed
            or KamIneligible or KamInactive
            or WorkflowNotAssignable or WorkflowVersionUnknown or UnsupportedActivityType
            or CheckDefinitionInvalid or CheckDefinitionVersionUnknown
            or CheckFamilyMissing or PackageInvalid or PackageHasNoChecks
            or DuplicateCheckInPackage or OptionalCheckNeedsPrice
            or PackageVersionUnknown
            or ClientPackageInvalid or ClientRejectionReasonRequired
            or CountryInactive or CurrencyInactive or CurrencyPrecisionInvalid
            or PersonalDataFieldInvalid or ClientCheckInvalid
            or IntakeDuplicateCheck or IntakeCheckUnresolved or IntakeDocumentMissing
            or LookupSetUnknown or CurrencyRateMissing
            or OrgUnitCalendarRequired or OrgUnitCalendarNotAllowed or OrgUnitCalendarInvalid
            or OrgUnitNotSeat or TeamMembershipRequired or TeamRoleInvalid or TeamReportsToInvalid
            or TeamNotInAgentUnit or PasswordPolicy or PasswordMismatch
            or CurrentPasswordInvalid or InvalidRole
            or MrzUnreadable or MrzInvalid or IdentityDocumentTypeNotAllowed
            or CorporateReviewInvalid or CorporatePaymentReferenceInvalid or ReferenceCodeInvalid => 400,
        Unauthorized or InvalidCredentials or TokenRevoked or RefreshTokenInvalid => 401,
        Forbidden or InvalidSignature or AccountInactive or AccountLocked
            or DevOtpNotEnabled or ApplicantInactive or CorporateNotActive
            or CorporateRegistrationClosed or CorporatePermissionDenied
            or CorporateFeedbackClosed => 403,
        NotFound or InsufficiencyNotFound or DeliveryNotFound or SpokeAlreadyStarted
            or NotificationNotFound or NotificationTemplateNotFound or SlaProfileNotFound
            or UserNotFound or RoleNotFound or OrgUnitNotFound or ProNotFound
            or ClientNotFound or KamNotFound or CaseflowNotFound
            or WorkflowDefinitionNotFound or CheckDefinitionNotFound
            or PackageDefinitionNotFound or CheckKeywordNotFound
            or ClientPackageNotFound or ClientCheckNotFound
            or PersonalDataFieldNotFound or CountryNotFound or CurrencyNotFound
            or LookupItemNotFound or ApplicantNotFound or IdentityDocumentNotFound
            or CorporateNotFound or CorporateMemberNotFound or CorporateUserNotFound
            or CorporateDemoRequestNotFound or CorporatePendingSubmissionNotFound
            or ReferenceCodeNotFound => 404,
        OwnerUnchanged or InsufficiencyAlreadyOpen or AttemptAlreadyPerformed
            or AttemptOutOfSequence or ResultImmutable or SpokeNotTerminal
            or NotificationNotRetryable or NotificationTemplateExists
            or UserLeadsOrgUnit or RoleImmutable or RoleInUse or OrgUnitCodeExists
            or OrgUnitCycle or OrgUnitHasChildren or OrgUnitHasMembers or OrgUnitInactive
            or OrgUnitLeaderNotMember or OrgUnitRootExists or PasswordAlreadySet
            or TeamCycle
            or DuplicateEmployeeCode or DuplicateEmail or CannotDeactivateSelf
            or LastSuperAdmin
            or ClientCodeExists or ClientInactive
            or ClientHasOpenCases or DefinitionInUse or ClientNotReady
            or WorkflowDefinitionExists
            or CheckCodeExists
            or CheckNotConfigured or CheckNotPublished
            or PackageCodeExists or PackageInUse or PackageNotConfigured
            or ClientPackageCodeExists or ClientCheckCodeExists or ClientCheckNotAuthored
            or ClientPackageVersionUnknown or ClientPackagePriceMissing
            or ClientPackageCurrencyNotPriced
            or ClientOnboardingStateInvalid or ClientPublishBlocked or ClientNotPublished
            or PersonalDataFieldExists or CountryCodeExists or CurrencyCodeExists
            or CheckKeywordExists
            or ReferenceCodeExists
            or LookupItemExists or LookupInUse or LookupDeleteNotSupported or CurrencyRateExists
            or DuplicateProCode
            or DuplicateCorporateEmail or CorporateWalletInsufficient or CorporateWalletCurrencyMismatch
            or CorporateClientMissing or CorporatePaymentMethodRequired
            or DuplicateApplicant or CaseInProgress => 409,
        // A burned challenge is a throttling answer, not a validation one: try again later.
        OtpAttemptsExceeded => 429,
        // "conflict" means the item is not in the state the request assumes (nothing marked to clear,
        // a duplicate handover…), so it answers 409 like the concurrency path in ApiExceptionMiddleware.
        Conflict => 409,
        NoAgentAvailable or DependencyUnavailable or MrzOcrUnavailable => 503,
        NotImplemented => 501,
        _ => 422,
    };
}
