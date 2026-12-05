using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace YeGuo.UI.Prototype;

internal enum CatalogSexFilter
{
    All = 0,
    Female = 1,
    Male = 2,
    Universal = 3
}

internal enum CatalogSortOrder
{
    IdAscending = 0,
    IdDescending = 1,
    NameAscending = 2,
    NameDescending = 3
}

internal static class CatalogFilterLogic
{
    public static List<T> Apply<T>(
        IEnumerable<T> source,
        ISet<int> favoriteIds,
        bool favoritesOnly,
        string? partFilter,
        string? searchText,
        CatalogSexFilter sexFilter,
        CatalogSortOrder sortOrder,
        Func<T, int> idSelector,
        Func<T, int> sexSelector,
        Func<T, string> nameSelector,
        Func<T, string> partSelector)
    {
        IEnumerable<T> query = source;

        if (favoritesOnly)
            query = query.Where(item => favoriteIds.Contains(idSelector(item)));

        if (!string.IsNullOrWhiteSpace(partFilter))
            query = query.Where(item => string.Equals(partSelector(item), partFilter, StringComparison.OrdinalIgnoreCase));

        query = sexFilter switch
        {
            CatalogSexFilter.Female => query.Where(item => sexSelector(item) == 2),
            CatalogSexFilter.Male => query.Where(item => sexSelector(item) == 1),
            CatalogSexFilter.Universal => query.Where(item => sexSelector(item) == 0),
            _ => query
        };

        string search = searchText?.Trim() ?? string.Empty;
        if (search.Length > 0)
        {
            query = query.Where(item =>
                (nameSelector(item) ?? string.Empty).Contains(search, StringComparison.OrdinalIgnoreCase) ||
                idSelector(item).ToString(CultureInfo.InvariantCulture).Contains(search, StringComparison.Ordinal));
        }

        return sortOrder switch
        {
            CatalogSortOrder.IdDescending => query.OrderByDescending(idSelector).ToList(),
            CatalogSortOrder.NameAscending => query.OrderBy(item => nameSelector(item), StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(idSelector).ToList(),
            CatalogSortOrder.NameDescending => query.OrderByDescending(item => nameSelector(item), StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(idSelector).ToList(),
            _ => query.OrderBy(idSelector).ToList()
        };
    }
}
