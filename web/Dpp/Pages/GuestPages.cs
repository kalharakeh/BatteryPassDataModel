// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Globalization;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;

namespace BatteryPassWeb.Dpp.Pages;

/// <summary>A battery a guest may be given, or has: its serial number and model.</summary>
public sealed record GuestBattery(string PackId, string Serial, string Model);

/// <summary>One guest on the users page (R13): their batteries, end date and state.</summary>
public sealed record GuestRow(
    string Id,
    string Name,
    string Email,
    string ClusterId,
    string ClusterName,
    IReadOnlyList<GuestBattery> Batteries,
    string EndDate,
    string State,
    bool Open,
    bool MayResend);

/// <summary>A customer's batteries that its users see on the Registry, which its admin may name in a grant.</summary>
public sealed record GuestChoice(string ClusterId, string ClusterName, IReadOnlyList<GuestBattery> Batteries);

/// <summary>The "Guests" list and the batteries to choose from, for the customers the admin runs (the team: every customer).</summary>
public sealed record GuestsView(IReadOnlyList<GuestRow> Rows, IReadOnlyList<GuestChoice> Choices, string MinDate, string MaxDate)
{
    // Written by Kassem Al-Harakeh for Battery Pass.
    /// <summary>
    /// The batteries a guest's change form offers: the customer's, plus any the grant names that are no longer on offer,
    /// so that "Save" never drops one the admin didn't untick.
    /// </summary>
    public IReadOnlyList<GuestBattery> ChangeChoices(GuestRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var offered = Choices.FirstOrDefault(choice => choice.ClusterId.Equals(row.ClusterId, StringComparison.OrdinalIgnoreCase))?.Batteries ?? [];
        return offered.Concat(row.Batteries.Where(named => offered.All(battery => battery.PackId != named.PackId))).ToArray();
    }
}

/// <summary>The users page's "Guests" part (R13, decision 77).</summary>
public sealed class GuestPages(GuestGrants grants, BatteryPages batteries, ClusterRepository clusters)
{
    // Kassem Al-Harakeh, Battery Pass, 2026.
    /// <summary>Where the users page finds the guests.</summary>
    public const string ViewKey = "Guests";

    public async Task<GuestsView> ForAsync(IReadOnlySet<string> clusterIds, bool team = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(clusterIds);
        var managed = clusterIds.Select(ClusterRepository.NormalizeClusterId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names = (await clusters.ListClustersAsync(cancellationToken))
            .ToDictionary(cluster => ClusterRepository.NormalizeClusterId(BsonHelpers.GetString(cluster, "clusterId")), cluster => BsonHelpers.GetString(cluster, "name"), StringComparer.OrdinalIgnoreCase);
        string Name(string cluster) => names.TryGetValue(cluster, out var name) && !string.IsNullOrWhiteSpace(name) ? name : cluster;

        // The batteries of these customers; those their own users see on the Registry are on offer (active, invalid or
        // marked, as RegistryList lists them), and every one keeps its serial number on a guest's row.
        var list = await batteries.ListOnePerBatteryAsync(null, row => row.ClusterId is { } cluster && managed.Contains(cluster), false, cancellationToken);
        var known = list.Rows.ToDictionary(row => row.PackId, row => new GuestBattery(row.PackId, row.SerialNumber, row.ModelName), StringComparer.Ordinal);
        var choices = list.Rows
            .Where(row => row.Active is not null || row.Latest?.DppStatus is DppStatuses.Invalid or DppStatuses.MarkedForDeletion)
            .GroupBy(row => ClusterRepository.NormalizeClusterId(row.ClusterId!), StringComparer.OrdinalIgnoreCase)
            .Select(group => new GuestChoice(group.Key, Name(group.Key), group.Select(row => known[row.PackId]).OrderBy(battery => battery.Serial, StringComparer.OrdinalIgnoreCase).ToArray()))
            .OrderBy(choice => choice.ClusterName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var rows = new List<GuestRow>();
        foreach (var grant in await grants.ListAsync(managed, cancellationToken))
        {
            var account = await clusters.GetUserByEmailAsync(grant.Email, cancellationToken);
            var open = grants.IsOpen(grant);
            rows.Add(new GuestRow(
                grant.Id,
                string.IsNullOrWhiteSpace(grant.Name) ? grant.Email : grant.Name,
                grant.Email,
                grant.ClusterId,
                Name(grant.ClusterId),
                grant.PackIds.Select(packId => known.GetValueOrDefault(packId) ?? new GuestBattery(packId, packId, string.Empty)).ToArray(),
                grant.EndDate,
                grants.StateWords(grant, account),
                open,
                open && grant.MadeAccount && Invitations.IsOpen(account) && (team || await MayLookAfterAsync(grant.Email, account, managed, cancellationToken))));
        }

        var today = GuestAccess.Today(grants.Now);
        return new GuestsView(
            rows.OrderBy(row => row.Open ? 0 : 1).ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ToArray(),
            choices,
            today.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            today.AddMonths(GuestAccess.MaxMonths).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    /// <summary>Review S2: a new one-time password only where "Make a new one-time password" on the users list would be allowed (R19).</summary>
    private async Task<bool> MayLookAfterAsync(string email, MongoDB.Bson.BsonDocument? account, IReadOnlySet<string> managed, CancellationToken cancellationToken) =>
        account is not null
        && AccessControlService.ClusterAdminMayChangeNameAndPassword(
            AccessControlService.RolesOf(account),
            (await clusters.GetClusterMembershipsForUserAsync(email, cancellationToken)).Select(membership => BsonHelpers.GetString(membership, "clusterId")).ToList(),
            managed,
            BsonHelpers.GetString(account, ClusterRepository.CreatedInClusterField),
            ClusterRepository.GuestOf(account));
}
