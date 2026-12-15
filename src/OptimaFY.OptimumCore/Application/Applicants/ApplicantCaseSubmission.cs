using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Application.Intake;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>
/// Turns a validated, signed draft into a case: validates payment (B2C), assembles the check documents,
/// calls CaseEngine's internal intake, and only on success marks the draft submitted and attaches the
/// documents and payment to the new case reference. A refused case leaves the payment <c>Rejected</c> so
/// the same reference can be retried.
/// </summary>
public sealed partial class ApplicantCaseSubmission
{
    private readonly OptimumCoreDbContext _db;
    private readonly ApplicantCredentials _credentials;
    private readonly ApplicantDrafts _drafts;
    private readonly ApplicantCaseDocuments _documents;
    private readonly IntakeResolver _intakes;
    private readonly ApplicantPayments _payments;
    private readonly IApplicantCaseGateway _cases;
    private readonly ApplicantActivities _activities;
    private readonly ISystemClock _clock;

    public ApplicantCaseSubmission(
        OptimumCoreDbContext db,
        ApplicantCredentials credentials,
        ApplicantDrafts drafts,
        ApplicantCaseDocuments documents,
        IntakeResolver intakes,
        ApplicantPayments payments,
        IApplicantCaseGateway cases,
        ApplicantActivities activities,
        ISystemClock clock)
    {
        _db = db;
        _credentials = credentials;
        _drafts = drafts;
        _documents = documents;
        _intakes = intakes;
        _payments = payments;
        _cases = cases;
        _activities = activities;
        _clock = clock;
    }
}