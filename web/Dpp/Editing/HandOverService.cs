// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using MongoDB.Bson;

namespace BatteryPassWeb.Dpp.Editing;

/// <summary>What asking for a hand-over did: the receiving cluster's name to confirm, the waiting hand-over, or why not.</summary>
public sealed record HandOverAsk(string? Problem, string? ReceiverName, HandOver? HandOver);

/// <summary>A hand-over waiting for a cluster admin's answer, with what the Registry card shows about it.</summary>
public sealed record WaitingHandOver(HandOver HandOver, string SerialNumber, string ModelName, string FromName)
{
    // Battery Pass · Kassem Al-Harakeh
    /// <summary>Why "Accept" is unavailable (finding R20): a cluster's written authorisation is missing; null when it can be accepted.</summary>
    public string? CannotAccept { get; init; }

    /// <summary>Who asked, in words (W2, P7): "the demo data", or the name of the person's account; null when the account
    /// has no name of its own or is gone, so the card names only the sending customer. Never the stored sender itself.</summary>
    public string? AskedByName { get; init; }
}

/// <summary>
/// Hand-overs between clusters (design 7.8, decisions 9, 14 and 34; step 4d). A battery's cluster admin names the receiving
/// cluster by its ID, sees its name, and confirms; the battery stays with them until the receiving cluster's admins
/// accept, and the receiver sees nothing until then. Either side can end it: the sender (or the team) cancels, the
/// receiver declines. On acceptance the battery moves; the cluster isn't passport data, so no version is made.
/// </summary>
public sealed class HandOverService(DppStore store, ClusterRepository clusters, ApplicationAuditService audit, TimeProvider clock)
{
    // K. Al-Harakeh / Battery Pass
    private readonly DemoBoundary demo = new(store, clusters);

    public const string AskedEvent = "dpp.handover-asked";
    public const string AnsweredEvent = "dpp.handover-answered";
    public const string CancelledEvent = "dpp.handover-cancelled";

    public const string NoBattery = "the battery was not found";
    public const string NotYours = "only the battery's customer admins hand it over";
    public const string TeamMovesDirectly = "the team moves a battery directly on its battery page";
    public const string OnlyActive = "only a battery with an active passport is handed over";
    public const string NoSuchCluster = "no customer has this ID; ask the receiving customer for theirs";
    public const string SameCluster = "the battery is already with this customer";
    public const string AlreadyWaiting = "a hand-over of this battery is already waiting";
    public const string NothingWaiting = "no hand-over of this battery is waiting";
    public const string NotTheReceiver = "only the receiving customer's admins answer a hand-over";
    public const string NotWaiting = "this hand-over isn't waiting any more";

    /// <summary>Why an accept is refused once the passport stopped being active while it waited, for the receiver.</summary>
    public const string NoLongerActive = "the battery's passport is no longer active (it was replaced by a new passport or marked invalid), so it can't move to you. Decline it, or ask the sending customer to cancel";

    /// <summary>Names (and with <paramref name="confirm"/>, asks for) the hand-over of a battery to the cluster with this ID.</summary>
    public async Task<HandOverAsk> AskAsync(ChangeSender sender, string packId, string? toClusterId, bool confirm, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        if (sender.Kind == SenderKind.Team)
        {
            return Refused(TeamMovesDirectly);
        }

        if (await store.GetAsync<BatteryPack>(packId, cancellationToken) is not { } pack)
        {
            return Refused(NoBattery);
        }

        // Cluster IDs are compared normalised, as ClusterBatteryPages does (the step 4 wrap-up's follow-up).
        if (sender.Kind != SenderKind.ClusterAdmin || pack.ClusterId is not { } stored || ClusterRepository.NormalizeClusterId(stored) is not { } from
            || !sender.ClusterIds.Contains(from)
            || !await demo.ReachesAsync(sender, pack, cancellationToken)) // finding R03
        {
            return Refused(NotYours);
        }

        if (await demo.WriteProblemAsync(sender, from, cancellationToken) is { } unauthorised) // finding R20
        {
            return Refused(unauthorised);
        }

        if (await store.GetActiveVersionAsync(packId, cancellationToken) is null)
        {
            return Refused(OnlyActive);
        }

        var to = string.IsNullOrWhiteSpace(toClusterId) ? string.Empty : ClusterRepository.NormalizeClusterId(toClusterId);
        if (to == from)
        {
            return Refused(SameCluster);
        }

        if (to.Length == 0 || await clusters.GetClusterByIdAsync(to, cancellationToken) is not { } cluster)
        {
            return Refused(NoSuchCluster);
        }

        if (!DemoScope.MayMove(sender, ClusterRepository.IsDemo(cluster))) // a demo admin hands over only into a demo cluster (finding R03)
        {
            return Refused(NoSuchCluster);
        }

        if (DemoDataRule.HasRealId(pack) && ClusterRepository.IsDemo(cluster)) // a real battery doesn't go into a demo customer (round two D)
        {
            return Refused(DemoDataRule.DemoCustomerHandOver);
        }

        if (await store.FindWaitingHandOverAsync(packId, cancellationToken) is not null)
        {
            return Refused(AlreadyWaiting);
        }

        var name = BsonHelpers.GetString(cluster, "name") is { Length: > 0 } named ? named : to;
        if (!confirm)
        {
            return new HandOverAsk(null, name, null);
        }

        var handOver = new HandOver
        {
            Id = $"handover-{Guid.NewGuid():N}",
            PackId = packId,
            FromClusterId = from,
            ToClusterId = to,
            State = HandOverStates.Waiting,
            AskedBy = sender.Who,
            AskedAtUtc = clock.GetUtcNow().UtcDateTime,
        };
        await store.InsertAsync(handOver, cancellationToken);
        await LogAsync(AskedEvent, sender, handOver, $"Battery {Serial(pack)}: hand-over to {name} asked", cancellationToken);
        return new HandOverAsk(null, name, handOver);
    }

    /// <summary>The receiving cluster's admin accepts (the battery moves) or declines. Null when done.</summary>
    public async Task<string?> AnswerAsync(ChangeSender sender, string handOverId, bool accept, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        if (await store.GetAsync<HandOver>(handOverId, cancellationToken) is not { } handOver)
        {
            return NotWaiting;
        }

        if (sender.Kind != SenderKind.ClusterAdmin || !sender.ClusterIds.Contains(ClusterRepository.NormalizeClusterId(handOver.ToClusterId)))
        {
            return NotTheReceiver;
        }

        var pack = await store.GetAsync<BatteryPack>(handOver.PackId, cancellationToken);
        if (pack is not null && !await demo.ReachesAsync(sender, pack, cancellationToken)) // a demo admin accepts only batteries inside the demo (finding R03)
        {
            return NotTheReceiver;
        }

        if (handOver.State != HandOverStates.Waiting || pack?.ClusterId is not { } now
            || ClusterRepository.NormalizeClusterId(now) != ClusterRepository.NormalizeClusterId(handOver.FromClusterId))
        {
            return NotWaiting;
        }

        // Accepting changes the battery's cluster: both clusters must be authorised in writing, the receiving one and the
        // giving one still (finding R20, round two). Declining leaves the battery where it is, so it stays open.
        if (accept && await demo.WriteProblemAsync(sender, handOver.ToClusterId, cancellationToken) is { } unauthorised)
        {
            return unauthorised;
        }

        if (accept && await demo.WriteProblemAsync(sender, handOver.FromClusterId, cancellationToken) is not null)
        {
            return WrittenAuthorisation.GiverRefusal;
        }

        // The passport may have stopped being active while it waited (a successor, a mark): it can't be managed then.
        if (accept && await store.GetActiveVersionAsync(handOver.PackId, cancellationToken) is null)
        {
            return NoLongerActive;
        }

        if (!await store.SetHandOverStateAsync(handOver.Id, accept ? HandOverStates.Accepted : HandOverStates.Declined, sender.Who, clock.GetUtcNow().UtcDateTime, cancellationToken))
        {
            return NotWaiting; // answered or cancelled meanwhile
        }

        if (accept)
        {
            await store.SetPackClusterAsync(handOver.PackId, handOver.ToClusterId, cancellationToken);
        }

        await LogAsync(AnsweredEvent, sender, handOver, $"Battery {Serial(pack)}: hand-over {(accept ? "accepted; it moved" : "declined; it stays")}", cancellationToken, accept);
        return null;
    }

    /// <summary>The sender's cluster admin, or the team, cancels the battery's waiting hand-over. Null when done.</summary>
    public async Task<string?> CancelAsync(ChangeSender sender, string packId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        if (await store.FindWaitingHandOverAsync(packId, cancellationToken) is not { } handOver)
        {
            return NothingWaiting;
        }

        var mayCancel = await demo.ReachesAsync(sender, packId, cancellationToken) && (sender.Kind == SenderKind.Team // finding R03
            || (sender.Kind == SenderKind.ClusterAdmin && sender.ClusterIds.Contains(ClusterRepository.NormalizeClusterId(handOver.FromClusterId))));
        if (!mayCancel)
        {
            return NotYours;
        }

        if (!await store.SetHandOverStateAsync(handOver.Id, HandOverStates.Cancelled, sender.Who, clock.GetUtcNow().UtcDateTime, cancellationToken))
        {
            return NothingWaiting;
        }

        var pack = await store.GetAsync<BatteryPack>(packId, cancellationToken);
        await LogAsync(CancelledEvent, sender, handOver, $"Battery {Serial(pack)}: hand-over cancelled", cancellationToken);
        return null;
    }

    /// <summary>How many hand-overs wait for the sender's answer, for the Registry's entry in the top bar (redesign R3).</summary>
    public async Task<int> WaitingCountAsync(ChangeSender sender, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        return sender.Kind != SenderKind.ClusterAdmin || sender.ClusterIds.Count == 0
            ? 0
            : (await WaitingHandOversAsync(sender, cancellationToken)).Count;
    }

    /// <summary>The hand-overs waiting for the sender; for a demo admin only those of batteries inside the demo (finding R03).</summary>
    private async Task<IReadOnlyList<HandOver>> WaitingHandOversAsync(ChangeSender sender, CancellationToken cancellationToken)
    {
        var waiting = new List<HandOver>();
        foreach (var handOver in await store.ListWaitingHandOversToAsync(sender.ClusterIds, cancellationToken))
        {
            // Finding U19: a hand-over an earlier version left waiting on a passport that is no longer active ends here,
            // as it now ends when the passport stops being active; the receiver no longer sees it. A draft's can't wait.
            if (await store.GetActiveVersionAsync(handOver.PackId, cancellationToken) is null
                && await store.GetLatestVersionAsync(handOver.PackId, cancellationToken) is { } latest)
            {
                await HandOverEnding.CancelAsync(store, audit, handOver, HandOverEnding.ByTheApp, "App", $"the passport is {DppStatuses.Words(latest.DppStatus).ToLowerInvariant()}", clock.GetUtcNow().UtcDateTime, cancellationToken);
                continue;
            }

            waiting.Add(handOver);
        }

        if (!sender.DemoOnly)
        {
            return waiting;
        }

        var inside = new List<HandOver>();
        foreach (var handOver in waiting)
        {
            if (await demo.ReachesAsync(sender, handOver.PackId, cancellationToken))
            {
                inside.Add(handOver);
            }
        }

        return inside;
    }

    /// <summary>The hand-overs waiting for the sender's answer: to a cluster they are admin of.</summary>
    public async Task<IReadOnlyList<WaitingHandOver>> WaitingForAsync(ChangeSender sender, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        if (sender.Kind != SenderKind.ClusterAdmin || sender.ClusterIds.Count == 0)
        {
            return [];
        }

        var waiting = new List<WaitingHandOver>();
        foreach (var handOver in await WaitingHandOversAsync(sender, cancellationToken))
        {
            var sources = await store.LoadSourcesAsync(handOver.PackId, cancellationToken);
            var from = await clusters.GetClusterByIdAsync(handOver.FromClusterId, cancellationToken);
            waiting.Add(new WaitingHandOver(
                handOver,
                sources is null ? handOver.PackId : Serial(sources.Pack),
                sources?.Model.Name ?? string.Empty,
                from is null ? handOver.FromClusterId : BsonHelpers.GetString(from, "name"))
            {
                // Finding R20: Accept is shown as unavailable, with the one line, rather than answering a refusal.
                CannotAccept = await demo.WriteProblemAsync(sender, handOver.ToClusterId, cancellationToken) is not null ? WrittenAuthorisation.Missing
                    : await demo.WriteProblemAsync(sender, handOver.FromClusterId, cancellationToken) is not null ? WrittenAuthorisation.GiverMissing
                    : null,
                AskedByName = await AskedByNameAsync(handOver.AskedBy, cancellationToken),
            });
        }

        return waiting;
    }

    /// <summary>"the demo data" for the demo seeder; the name of the asking person's account when it has one of its own.</summary>
    private async Task<string?> AskedByNameAsync(string askedBy, CancellationToken cancellationToken)
    {
        if (askedBy == Demo.DemoDataService.SeedActor)
        {
            return "the demo data";
        }

        if (string.IsNullOrWhiteSpace(askedBy) || await clusters.GetUserByEmailAsync(askedBy, cancellationToken) is not { } user)
        {
            return null;
        }

        var name = BsonHelpers.GetString(user, "name").Trim();
        return name.Length == 0 || string.Equals(name, askedBy.Trim(), StringComparison.OrdinalIgnoreCase) ? null : name;
    }

    private Task LogAsync(string eventType, ChangeSender sender, HandOver handOver, string message, CancellationToken cancellationToken, bool? accepted = null)
    {
        var metadata = new BsonDocument { ["handOver"] = handOver.Id, ["from"] = handOver.FromClusterId, ["to"] = handOver.ToClusterId };
        if (accepted is { } answer)
        {
            metadata["accepted"] = answer;
        }

        return audit.AppendApplicationAuditEventAsync(eventType, sender.Who, sender.Kind.ToString(), "form", message, metadata, entityType: "dpp-pack", entityId: handOver.PackId, cancellationToken: cancellationToken);
    }

    private static HandOverAsk Refused(string problem) => new(problem, null, null);

    private static string Serial(BatteryPack? pack) => pack is null ? "?" : BatteryPassWeb.Dpp.Pages.BatteryPages.Text(pack, "batterySerialNumber") ?? pack.Id;
}
