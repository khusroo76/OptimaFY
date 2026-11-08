using Microsoft.EntityFrameworkCore;
using Optify.Modules.Case.Infrastructure;
using Optify.Shared.States;

namespace Optify.Api.Startup;

/// <summary>
/// Loads all lookup catalogs from the database once at application startup
/// and returns them ready to be inserted into <see cref="CatalogHolder"/>.
/// </summary>
public static class CatalogLoader
{
    /// <summary>
    /// Loads stage and status catalogs from the database.
    /// </summary>
    /// <param name="sp">Root service provider (used to create a scope).</param>
    /// <returns>A tuple of the loaded catalogs.</returns>
    public static async Task<(StageCatalog Stage, StatusCatalog Status)> LoadAsync(
        IServiceProvider sp)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CaseDbContext>();

        var stageRows = await db.CaseStates
            .Where(s => s.IsActive)
            .OrderBy(s => s.DisplayOrder)
            .ToListAsync();

        var stages = stageRows.Select(s => new StageDefinition
        {
            StageId = s.StateId,
            StageCode = s.StateCode,
            DisplayNameEn = s.DisplayNameEn,
            DisplayNameAr = s.DisplayNameAr,
            IsTerminal = s.IsTerminal,
            DisplayOrder = s.DisplayOrder,
            Level = s.Level
        }).ToList();

        var transitions = await db.CaseStateTransitions
            .Select(t => new ValueTuple<byte, byte>(t.FromStateId, t.ToStateId))
            .ToListAsync();

        var statusRows = await db.CheckStatuses
            .Where(s => s.IsActive)
            .ToListAsync();

        var statuses = statusRows.Select(s => new StatusDefinition
        {
            StatusId = s.StatusId,
            StatusCode = s.StatusCode,
            DisplayNameEn = s.DisplayNameEn,
            DisplayNameAr = s.DisplayNameAr,
            StageId = s.StageId,
            IsTerminalForStage = s.IsTerminalForStage
        }).ToList();

        return (new StageCatalog(stages, transitions), new StatusCatalog(statuses));
    }
}