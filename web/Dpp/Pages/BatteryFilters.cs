// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Store;

namespace BatteryPassWeb.Dpp.Pages;

/// <summary>What the address of a battery list picks (finding U10).</summary>
public sealed record BatteryPick(string? Status = null, string? Cluster = null, string? Model = null, int? Page = null);

/// <summary>One choice of a filter, with how many batteries picking it would give.</summary>
public sealed record FilterChoice(string Value, string Words, int Count);

/// <summary>A battery list narrowed and cut into pages: what is picked ("" for all) and what can be picked.</summary>
public sealed record BatteryFiltering(
    ListPage<BatteryRow> Page,
    string Status,
    string Cluster,
    string Model,
    IReadOnlyList<FilterChoice> Statuses,
    IReadOnlyList<FilterChoice> Clusters,
    IReadOnlyList<FilterChoice> Models)
{
    // Original work of Kassem Al-Harakeh.
    public bool Picked => Status.Length > 0 || Cluster.Length > 0 || Model.Length > 0;
}

/// <summary>
/// The Status, Cluster (or Customer) and Model filters of the battery lists (finding U10). It works on the rows the page
/// already shows its reader, after every rule about who sees what, so it can only narrow them. A value the reader isn't
/// offered is left aside, so an address typed by hand tells them nothing.
/// </summary>
public static class BatteryFilters
{
    // (Battery Pass; K. Al-Harakeh)
    /// <summary>The address value for "no cluster yet".</summary>
    public const string NoCluster = "(none)";

    /// <summary>The statuses in the order offered. "Team only" ones are never on the Registry, so it doesn't offer them.</summary>
    private static readonly (string Value, string Words, bool TeamOnly, Func<BatteryRow, bool> Keeps)[] StatusKinds =
    [
        ("draft", "Draft", true, row => row.IsDraft),
        ("active", "Active", false, row => row.StatusName == DppStatuses.Active),
        ("waiting", "Changes waiting", true, row => row.ChangesWaiting),
        ("inactive", "Inactive", true, row => row.StatusName == DppStatuses.Inactive),
        ("invalid", "Invalid", false, row => row.StatusName == DppStatuses.Invalid),
        ("marked", "Marked for deletion", false, row => row.StatusName == DppStatuses.MarkedForDeletion),
    ];

    /// <param name="found">The reader's rows that match the search, in the list's order.</param>
    /// <param name="listed">The reader's rows before the search: a search narrows the counts, never the choices.</param>
    /// <param name="teamStatuses">True on the team's list, which also holds drafts and replaced passports.</param>
    /// <param name="showClusters">Whether this reader may see clusters; without it there is no such filter.</param>
    /// <param name="clusterWord">"Cluster" or "Customer", as the list's column says.</param>
    public static BatteryFiltering Apply(
        IReadOnlyList<BatteryRow> found,
        IReadOnlyList<BatteryRow> listed,
        BatteryPick pick,
        bool teamStatuses,
        bool showClusters,
        string clusterWord,
        int pageSize = ListPages.Size)
    {
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(listed);
        ArgumentNullException.ThrowIfNull(pick);
        ArgumentNullException.ThrowIfNull(clusterWord);
        var all = listed.Count > 0 ? listed : found;

        var statuses = StatusKinds.Where(kind => teamStatuses || !kind.TeamOnly).ToArray();
        var status = statuses.FirstOrDefault(kind => kind.Value == pick.Status);

        var modelOf = ModelLabels(all);
        var models = all.Select(modelOf).Distinct(StringComparer.Ordinal).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var model = models.Contains(pick.Model, StringComparer.Ordinal) ? pick.Model! : string.Empty;

        var clusters = showClusters
            ? all.GroupBy(ClusterOf, StringComparer.OrdinalIgnoreCase)
                .Select(group => (
                    Value: group.Key,
                    Words: group.Key == NoCluster ? $"No {clusterWord.ToLowerInvariant()} yet" : group.First().ClusterLabel))
                .OrderBy(choice => choice.Value == NoCluster)
                .ThenBy(choice => choice.Words, StringComparer.OrdinalIgnoreCase)
                .ToArray()
            : [];
        var cluster = clusters.FirstOrDefault(choice => string.Equals(choice.Value, pick.Cluster, StringComparison.OrdinalIgnoreCase)).Value ?? string.Empty;

        bool InStatus(BatteryRow row) => status.Keeps is null || status.Keeps(row);
        bool InCluster(BatteryRow row) => cluster.Length == 0 || string.Equals(ClusterOf(row), cluster, StringComparison.OrdinalIgnoreCase);
        bool InModel(BatteryRow row) => model.Length == 0 || modelOf(row) == model;

        // Each count is what picking the choice would give: after the search and the other two filters.
        var forStatus = found.Where(row => InCluster(row) && InModel(row)).ToArray();
        var forCluster = found.Where(row => InStatus(row) && InModel(row)).ToArray();
        var forModel = found.Where(row => InStatus(row) && InCluster(row)).ToArray();

        return new BatteryFiltering(
            ListPages.Of(found.Where(row => InStatus(row) && InCluster(row) && InModel(row)).ToArray(), pick.Page, pageSize),
            status.Value ?? string.Empty,
            cluster,
            model,
            statuses.Select(kind => new FilterChoice(kind.Value, kind.Words, forStatus.Count(kind.Keeps))).ToArray(),
            // A filter with one choice only would narrow nothing, so it is left out.
            clusters.Length < 2 && cluster.Length == 0
                ? []
                : clusters.Select(choice => new FilterChoice(choice.Value, choice.Words, forCluster.Count(row => string.Equals(ClusterOf(row), choice.Value, StringComparison.OrdinalIgnoreCase)))).ToArray(),
            models.Length < 2 && model.Length == 0
                ? []
                : models.Select(name => new FilterChoice(name, name, forModel.Count(row => modelOf(row) == name))).ToArray());
    }

    private static string ClusterOf(BatteryRow row) => row.ClusterId ?? NoCluster;

    /// <summary>A model's name, with its family when two families have a model of that name.</summary>
    private static Func<BatteryRow, string> ModelLabels(IReadOnlyList<BatteryRow> rows)
    {
        var shared = rows.GroupBy(row => row.ModelName, StringComparer.Ordinal)
            .Where(group => group.Select(row => row.FamilyName).Distinct(StringComparer.Ordinal).Count() > 1)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.Ordinal);
        return row => shared.Contains(row.ModelName) ? $"{row.ModelName} · {row.FamilyName}" : row.ModelName;
    }
}
