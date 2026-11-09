using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Optify.Api.Contracts;
using Optify.Api.Services;
using Optify.Modules.Hub.Domain;
using Optify.Modules.Spokes.Domain;
using Optify.Shared.Errors;
using Optify.Shared.Results; // <-- FIX: Added for StatusDto and ValidationErrorDto
using System.Text.Json;

namespace Optify.Api.Controllers;

[ApiController]
[Route("api/cases")]
[Authorize]
public sealed class CasesController : ControllerBase
{
    private readonly CaseCreationService _creationService;

    public CasesController(CaseCreationService creationService)
    {
        _creationService = creationService;
    }

    [HttpPost("create")]
    public async Task<IActionResult> CreateCase([FromBody] CreateCaseRequest request)
    {
        var correlationId = Request.Headers["X-Correlation-Id"].FirstOrDefault() 
                            ?? $"CLIENT-{DateTime.UtcNow.Year}-0001-{request.CaseContext?.JoinRequestId}";
        Response.Headers.Append("X-Correlation-Id", correlationId);

        var receiptId = $"RCPT-{DateTime.UtcNow.Year}-{new Random().Next(1000, 9999)}-{request.CaseContext?.JoinRequestId}";

        var validationErrors = new List<ValidationErrorDto>();

        if (string.IsNullOrWhiteSpace(request.LoaDocumentId) || !Guid.TryParse(request.LoaDocumentId, out _))
        {
            validationErrors.Add(new ValidationErrorDto
            {
                Code = (int)ErrorCode.InvalidLoa,
                CodeString = ErrorCodes.GetString(ErrorCode.InvalidLoa),
                Field = "loaDocumentId",
                Message = "The Letter of Authority (LOA) document ID is required and must be a valid GUID."
            });
        }

        if (request.MetaData?.PersonalData == null || string.IsNullOrWhiteSpace(request.MetaData.PersonalData.ApplicantNameAr))
        {
            validationErrors.Add(new ValidationErrorDto
            {
                Code = (int)ErrorCode.RequiredFieldMissing,
                CodeString = ErrorCodes.GetString(ErrorCode.RequiredFieldMissing),
                Field = "metaData.personalData.applicantNameAr",
                Message = "Applicant full name in Arabic is required."
            });
        }

        if (request.Identity == null || (string.IsNullOrWhiteSpace(request.Identity.IdNo) && string.IsNullOrWhiteSpace(request.Identity.PassportNo)))
        {
            validationErrors.Add(new ValidationErrorDto
            {
                Code = (int)ErrorCode.MissingIdentity,
                CodeString = ErrorCodes.GetString(ErrorCode.MissingIdentity),
                Field = "identity",
                Message = "At least one of identity.idNo or identity.passportNo is required."
            });
        }

        if (request.Documents != null)
        {
            for (int i = 0; i < request.Documents.Count; i++)
            {
                if (request.Documents[i].DocumentTypeId < 1 || request.Documents[i].DocumentTypeId > 5)
                {
                    validationErrors.Add(new ValidationErrorDto
                    {
                        Code = (int)ErrorCode.InvalidDocumentType,
                        CodeString = ErrorCodes.GetString(ErrorCode.InvalidDocumentType),
                        Field = $"documents[{i}].documentTypeId",
                        Message = "documentTypeId must be between 1 and 5."
                    });
                }
            }
        }

        if (validationErrors.Any())
        {
            return BadRequest(new CreateCaseResponse
            {
                ReceiptId = receiptId,
                Status = new StatusDto
                {
                    Success = false,
                    Message = "Validation failed.",
                    Errors = validationErrors
                },
                CaseAcknowledgement = null
            });
        }

        try
        {
            var caseId = Guid.NewGuid();
            
            // FIX: Added null-forgiving operators (!) since we already validated they exist above
            var personalData = new PersonalData
            {
                CaseId = caseId,
                ApplicantNameEn = request.MetaData!.PersonalData!.ApplicantNameEn,
                ApplicantNameAr = request.MetaData.PersonalData.ApplicantNameAr,
                Birthday = request.MetaData.PersonalData.Birthday.HasValue ? DateOnly.FromDateTime(request.MetaData.PersonalData.Birthday.Value) : null,
                GenderId = request.MetaData.PersonalData.GenderId,
                NationalityNameEn = request.MetaData.PersonalData.NationalityNameEn,
                NationalityNameAr = request.MetaData.PersonalData.NationalityNameAr,
                Alpha3 = request.MetaData.PersonalData.Alpha3,
                IdNo = request.Identity!.IdNo,
                PassportNo = request.Identity.PassportNo,
                PassportExpiryDate = request.Identity.PassportExpiryDate.HasValue ? DateOnly.FromDateTime(request.Identity.PassportExpiryDate.Value) : null
            };

            var educationalDetails = request.MetaData.EducationalDetails.Select(dto => new EducationalDetail
            {
                CaseId = caseId,
                InputJson = JsonSerializer.Serialize(dto),
                CurrentStageId = 1, CurrentStatusId = 1, CurrentResultId = 1 
            }).ToList();

            var experienceDetails = request.MetaData.ExperienceDetails.Select(dto => new ExperienceDetail
            {
                CaseId = caseId,
                InputJson = JsonSerializer.Serialize(dto),
                CurrentStageId = 1, CurrentStatusId = 1, CurrentResultId = 1
            }).ToList();

            var result = await _creationService.CreateCaseAsync(
                caseId, 
                request.CaseContext!.JoinRequestId, 
                request.CaseContext.RegulatoryName, 
                request.LoaDocumentId!, 
                personalData, 
                educationalDetails, 
                experienceDetails);

            if (!result.IsSuccess)
            {
                var errorCode = result.Error switch
                {
                    "InvalidLoa" => ErrorCode.InvalidLoa,
                    "DuplicateCase" => ErrorCode.DuplicateCase,
                    "InternalError" => ErrorCode.InternalError,
                    _ => ErrorCode.BusinessError
                };

                string message = errorCode switch
                {
                    ErrorCode.InvalidLoa => "A valid Letter of Authority (LOA) document is required and must be uploaded first.",
                    ErrorCode.DuplicateCase => "An active case already exists for the supplied identity (idNo and/or passportNo).",
                    ErrorCode.InternalError => $"An unexpected error occurred. Quote receiptId {receiptId} when contacting support.",
                    _ => "An unexpected business error occurred."
                };

                if (errorCode == ErrorCode.InternalError)
                {
                    return StatusCode(500, new CreateCaseResponse
                    {
                        ReceiptId = receiptId,
                        Status = new StatusDto
                        {
                            Success = false,
                            Message = "Internal server error.",
                            Errors = new List<ValidationErrorDto> 
                            { 
                                new ValidationErrorDto { Code = (int)errorCode, CodeString = ErrorCodes.GetString(errorCode), Field = null, Message = message } 
                            }
                        },
                        CaseAcknowledgement = null
                    });
                }

                return BadRequest(new CreateCaseResponse
                {
                    ReceiptId = receiptId,
                    Status = new StatusDto
                    {
                        Success = false,
                        Message = errorCode == ErrorCode.DuplicateCase ? "Duplicate case detected." : "Case creation failed.",
                        Errors = new List<ValidationErrorDto> 
                        { 
                            new ValidationErrorDto { Code = (int)errorCode, CodeString = ErrorCodes.GetString(errorCode), Field = "identity", Message = message } 
                        }
                    },
                    CaseAcknowledgement = null
                });
            }

            var serviceData = result.Value!; // FIX: Added ! to avoid null warnings
            return Ok(new CreateCaseResponse
            {
                ReceiptId = serviceData.ReceiptId,
                Status = new StatusDto { Success = true, Message = "Case received successfully.", Errors = null },
                CaseAcknowledgement = new CaseAcknowledgementDto
                {
                    CaseReferenceId = serviceData.CaseId,
                    JoinRequestId = request.CaseContext.JoinRequestId,
                    RequiredDocuments = serviceData.Documents.Select(doc => new RequiredDocumentDto
                    {
                        DocumentId = doc.DocumentId,
                        DocumentTypeId = doc.DocumentTypeId,
                        DocumentTypeCode = ((DocumentType)doc.DocumentTypeId).ToString().ToUpper(),
                        Required = doc.Required,
                        Received = !string.IsNullOrEmpty(doc.StoragePath),
                        UploadedAtUtc = doc.UploadedAt == default ? null : doc.UploadedAt
                    }).ToList()
                }
            });
        }
        catch (Exception)
        {
            return StatusCode(500, new CreateCaseResponse
            {
                ReceiptId = receiptId,
                Status = new StatusDto
                {
                    Success = false,
                    Message = "Internal server error.",
                    Errors = new List<ValidationErrorDto> 
                    { 
                        new ValidationErrorDto { Code = (int)ErrorCode.InternalError, CodeString = ErrorCodes.GetString(ErrorCode.InternalError), Field = null, Message = $"An unexpected error occurred. Quote receiptId {receiptId} when contacting support." } 
                    }
                },
                CaseAcknowledgement = null
            });
        }
    }
}