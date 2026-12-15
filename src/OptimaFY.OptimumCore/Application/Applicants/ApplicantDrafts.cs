using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Application.Intake;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>
/// Draft auto-save, resume, validation, acknowledgment, LOA and signature. A draft is owned by one
/// applicant and pinned to its client; documents are stored separately (keyed by the draft number) and the
/// draft data references them by id. Nothing here creates a case - that is <see cref="ApplicantCaseSubmission"/>.
/// </summary>
public sealed partial class ApplicantDrafts
{
    private readonly OptimumCoreDbContext _db;
    private readonly ApplicantCredentials _credentials;
    private readonly ApplicantCaseDocuments _documents;
    private readonly IntakeResolver _intakes;
    private readonly ApplicantActivities _activities;
    private readonly ILoaPdfRenderer _loa;
    private readonly ISystemClock _clock;

    public ApplicantDrafts(
        OptimumCoreDbContext db,
        ApplicantCredentials credentials,
        ApplicantCaseDocuments documents,
        IntakeResolver intakes,
        ApplicantActivities activities,
        ILoaPdfRenderer loa,
        ISystemClock clock)
    {
        _db = db;
        _credentials = credentials;
        _documents = documents;
        _intakes = intakes;
        _activities = activities;
        _loa = loa;
        _clock = clock;
    }

    public async Task<IReadOnlyList<ApplicantDraftSummary>> ListAsync(
        Guid applicantId,
        CancellationToken cancellationToken = default) =>
        await _db.ApplicantDrafts
            .AsNoTracking()
            .Where(draft => draft.ApplicantId == applicantId)
            .OrderByDescending(draft => draft.UpdatedAt)
            .Select(draft => new ApplicantDraftSummary(
                draft.Id,
                draft.DraftNumber,
                draft.PackageCode,
                draft.Status.ToString(),
                draft.CaseReference,
                draft.CreatedAt,
                draft.UpdatedAt,
                draft.SubmittedAt,
                draft.ReminderCount,
                draft.SignedAt != null))
            .ToArrayAsync(cancellationToken);

    public async Task<Result<ApplicantDraftResponse>> GetAsync(
        Guid applicantId,
        string draftNumber,
        CancellationToken cancellationToken = default)
    {
        var draft = await LoadDraftAsync(applicantId, draftNumber, cancellationToken);

        return draft is null
            ? Result<ApplicantDraftResponse>.Fail(
                ErrorCodes.NotFound, $"Draft '{draftNumber}' does not exist.")
            : Result<ApplicantDraftResponse>.Ok(ToResponse(draft));
    }
}
