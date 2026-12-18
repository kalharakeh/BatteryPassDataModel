// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Globalization;

namespace BatteryPassWeb.Dpp.Pages;

/// <summary>
/// One battery list for the team's Batteries page and the Registry (redesign R7, the owner's choice "One shared list"):
/// the same search, columns and row icons; each page brings its own rows, rules and links. Who sees which batteries,
/// clusters and battery statuses (#22) stays each page's rule, unchanged.
/// </summary>
/// <param name="Action">Where the search goes: "/admin/batteries" or "/registry".</param>
/// <param name="ShowClusters">Whether the reader may see clusters (and search by them, R6).</param>
/// <param name="OpenHref">Where a battery's serial number leads: its battery page for the team and its cluster admins, else its detail page.</param>
/// <param name="ShowsBatteryStatus">Whether the reader may see this battery's status (#22, purchaser data).</param>
public sealed record BatteryListView(
    string Action,
    string Query,
    IReadOnlyList<BatteryRow> Rows,
    bool ShowClusters,
    Func<BatteryRow, string> OpenHref,
    Func<BatteryRow, RowActions> Actions,
    Func<BatteryRow, bool> ShowsBatteryStatus)
{
    // K. Al-Harakeh / Battery Pass
    /// <summary>The team's "Create battery" button beside the search; null on the Registry.</summary>
    public string? CreateHref { get; init; }

    /// <summary>What an empty list says when nothing was searched.</summary>
    public string Empty { get; init; } = "No batteries to show.";

    /// <summary>The page's filters and the rows of the page shown (finding U10).</summary>
    public BatteryFiltering? Filtering { get; init; }

    /// <summary>The rows drawn: the page shown, of the rows the filters keep.</summary>
    public IReadOnlyList<BatteryRow> Shown => Filtering?.Page.Items ?? Rows;

    /// <summary>The cluster column's name: "Cluster" on the team's pages, "Customer" for a customer's people (decision 55, W07).</summary>
    public string ClusterWord { get; init; } = "Cluster";

    /// <summary>What the search finds by, short enough to stand beside the filters: a cluster only for readers who may see clusters (R6).</summary>
    public string Placeholder => ShowClusters ? $"Serial number, ID or {ClusterWord.ToLowerInvariant()}" : "Serial number or ID";

    public bool Searched => !string.IsNullOrWhiteSpace(Query);

    /// <summary>Whether a search or a filter is on.</summary>
    public bool Narrowed => Searched || Filtering?.Picked == true;

    /// <summary>The team's "?registry=missing" list, kept while filtering and paging.</summary>
    public bool OnlyNotInTheRegistry { get; init; }

    /// <summary>The list without search or filters.</summary>
    public string ClearHref => ListPages.Href(Action, ("registry", OnlyNotInTheRegistry ? "missing" : null));

    /// <summary>Another page of the same list, with the same search and filters.</summary>
    public string PageHref(int page) => ListPages.Href(
        Action,
        ("registry", OnlyNotInTheRegistry ? "missing" : null),
        ("q", Query),
        ("status", Filtering?.Status),
        ("cluster", Filtering?.Cluster),
        ("model", Filtering?.Model),
        ("page", page > 1 ? page.ToString(CultureInfo.InvariantCulture) : null));

    /// <summary>The line above the list: "1–50 of 66 batteries", or "… that match".</summary>
    public string CountLine => ListPages.CountLine(Filtering?.Page ?? ListPages.Of(Rows, 1, Math.Max(1, Rows.Count)), "battery", "batteries", Narrowed);

    /// <summary>The version and its last update, short: "v2 · 3 Nov"; null for a draft.</summary>
    public static string? Updated(BatteryRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return (row.Active ?? row.Latest) is { } shown ? $"v{shown.Number} · {shown.LastUpdatedUtc.ToString("d MMM", CultureInfo.InvariantCulture)}" : null;
    }

    /// <summary>The same in full, on hover: "Version 2 · updated 3 Nov 2026, 15:36".</summary>
    public static string? UpdatedInFull(BatteryRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return (row.Active ?? row.Latest) is { } shown ? $"Version {shown.Number} · updated {ValueWords.Time(shown.LastUpdatedUtc)}" : null;
    }
}
