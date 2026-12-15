using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Messaging;
using OptimaFY.OptimumCore.Application.Intake;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed partial class ApplicantCaseSubmission
{
    public async Task<Result<ApplicantCaseCreatedResponse>> SubmitAsync(
        Guid applicantId,
        SubmitApplicantCaseRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.DraftNumber))
        {
            return Result<ApplicantCaseCreatedResponse>.Fail(
                AppError.Validation("draftNumber", "A draft number is required."));
        }

        var applicant = await _credentials.FindByIdAsync(applicantId, cancellationToken);

        if (applicant is null)
        {
            return Result<ApplicantCaseCreatedResponse>.Fail(
                ErrorCodes.ApplicantNotFound, "No applicant account exists with that id.");
        }

        if (!applicant.IsActive)
        {
            return Result<ApplicantCaseCreatedResponse>.Fail(
                ErrorCodes.ApplicantInactive, "This account is deactivated. Contact your client administrator.");
        }

        var folded = Client.Normalize(applicant.CustomerId ?? string.Empty);

        var client = await _db.Clients
            .AsNoTracking()
            .FirstOrDefaultAsync(row => row.ClientCodeNormalized == folded, cancellationToken);

        if (client is null || !client.IsActive)
        {
            return Result<ApplicantCaseCreatedResponse>.Fail(
                ErrorCodes.ClientNotFound, "The applicant's client is not active.");
        }

        var draft = await _db.ApplicantDrafts.FirstOrDefaultAsync(
            row => row.ApplicantId == applicantId && row.DraftNumber == request.DraftNumber.Trim(),
            cancellationToken);

        if (draft is null)
        {
            return Result<ApplicantCaseCreatedResponse>.Fail(
                ErrorCodes.NotFound, $"Draft '{request.DraftNumber}' does not exist.");
        }

        if (draft.Status != ApplicantDraftStatus.Draft)
        {
            return Result<ApplicantCaseCreatedResponse>.Fail(
                ErrorCodes.Conflict, "This application has already been submitted.");
        }

        var validation = await _drafts.ValidateAsync(applicantId, draft.DraftNumber, cancellationToken);

        if (validation.IsFailure)
        {
            return Result<ApplicantCaseCreatedResponse>.Fail(validation.Error!);
        }

        if (!validation.Value.IsValid)
        {
            return Result<ApplicantCaseCreatedResponse>.Fail(AppError.Validation(validation.Value.Errors));
        }

        if (draft.SignedAt is null || draft.LoaPdf is null)
        {
            return Result<ApplicantCaseCreatedResponse>.Fail(
                AppError.Validation("signature", "The application must be signed before it is submitted."));
        }

        var data = JsonSerializer.Deserialize<ApplicantDraftData>(draft.DataJson, EventSerializer.Options)
                   ?? new ApplicantDraftData();
        var selectedOptional = JsonSerializer.Deserialize<string[]>(
            draft.SelectedOptionalChecksJson, EventSerializer.Options) ?? [];

        var resolved = await _intakes.ResolveAsync(
            new IntakeResolveRequest(client.ClientCode, draft.PackageCode, null, selectedOptional, null, null),
            cancellationToken);

        if (resolved.IsFailure)
        {
            return Result<ApplicantCaseCreatedResponse>.Fail(resolved.Error!);
        }

        var resolution = resolved.Value;
        var quote = BuildQuote(resolution, draft.PackageCode, selectedOptional);

        var paymentResult = await _payments.PrepareAsync(
            applicantId, client, draft.DraftNumber, request.Payment, quote, cancellationToken);

        if (paymentResult.IsFailure)
        {
            return Result<ApplicantCaseCreatedResponse>.Fail(paymentResult.Error!);
        }

        var payment = paymentResult.Value;
        var documents = await BuildDocumentsAsync(applicantId, draft, data, resolution, cancellationToken);
        var applicantName = string.IsNullOrWhiteSpace(data.Persona?.FullName)
            ? applicant.FullName
            : data.Persona!.FullName!.Trim();
        var email = string.IsNullOrWhiteSpace(data.Persona?.Email)
            ? applicant.Email
            : data.Persona!.Email!.Trim();

        var created = await _cases.SubmitIntakeAsync(
            new ApplicantIntakeRequest(
                applicantId.ToString("D"), applicantName, email, client.ClientCode, request.SubjectName,
                data.Persona?.PhoneNumber ?? applicant.PhoneNumber, draft.PackageCode, selectedOptional, documents),
            cancellationToken);

        if (created.IsFailure)
        {
            if (payment is not null)
            {
                await _payments.MarkRejectedAsync(
                    payment, "Case creation failed: " + created.Error!.Message, cancellationToken);
            }

            return Result<ApplicantCaseCreatedResponse>.Fail(created.Error!);
        }

        return await FinalizeAsync(
            applicantId, client, draft, created.Value, resolution, payment, applicantName, cancellationToken);
    }
}
