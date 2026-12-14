using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Common.Paging;

/// <summary>The actual page after counting: its number is clamped to 1..TotalPages, and the offset is computed as a long.</summary>
public readonly record struct PageWindow(int Page, int Size, int Total, int TotalPages)
{
    public int Skip => Paging.Skip(Page, Size);
}

/// <summary>
/// Unified paging. Every paged query goes through <see cref="CountPageAsync{T}"/> and then <see cref="Page{T}"/>,
/// instead of repeating the count, the clamping and (page - 1) * size everywhere.
/// </summary>
public static class Paging
{
    public const int MinPageSize = 5;
    public const int MaxPageSize = 100;

    /// <summary>Number of pages (at least one page, even with zero results).</summary>
    public static int TotalPages(int totalCount, int pageSize)
        => Math.Max(1, (int)Math.Ceiling(totalCount / (double)Math.Max(1, pageSize)));

    /// <summary>Clamps the requested page number to 1..TotalPages.</summary>
    public static int ClampPage(int page, int totalPages) => Math.Clamp(page, 1, Math.Max(1, totalPages));

    /// <summary>Normalises the page number (1 or more) and the page size (MinPageSize..MaxPageSize). The number is clamped again by ClampPage after counting.</summary>
    public static (int Page, int Size) Normalize(int page, int size)
        => (Math.Max(1, page), Math.Clamp(size, MinPageSize, MaxPageSize));

    /// <summary>Number of items skipped for the page; computed as a long so a huge number does not wrap around to a negative offset.</summary>
    public static int Skip(int page, int pageSize)
        => (int)Math.Min(int.MaxValue, (long)(Math.Max(1, page) - 1) * Math.Max(1, pageSize));

    /// <summary>Counts the filtered query's results and computes the actual page. The caller clamps <paramref name="pageSize"/> to its limits.</summary>
    public static async Task<PageWindow> CountPageAsync<T>(this IQueryable<T> query, int page, int pageSize, CancellationToken ct)
    {
        var size = Math.Max(1, pageSize);
        var total = await query.CountAsync(ct);
        var totalPages = TotalPages(total, size);
        return new PageWindow(ClampPage(page, totalPages), size, total, totalPages);
    }

    /// <summary>Skip/Take for a computed page; called after OrderBy.</summary>
    public static IQueryable<T> Page<T>(this IQueryable<T> orderedQuery, PageWindow window)
        => orderedQuery.Skip(window.Skip).Take(window.Size);
}
