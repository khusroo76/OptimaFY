using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;

namespace OptimaFY.OptimumCore.Application.Definitions;

/// <summary>The validated shape of a workflow body.</summary>
public sealed record WorkflowShape(int ActivityCount, string Fingerprint, IReadOnlyList<string> ActivityTypes);

/// <summary>
/// The authoring contract for a workflow definition body. OptimumCore stores the document but never
/// executes it, so this file is the <em>only</em> thing that decides whether a JSON body is admissible.
/// <para>
/// The allow-list is a pinned vocabulary rather than a reference to Elsa: OptimumCore must not depend
/// on the workflow engine. Every entry below corresponds to an activity this repository actually
/// registers, so a body that passes here is one CaseEngine can materialise.
/// </para>
/// </summary>
public static class WorkflowDefinitionRules
{
    public const int MaxJsonBytes = 256 * 1024;
    public const int MaxActivities = 200;

    /// <summary>
    /// The activities an authored workflow may use. Structural activities come from Elsa core, the two
    /// call/notification activities from <c>OptimaFY.Core.Workflows.Activities</c>. Anything else -
    /// notably a script, a timer or an HTTP call to an arbitrary host - is rejected.
    /// </summary>
    public static readonly string[] AllowedActivityTypes =
    [
        // Elsa core structure
        "Sequence",
        "Flowchart",
        "If",
        "Switch",
        "ForEach",
        "While",
        "Parallel",
        "Fork",
        "Join",
        "Delay",
        "WriteLine",
        // OptimaFY vocabulary
        "CallOptimaFyEndpointActivity",
        "SendAttemptNotificationActivity",
    ];

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        MaxDepth = 64,
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>
    /// Validates a body and returns its shape. The fingerprint is the SHA-256 of the stored text, so it
    /// is stable for a given stored document and changes when a single byte does.
    /// </summary>
    public static Result<WorkflowShape> Validate(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Result<WorkflowShape>.Fail(AppError.Validation("workflowJson", "A workflow body is required."));
        }

        if (Encoding.UTF8.GetByteCount(json) > MaxJsonBytes)
        {
            return Result<WorkflowShape>.Fail(AppError.Validation(
                "workflowJson", $"A workflow body may not exceed {MaxJsonBytes} bytes."));
        }

        JsonDocument document;

        try
        {
            document = JsonDocument.Parse(json, DocumentOptions);
        }
        catch (JsonException exception)
        {
            return Result<WorkflowShape>.Fail(AppError.Validation(
                "workflowJson", $"The body is not valid JSON: {exception.Message}"));
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("activities", out var activities)
                || activities.ValueKind != JsonValueKind.Array)
            {
                return Result<WorkflowShape>.Fail(AppError.Validation(
                    "workflowJson", "A workflow body is an object with an 'activities' array."));
            }

            if (activities.GetArrayLength() == 0)
            {
                return Result<WorkflowShape>.Fail(AppError.Validation(
                    "workflowJson", "A workflow needs at least one activity."));
            }

            if (activities.GetArrayLength() > MaxActivities)
            {
                return Result<WorkflowShape>.Fail(AppError.Validation(
                    "workflowJson", $"A workflow may not declare more than {MaxActivities} activities."));
            }

            var types = new List<string>(activities.GetArrayLength());
            var ids = new HashSet<string>(StringComparer.Ordinal);

            foreach (var activity in activities.EnumerateArray())
            {
                if (activity.ValueKind != JsonValueKind.Object)
                {
                    return Result<WorkflowShape>.Fail(AppError.Validation(
                        "workflowJson", "Every entry of 'activities' must be an object."));
                }

                var type = ReadType(activity);

                if (type.Length == 0)
                {
                    return Result<WorkflowShape>.Fail(AppError.Validation(
                        "workflowJson", "Every activity needs a 'type'."));
                }

                if (!AllowedActivityTypes.Contains(type, StringComparer.Ordinal))
                {
                    return Result<WorkflowShape>.Fail(ErrorCodes.UnsupportedActivityType,
                        $"Activity type '{type}' is not part of the OptimaFY vocabulary. " +
                        $"Allowed: {string.Join(", ", AllowedActivityTypes)}.");
                }

                if (activity.TryGetProperty("id", out var id)
                    && id.ValueKind == JsonValueKind.String
                    && !ids.Add(id.GetString() ?? string.Empty))
                {
                    return Result<WorkflowShape>.Fail(AppError.Validation(
                        "workflowJson", $"Activity id '{id.GetString()}' is declared twice."));
                }

                types.Add(type);
            }

            return Result<WorkflowShape>.Ok(new WorkflowShape(types.Count, Fingerprint(json), types));
        }
    }

    /// <summary>
    /// Accepts both the export form (<c>"Elsa.Activities.Sequence, Elsa.Core"</c>) and the short form
    /// (<c>"Sequence"</c>): the allow-list is matched on the simple type name.
    /// </summary>
    public static string ReadType(JsonElement activity)
    {
        if (!activity.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String)
        {
            return string.Empty;
        }

        return SimpleName(type.GetString());
    }

    public static string SimpleName(string? type)
    {
        var value = (type ?? string.Empty).Trim();

        var comma = value.IndexOf(',');
        if (comma >= 0)
        {
            value = value[..comma].Trim();
        }

        var dot = value.LastIndexOf('.');
        if (dot >= 0 && dot < value.Length - 1)
        {
            value = value[(dot + 1)..].Trim();
        }

        return value;
    }

    /// <summary>Lower-case hex SHA-256 of the stored text; the token a drift check compares.</summary>
    public static string Fingerprint(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
