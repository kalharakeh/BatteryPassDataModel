// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using MongoDB.Bson;

namespace BatteryPassWeb.Dpp.Editing;

/// <summary>
/// Finding U19, second half (decision 138, point 4): a hand-over waiting for the receiving cluster is cancelled when the
/// battery's passport stops being active (marked invalid, marked for deletion, or made inactive by its new passport).
/// The receiving cluster no longer sees it; an audit line says why. A waste status alone leaves the passport active, so
/// it leaves the hand-over waiting (the manager, 14 Dec 2026).
/// </summary>
public static class HandOverEnding
{
    /* Battery Pass - Kassem Al-Harakeh */
    /// <summary>The audit line's reason, in its metadata.</summary>
    public const string PassportNotActive = "passport-not-active";

    /// <summary>Who ended a hand-over an earlier version left waiting on a passport that was no longer active.</summary>
    public const string ByTheApp = "the app";

    /// <summary>
    /// Cancels the battery's waiting hand-over, if any, because its passport is no longer active (<paramref name="why"/>:
    /// "the passport was marked invalid"). True when one was cancelled.
    /// </summary>
    public static async Task<bool> CancelWaitingAsync(
        DppStore store,
        ApplicationAuditService audit,
        string packId,
        string who,
        string role,
        string why,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(audit);
        if (await store.FindWaitingHandOverAsync(packId, cancellationToken) is not { } waiting)
        {
            return false;
        }

        return await CancelAsync(store, audit, waiting, who, role, why, nowUtc, cancellationToken);
    }

    /// <summary>Cancels this waiting hand-over because its passport is no longer active. False when it no longer waited.</summary>
    public static async Task<bool> CancelAsync(
        DppStore store,
        ApplicationAuditService audit,
        HandOver waiting,
        string who,
        string role,
        string why,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(waiting);
        if (!await store.SetHandOverStateAsync(waiting.Id, HandOverStates.Cancelled, who, nowUtc, cancellationToken))
        {
            return false; // answered or cancelled meanwhile
        }

        var pack = await store.GetAsync<BatteryPack>(waiting.PackId, cancellationToken);
        var serial = pack is null ? waiting.PackId : Pages.BatteryPages.Text(pack, "batterySerialNumber") ?? pack.Id;
        await audit.AppendApplicationAuditEventAsync(
            HandOverService.CancelledEvent,
            who,
            role,
            "app",
            $"Battery {serial}: hand-over to {waiting.ToClusterId} cancelled: {why}",
            new BsonDocument
            {
                ["handOver"] = waiting.Id,
                ["from"] = waiting.FromClusterId,
                ["to"] = waiting.ToClusterId,
                ["reason"] = PassportNotActive,
            },
            entityType: "dpp-pack",
            entityId: waiting.PackId,
            cancellationToken: cancellationToken);
        return true;
    }
}
