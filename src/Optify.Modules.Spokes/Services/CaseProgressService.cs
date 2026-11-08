

using Microsoft.EntityFrameworkCore;
using Optify.Modules.Spokes.Infrastructure;
using Optify.Shared.States;

namespace Optify.Modules.Spokes.Services;

/// <summary>
/// Snapshot of a case's verification progress and aggregated result.
/// </summary>
/// <param name="EducationTotal">Total education claims.</param>
/// <param name="EducationDone">Education claims in a terminal stage.</param>
/// <param name="ExperienceTotal">Total employment claims.</param>
/// <param name="ExperienceDone">Employment claims in a terminal stage.</param>
/// <param name="EducationResults">Result ids of terminal education claims.</param>
/// <param name="ExperienceResults">Result ids of terminal employment claims.</param>
public sealed record CaseProgress(
    int EducationTotal,
    int EducationDone,
    int ExperienceTotal,
    int ExperienceDone,
    IReadOnlyList<byte> EducationResults,
    IReadOnlyList<byte> ExperienceResults)
{
    /// <summary>
    /// True when every claim (0..*) is in a terminal stage.
    /// </summary>
    public bool AllDone =>
        EducationDone == EducationTotal &&
        ExperienceDone == ExperienceTotal;

    /// <summary>
    /// Aggregated result: any Negative wins; then any UnableToVerify;
    /// then Positive only if all are Positive; otherwise None.
    /// </summary>
    public byte AggregateResult
    {
        get
        {
            var all = EducationResults.Concat(ExperienceResults).ToList();
            if (all.Count == 0) return (byte)CheckResultId.None;
            if (all.Any(r => r == (byte)CheckResultId.Negative))
                return (byte)CheckResultId.Negative;
            if (all.Any(r => r == (byte)CheckResultId.UnableToVerify))
                return (byte)CheckResultId.UnableToVerify;
            if (all.All(r => r == (byte)CheckResultId.Positive))
                return (byte)CheckResultId.Positive;
            return (byte)CheckResultId.None;
        }
    }
}

/// <summary>
/// Computes <see cref="CaseProgress"/> for a case.
/// </summary>
public sealed class CaseProgressService
{
    private readonly SpokeDbContext _db;

    /// <summary>Initializes a new instance.</summary>
    public CaseProgressService(SpokeDbContext db) => _db = db;

    /// <summary>
    /// Loads the current progress snapshot for the given case.
    /// </summary>
    /// <param name="caseId">The case id.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The progress snapshot.</returns>
    public async Task<CaseProgress> GetAsync(Guid caseId, CancellationToken ct = default)
    {
        var eduRows = await _db.EducationalDetails
            .Where(x => x.CaseId == caseId)
            .Select(x => new { x.CurrentStageId, x.CurrentResultId })
            .ToListAsync(ct);

        var expRows = await _db.ExperienceDetails
            .Where(x => x.CaseId == caseId)
            .Select(x => new { x.CurrentStageId, x.CurrentResultId })
            .ToListAsync(ct);

        static bool IsDone(byte s) =>
            s == (byte)CaseStageId.SpokeCompleted ||
            s == (byte)CaseStageId.SpokeFailed;

        return new CaseProgress(
            eduRows.Count,
            eduRows.Count(x => IsDone(x.CurrentStageId)),
            expRows.Count,
            expRows.Count(x => IsDone(x.CurrentStageId)),
            eduRows.Where(x => IsDone(x.CurrentStageId))
                   .Select(x => x.CurrentResultId).ToList(),
            expRows.Where(x => IsDone(x.CurrentStageId))
                   .Select(x => x.CurrentResultId).ToList());
    }
}