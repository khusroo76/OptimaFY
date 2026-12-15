using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>
/// Per-check document storage for the applicant portal. The bytes stay in OptimumCore (CaseEngine remains
/// metadata-only), keyed by applicant + application number + check reference, and every upload runs the
/// configured OCR seam so the detected document type and extracted fields come back with the response.
/// </summary>
public sealed partial class ApplicantCaseDocuments
{
    public const long MaxDocumentBytes = 5 * 1024 * 1024;

    public const int MaxDocumentsPerApplication = 20;

    private static readonly string[] AllowedContentTypes = ["application/pdf", "image/jpeg", "image/png"];

    private readonly OptimumCoreDbContext _db;
    private readonly ApplicantCredentials _credentials;
    private readonly ApplicantPackageCatalog _packages;
    private readonly IDocumentOcrEngine _ocr;
    private readonly ApplicantActivities _activities;
    private readonly ISystemClock _clock;

    public ApplicantCaseDocuments(
        OptimumCoreDbContext db,
        ApplicantCredentials credentials,
        ApplicantPackageCatalog packages,
        IDocumentOcrEngine ocr,
        ApplicantActivities activities,
        ISystemClock clock)
    {
        _db = db;
        _credentials = credentials;
        _packages = packages;
        _ocr = ocr;
        _activities = activities;
        _clock = clock;
    }

    public Task<Result<ApplicantCaseDocumentResponse>> UploadAsync(
        Guid applicantId,
        ApplicantCaseDocumentUploadRequest request,
        CancellationToken cancellationToken = default) =>
        UploadAsync(applicantId, request, ApplicantCaseDocumentPurpose.Application, null, cancellationToken);
}
