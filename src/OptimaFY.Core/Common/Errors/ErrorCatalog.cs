namespace OptimaFY.Core.Common.Errors;

/// <summary>One catalogued error code: its stable token, a short title and what it means operationally.</summary>
public sealed record ErrorCodeInfo(string Code, string Title, string Meaning)
{
    /// <summary>The HTTP status <see cref="ErrorCodes.ToStatusCode"/> answers with; kept beside the meaning.</summary>
    public int StatusCode => ErrorCodes.ToStatusCode(Code);
}

/// <summary>
/// Every code in <see cref="ErrorCodes"/>, described once. The codes are the contract a client branches on;
/// this catalogue is what a support engineer or a runbook reads, and what the wiki's error table is built
/// from. <c>ErrorCatalogTests</c> reflects over <see cref="ErrorCodes"/> and fails when a new constant is
/// added without a description here, so the two lists cannot drift.
/// </summary>
public static class ErrorCatalog
{
    public static IReadOnlyList<ErrorCodeInfo> All { get; } =
    [
        // Envelope and infrastructure
        new(ErrorCodes.ValidationFailed, "Validation failed", "One or more fields were rejected; read validationErrors for the per-field detail."),
        new(ErrorCodes.NotFound, "Not found", "The addressed resource does not exist, or the caller may not learn that it does."),
        new(ErrorCodes.Conflict, "Conflict", "The resource is not in the state the request assumes (duplicate, already applied, concurrently changed)."),
        new(ErrorCodes.Forbidden, "Forbidden", "The caller is authenticated but not permitted to perform this action."),
        new(ErrorCodes.Unauthorized, "Unauthorized", "The token is missing, expired or not accepted by this service."),
        new(ErrorCodes.Unexpected, "Unexpected error", "An unhandled fault. The correlation id in the response identifies the log entry."),
        new(ErrorCodes.DependencyUnavailable, "Dependency unavailable", "A downstream service could not be reached, so the request was refused rather than guessed."),

        // Case state machine
        new(ErrorCodes.InvalidTransition, "Invalid case transition", "The stage machine does not allow this trigger from the case's current stage."),
        new(ErrorCodes.ReasonRequired, "Reason required", "This transition must state why it happened."),
        new(ErrorCodes.OwnerRequired, "Owner required", "The case must have an owner agent before this transition."),
        new(ErrorCodes.CaseReadOnly, "Case read-only", "The case is closed and cannot be changed."),
        new(ErrorCodes.ChecksNotStarted, "Checks not started", "The case cannot be closed before its checks have been dispatched."),
        new(ErrorCodes.ChecksNotTerminal, "Checks not terminal", "Every check must reach a terminal result before the case can be marked sufficient."),
        new(ErrorCodes.ReportNotComposed, "Report not composed", "The validation report does not exist yet."),

        // Assignment
        new(ErrorCodes.OwnerUnchanged, "Owner unchanged", "The case is already owned by the agent named in the request."),
        new(ErrorCodes.NoAgentAvailable, "No agent available", "Auto-assignment found no eligible agent with capacity."),

        // Documents
        new(ErrorCodes.DocumentTooLarge, "Document too large", "A submitted document exceeds the per-document size limit."),
        new(ErrorCodes.DocumentTypeNotAllowed, "Document type not allowed", "A submitted document is not PDF, JPEG or PNG."),
        new(ErrorCodes.DocumentLimitExceeded, "Document limit exceeded", "The intake carries more documents than one case may hold."),

        // Insufficiency
        new(ErrorCodes.InsufficiencyNotFound, "Insufficiency not found", "No insufficiency cycle exists for the case."),
        new(ErrorCodes.InsufficiencyAlreadyOpen, "Insufficiency already open", "The case already has an open insufficiency cycle."),
        new(ErrorCodes.InsufficiencyClosed, "Insufficiency closed", "The cycle is closed and cannot accept this action."),
        new(ErrorCodes.InsufficiencyNotDue, "Insufficiency not due", "The follow-up attempt is not due yet."),
        new(ErrorCodes.AttemptOutOfSequence, "Attempt out of sequence", "The BRD plan requires the attempts to be performed in order."),
        new(ErrorCodes.AttemptAlreadyPerformed, "Attempt already performed", "That attempt has already been recorded."),
        new(ErrorCodes.BackDatingNotAllowed, "Back-dating not allowed", "An attempt cannot be recorded in the past."),
        new(ErrorCodes.SlaExpired, "SLA expired", "The response window has closed."),
        new(ErrorCodes.StatusNotAllowed, "Insufficiency status not allowed", "The insufficiency does not accept this status."),

        // Service levels
        new(ErrorCodes.SlaProfileNotFound, "SLA profile not found", "No service-level profile is configured for that customer."),
        new(ErrorCodes.SlaProfileInvalid, "SLA profile invalid", "The service-level profile is not coherent (windows, bands or working days)."),

        // Spokes (the frozen legacy vocabulary; payloads now carry check codes)
        new(ErrorCodes.SpokeAlreadyStarted, "Check already started", "The check has already been dispatched for this case."),
        new(ErrorCodes.SpokeNotTerminal, "Check not terminal", "The check has not reached a terminal result."),
        new(ErrorCodes.ResultImmutable, "Result immutable", "A terminal check result cannot change."),
        new(ErrorCodes.ResultRequired, "Result required", "A terminal result is required in the request body."),

        // Integration
        new(ErrorCodes.DeliveryNotFound, "Delivery not found", "No delivery record exists for that reference."),
        new(ErrorCodes.InvalidSignature, "Invalid signature", "The webhook signature does not match the body."),

        // Notifications
        new(ErrorCodes.NotificationNotFound, "Notification not found", "No notification exists with that id."),
        new(ErrorCodes.NotificationNotRetryable, "Notification not retryable", "The notification is not in a state that can be retried."),
        new(ErrorCodes.NotificationTemplateNotFound, "Template not found", "No template exists for that (key, channel, locale)."),
        new(ErrorCodes.NotificationTemplateExists, "Template exists", "A template already exists for that (key, channel, locale)."),
        new(ErrorCodes.NotificationTemplateMissing, "Template missing", "A template is required before the notification can be dispatched."),

        // OptimumCore: users, roles, organisation
        new(ErrorCodes.UserNotFound, "User not found", "No roster member exists with that id."),
        new(ErrorCodes.UserLeadsOrgUnit, "User leads an org unit", "An org-unit leader cannot be removed while leading it."),
        new(ErrorCodes.RoleNotFound, "Role not found", "No role exists with that code."),
        new(ErrorCodes.RoleImmutable, "Role immutable", "System roles cannot be edited or deleted."),
        new(ErrorCodes.RoleInUse, "Role in use", "The role is still granted to at least one user."),
        new(ErrorCodes.OrgUnitNotFound, "Org unit not found", "No org unit exists with that id."),
        new(ErrorCodes.OrgUnitCodeExists, "Org unit code exists", "An org unit already uses that code."),
        new(ErrorCodes.OrgUnitLevelInvalid, "Org unit level invalid", "The level does not follow its parent's level."),
        new(ErrorCodes.OrgUnitCycle, "Org unit cycle", "The move would make an org unit its own ancestor."),
        new(ErrorCodes.OrgUnitHasChildren, "Org unit has children", "The unit still has child units."),
        new(ErrorCodes.OrgUnitHasMembers, "Org unit has members", "The unit still has members."),
        new(ErrorCodes.OrgUnitInactive, "Org unit inactive", "The unit is inactive and cannot receive members or children."),
        new(ErrorCodes.OrgUnitLeaderNotMember, "Leader not a member", "The leader must belong to the unit they lead."),
        new(ErrorCodes.OrgUnitRootExists, "Root exists", "The organisation already has a root unit."),
        new(ErrorCodes.OrgUnitCalendarRequired, "Office calendar required", "A Unit must be given a country, city, working week, working day and GMT offset."),
        new(ErrorCodes.OrgUnitCalendarNotAllowed, "Office calendar not allowed", "Only a Unit carries a calendar; the root, a department and a team do not."),
        new(ErrorCodes.OrgUnitCalendarInvalid, "Office calendar invalid", "The calendar's city, working days, working day window or GMT offset is not usable."),
        new(ErrorCodes.OrgUnitNotSeat, "Not a seat", "Staff are seated in a Unit (office) or a Team, never the root or a department."),
        new(ErrorCodes.TeamMembershipRequired, "Team membership required", "A staff member must belong to at least one team."),
        new(ErrorCodes.TeamRoleInvalid, "Team role invalid", "The hierarchy role is not one of manager, team_lead, senior_agent or agent."),
        new(ErrorCodes.TeamReportsToInvalid, "Reporting line invalid", "The reporting line must point at another member of the same team."),
        new(ErrorCodes.TeamNotInAgentUnit, "Team outside the member's office", "The team belongs to a different office than the staff member sits in."),
        new(ErrorCodes.TeamCycle, "Reporting cycle", "That reporting line would make the team's hierarchy cyclic."),

        // Sign-in
        new(ErrorCodes.InvalidCredentials, "Invalid credentials", "Unknown identifier or wrong password - deliberately one answer for both."),
        new(ErrorCodes.AccountInactive, "Account inactive", "The principal is deactivated."),
        new(ErrorCodes.AccountLocked, "Account locked", "Too many failed attempts; the account is locked until the window passes."),
        new(ErrorCodes.PasswordAlreadySet, "Password already set", "The principal already has a password and cannot set one again this way."),
        new(ErrorCodes.NotImplemented, "Not implemented", "The contract exists on paper but is not built in this release."),
        new(ErrorCodes.OtpInvalid, "One-time code invalid", "The submitted code does not match."),
        new(ErrorCodes.OtpExpired, "One-time code expired", "The challenge has expired; request a new one."),
        new(ErrorCodes.OtpAlreadyUsed, "One-time code already used", "The challenge was already consumed."),
        new(ErrorCodes.OtpAttemptsExceeded, "One-time code attempts exceeded", "The challenge is burned; request a new one."),
        new(ErrorCodes.DevOtpNotEnabled, "Development code disabled", "One-time codes are not exposed on this host."),

        // The external PRO register and the role catalogue
        new(ErrorCodes.ProNotFound, "PRO not found", "No PRO exists with that code or id."),
        new(ErrorCodes.DuplicateProCode, "Duplicate PRO code", "Another PRO already uses that code."),
        new(ErrorCodes.InvalidRole, "Role invalid", "The role code is not in the catalogue; a validation answer, never a 404."),

        // Password management
        new(ErrorCodes.PasswordPolicy, "Password policy", "At least one password rule was not met; the response names each one."),
        new(ErrorCodes.PasswordMismatch, "Password mismatch", "The confirmation does not match the new password."),
        new(ErrorCodes.CurrentPasswordInvalid, "Current password invalid", "The password presented as the current one is not this account's password."),

        // Token lifecycle
        new(ErrorCodes.TokenRevoked, "Token revoked", "The access token was logged out or superseded and must not be honoured."),
        new(ErrorCodes.RefreshTokenInvalid, "Refresh token invalid", "The refresh token is unknown, expired, already spent or revoked; sign in again."),

        // v1 user management
        new(ErrorCodes.DuplicateEmployeeCode, "Duplicate employee code", "Another roster member already uses that employee code."),
        new(ErrorCodes.DuplicateEmail, "Duplicate email", "Another roster member already uses that email address."),
        new(ErrorCodes.CannotDeactivateSelf, "Cannot deactivate self", "A user cannot deactivate their own account."),
        new(ErrorCodes.LastSuperAdmin, "Last super administrator", "The last active super administrator cannot be deactivated."),

        // Client master
        new(ErrorCodes.ClientNotFound, "Client not found", "No client exists with that code or id."),
        new(ErrorCodes.ClientCodeExists, "Duplicate client code", "Another client already uses that code."),
        new(ErrorCodes.ClientInactive, "Client inactive", "The client is deactivated and may neither receive cases nor be configured."),
        new(ErrorCodes.KamNotFound, "KAM not found", "No roster member exists with that id."),
        new(ErrorCodes.KamIneligible, "KAM not eligible", "The agent does not hold the key account manager role."),
        new(ErrorCodes.KamInactive, "KAM inactive", "The agent is deactivated and cannot own clients."),
        new(ErrorCodes.ClientHasOpenCases, "Client has open cases", "The change is refused while the client still has cases in flight."),
        new(ErrorCodes.DefinitionInUse, "Definition in use", "An in-flight case still runs this definition, so it cannot be retired."),
        new(ErrorCodes.ClientNotReady, "Client not ready", "The client is missing a workflow, a package or its checks."),
        new(ErrorCodes.CaseflowNotFound, "Case flow not found", "The client has no active workflow binding."),

        // Workflow catalogue
        new(ErrorCodes.WorkflowDefinitionNotFound, "Workflow definition not found", "No workflow definition exists with that id."),
        new(ErrorCodes.WorkflowDefinitionExists, "Workflow definition exists", "A workflow definition already uses that id."),
        new(ErrorCodes.WorkflowNotAssignable, "Workflow not assignable", "The workflow is retired or has no published version."),
        new(ErrorCodes.WorkflowVersionUnknown, "Workflow version unknown", "The workflow has no such published version."),
        new(ErrorCodes.UnsupportedActivityType, "Unsupported activity type", "The body declares an activity the platform cannot run."),

        // Check catalogue
        new(ErrorCodes.CheckDefinitionNotFound, "Check definition not found", "No check definition exists with that id."),
        new(ErrorCodes.CheckCodeExists, "Check code exists", "A check definition already uses that code."),
        new(ErrorCodes.CheckDefinitionInvalid, "Check definition invalid", "The stored definition body cannot be read (a data-integrity alarm)."),
        new(ErrorCodes.CheckDefinitionVersionUnknown, "Check version unknown", "The check has no such published version."),
        new(ErrorCodes.CheckNotConfigured, "Check not configured for client", "The client has not adopted the check, so it may not be submitted against it."),
        new(ErrorCodes.CheckFamilyMissing, "Check family missing", "A check must declare a family before it can be published."),
        new(ErrorCodes.CheckNotPublished, "Check not published", "The check has no published version to adopt or package."),

        // Check packages
        new(ErrorCodes.PackageDefinitionNotFound, "Package not found", "No check package exists with that code or id."),
        new(ErrorCodes.PackageCodeExists, "Package code exists", "A package already uses that code."),
        new(ErrorCodes.PackageInvalid, "Package invalid", "The package body is structurally wrong (title, price, currency or members)."),
        new(ErrorCodes.PackageVersionUnknown, "Package version unknown", "The package has no such published version."),
        new(ErrorCodes.PackageHasNoChecks, "Package has no checks", "A package must carry at least one check."),
        new(ErrorCodes.PackageInUse, "Package in use", "An in-flight case still runs this package, so it cannot be retired."),
        new(ErrorCodes.DuplicateCheckInPackage, "Duplicate check in package", "A package may name a check only once."),
        new(ErrorCodes.OptionalCheckNeedsPrice, "Optional check needs a price", "An optional member must carry its own unit cost (D4)."),
        new(ErrorCodes.PackageNotConfigured, "Package not configured for client", "The client has not adopted the package."),

        // Keywords (client-scoped, D5)
        new(ErrorCodes.CheckKeywordExists, "Keyword exists", "The client already maps that keyword to a check."),
        new(ErrorCodes.CheckKeywordNotFound, "Keyword not found", "The client has no such keyword."),

        // Reference codes (client-scoped, item 18): the codes a client hands to its business partners
        new(ErrorCodes.ReferenceCodeExists, "Reference code exists", "The code is already issued; reference codes are unique platform-wide."),
        new(ErrorCodes.ReferenceCodeNotFound, "Reference code not found", "The client has no such reference code."),
        new(ErrorCodes.ReferenceCodeInvalid, "Reference code invalid", "The code is unknown or revoked, so it cannot select a client on registration."),

        // Client onboarding (Stage 1)
        new(ErrorCodes.ClientOnboardingStateInvalid, "Onboarding state invalid", "The action does not apply to the client's current onboarding status."),
        new(ErrorCodes.ClientPublishBlocked, "Publication blocked", "The record is approved but not runnable: the blockers name what is missing."),
        new(ErrorCodes.ClientRejectionReasonRequired, "Rejection reason required", "A rejection must say why, because it is the instruction the author works from."),
        new(ErrorCodes.ClientNotPublished, "Client not published", "The client has no released configuration yet."),

        // Client-owned packages and their prices
        new(ErrorCodes.ClientPackageNotFound, "Client package not found", "The client offers no active package with that id."),
        new(ErrorCodes.ClientPackageCodeExists, "Client package code exists", "The client already offers a package with that code."),
        new(ErrorCodes.ClientPackageInvalid, "Client package invalid", "The package names no checks the client has adopted."),
        new(ErrorCodes.ClientPackageVersionUnknown, "Client package version unknown", "The client package has no such revision."),
        new(ErrorCodes.ClientPackagePriceMissing, "Package price missing", "A package needs at least one amount, in one currency."),
        new(ErrorCodes.ClientPackageCurrencyNotPriced, "Currency not priced", "The package carries no amount in that currency."),
        new(ErrorCodes.ClientCheckNotFound, "Client check not found", "The client has not adopted a check with that code."),
        new(ErrorCodes.ClientCheckCodeExists, "Client check code exists", "The client already has a check with that code."),
        new(ErrorCodes.ClientCheckInvalid, "Client check invalid", "The client check body cannot be read or does not belong to the client."),
        new(ErrorCodes.ClientCheckNotAuthored, "Client check not authored", "The check was adopted from the catalogue, so it is revised by adopting a newer version, not by editing the copy."),

        // Personal-data fields pinned to a case
        new(ErrorCodes.PersonalDataFieldNotFound, "Personal-data field not found", "The client has no personal-data field with that id."),
        new(ErrorCodes.PersonalDataFieldExists, "Personal-data field exists", "The client already uses that field code."),
        new(ErrorCodes.PersonalDataFieldInvalid, "Personal-data field invalid", "The field code or type is not one the platform supports."),

        // Reference data (countries and currencies)
        new(ErrorCodes.CountryNotFound, "Country not found", "No country exists with that ISO 3166-1 alpha-2 code."),
        new(ErrorCodes.CountryCodeExists, "Country code exists", "The country master already holds that code."),
        new(ErrorCodes.CountryInactive, "Country inactive", "The country is deactivated, so a client cannot be published in it."),
        new(ErrorCodes.CurrencyNotFound, "Currency not found", "No currency exists with that ISO 4217 code."),
        new(ErrorCodes.CurrencyCodeExists, "Currency code exists", "The currency master already holds that code."),
        new(ErrorCodes.CurrencyInactive, "Currency inactive", "The currency is deactivated, so a package cannot be priced in it."),
        new(ErrorCodes.CurrencyPrecisionInvalid, "Currency precision invalid", "A currency allows 0-4 decimal places."),

        // Reference-data sets: the administrator-maintained vocabularies a check or a form borrows from
        new(ErrorCodes.LookupSetUnknown, "Reference-data set unknown", "The platform owns no reference-data set with that key."),
        new(ErrorCodes.LookupItemNotFound, "Reference-data item not found", "The set holds no row with that code."),
        new(ErrorCodes.LookupItemExists, "Reference-data item exists", "The set already holds a row with that code."),
        new(ErrorCodes.LookupInUse, "Reference-data item in use", "Something holds the value, so the row can be deactivated but not deleted."),
        new(ErrorCodes.LookupDeleteNotSupported, "Reference-data delete not supported", "The set lives in a master table of its own: deactivate the row instead of deleting it."),
        new(ErrorCodes.CurrencyRateExists, "Currency rate exists", "A rate for that currency, base and effective moment is already on record."),
        new(ErrorCodes.CurrencyRateMissing, "Currency rate missing", "No rate is on record for that currency and base as of the requested date."),

        // Intake
        new(ErrorCodes.IntakeDuplicateCheck, "Duplicate check in intake", "The intake names the same check twice."),
        new(ErrorCodes.IntakeCheckUnresolved, "Intake check unresolved", "A requested check is neither in the package nor adopted by the client."),
        new(ErrorCodes.IntakeDocumentMissing, "Intake document missing", "A dispatched check has no submitted document."),

        // Applicant self-service (`/api/v1/core/applicant`)
        new(ErrorCodes.DuplicateApplicant, "Duplicate applicant", "The email or identity document is already registered against this customer."),
        new(ErrorCodes.ApplicantNotFound, "Applicant not found", "No applicant account exists for that customer and email."),
        new(ErrorCodes.ApplicantInactive, "Applicant inactive", "The applicant account is deactivated."),
        new(ErrorCodes.CaseInProgress, "Case in progress", "A case is in flight, so the profile details are locked until it is finalised."),
        new(ErrorCodes.MrzUnreadable, "MRZ unreadable", "No machine-readable zone the parser recognises was found in the payload."),
        new(ErrorCodes.MrzInvalid, "MRZ invalid", "An MRZ line was found but a check digit or a date fails validation."),
        new(ErrorCodes.MrzOcrUnavailable, "MRZ OCR unavailable", "The payload is an image and this host has no OCR engine configured to read it."),
        new(ErrorCodes.IdentityDocumentTypeNotAllowed, "Identity document type not allowed", "The type is not in the identity-document-types reference-data set."),
        new(ErrorCodes.IdentityDocumentNotFound, "Identity document not found", "The applicant has no uploaded document with that id."),

        // Corporates: the PRO / business-partner portal and the IMS corporate surface
        new(ErrorCodes.DuplicateCorporateEmail, "Duplicate corporate email", "The email already belongs to a staff member, a PRO or another corporate's user."),
        new(ErrorCodes.CorporateNotFound, "Corporate not found", "No corporate exists with that id."),
        new(ErrorCodes.CorporateMemberNotFound, "Corporate member not found", "No user in this corporate has that id."),
        new(ErrorCodes.CorporateUserNotFound, "Corporate user not found", "No corporate user has that email, so there is no password to reset."),
        new(ErrorCodes.CorporateNotActive, "Corporate not active", "The corporate is pending, suspended or rejected, so the portal refuses the action."),
        new(ErrorCodes.CorporateRegistrationClosed, "Corporate registration closed", "The client does not accept business-partner registrations: it is not active and published, or its business-partner switch is off."),
        new(ErrorCodes.CorporateReviewInvalid, "Corporate review invalid", "The review status or payment method is not one of the accepted values."),
        new(ErrorCodes.CorporateWalletInsufficient, "Corporate wallet insufficient", "A draw-down would take the wallet balance below zero."),
        new(ErrorCodes.CorporateWalletCurrencyMismatch, "Corporate wallet currency mismatch", "The movement is in a different currency than the corporate's wallet."),
        new(ErrorCodes.CorporateDemoRequestNotFound, "Corporate demo request not found", "No demo request exists with that id."),
        new(ErrorCodes.CorporatePermissionDenied, "Corporate permission denied", "The corporate user does not hold the permission this action needs (create_case, view_billing, view_all_cases or manage_users)."),
        new(ErrorCodes.CorporateClientMissing, "Corporate client missing", "The corporate is not bound to a client yet, so it has no packages to submit a case against."),
        new(ErrorCodes.CorporateFeedbackClosed, "Corporate feedback closed", "The client's EnableFeedback switch is off, so the portal does not collect feedback for it."),
        new(ErrorCodes.CorporatePaymentMethodRequired, "Corporate payment method required", "The corporate has no payment method yet, so Finance has to set one before it can submit a case."),
        new(ErrorCodes.CorporatePendingSubmissionNotFound, "Corporate pending submission not found", "No held pay-on-submit submission with that id belongs to this corporate."),
        new(ErrorCodes.CorporatePaymentReferenceInvalid, "Corporate payment reference invalid", "The payment reference is missing, already settles another charge, or the amount does not cover the submission price."),
    ];

    private static readonly Dictionary<string, ErrorCodeInfo> ByCode =
        All.ToDictionary(info => info.Code, StringComparer.Ordinal);

    /// <summary>The catalogue entry for a code, or null when the code is not catalogued.</summary>
    public static ErrorCodeInfo? Find(string? code) =>
        code is not null && ByCode.TryGetValue(code, out var info) ? info : null;

    /// <summary>"title (code)" - what a runbook or a log line should say about a failure.</summary>
    public static string Describe(string? code) =>
        Find(code) is { } info ? $"{info.Title} ({info.Code})" : $"Uncatalogued error ({code})";
}
