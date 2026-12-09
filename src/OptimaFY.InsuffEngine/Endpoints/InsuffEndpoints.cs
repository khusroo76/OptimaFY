using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.Core.Security;
using OptimaFY.Core.Web;
using OptimaFY.InsuffEngine.Application;
using OptimaFY.InsuffEngine.Domain;

namespace OptimaFY.InsuffEngine.Endpoints;

public sealed record RaiseInsufficiencyRequest(
    Guid CaseId,
    string ReferenceNumber,
    InsufficiencyType Type,
    string Reason,
    string? CustomerId = null,
    string? ApplicantEmail = null,
    string? ApplicantPhone = null,
    string? ApplicantName = null,
    string? Locale = null,
    string? OwnerAgentId = null)
{
    public FollowUpContact ToContact() => new(ApplicantEmail, ApplicantPhone, Locale, ApplicantName);
}

public sealed record RecordAttemptRequest(
    int AttemptNumber,
    AttemptOutcome Outcome,
    string? Notes = null);

/// <summary>Body of <c>POST /api/insufficiencies/{id}/assign</c>: who works it, and why it moved.</summary>
public sealed record AssignInsufficiencyRequest(string AgentId, string? Note = null);

/// <summary>Body of <c>POST /api/insufficiencies/{id}/mark</c>: the triage chip and the reason.</summary>
public sealed record MarkInsufficiencyRequest(InsufficiencyMark Mark, string? Note = null);

public sealed record UpsertSlaProfileRequest(
    string Name,
    int ResponseWindowWorkingDays,
    double GreenMaxWorkingDays,
    double AmberMaxWorkingDays,
    double RedMaxWorkingDays,
    double PurpleMaxWorkingDays,
    bool PauseWindowWhileReviewing = true,
    string? FollowUpChannels = null,
    int? AttemptCount = null,
    IReadOnlyList<int>? AttemptDelays = null,
    string? Unit = null,
    string? WorkingWeek = null)
{
    public InsufficiencySlaProfileInput ToInput() => new(
        Name,
        ResponseWindowWorkingDays,
        GreenMaxWorkingDays,
        AmberMaxWorkingDays,
        RedMaxWorkingDays,
        PurpleMaxWorkingDays,
        PauseWindowWhileReviewing,
        FollowUpChannels,
        AttemptCount,
        AttemptDelays,
        Unit,
        WorkingWeek);
}

public static class InsuffEndpoints
{
    public static IEndpointRouteBuilder MapInsuffEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/insufficiencies").WithTags("Insufficiencies");

        group.MapGet("/case/{caseId:guid}", async (
                Guid caseId,
                InsufficiencyService service,
                CancellationToken cancellationToken) =>
                Results.Ok(await service.ListForCaseAsync(caseId, cancellationToken)))
            .RequireAuthorization(Policies.BusinessUser);

        // Live clocks: the queue an operator actually works from, most urgent first.
        group.MapGet("/clocks", async (
                string? customerId,
                bool? includeClosed,
                InsufficiencyService service,
                CancellationToken cancellationToken) =>
                Results.Ok(await service.ListClocksAsync(
                    customerId, includeClosed ?? false, cancellationToken)))
            .RequireAuthorization(Policies.BusinessUser)
            .WithName("ListInsufficiencyClocks");

        // The IMT worklist grid: filters, sort and paging in the query string, rows enriched with the live
        // clock, the owner and the operator mark. `pageSize=0` (or `all=true`) returns the whole set.
        group.MapGet("/", async (
                Guid? caseId,
                string? customerId,
                string? referenceNumber,
                string[]? status,
                string[]? band,
                string[]? type,
                string[]? mark,
                string[]? channel,
                string? assignedTo,
                bool? unassigned,
                bool? open,
                DateOnly? raisedFrom,
                DateOnly? raisedTo,
                DateOnly? dueFrom,
                DateOnly? dueTo,
                string? sort,
                string? order,
                int? page,
                int? pageSize,
                bool? all,
                InsufficiencyService service,
                CancellationToken cancellationToken) =>
            {
                var (query, errors) = InsufficiencyListRequest.Bind(
                    caseId, customerId, referenceNumber, status, band, type, mark, channel, assignedTo,
                    unassigned, open, raisedFrom, raisedTo, dueFrom, dueTo, sort, order, page, pageSize, all);

                return errors.Count == 0
                    ? Results.Ok(await service.ListAsync(query, cancellationToken))
                    : AppError.Validation(errors).ToApiResult();
            })
            .RequireAuthorization(Policies.BusinessUser)
            .WithName("ListInsufficiencies");

        group.MapGet("/{insufficiencyId:guid}", (
                Guid insufficiencyId,
                InsufficiencyService service,
                CancellationToken cancellationToken) =>
                service.GetAsync(insufficiencyId, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.BusinessUser);

        // The 360 payload: the aggregate, what to do next and the head of the audit trail in one call.
        group.MapGet("/{insufficiencyId:guid}/detail", (
                Guid insufficiencyId,
                int? auditPageSize,
                InsufficiencyService service,
                CancellationToken cancellationToken) =>
                service.GetDetailAsync(insufficiencyId, auditPageSize, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.BusinessUser)
            .WithName("GetInsufficiencyDetail");


        group.MapGet("/{insufficiencyId:guid}/clock", (
                Guid insufficiencyId,
                InsufficiencyService service,
                CancellationToken cancellationToken) =>
                service.GetClockAsync(insufficiencyId, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.BusinessUser)
            .WithName("GetInsufficiencyClock");

        // --- Triage: assignment and operator mark. Neither moves the eight-status lifecycle, both are
        // audited, and both are allowed on closed items so the desk can annotate history. ---

        group.MapPost("/{insufficiencyId:guid}/assign", (
                Guid insufficiencyId,
                AssignInsufficiencyRequest request,
                InsufficiencyService service,
                ICurrentUser currentUser,
                CancellationToken cancellationToken) =>
                service.AssignAsync(
                    insufficiencyId,
                    request.AgentId,
                    request.Note,
                    currentUser.SubjectName,
                    cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.ValidationAgent)
            .WithName("AssignInsufficiency");

        group.MapDelete("/{insufficiencyId:guid}/assignment", (
                Guid insufficiencyId,
                string? note,
                InsufficiencyService service,
                ICurrentUser currentUser,
                CancellationToken cancellationToken) =>
                service.ClearAssignmentAsync(
                    insufficiencyId, note, currentUser.SubjectName, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.ValidationAgent)
            .WithName("ClearInsufficiencyAssignment");

        group.MapPost("/{insufficiencyId:guid}/mark", (
                Guid insufficiencyId,
                MarkInsufficiencyRequest request,
                InsufficiencyService service,
                ICurrentUser currentUser,
                CancellationToken cancellationToken) =>
                service.SetMarkAsync(
                    insufficiencyId,
                    request.Mark,
                    request.Note,
                    currentUser.SubjectName,
                    cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.ValidationAgent)
            .WithName("MarkInsufficiency");

        group.MapDelete("/{insufficiencyId:guid}/mark", (
                Guid insufficiencyId,
                InsufficiencyService service,
                ICurrentUser currentUser,
                CancellationToken cancellationToken) =>
                service.ClearMarkAsync(insufficiencyId, currentUser.SubjectName, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.ValidationAgent)
            .WithName("ClearInsufficiencyMark");

        // The append-only trail: who did what, when, from which status to which status. Oldest line first.
        group.MapGet("/{insufficiencyId:guid}/audit", (
                Guid insufficiencyId,
                string[]? action,
                DateTimeOffset? from,
                DateTimeOffset? to,
                int? page,
                int? pageSize,
                bool? all,
                InsufficiencyService service,
                CancellationToken cancellationToken) =>
            {
                var (query, errors) = InsufficiencyAuditRequest.Bind(action, from, to, page, pageSize, all);

                return errors.Count == 0
                    ? service.GetAuditTrailAsync(insufficiencyId, query, cancellationToken).ToApiResultAsync()
                    : Task.FromResult(AppError.Validation(errors).ToApiResult());
            })
            .RequireAuthorization(Policies.BusinessUser)
            .WithName("GetInsufficiencyAuditTrail");

        group.MapPost("/", (
                RaiseInsufficiencyRequest request,
                InsufficiencyService service,
                ICurrentUser currentUser,
                CancellationToken cancellationToken) =>
                service.RaiseAsync(
                    request.CaseId,
                    request.ReferenceNumber,
                    request.Type,
                    request.Reason,
                    request.CustomerId,
                    request.ToContact(),
                    request.OwnerAgentId,
                    currentUser.SubjectName,
                    cancellationToken).ToApiResultAsync(StatusCodes.Status201Created))
            .RequireAuthorization(Policies.InternalService);
        group.MapPost("/{insufficiencyId:guid}/attempts", (
                Guid insufficiencyId,
                RecordAttemptRequest request,
                InsufficiencyService service,
                ICurrentUser currentUser,
                CancellationToken cancellationToken) =>
                service.RecordAttemptAsync(
                    insufficiencyId,
                    request.AttemptNumber,
                    request.Outcome,
                    currentUser.SubjectName,
                    request.Notes,
                    currentUser.SubjectName,
                    cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.ValidationAgent);

        group.MapPost("/{insufficiencyId:guid}/follow-ups", (
                Guid insufficiencyId,
                InsufficiencyService service,
                ICurrentUser currentUser,
                CancellationToken cancellationToken) =>
                service.IssueFollowUpAsync(insufficiencyId, currentUser.SubjectName, cancellationToken)
                    .ToApiResultAsync())
            .RequireAuthorization(Policies.ValidationAgent);

        // The follow-up log: plan, attempts, outcomes and the evidence kept against each one.
        group.MapGet("/{insufficiencyId:guid}/follow-ups", (
                Guid insufficiencyId,
                InsufficiencyService service,
                CancellationToken cancellationToken) =>
                service.GetFollowUpLogAsync(insufficiencyId, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.BusinessUser)
            .WithName("GetInsufficiencyFollowUpLog");

        // Telephonic follow-up: the IMT agent sends the call details and the evidence image in one request
        // (multipart/form-data), so the log entry and its proof are written together (BRD §6.3 / §6.4).
        group.MapPost("/{insufficiencyId:guid}/call-attempts", async (
                Guid insufficiencyId,
                HttpRequest request,
                InsufficiencyService service,
                ICurrentUser currentUser,
                CancellationToken cancellationToken) =>
            {
                if (!request.HasFormContentType)
                {
                    return AppError.Validation("form",
                        "Send the call details and the evidence image as multipart/form-data.").ToApiResult();
                }

                var form = await request.ReadFormAsync(cancellationToken);

                if (!int.TryParse(form["attemptNumber"], out var attemptNumber))
                {
                    return AppError.Validation("attemptNumber",
                        "attemptNumber is required (the next attempt in the plan).").ToApiResult();
                }

                if (!TryOutcome(form["outcome"], out var outcome))
                {
                    return AppError.Validation("outcome",
                        "outcome must be Answered, NoAnswer, WrongNumber or PromisedToSubmit.").ToApiResult();
                }

                int? duration = int.TryParse(form["durationSeconds"], out var seconds) ? seconds : null;

                var uploads = OpenEvidence(form.Files, form["evidenceNotes"]);

                try
                {
                    var result = await service.RecordCallAsync(
                        insufficiencyId,
                        attemptNumber,
                        outcome,
                        currentUser.SubjectName,
                        form["calledNumber"],
                        duration,
                        form["notes"],
                        uploads,
                        currentUser.SubjectName,
                        cancellationToken);

                    return result.ToApiResult();
                }
                finally
                {
                    foreach (var upload in uploads)
                    {
                        await upload.Content.DisposeAsync();
                    }
                }
            })
            .DisableAntiforgery()
            .RequireAuthorization(Policies.ValidationAgent)
            .WithName("RecordTelephoneFollowUp");

        // Attach evidence to an attempt that is already recorded (a document that arrived later).
        group.MapPost("/{insufficiencyId:guid}/attempts/{attemptNumber:int}/evidence", async (
                Guid insufficiencyId,
                int attemptNumber,
                HttpRequest request,
                InsufficiencyService service,
                ICurrentUser currentUser,
                CancellationToken cancellationToken) =>
            {
                if (!request.HasFormContentType)
                {
                    return AppError.Validation("form", "Send the evidence as multipart/form-data.").ToApiResult();
                }

                var form = await request.ReadFormAsync(cancellationToken);
                var uploads = OpenEvidence(form.Files, form["notes"]);

                try
                {
                    var result = await service.AttachEvidenceAsync(
                        insufficiencyId, attemptNumber, uploads, currentUser.SubjectName, cancellationToken);

                    return result.ToApiResult();
                }
                finally
                {
                    foreach (var upload in uploads)
                    {
                        await upload.Content.DisposeAsync();
                    }
                }
            })
            .DisableAntiforgery()
            .RequireAuthorization(Policies.BusinessUser)
            .WithName("AttachFollowUpEvidence");

        group.MapGet("/{insufficiencyId:guid}/attempts/{attemptNumber:int}/evidence/{evidenceId:guid}", async (
                Guid insufficiencyId,
                int attemptNumber,
                Guid evidenceId,
                InsufficiencyService service,
                CancellationToken cancellationToken) =>
            {
                var opened = await service.OpenEvidenceAsync(
                    insufficiencyId, attemptNumber, evidenceId, cancellationToken);

                if (opened.IsFailure)
                {
                    return opened.Error!.ToApiResult();
                }

                var (evidence, stream) = opened.Value;

                return Results.File(stream, evidence.ContentType, evidence.FileName);
            })
            .RequireAuthorization(Policies.BusinessUser)
            .WithName("DownloadFollowUpEvidence");

        group.MapPost("/{insufficiencyId:guid}/resolve", (
                Guid insufficiencyId,
                InsufficiencyService service,
                ICurrentUser currentUser,
                CancellationToken cancellationToken) =>
                service.ResolveAsync(insufficiencyId, currentUser.SubjectName, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.ValidationAgent);

        group.MapPost("/{insufficiencyId:guid}/return", (
                Guid insufficiencyId,
                InsufficiencyService service,
                ICurrentUser currentUser,
                CancellationToken cancellationToken) =>
                service.ReturnAsync(insufficiencyId, currentUser.SubjectName, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.Applicant);

        // Escalation path (Elsa calls it, the sweep does it automatically): closes the plan. An expired
        // window hands the case to QA (BRD §6.5); an exhausted plan is "fulfilment unsuccessful".
        group.MapPost("/{insufficiencyId:guid}/expire", (
                Guid insufficiencyId,
                InsufficiencyService service,
                CancellationToken cancellationToken) =>
                service.ExpireAsync(insufficiencyId, actor: null, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.InternalService);

        // An early QA handover, e.g. when the applicant is known to be unreachable.
        group.MapPost("/{insufficiencyId:guid}/handover-to-qa", (
                Guid insufficiencyId,
                InsufficiencyService service,
                ICurrentUser currentUser,
                CancellationToken cancellationToken) =>
                service.HandOverToQaAsync(insufficiencyId, currentUser.SubjectName, cancellationToken)
                    .ToApiResultAsync())
            .RequireAuthorization(Policies.QualityAssurance)
            .WithName("HandOverInsufficiencyToQa");

        // Manual clock pass: the background sweeper runs anyway, this is for operators and tests.
        group.MapPost("/sweep", async (
                InsufficiencyService service,
                CancellationToken cancellationToken) =>
                Results.Ok(await service.SweepAsync(cancellationToken)))
            .RequireAuthorization(Policies.InternalService)
            .WithName("SweepInsufficiencyClocks");

        MapSlaProfileEndpoints(endpoints);

        return endpoints;
    }

    /// <summary>Opens the uploaded files so the engine can validate, store and dispose them.</summary>
    private static List<EvidenceUpload> OpenEvidence(IFormFileCollection files, string? notes)
    {
        var uploads = new List<EvidenceUpload>(files.Count);

        foreach (var file in files)
        {
            uploads.Add(new EvidenceUpload(
                file.FileName, file.ContentType, file.Length, file.OpenReadStream(), notes));
        }

        return uploads;
    }

    /// <summary>Only the four outcomes an IMT agent can record after a call are accepted.</summary>
    private static bool TryOutcome(string? value, out AttemptOutcome outcome)
    {
        outcome = default;

        return !string.IsNullOrWhiteSpace(value)
            && Enum.TryParse(value, ignoreCase: true, out outcome)
            && outcome is AttemptOutcome.Answered or AttemptOutcome.NoAnswer
                or AttemptOutcome.WrongNumber or AttemptOutcome.PromisedToSubmit;
    }

    /// <summary>Service levels are contract data: everybody may read, only administrators may change.</summary>
    private static void MapSlaProfileEndpoints(IEndpointRouteBuilder endpoints)
    {
        var profiles = endpoints.MapGroup("/api/insufficiency-sla-profiles").WithTags("Insufficiency SLA");

        profiles.MapGet("/", async (
                bool? includeInactive,
                InsufficiencySlaProfileService service,
                CancellationToken cancellationToken) =>
                Results.Ok(await service.ListAsync(includeInactive ?? false, cancellationToken)))
            .RequireAuthorization(Policies.BusinessUser);

        profiles.MapGet("/{customerId}", (
                string customerId,
                InsufficiencySlaProfileService service,
                CancellationToken cancellationToken) =>
                service.GetAsync(customerId, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.BusinessUser);

        profiles.MapPut("/{customerId}", (
                string customerId,
                UpsertSlaProfileRequest request,
                InsufficiencySlaProfileService service,
                CancellationToken cancellationToken) =>
                service.UpsertAsync(customerId, request.ToInput(), cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.Administrator);

        profiles.MapDelete("/{customerId}", (
                string customerId,
                InsufficiencySlaProfileService service,
                CancellationToken cancellationToken) =>
                service.DeactivateAsync(customerId, cancellationToken).ToApiResultAsync())
            .RequireAuthorization(Policies.Administrator);
    }
}
