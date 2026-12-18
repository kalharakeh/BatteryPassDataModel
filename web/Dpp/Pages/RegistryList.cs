// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Store;

namespace BatteryPassWeb.Dpp.Pages;

/// <summary>The Registry: the published batteries a signed-in reader may open, and whether to show their clusters.</summary>
public sealed record RegistryPage(IReadOnlyList<BatteryRow> Rows, string Query, bool ShowClusters, string Scope)
{
    // Original work of Kassem Al-Harakeh.
    /// <summary>The reader's batteries before the search, so a filter keeps its choices (finding U10).</summary>
    public IReadOnlyList<BatteryRow> All { get; init; } = [];

    /// <summary>The page's filters and the rows of the page shown (finding U10). <see cref="Rows"/> stays the whole list found.</summary>
    public BatteryFiltering? Filtering { get; init; }

    /// <summary>The page with the filters and the page of the address applied, after every rule about who sees what.</summary>
    public RegistryPage Filtered(BatteryPick pick) => this with
    {
        Filtering = BatteryFilters.Apply(Rows, All, pick, teamStatuses: false, ShowClusters, Team ? "Cluster" : "Customer"),
    };

    /// <summary>The clusters the signed-in user is admin of (step 4a); empty for everyone else, the team included.</summary>
    public IReadOnlySet<string> ManagedClusterIds { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The hand-overs waiting for the signed-in cluster admin's answer (step 4d, mock-up S1).</summary>
    public IReadOnlyList<WaitingHandOver> Waiting { get; init; } = [];

    /// <summary>The batteries whose status (#22, purchaser data) the reader may see: the team, market surveillance, their cluster's (redesign R3).</summary>
    public IReadOnlySet<string> BatteryStatusShown { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// The cluster admin's page of a battery of a cluster they are admin of, while its passport is active or marked (read
    /// only then, redesign R6b); null otherwise.
    /// </summary>
    public string? ManageHref(BatteryRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return (row.Active is not null || DppStatuses.IsMarked(row.Latest?.DppStatus)) && row.ClusterId is { } cluster && ManagedClusterIds.Contains(cluster)
            ? ClusterBatteryPages.BatteryHref(row.PackId)
            : null;
    }

    /// <summary>
    /// Where a battery's serial number leads (redesign R7): its battery page for the team and its cluster admins, as the
    /// pencil does; its detail page for everyone else.
    /// </summary>
    public string OpenHref(BatteryRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return (Team ? BatteryPages.BatteryHref(row.PackId) : ManageHref(row)) ?? PassportPages.DetailHref(row.Identifier);
    }

    /// <summary>True for the team: its rows open the team's battery page and its history (redesign R5).</summary>
    public bool Team { get; init; }

    /// <summary>A row's icon actions (redesign R5, owner's item 1): the team's or the cluster admin's battery page, the public and detail pages, and for the team the history.</summary>
    public RowActions Actions(BatteryRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return RowActions.For(row, Team ? BatteryPages.BatteryHref(row.PackId) : ManageHref(row), Team);
    }
}

/// <summary>
/// Who the Registry lists which batteries for (decision 30). The team, the authorities and the legitimate-interest roles
/// see every published battery: each one's public and shared values are theirs to read. A cluster's users and admins see
/// their own clusters' batteries. Drafts are never listed here; the team finds them on the Batteries page.
/// </summary>
public static class RegistryList
{
    // Designed and written by Kassem Al-Harakeh.
    private static readonly ReaderRole[] EveryPublishedBattery =
    [
        ReaderRole.Team, ReaderRole.NotifiedBody, ReaderRole.MarketSurveillance, ReaderRole.Commission,
        ReaderRole.LiRepair, ReaderRole.LiRecycling, ReaderRole.LiTreatment,
    ];

    public static bool MayList(Reader reader, BatteryRow row)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(row);
        reader = GuestAccess.On(reader, row.PackId); // a guest's named battery, as its cluster's users see it (R13)
        // An active, invalid or marked-for-deletion passport is listed (decision 34): market surveillance finds what it
        // flagged, and the cluster still owns the battery. An inactive battery continues on its new passport (step 4c).
        return (row.Active is not null || row.Latest?.DppStatus is DppStatuses.Invalid or DppStatuses.MarkedForDeletion)
            && (EveryPublishedBattery.Any(reader.Roles.Contains) || (row.ClusterId is { } cluster && reader.ClusterIds.Contains(cluster)));
    }

    /// <summary>A battery's cluster is the team's and its members' business, not the authorities' or other readers'.</summary>
    public static bool ShowsClusters(Reader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        // Review S1: being a guest shows the customer column only to a reader who doesn't already see every published battery.
        return reader.Roles.Contains(ReaderRole.Team) || reader.ClusterIds.Count > 0
            || (GuestAccess.IsGuest(reader) && !EveryPublishedBattery.Any(reader.Roles.Contains));
    }

    /// <summary>What the Registry says to a guest who belongs to no customer (R13).</summary>
    public const string GuestScope = "The batteries shared with you as a guest.";

    public static string Scope(Reader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return EveryPublishedBattery.Any(reader.Roles.Contains) ? "Every published battery passport."
            : reader.ClusterIds.Count > 0 ? "Your published batteries."
            : GuestAccess.IsGuest(reader) ? GuestScope
            : "No batteries are shared with your account yet. Ask your customer admin or the manufacturer's team.";
    }

    /// <param name="editor">The signed-in user as the sender of a change; a cluster admin's rows get a "Manage" link (step 4a).</param>
    public static RegistryPage Build(Reader reader, BatteriesPage batteries, ChangeSender? editor = null)
    {
        ArgumentNullException.ThrowIfNull(batteries);
        BatteryRow[] Theirs(IReadOnlyList<BatteryRow> rows) => DemoScope.Lists(reader, rows, row => row.IsDemo).Where(row => MayList(reader, row)).ToArray(); // finding R03
        return new RegistryPage(
            Theirs(batteries.Rows),
            batteries.Query,
            ShowsClusters(reader),
            Scope(reader))
        {
            All = Theirs(batteries.All),
            Team = reader.Roles.Contains(ReaderRole.Team),
            // Case-blind, as the rights check (H1 round two): an old battery stored with capitals keeps its "Manage" link.
            ManagedClusterIds = editor is { Kind: SenderKind.ClusterAdmin } ? editor.ClusterIds.ToHashSet(StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            BatteryStatusShown = batteries.Rows
                .Where(row => AudienceRules.MaySeePurchaserData(GuestAccess.On(reader, row.PackId), row.ClusterId is { } cluster ? [cluster] : []))
                .Select(row => row.PackId)
                .ToHashSet(StringComparer.Ordinal),
        };
    }
}
