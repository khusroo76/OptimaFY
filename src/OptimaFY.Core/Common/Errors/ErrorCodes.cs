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
    public const string AttemptOutOfSequence = "attempt_out_of_sequence";
    public const string AttemptAlreadyPerformed = "attempt_already_performed";
    public const string BackDatingNotAllowed = "back_dating_not_allowed";
    public const string SlaExpired = "sla_expired";
    public const string StatusNotAllowed = "insufficiency_status_not_allowed";

    // Spokes
    public const string SpokeAlreadyStarted = "spoke_already_started";
    public const string SpokeNotTerminal = "spoke_not_terminal";
    public const string ResultImmutable = "spoke_result_immutable";
    public const string ResultRequired = "spoke_result_required";

    // Integration
    public const string DeliveryNotFound = "delivery_not_found";
    public const string InvalidSignature = "invalid_signature";

    /// <summary>Maps a domain error code onto the HTTP status code returned by the API.</summary>
    public static int ToStatusCode(string code) => code switch
    {
        ValidationFailed or ReasonRequired or BackDatingNotAllowed or ResultRequired => 400,
        Unauthorized => 401,
        Forbidden or InvalidSignature => 403,
        NotFound or InsufficiencyNotFound or DeliveryNotFound or SpokeAlreadyStarted => 404,
        OwnerUnchanged or InsufficiencyAlreadyOpen or AttemptAlreadyPerformed
            or AttemptOutOfSequence or ResultImmutable or SpokeNotTerminal => 409,
        NoAgentAvailable or DependencyUnavailable => 503,
        _ => 422,
    };
}
