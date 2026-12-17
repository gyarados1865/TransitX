using Microsoft.EntityFrameworkCore;

namespace TrackSure.AU.Services;

internal static class TableQueries
{
    private const int PageSize = 12;

    public static async Task<TablePage<T>> GetPageAsync<T>(this IQueryable<T> query, int requestedPage)
    {
        var total = await query.CountAsync();
        var pageCount = Math.Max(1, (int)Math.Ceiling((double)total / PageSize));
        var page = Math.Clamp(requestedPage, 1, pageCount);
        var items = await query.Skip((page - 1) * PageSize).Take(PageSize).ToListAsync();
        return new(items, page, pageCount, total);
    }

    public static string ContainsPattern(string text)
    {
        var escaped = text.Trim().Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
        return $"%{escaped}%";
    }
}

public sealed record TablePage<T>(IReadOnlyList<T> Items, int Page, int PageCount, int Total);
