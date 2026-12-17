namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// Feedback one corporate portal user left for the client its corporate is bound to (roadmap item 18, the
/// <c>EnableFeedback</c> portal switch). The rows are kept per client so the IMS client screen can count them;
/// the portal offers the form only while the client's switch is on.
/// </summary>
public sealed class ClientFeedback
{
    public const int MinRating = 1;
    public const int MaxRating = 5;
    public const int MaxCommentLength = 1000;

    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid ClientId { get; private set; }

    /// <summary>The partner the feedback came from.</summary>
    public Guid CorporateId { get; private set; }

    /// <summary>The PRO row that submitted it; never a value from the request body.</summary>
    public Guid SubmittedByUserId { get; private set; }

    public int Rating { get; private set; }

    public string? Comment { get; private set; }

    public DateTimeOffset SubmittedAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static ClientFeedback Submit(
        Guid clientId,
        Guid corporateId,
        Guid submittedByUserId,
        int rating,
        string? comment,
        DateTimeOffset now) => new()
    {
        ClientId = clientId,
        CorporateId = corporateId,
        SubmittedByUserId = submittedByUserId,
        Rating = rating,
        Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim(),
        SubmittedAt = now,
    };
}
