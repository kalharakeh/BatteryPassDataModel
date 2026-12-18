// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
namespace BatteryPassWeb.Dpp.Pages;

/// <summary>One page of a long list (finding U10).</summary>
/// <param name="First">The place of the page's first item in the whole list, from 1; 0 when the list is empty.</param>
public sealed record ListPage<T>(IReadOnlyList<T> Items, int Number, int Pages, int Total, int First, int Last);

/// <summary>What the address of a searched and paged list asks for.</summary>
/// <param name="Open">The row to draw opened (a user's e-mail or a token's ID); "" for none.</param>
public sealed record ListAsk(string Query, int? Page, string Open)
{
    // This type belongs to Battery Pass (Kassem Al Harakeh).
    public static ListAsk From(IQueryCollection query, string openName)
    {
        ArgumentNullException.ThrowIfNull(query);
        return new ListAsk(query["q"].ToString().Trim(), int.TryParse(query["page"], out var page) ? page : null, query[openName].ToString());
    }

    public bool Searched => Query.Length > 0;
}

/// <summary>A list's search box, sent to the server so it looks through every page.</summary>
/// <param name="Tab">The tab of the page that holds the list, kept in the address; null where the page has no tabs.</param>
public sealed record ListFindView(string Action, string? Tab, string Query, string Label, string Placeholder)
{
    // Battery Pass · Kassem Al-Harakeh
    /// <summary>The list without the search.</summary>
    public string Home => ListPages.Href(Action, ("tab", Tab));
}

/// <summary>The pager under a list: where it is, and the address of another page.</summary>
public sealed record PagerView(int Number, int Pages, Func<int, string> Href);

/// <summary>
/// Long lists show 50 a page (finding U10). Pages are cut from rows the reader may already see, after every rule, so a
/// page or a search can only narrow a list.
/// </summary>
public static class ListPages
{
    // Kassem Al-Harakeh, Battery Pass, 2026.
    public const int Size = 50;

    /// <param name="asked">The page asked for in the address; kept inside the list.</param>
    /// <param name="holding">When it finds an item, the page that holds it is shown instead (a row just opened or saved).</param>
    public static ListPage<T> Of<T>(IReadOnlyList<T> all, int? asked, int size = Size, Predicate<T>? holding = null)
    {
        ArgumentNullException.ThrowIfNull(all);
        var pages = Math.Max(1, (all.Count + size - 1) / size);
        var number = Math.Clamp(asked ?? 1, 1, pages);
        // On purpose over the page asked for: an opened or saved row is shown wherever the list now puts it.
        for (var i = 0; holding is not null && i < all.Count; i++)
        {
            if (holding(all[i]))
            {
                number = (i / size) + 1;
                break;
            }
        }

        var before = (number - 1) * size;
        var items = all.Skip(before).Take(size).ToArray();
        return new ListPage<T>(items, number, pages, all.Count, items.Length == 0 ? 0 : before + 1, before + items.Length);
    }

    /// <summary>The page numbers the pager shows; null stands for "…". Up to seven pages are all shown.</summary>
    public static IReadOnlyList<int?> Numbers(int page, int pages)
    {
        if (pages <= 7)
        {
            return Enumerable.Range(1, Math.Max(1, pages)).Select(number => (int?)number).ToArray();
        }

        var wanted = new SortedSet<int> { 1, pages, page - 1, page, page + 1 };
        if (page <= 4)
        {
            wanted.UnionWith([2, 3, 4]);
        }

        if (page >= pages - 3)
        {
            wanted.UnionWith([pages - 3, pages - 2, pages - 1]);
        }

        var shown = new List<int?>();
        var last = 0;
        foreach (var number in wanted.Where(number => number >= 1 && number <= pages))
        {
            if (number - last == 2)
            {
                shown.Add(number - 1); // "…" for one number would take as much room as the number
            }
            else if (number - last > 2)
            {
                shown.Add(null);
            }

            shown.Add(number);
            last = number;
        }

        return shown;
    }

    /// <summary>The line above a list: "1–50 of 66 batteries", or "… that match" while a search or filter is on.</summary>
    public static string CountLine<T>(ListPage<T> page, string one, string many, bool narrowed)
    {
        ArgumentNullException.ThrowIfNull(page);
        var matching = !narrowed ? string.Empty : page.Total == 1 ? " that matches" : " that match";
        return $"{page.First}–{page.Last} of {Words.Count(page.Total, one, many)}{matching}";
    }

    /// <summary>Whether a list's search finds a row: the typed text is part of one of the row's texts, whatever the capitals.</summary>
    public static bool Finds(string? query, params string?[] texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        var wanted = query?.Trim() ?? string.Empty;
        return wanted.Length == 0 || texts.Any(text => text?.Contains(wanted, StringComparison.OrdinalIgnoreCase) == true);
    }

    /// <summary>A list's address with what is picked: parts without a value are left out.</summary>
    public static string Href(string path, params (string Name, string? Value)[] query)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(query);
        var parts = string.Join('&', query.Where(part => !string.IsNullOrEmpty(part.Value)).Select(part => $"{part.Name}={Uri.EscapeDataString(part.Value!)}"));
        return parts.Length == 0 ? path : $"{path}{(path.Contains('?', StringComparison.Ordinal) ? '&' : '?')}{parts}";
    }
}
