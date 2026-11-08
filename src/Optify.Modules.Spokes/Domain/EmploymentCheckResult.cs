namespace Optify.Modules.Spokes.Domain;

/// <summary>
/// The outcome of one verification attempt for one employment claim.
/// </summary>
public class EmploymentCheckResult
{
    /// <summary>Primary key.</summary>
    public Guid EmploymentCheckResultId { get; set; } = Guid.NewGuid();

    /// <summary>Owning case (denormalized for fast case-level queries).</summary>
    public Guid CaseId { get; set; }

    /// <summary>The employment claim this attempt verified.</summary>
    public Guid ExperienceDetailId { get; set; }

    /// <summary>The result of this attempt.</summary>
    public byte ResultId { get; set; } = 1;

    /// <summary>Raw vendor/checker response.</summary>
    public string ResultJson { get; set; } = "{}";

    /// <summary>Completion timestamp (UTC).</summary>
    public DateTime CompletedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Navigation to the parent claim.</summary>
    public ExperienceDetail ExperienceDetail { get; set; } = default!;
}