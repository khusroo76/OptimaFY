using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using OptimaFY.CaseEngine.Cases;
using OptimaFY.CaseEngine.Clients;
using OptimaFY.CaseEngine.Contracts;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Security;
using OptimaFY.Core.Validation;
using OptimaFY.Core.Workflows;

namespace OptimaFY.CaseEngine.Application;

/// <summary>
/// The applicant intake: resolve → validate → create → pin → dispatch (D3, D6).
/// <para>
/// CaseEngine is both the executor and the validator of a case (D2), so the resolve brings the frozen
/// schema with it and nothing here calls back into OptimumCore to validate an answer. Everything that can
/// refuse the intake - an unready client, an unresolved check, an oversized document, a missing field -
/// refuses it <em>before</em> the case row exists, which is why a case never half-starts.
/// </para>
/// </summary>
public sealed partial class CaseService
{
    /// <summary>Per-document cap once decoded. The gateway caps the body; this caps one file.</summary>
    public const long MaxDocumentBytes = 5 * 1024 * 1024;

    public const int MaxDocumentsPerIntake = 20;

    private static readonly string[] AllowedDocumentTypes = ["application/pdf", "image/jpeg", "image/png"];

    public async Task<Result<CaseResponse>> IntakeAsync(
        IntakeCaseRequest request,
        CancellationToken cancellationToken = default)
    {
        var errors = ValidateIntake(request);

        if (errors.Count > 0)
        {
            return Result<CaseResponse>.Fail(AppError.Validation(errors));
        }

        var documents = request.Documents ?? [];

        if (documents.Count > MaxDocumentsPerIntake)
        {
            return Result<CaseResponse>.Fail(ErrorCodes.DocumentLimitExceeded,
                $"An intake may carry at most {MaxDocumentsPerIntake} documents.");
        }

        var resolved = await _intakes.ResolveAsync(
            new IntakeResolveRequest(
                request.ClientCode.Trim(),
                request.PackageCode,
                request.RequestedChecks,
                request.SelectedOptionalChecks,
                request.FreeText,
                request.Locale),
            cancellationToken);

        switch (resolved.Status)
        {
            case IntakeResolveStatus.Rejected:
                return Result<CaseResponse>.Fail(
                    resolved.Code ?? ErrorCodes.ValidationFailed,
                    resolved.Message ?? "The intake was refused.");

            case IntakeResolveStatus.Unavailable:
                return Result<CaseResponse>.Fail(
                    ErrorCodes.DependencyUnavailable,
                    resolved.Message ?? "The intake could not be resolved.");
        }

        var resolution = resolved.Resolution!;

        var lookup = await _configurations.LookupAsync(resolution.ClientCode, cancellationToken);

        if (lookup.Status != ClientConfigurationLookupStatus.Found || lookup.Configuration?.Caseflow is null)
        {
            return Result<CaseResponse>.Fail(
                lookup.Status == ClientConfigurationLookupStatus.NotFound
                    ? ErrorCodes.ClientNotFound
                    : ErrorCodes.DependencyUnavailable,
                lookup.Message ?? $"Client '{resolution.ClientCode}' has no workflow to run.");
        }

        var caseflow = lookup.Configuration.Caseflow;

        var checkedDocuments = ValidateDocuments(resolution, documents, out var documentError);

        if (documentError is not null)
        {
            return Result<CaseResponse>.Fail(documentError);
        }

        var now = _clock.UtcNow;

        var file = CaseFile.Submit(
            await NextReferenceNumberAsync(now, resolution.ClientCode, cancellationToken),
            request.ApplicantId.Trim(),
            request.ApplicantName.Trim(),
            request.ApplicantEmail.Trim(),
            request.SubjectName?.Trim(),
            now,
            resolution.ClientCode,
            request.ApplicantPhone?.Trim(),
            request.SubmittedByCorporateId,
            request.SubmittedByUserId,
            request.SubmittedByUserName);

        if (_assignment.AutoAssign)
        {
            var agentId = await _agents.SelectAgentAsync(Roles.ValidationAgent, cancellationToken)
                          ?? _assignment.DefaultAgentId;

            if (!string.IsNullOrWhiteSpace(agentId))
            {
                var assigned = file.Assign(agentId!, now);

                if (assigned.IsFailure)
                {
                    return Result<CaseResponse>.Fail(assigned.Error!);
                }
            }
        }

        var snapshot = BuildSnapshot(resolution, caseflow, now);

        file.PinConfiguration(snapshot, now);

        var activated = file.Activate(now);

        if (activated.IsFailure)
        {
            return Result<CaseResponse>.Fail(activated.Error!);
        }

        _db.Cases.Add(file);

        foreach (var document in checkedDocuments)
        {
            _db.CaseDocuments.Add(CaseDocument.Record(
                file.Id,
                document.CheckCode,
                document.FileName,
                document.ContentType,
                document.SizeBytes,
                document.Sha256,
                now));
        }

        foreach (var submission in checkedDocuments
                     .Where(document => document.ValuesJson is not null)
                     .GroupBy(document => document.CheckCode, StringComparer.OrdinalIgnoreCase))
        {
            _db.CaseCheckSubmissions.Add(CaseCheckSubmission.Record(
                file.Id,
                submission.Key,
                submission.First().CheckVersion,
                submission.First().ValuesJson!,
                now));
        }

        RequestIntakeAcknowledgement(file, resolution);

        await CommitAsync(file, EventContext.System, cancellationToken);

        await TryStartWorkflowAsync(OptimaFyDefinitions.CaseLifecycle, file, cancellationToken);

        _logger.LogInformation(
            "Intake {Reference} for client {ClientCode} dispatched {Checks} under package {Package}",
            file.ReferenceNumber,
            resolution.ClientCode,
            string.Join(", ", snapshot.CheckCodes),
            resolution.PackageCode ?? "(none)");

        return Result<CaseResponse>.Ok(CaseResponse.From(file));
    }

    /// <summary>One document after decoding: metadata, hash and - on the first document of a check - its values.</summary>
    private sealed record CheckedDocument(
        string CheckCode,
        string FileName,
        string ContentType,
        long SizeBytes,
        string Sha256,
        int CheckVersion,
        string? ValuesJson);

    private static Dictionary<string, string[]> ValidateIntake(IntakeCaseRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.ApplicantId))
        {
            errors[nameof(request.ApplicantId)] = ["Applicant id is required."];
        }

        if (string.IsNullOrWhiteSpace(request.ApplicantName))
        {
            errors[nameof(request.ApplicantName)] = ["Applicant name is required."];
        }

        if (string.IsNullOrWhiteSpace(request.ApplicantEmail) || !request.ApplicantEmail.Contains('@'))
        {
            errors[nameof(request.ApplicantEmail)] = ["A valid applicant email is required."];
        }

        if (string.IsNullOrWhiteSpace(request.ClientCode))
        {
            errors[nameof(request.ClientCode)] = ["A client code is required; a case is never unpinned."];
        }

        if (request.ApplicantPhone is { Length: > 32 })
        {
            errors[nameof(request.ApplicantPhone)] = ["An applicant phone number cannot be longer than 32 characters."];
        }

        return errors;
    }

    /// <summary>
    /// Decodes and validates every document against the check it evidences. Values are validated once per
    /// check, against that check's frozen schema, and a failure is reported per field - prefixed with the
    /// check code, so two checks sharing a field name do not collide.
    /// </summary>
    private static List<CheckedDocument> ValidateDocuments(
        IntakeResolution resolution,
        IReadOnlyList<IntakeDocument> documents,
        out AppError? error)
    {
        error = null;

        var resolved = resolution.ResolvedChecks;

        var stray = documents
            .Select(document => (document.CheckCode ?? string.Empty).Trim())
            .Where(code => !resolved.Any(check =>
                string.Equals(check.CheckCode, code, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (stray.Length > 0)
        {
            error = AppError.Create(ErrorCodes.IntakeCheckUnresolved,
                $"Document(s) name check(s) this case does not run: {string.Join(", ", stray)}.");
            return [];
        }

        var checkedDocuments = new List<CheckedDocument>(documents.Count);
        var fieldErrors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        foreach (var check in resolved)
        {
            var forCheck = documents
                .Where(document => string.Equals(
                    (document.CheckCode ?? string.Empty).Trim(),
                    check.CheckCode,
                    StringComparison.OrdinalIgnoreCase))
                .ToArray();

            if (forCheck.Length == 0)
            {
                error = AppError.Create(ErrorCodes.IntakeDocumentMissing,
                    $"Check '{check.CheckCode}' has no submitted document.");
                return [];
            }

            var decoded = new List<(string FileName, string ContentType, long Size, string Hash)>();

            foreach (var document in forCheck)
            {
                var contentType = (document.ContentType ?? string.Empty).Trim().ToLowerInvariant();

                if (!AllowedDocumentTypes.Contains(contentType, StringComparer.Ordinal))
                {
                    error = AppError.Create(ErrorCodes.DocumentTypeNotAllowed,
                        $"'{document.FileName}' is '{contentType}'; a check accepts PDF, JPEG or PNG.");
                    return [];
                }

                byte[] bytes;

                try
                {
                    bytes = Convert.FromBase64String(document.ContentBase64 ?? string.Empty);
                }
                catch (FormatException)
                {
                    error = AppError.Validation(
                        $"documents[{check.CheckCode}]", $"'{document.FileName}' is not valid base64.");
                    return [];
                }

                if (bytes.LongLength > MaxDocumentBytes)
                {
                    error = AppError.Create(ErrorCodes.DocumentTooLarge,
                        $"'{document.FileName}' is {bytes.LongLength} bytes; the limit is {MaxDocumentBytes}.");
                    return [];
                }

                decoded.Add((
                    document.FileName ?? string.Empty,
                    contentType,
                    bytes.LongLength,
                    Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()));
            }

            var schema = CheckDefinitionValidator.ParseStored(check.DefinitionJson);

            if (schema.IsFailure)
            {
                error = AppError.Create(ErrorCodes.CheckDefinitionInvalid,
                    $"The frozen definition of check '{check.CheckCode}' is unreadable.");
                return [];
            }

            var validated = CheckDataValidator.Validate(schema.Value, MergeValues(forCheck));

            if (validated.IsFailure)
            {
                foreach (var (field, messages) in validated.Error!.ValidationErrors ?? new Dictionary<string, string[]>())
                {
                    fieldErrors[$"{check.CheckCode}.{field}"] = messages;
                }
            }

            var valuesJson = validated.IsSuccess
                ? JsonSerializer.Serialize(validated.Value, EventSerializer.Options)
                : null;

            for (var index = 0; index < decoded.Count; index++)
            {
                var (fileName, contentType, size, hash) = decoded[index];

                checkedDocuments.Add(new CheckedDocument(
                    check.CheckCode,
                    fileName,
                    contentType,
                    size,
                    hash,
                    check.Version,
                    index == 0 ? valuesJson : null));
            }
        }

        if (fieldErrors.Count > 0)
        {
            error = AppError.Validation(fieldErrors);
            return [];
        }

        return checkedDocuments;
    }

    private static Dictionary<string, JsonElement> MergeValues(IReadOnlyList<IntakeDocument> documents)
    {
        var merged = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);

        foreach (var document in documents)
        {
            foreach (var (key, value) in document.Values ?? [])
            {
                merged[key] = value;
            }
        }

        return merged;
    }

    /// <summary>
    /// The snapshot the case is pinned to: the workflow version OptimumCore served, the checks the resolve
    /// named (with their frozen fingerprints), and the package that priced them (D6).
    /// </summary>
    private static CaseConfigurationSnapshot BuildSnapshot(
        IntakeResolution resolution,
        AdoptedCaseflow caseflow,
        DateTimeOffset now) => new(
        resolution.ClientCode,
        caseflow.DefinitionId,
        caseflow.Version,
        caseflow.Fingerprint,
        resolution.ResolvedChecks
            .Select(check => new CaseCheckSnapshot(
                check.CheckCode,
                check.Version,
                check.Fingerprint,
                check.Family,
                check.IsOptional,
                check.UnitCost))
            .ToArray(),
        now)
    {
        Package = resolution.PackageCode is null || resolution.PackageVersion is null
            ? null
            : new CasePackageSnapshot(
                resolution.PackageCode,
                resolution.PackageVersion.Value,
                resolution.PackageFingerprint ?? string.Empty,
                resolution.PackagePrice,
                resolution.Currency),
    };

    /// <summary>
    /// The acknowledgement the applicant receives. It is a request in the outbox, not a direct send: the
    /// notification engine owns delivery, retries and provider fallback (P7).
    /// </summary>
    private void RequestIntakeAcknowledgement(CaseFile file, IntakeResolution resolution)
    {
        var checks = string.Join(", ", resolution.ResolvedChecks.Select(check =>
            string.IsNullOrWhiteSpace(check.CheckNameEn) ? check.CheckCode : check.CheckNameEn));

        _db.Enqueue(
            Topics.NotificationCommands,
            EventTypes.NotificationRequested,
            new IntakeNotificationCommand(
                file.Id,
                null,
                file.ApplicantEmail,
                EmailChannel,
                "case.intake-received",
                new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["referenceNumber"] = file.ReferenceNumber,
                    ["applicantName"] = file.ApplicantName,
                    ["caseDate"] = file.SubmittedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["checks"] = checks,
                    ["packageCode"] = resolution.PackageCode ?? string.Empty,
                    ["quoteTotal"] = resolution.QuoteTotal.ToString(CultureInfo.InvariantCulture),
                    ["currency"] = resolution.Currency,
                    ["caseStage"] = file.Stage.ToString(),
                }),
            _clock.UtcNow,
            EventContext.System,
            file.Id);
    }

    /// <summary>The email channel byte, matching <c>NotificationChannel.Email</c> in the notification engine.</summary>
    private const byte EmailChannel = 1;

    /// <summary>
    /// The resolver a deployment without OptimumCore wired gets: every intake is refused, because an intake
    /// that cannot be resolved must never become a case. It is a refusal, not a crash.
    /// </summary>
    private sealed class UnavailableIntakeResolver : IIntakeResolver
    {
        public Task<IntakeResolveResult> ResolveAsync(
            IntakeResolveRequest request,
            CancellationToken cancellationToken) =>
            Task.FromResult(IntakeResolveResult.Unavailable(
                "No intake resolver is configured, so the intake cannot be resolved."));
    }

    /// <summary>Mirrors the notification engine's command shape; the outbox is the contract between them.</summary>
    private sealed record IntakeNotificationCommand(
        Guid? CaseId,
        string? RecipientId,
        string Recipient,
        byte Channel,
        string TemplateKey,
        Dictionary<string, string?>? Data = null,
        string? Locale = null,
        string? Subject = null,
        string? Body = null);
}