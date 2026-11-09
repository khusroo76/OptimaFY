using Microsoft.EntityFrameworkCore;
using Optify.Modules.Case.Domain;
using Optify.Modules.Case.Infrastructure;
using Optify.Modules.Case.Services;
using Optify.Modules.Hub.Domain;
using Optify.Modules.Hub.Infrastructure;
using Optify.Shared.Results;
using Optify.Shared.States;

namespace Optify.Api.Services;

/// <summary>
/// Handles the Data Validation stage for a case.
/// Ensures mandatory Hub data (LOA, Personal Data) is present before proceeding to Verification.
/// </summary>
public sealed class DataValidationService
{
    private readonly HubDbContext _hubDb;
    private readonly CaseDbContext _caseDb;
    private readonly CaseTransitionService _caseTransition;

    public DataValidationService(
        HubDbContext hubDb, 
        CaseDbContext caseDb, 
        CaseTransitionService caseTransition)
    {
        _hubDb = hubDb;
        _caseDb = caseDb;
        _caseTransition = caseTransition;
    }

    /// <summary>
    /// Executes the data validation logic for a given case.
    /// </summary>
    public async Task<Result> ValidateCaseAsync(Guid caseId, string changedBy, CancellationToken ct = default)
    {
        var deficiencies = new List<CaseDeficiency>();

        // 1. Check for Mandatory LOA Document
        var hasLoa = await _hubDb.CaseDocuments
            .AnyAsync(x => x.CaseId == caseId && x.DocumentTypeId == (int)DocumentType.LetterOfAuthority, ct);

        if (!hasLoa)
        {
            deficiencies.Add(new CaseDeficiency
            {
                CaseId = caseId,
                FieldName = "LOA_Document",
                Reason = "The mandatory Letter of Authority (LOA) is missing.",
                Severity = "Blocking"
            });
        }

        // 2. Check for Personal Data
        var personalData = await _hubDb.PersonalData
            .FirstOrDefaultAsync(x => x.CaseId == caseId, ct);

        if (personalData is null)
        {
            deficiencies.Add(new CaseDeficiency
            {
                CaseId = caseId,
                FieldName = "PersonalData",
                Reason = "Personal data record is entirely missing.",
                Severity = "Blocking"
            });
        }
        else
        {
            if (string.IsNullOrWhiteSpace(personalData.ApplicantNameEn) && string.IsNullOrWhiteSpace(personalData.ApplicantNameAr))
            {
                deficiencies.Add(new CaseDeficiency { CaseId = caseId, FieldName = "ApplicantName", Reason = "Applicant name (English or Arabic) is required.", Severity = "Blocking" });
            }

            if (string.IsNullOrWhiteSpace(personalData.IdNo) && string.IsNullOrWhiteSpace(personalData.PassportNo))
            {
                deficiencies.Add(new CaseDeficiency { CaseId = caseId, FieldName = "Identity", Reason = "Either National ID or Passport Number is required.", Severity = "Blocking" });
            }
        }

        // 3. Evaluate Results
        if (deficiencies.Any())
        {
            _caseDb.CaseDeficiencies.AddRange(deficiencies);
            await _caseDb.SaveChangesAsync(ct);

            await _caseTransition.TransitionAsync(caseId, (byte)CaseStageId.Insufficiency, changedBy, reason: "Data validation failed due to missing mandatory information.", ct: ct);
            return Result.Fail("Data validation failed. Case moved to Insufficiency.");
        }

        // 4. Passed -> Transition to Verification
        await _caseTransition.TransitionAsync(caseId, (byte)CaseStageId.Verification, changedBy, reason: "All mandatory data and LOA verified. Proceeding to Verification.", ct: ct);
        return Result.Ok();
    }
}