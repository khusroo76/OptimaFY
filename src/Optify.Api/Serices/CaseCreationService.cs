using Microsoft.EntityFrameworkCore;
using Optify.Modules.Case.Domain;
using Optify.Modules.Case.Infrastructure;
using Optify.Modules.Hub.Domain;
using Optify.Modules.Hub.Infrastructure;
using Optify.Modules.Spokes.Domain;
using Optify.Modules.Spokes.Infrastructure;
using Optify.Shared.Errors;
using Optify.Shared.Results;
using Optify.Shared.States;

namespace Optify.Api.Services;

public record CaseCreationResult(Guid CaseId, string ReceiptId, List<CaseDocument> Documents);

public sealed class CaseCreationService
{
    private readonly CaseDbContext _caseDb;
    private readonly HubDbContext _hubDb;
    private readonly SpokeDbContext _spokeDb;

    public CaseCreationService(CaseDbContext caseDb, HubDbContext hubDb, SpokeDbContext spokeDb)
    {
        _caseDb = caseDb;
        _hubDb = hubDb;
        _spokeDb = spokeDb;
    }

    public async Task<Result<CaseCreationResult>> CreateCaseAsync(
        Guid caseId,
        string joinRequestId,
        string regulatoryName,
        string loaDocumentId,
        PersonalData personalData,
        List<EducationalDetail> educationalDetails,
        List<ExperienceDetail> experienceDetails,
        CancellationToken ct = default)
    {
        if (!Guid.TryParse(loaDocumentId, out var parsedLoaId))
            return Result<CaseCreationResult>.Fail(ErrorCode.InvalidLoa.ToString());

        var loaDoc = await _hubDb.CaseDocuments
            .FirstOrDefaultAsync(x => x.DocumentId == parsedLoaId && 
                                      x.DocumentTypeId == (int)DocumentType.LetterOfAuthority, ct);

        if (loaDoc is null)
            return Result<CaseCreationResult>.Fail(ErrorCode.InvalidLoa.ToString());

        var existingData = await _hubDb.PersonalData
            .Join(_caseDb.Cases, pd => pd.CaseId, c => c.CaseId, (pd, c) => new { PersonalData = pd, Case = c })
            .FirstOrDefaultAsync(x => 
                ((x.PersonalData.IdNo == personalData.IdNo && !string.IsNullOrEmpty(personalData.IdNo)) ||
                 (x.PersonalData.PassportNo == personalData.PassportNo && !string.IsNullOrEmpty(personalData.PassportNo))) &&
                x.Case.CurrentStateId != (byte)CaseStageId.Delivered, ct);

        if (existingData != null)
            return Result<CaseCreationResult>.Fail(ErrorCode.DuplicateCase.ToString());

        var receiptId = $"RCPT-{DateTime.UtcNow.Year}-{new Random().Next(1000, 9999)}-{joinRequestId}";

        await using var tx = await _caseDb.Database.BeginTransactionAsync(ct);

        try
        {
            // ... (Database Save Logic remains the same)
            var newCase = new Optify.Modules.Case.Domain.Case
            {
                CaseId = caseId,
                JoinRequestId = joinRequestId,
                RegulatoryName = regulatoryName,
                CurrentStateId = (byte)CaseStageId.DataValidation
            };
            _caseDb.Cases.Add(newCase);

            _caseDb.CaseStateHistory.Add(new CaseStateHistory
            {
                CaseId = caseId,
                FromStateId = null,
                ToStateId = (byte)CaseStageId.DataValidation,
                ChangedBy = "System",
                ChangedAt = DateTime.UtcNow,
                Reason = "Case Created via API."
            });

            personalData.CaseId = caseId;
            _hubDb.PersonalData.Add(personalData);

            loaDoc.CaseId = caseId;
            _hubDb.CaseDocuments.Update(loaDoc);

            var placeholderDocs = new List<CaseDocument>
            {
                new CaseDocument { CaseId = caseId, DocumentTypeId = (int)DocumentType.PassportCopy, FileName = "PASSPORT_PENDING", Required = true },
                new CaseDocument { CaseId = caseId, DocumentTypeId = (int)DocumentType.EducationCertificate, FileName = "DEGREE_PENDING", Required = true },
                new CaseDocument { CaseId = caseId, DocumentTypeId = 5, FileName = "TRANSCRIPT_PENDING", Required = false }
            };
            _hubDb.CaseDocuments.AddRange(placeholderDocs);

            foreach (var edu in educationalDetails)
            {
                edu.CaseId = caseId;
                _spokeDb.EducationalDetails.Add(edu);
            }

            foreach (var exp in experienceDetails)
            {
                exp.CaseId = caseId;
                _spokeDb.ExperienceDetails.Add(exp);
            }

            await _caseDb.SaveChangesAsync(ct);
            await _hubDb.SaveChangesAsync(ct);
            await _spokeDb.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            var allDocs = new List<CaseDocument> { loaDoc };
            allDocs.AddRange(placeholderDocs);

            return Result<CaseCreationResult>.Ok(new CaseCreationResult(caseId, receiptId, allDocs));
        }
      catch (Exception)
        {
            await tx.RollbackAsync(ct);
            return Result<CaseCreationResult>.Fail(ErrorCode.InternalError.ToString());
        }
    }
}