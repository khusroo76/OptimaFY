using Microsoft.EntityFrameworkCore;

namespace OptimaFY.Core.Common.Results;

/// <summary>A window over a larger collection. Counts are always of the filtered set, not of the page.</summary>
public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);

    public bool HasNext => Page * PageSize < TotalCount;

    public static PagedResponse<T> Empty(int pageSize) => new([], 1, pageSize, 0);
}

/// <summary>Caller-supplied paging, clamped to values the database can serve cheaply.</summary>
public sealed record PageRequest(int Page, int PageSize)
{
    public const int DefaultPageSize = 25;

    public const int MaxPageSize = 200;

    public int Skip => (Page - 1) * PageSize;

    public static PageRequest Normalise(int? page, int? pageSize) =>
        new(Math.Max(1, page ?? 1), Math.Clamp(pageSize ?? DefaultPageSize, 1, MaxPageSize));
}

public static class PagingExtensions
{
    /// <summary>Counts, then materialises one page. Ordering is the caller's responsibility.</summary>
    public static async Task<PagedResponse<T>> ToPagedResponseAsync<T>(
        this IQueryable<T> query,
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query.Skip(page.Skip).Take(page.PageSize).ToArrayAsync(cancellationToken);

        return new PagedResponse<T>(items, page.Page, page.PageSize, totalCount);
    }
}
