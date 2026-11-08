namespace Optify.Shared.States;

/// <summary>
/// Mutable holder for the singleton catalogs. Populated once at startup
/// after <c>CatalogLoader</c> runs. Injected wherever catalogs are needed.
/// </summary>
public sealed class CatalogHolder
{
    /// <summary>The stage catalog. Set once at startup.</summary>
    public StageCatalog Stage { get; set; } = default!;

    /// <summary>The status catalog. Set once at startup.</summary>
    public StatusCatalog Status { get; set; } = default!;
}