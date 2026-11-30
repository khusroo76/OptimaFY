using Microsoft.EntityFrameworkCore;
using OptimaFY.CaseEngine.Persistence;
using OptimaFY.Core.Time;
using OptimaFY.Core.Workflows;

namespace OptimaFY.CaseEngine.Workflows;

/// <summary>
/// Stores the client → definition binding in CaseEngine's own database. The definitions stay in
/// <c>OptimaWF_DB</c> under the client's tenant; this is the business fact, so it is written and read
/// with the client's other configuration and survives the engine database being rebuilt.
/// </summary>
public sealed class WorkflowBindingStore : IWorkflowBindingStore
{
    private readonly CaseDbContext _db;
    private readonly ISystemClock _clock;

    public WorkflowBindingStore(CaseDbContext db, ISystemClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<WorkflowBinding?> GetAsync(string clientId, CancellationToken cancellationToken = default)
    {
        var id = Normalize(clientId, nameof(clientId));

        return await _db.WorkflowBindings
            .AsNoTracking()
            .FirstOrDefaultAsync(binding => binding.ClientId == id, cancellationToken);
    }

    public async Task<IReadOnlyList<WorkflowBinding>> ListAsync(CancellationToken cancellationToken = default) =>
        await _db.WorkflowBindings
            .AsNoTracking()
            .OrderBy(binding => binding.ClientId)
            .ToListAsync(cancellationToken);

    public async Task<WorkflowBinding> BindAsync(
        string clientId,
        string definitionId,
        int version,
        DateTimeOffset effectiveFrom,
        CancellationToken cancellationToken = default)
    {
        var id = Normalize(clientId, nameof(clientId));
        var definition = Normalize(definitionId, nameof(definitionId));

        if (version <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(version), version, "A definition version starts at 1.");
        }

        var binding = await _db.WorkflowBindings
            .FirstOrDefaultAsync(existing => existing.ClientId == id, cancellationToken);

        if (binding is null)
        {
            binding = new WorkflowBinding { ClientId = id };
            _db.WorkflowBindings.Add(binding);
        }

        binding.DefinitionId = definition;
        binding.Version = version;
        binding.EffectiveFrom = effectiveFrom;
        binding.UpdatedAt = _clock.UtcNow;

        await _db.SaveChangesAsync(cancellationToken);

        return binding;
    }

    private static string Normalize(string value, string parameterName)
    {
        var trimmed = value?.Trim();

        return string.IsNullOrEmpty(trimmed)
            ? throw new ArgumentException("A client id and a definition id are both required.", parameterName)
            : trimmed;
    }
}
