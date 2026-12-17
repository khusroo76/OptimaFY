using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Corporates;

/// <summary>The portal's feedback form: a 1-5 rating and an optional comment. Members are nullable so a missing field answers 400, never a 500.</summary>
public sealed record CorporateFeedbackRequest(int? Rating = null, string? Comment = null);

public sealed record CorporateFeedbackResponse(
    Guid Id,
    Guid ClientId,
    int Rating,
    string? Comment,
    DateTimeOffset SubmittedAt);

/// <summary>
/// The feedback a corporate portal user leaves for the client its corporate is bound to (roadmap item 18).
/// The client's <c>EnableFeedback</c> switch gates the form - a client that has not turned it on answers
/// <c>corporate_feedback_closed</c> - and the rows are what the client's <c>Feedback</c> counter counts.
/// </summary>
public sealed class CorporateFeedback
{
    private readonly OptimumCoreDbContext _db;
    private readonly CorporateGate _gate;
    private readonly UserAuditLog _audit;
    private readonly ISystemClock _clock;

    public CorporateFeedback(
        OptimumCoreDbContext db,
        CorporateGate gate,
        UserAuditLog audit,
        ISystemClock clock)
    {
        _db = db;
        _gate = gate;
        _audit = audit;
        _clock = clock;
    }

    public async Task<Result<CorporateFeedbackResponse>> SubmitAsync(
        Guid proId,
        CorporateFeedbackRequest request,
        CancellationToken cancellationToken = default)
    {
        var context = await _gate.RequireActiveAsync(proId, cancellationToken: cancellationToken);

        if (context.IsFailure)
        {
            return Result<CorporateFeedbackResponse>.Fail(context.Error!);
        }

        var errors = new Dictionary<string, string[]>();

        if (request.Rating is not { } rating
            || rating < ClientFeedback.MinRating
            || rating > ClientFeedback.MaxRating)
        {
            errors["rating"] = [$"A rating from {ClientFeedback.MinRating} to {ClientFeedback.MaxRating} is required."];
        }

        if (request.Comment is { } comment && comment.Trim().Length > ClientFeedback.MaxCommentLength)
        {
            errors["comment"] = [$"A comment cannot be longer than {ClientFeedback.MaxCommentLength} characters."];
        }

        if (errors.Count > 0)
        {
            return Result<CorporateFeedbackResponse>.Fail(AppError.Validation(errors));
        }

        var user = context.Value.User;
        var corporate = context.Value.Corporate;

        if (corporate.ClientId is not { } clientId)
        {
            return Result<CorporateFeedbackResponse>.Fail(ErrorCodes.CorporateClientMissing,
                $"Corporate '{corporate.CorporateName}' is not bound to a client yet, so there is no client to leave feedback for.");
        }

        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return Result<CorporateFeedbackResponse>.Fail(ErrorCodes.ClientNotFound,
                $"Client {clientId} does not exist.");
        }

        if (!client.EnableFeedback)
        {
            return Result<CorporateFeedbackResponse>.Fail(ErrorCodes.CorporateFeedbackClosed,
                $"'{client.ClientCode}' does not collect feedback.");
        }

        var feedback = ClientFeedback.Submit(
            clientId, corporate.Id, user.Id, request.Rating!.Value, request.Comment, _clock.UtcNow);

        _db.ClientFeedback.Add(feedback);

        _audit.RecordFor(
            user.Id,
            user.FullName,
            UserAuditActions.CorporateFeedbackSubmitted,
            AuditEntityTypes.Client,
            clientId,
            $"{corporate.CorporateName} rated {client.ClientCode} {feedback.Rating}/{ClientFeedback.MaxRating}.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CorporateFeedbackResponse>.Ok(new CorporateFeedbackResponse(
            feedback.Id, clientId, feedback.Rating, feedback.Comment, feedback.SubmittedAt));
    }
}
