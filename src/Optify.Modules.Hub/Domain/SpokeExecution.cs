using Optify.Shared.States;

namespace Optify.Modules.Spokes.Domain;

public class SpokeExecution
{
    public long Id { get; set; }
    public Guid CaseId { get; set; }
    public string SpokeType { get; set; } = default!;   // Education | Employment | Character
    public byte CurrentStateId { get; set; } = (byte)CaseStageId.DataValidation;
    public int AttemptCount { get; set; }
    public DateTime LastUpdated { get; set; } = DateTime.UtcNow;
}