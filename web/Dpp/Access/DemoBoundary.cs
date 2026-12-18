// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;

namespace BatteryPassWeb.Dpp.Access;

/// <summary>
/// Reads what <see cref="DemoScope.Inside"/> needs (the pack, its batch, model and operator, and its cluster) and answers
/// for demo readers and senders only, so a real reader or sender costs nothing extra (finding R03).
/// </summary>
public sealed class DemoBoundary(DppStore store, ClusterRepository clusters)
{
    // Battery Pass · Kassem Al-Harakeh
    /// <summary>Whether the battery is inside the demo.</summary>
    public async Task<bool> InsideAsync(BatteryPack pack, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pack);
        if (!pack.IsDemo)
        {
            return false;
        }

        var batch = await store.GetAsync<ProductionBatch>(pack.BatchId, cancellationToken);
        var model = batch is null ? null : await store.GetAsync<BatteryModel>(batch.ModelId, cancellationToken);
        var economicOperator = await store.GetAsync<EconomicOperator>(pack.OperatorId, cancellationToken);
        return DemoScope.Inside(pack, batch, model, economicOperator, await ClusterIsDemoOrNoneAsync(pack.ClusterId, cancellationToken));
    }

    /// <summary>Whether the cluster is a demo cluster, or there is none.</summary>
    public async Task<bool> ClusterIsDemoOrNoneAsync(string? clusterId, CancellationToken cancellationToken = default) =>
        string.IsNullOrWhiteSpace(clusterId) || ClusterRepository.IsDemo(await clusters.GetClusterByIdAsync(clusterId, cancellationToken));

    /// <summary>
    /// The reader as it counts on this battery: a guest's grant first (<see cref="GuestAccess.On"/>, R13), then the demo's
    /// boundary (<see cref="DemoScope.On"/>), so a demo guest stays a visitor outside the demo.
    /// </summary>
    public async Task<Reader> OnAsync(Reader reader, BatteryPack pack, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pack);
        reader = GuestAccess.On(reader, pack.Id);
        return reader.DemoOnly ? DemoScope.On(reader, await InsideAsync(pack, cancellationToken)) : reader;
    }

    public async Task<Reader> OnAsync(Reader reader, string packId, CancellationToken cancellationToken = default)
    {
        reader = GuestAccess.On(reader, packId);
        return !reader.DemoOnly ? reader
            : await store.GetAsync<BatteryPack>(packId, cancellationToken) is { } pack ? DemoScope.On(reader, await InsideAsync(pack, cancellationToken))
            : DemoScope.On(reader, false);
    }

    /// <summary>Whether the reader's roles count on this battery (<see cref="DemoScope.Reaches(Reader, bool)"/>).</summary>
    public async Task<bool> ReachesAsync(Reader reader, BatteryPack pack, CancellationToken cancellationToken = default) =>
        !reader.DemoOnly || await InsideAsync(pack, cancellationToken);

    /// <summary>Whether the sender may change this battery at all (<see cref="DemoScope.Reaches(ChangeSender, bool)"/>).</summary>
    public async Task<bool> ReachesAsync(ChangeSender sender, BatteryPack pack, CancellationToken cancellationToken = default) =>
        !sender.DemoOnly || await InsideAsync(pack, cancellationToken);

    public async Task<bool> ReachesAsync(ChangeSender sender, string packId, CancellationToken cancellationToken = default) =>
        !sender.DemoOnly || (await store.GetAsync<BatteryPack>(packId, cancellationToken) is { } pack && await InsideAsync(pack, cancellationToken));

    /// <summary>
    /// Null when the sender may change passport data of a battery in this cluster; otherwise the one line why not: the
    /// cluster has no written authorisation (<see cref="WrittenAuthorisation"/>, finding R20). The team costs nothing extra.
    /// </summary>
    public async Task<string?> WriteProblemAsync(ChangeSender sender, string? clusterId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        if (!WrittenAuthorisation.Needed(sender))
        {
            return null;
        }

        var cluster = string.IsNullOrWhiteSpace(clusterId) ? null : await clusters.GetClusterByIdAsync(clusterId, cancellationToken);
        return WrittenAuthorisation.Problem(sender, cluster);
    }

    public Task<string?> WriteProblemAsync(ChangeSender sender, BatteryPack pack, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pack);
        return WriteProblemAsync(sender, pack.ClusterId, cancellationToken);
    }
}
