// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Access;
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Identifiers;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;
using BatteryPassWeb.Services;
using MongoDB.Bson;

namespace BatteryPassWeb.Dpp.Editing;

/// <summary>A battery the new passport may also be made from (finding D17), for the "Add an earlier passport" window.</summary>
public sealed record EarlierChoice(string PackId, string SerialNumber, DateTime Since);

/// <summary>Another operator who places the battery on the market again: their #7 and #14, and their new passport's ID or address.</summary>
public sealed record OtherOperator(string? OperatorId, string? OperatorInfo, string? Passport);

/// <summary>
/// The battery's new linked passport (design 7.5, decisions 13, 19 and 34; step 4c-1), once a status change placed it on
/// the market again. Scania's: the team makes a new draft pack that starts from the old one, and publishing it makes the
/// old passport inactive. Another operator's: the team or the battery's cluster admins enter the operator and, once known,
/// link its new passport, which makes the old one inactive. Until then the team can cancel and put the old status back.
/// </summary>
public sealed class SuccessionService(
    DppStore store,
    DemoBoundary demo,
    PackCreationService creation,
    SavePipeline pipeline,
    PublicationService publication,
    ApplicationAuditService audit,
    TimeProvider clock)
{
    // This type belongs to Battery Pass (Kassem Al Harakeh).
    public const string SuccessorMadeEvent = "dpp.successor-made";
    public const string OtherOperatorEvent = "dpp.successor-other-operator";
    public const string CancelledEvent = "dpp.successor-cancelled";

    public const string NoBattery = "the battery was not found";
    public const string NotAwaited = "the battery isn't waiting for a new passport";
    public const string TeamMakesIt = "the team makes Scania's new passport";
    public const string TeamCancels = "only the team cancels the new passport";
    public const string NotYours = "only the team and the battery's customer admins name the operator";
    public const string NoOperator = "choose an economic operator";
    public const string AlreadyMade = "the new passport is already made";
    public const string PassportNotAnAddress = "the new passport's ID must be a battery or passport ID, or a web address that starts with http:// or https://";

    public const string LinkNeedsPassport = "give the new passport's ID or web address to link it";

    public const string EarlierAddedEvent = "dpp.successor-earlier-added";
    public const string EarlierRemovedEvent = "dpp.successor-earlier-removed";

    /// <summary>Finding D17: the other batteries of a removed or cancelled new passport's draft wait again.</summary>
    public const string EarlierFreedEvent = "dpp.successor-earlier-freed";

    /// <summary>Why another battery can't be added to a new passport (finding D17).</summary>
    public const string NotANewDraft = "only a new passport's draft is made from more than one battery";

    public const string NotACandidate = "choose a battery that waits for a new passport with the same status, with none made yet";

    public const string NotAnEarlier = "this battery isn't one this new passport is made from";
    public const string NeedsOperator = "give the operator's identifier or name";

    /// <summary>The pack values the new passport starts from (Q2 of 4c): serial number, service provider, manufacturing date.</summary>
    public static readonly string[] CarriedValues = ["batterySerialNumber", "thirdPartyServiceProvider", "manufacturingDate"];

    /// <summary>
    /// Makes Scania's new passport as a draft (design 7.5, J-2): a new battery ID, the chosen operator, the old battery's
    /// batch, cluster, serial number, service provider and manufacturing date, its new status and re-stated values, and
    /// its module list and its last measured values. The warranty (#19) is left for the team. Not copied: the accident reports (and any old
    /// repair entries, no longer read since decision 135), which stay with the old passport.
    /// </summary>
    public async Task<(string? SuccessorPackId, string? Problem)> CreateSuccessorAsync(ChangeSender sender, string packId, string? operatorId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        if (await store.LoadSourcesAsync(packId, cancellationToken) is not { } sources)
        {
            return (null, NoBattery);
        }

        var old = sources.Pack;
        if (sender.Kind != SenderKind.Team || !await demo.ReachesAsync(sender, old, cancellationToken)) // finding R03
        {
            return (null, TeamMakesIt);
        }

        if (old.Succession is not { LinkedAtUtc: null } succession)
        {
            return (null, NotAwaited);
        }

        if (succession.SuccessorPackId is not null || succession.OtherPassport is not null)
        {
            return (null, AlreadyMade);
        }

        if (string.IsNullOrWhiteSpace(operatorId) || await store.GetAsync<EconomicOperator>(operatorId, cancellationToken) is null)
        {
            return (null, NoOperator);
        }

        var values = CarriedValues
            .Where(old.Values.ContainsKey)
            .ToDictionary(key => key, key => old.Values[key].Value?.DeepClone(), StringComparer.Ordinal);
        var created = await creation.CreateAsync(sender, new NewPack(old.BatchId, operatorId, old.ClusterId, values, "form", PredecessorPackId: old.Id, IsDemo: old.IsDemo, SoftwareVersionId: old.SoftwareVersionId), cancellationToken);
        if (created.Pack is not { } pack)
        {
            return (null, created.Problem ?? "the new passport couldn't be made");
        }

        // The new status and the re-stated values, as the old passport's last status change stated them.
        var now = clock.GetUtcNow().UtcDateTime;
        var carried = new Dictionary<string, Values.AttributeValue>(StringComparer.Ordinal)
        {
            ["batteryStatus"] = new() { Value = new JsonObject { ["batteryStatusValues"] = succession.Status }, GeneratedAtUtc = now, Source = "system", Who = sender.Who },
        };
        foreach (var attribute in StatusChangeService.RestatedAttributes(sources))
        {
            if (SourceValues.Of(attribute, sources) is { } value)
            {
                carried[attribute.Property] = value;
            }
        }

        // The battery's last measured values continue on the new passport, with their measurement times: it is the
        // same battery, and the passport needs them to be published (7.1). #92 stays the new passport's own page.
        foreach (var attribute in AttributeCatalog.All.Where(attribute => attribute.Change == ChangeRule.Live && attribute.Property != Documents.DocumentService.Accidents))
        {
            if (old.Values.GetValueOrDefault(attribute.Property) is { } value)
            {
                carried[attribute.Property] = value;
            }
        }

        await store.SetValuesAsync<BatteryPack>(pack.Id, carried, cancellationToken);
        await store.SetPackModulesAsync(pack.Id, old.Modules, cancellationToken);
        succession.SuccessorPackId = pack.Id;
        await store.SetSuccessionAsync(old.Id, succession, cancellationToken);
        await audit.AppendApplicationAuditEventAsync(
            SuccessorMadeEvent,
            sender.Who,
            sender.Kind.ToString(),
            "form",
            $"New passport of battery {Serial(old)} made as a draft ({succession.Status})",
            new BsonDocument { ["successor"] = pack.Id, ["status"] = succession.Status },
            entityType: "dpp-pack",
            entityId: old.Id,
            cancellationToken: cancellationToken);
        return (pack.Id, null);
    }

    /// <summary>
    /// Another operator places the battery on the market again (design 7.5): their details are saved, and with
    /// <paramref name="link"/> their new passport's ID or address links it, which makes the old passport inactive.
    /// Null when done; otherwise why not.
    /// </summary>
    public async Task<string?> SaveOtherOperatorAsync(ChangeSender sender, string packId, OtherOperator details, bool link, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        ArgumentNullException.ThrowIfNull(details);
        if (await store.GetAsync<BatteryPack>(packId, cancellationToken) is not { } old)
        {
            return NoBattery;
        }

        var mayName = await demo.ReachesAsync(sender, old, cancellationToken) && (sender.Kind == SenderKind.Team // finding R03
            || (sender.Kind == SenderKind.ClusterAdmin && old.ClusterId is { } cluster && sender.ClusterIds.Contains(cluster)));
        if (!mayName)
        {
            return NotYours;
        }

        if (await demo.WriteProblemAsync(sender, old, cancellationToken) is { } unauthorised) // finding R20
        {
            return unauthorised;
        }

        if (old.Succession is not { LinkedAtUtc: null } succession)
        {
            return NotAwaited;
        }

        if (succession.SuccessorPackId is not null)
        {
            return AlreadyMade;
        }

        var operatorId = Clean(details.OperatorId);
        var operatorInfo = Clean(details.OperatorInfo);
        var passport = Clean(details.Passport);
        if (operatorId is null && operatorInfo is null)
        {
            return NeedsOperator;
        }

        // The new passport's address ends up as a link on the team's page: an ID of this app or an http(s) address only (S01).
        if (passport is not null && !WebAddress.IsWebAddress(passport) && !IdentifierForms.IsAppId(passport))
        {
            return PassportNotAnAddress;
        }

        // The details are kept even when the link must wait for the new passport's ID, so nothing typed is lost.
        succession.OtherOperatorId = operatorId;
        succession.OtherOperatorInfo = operatorInfo;
        succession.OtherPassport = passport;
        await store.SetSuccessionAsync(old.Id, succession, cancellationToken);
        if (link && passport is null)
        {
            return LinkNeedsPassport;
        }

        await audit.AppendApplicationAuditEventAsync(
            OtherOperatorEvent,
            sender.Who,
            sender.Kind.ToString(),
            "form",
            link
                ? $"Battery {Serial(old)} is placed on the market again by {operatorInfo ?? operatorId}; new passport {passport}"
                : $"Battery {Serial(old)} will be placed on the market again by {operatorInfo ?? operatorId}",
            new BsonDocument
            {
                ["operatorId"] = (BsonValue?)operatorId ?? BsonNull.Value,
                ["operator"] = (BsonValue?)operatorInfo ?? BsonNull.Value,
                ["passport"] = (BsonValue?)passport ?? BsonNull.Value,
                ["linked"] = link,
            },
            entityType: "dpp-pack",
            entityId: old.Id,
            cancellationToken: cancellationToken);
        if (link)
        {
            await publication.InactivateAsync(sender, old.Id, $"another operator's new passport {passport} is linked", cancellationToken);
        }

        return null;
    }

    /// <summary>
    /// The team cancels the new passport while the old one isn't yet inactive (decision 34): a draft new pack is
    /// deleted, the old status is put back with a new version, and the battery no longer waits. Null when done.
    /// </summary>
    public async Task<string?> CancelAsync(ChangeSender sender, string packId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        if (await store.GetAsync<BatteryPack>(packId, cancellationToken) is not { } old)
        {
            return NoBattery;
        }

        if (sender.Kind != SenderKind.Team || !await demo.ReachesAsync(sender, old, cancellationToken)) // finding R03
        {
            return TeamCancels;
        }

        if (old.Succession is not { LinkedAtUtc: null } succession)
        {
            return NotAwaited;
        }

        if (succession.SuccessorPackId is { } successorId)
        {
            if (await store.GetLatestVersionNumberAsync(successorId, cancellationToken) > 0)
            {
                return NotAwaited; // published: the old passport is already inactive
            }

            var successor = await store.GetAsync<BatteryPack>(successorId, cancellationToken);
            if (successor is not null && successor.SuccessorOf != old.Id)
            {
                // Finding D17: this battery is one more the new passport is made from; it leaves that draft, which stays.
                await store.RemoveEarlierPackAsync(successorId, old.Id, cancellationToken);
            }
            else
            {
                await store.DeleteAsync<BatteryPack>(successorId, cancellationToken);
                await FreeEarlierPacksAsync(sender, successor, cancellationToken); // finding D17: the others wait again
            }
        }

        await store.SetSuccessionAsync(old.Id, null, cancellationToken);
        var saved = await pipeline.SaveStatusChangeAsync(
            sender,
            old.Id,
            new Dictionary<string, JsonNode?> { ["batteryStatus"] = new JsonObject { ["batteryStatusValues"] = succession.StatusBefore } },
            cancellationToken);
        await audit.AppendApplicationAuditEventAsync(
            CancelledEvent,
            sender.Who,
            sender.Kind.ToString(),
            "form",
            $"New passport of battery {Serial(old)} cancelled; status back to {succession.StatusBefore}",
            new BsonDocument { ["from"] = succession.Status, ["to"] = succession.StatusBefore, ["saved"] = saved.Saved },
            entityType: "dpp-pack",
            entityId: old.Id,
            cancellationToken: cancellationToken);
        return null;
    }

    /// <summary>
    /// The batteries a new passport's draft may also be made from (finding D17): each waits for a new passport with the
    /// same status as the battery it replaces, with none made or linked yet, inside the same demo boundary.
    /// </summary>
    public async Task<IReadOnlyList<EarlierChoice>> EarlierChoicesAsync(ChangeSender sender, string draftId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        if (await NewDraftAsync(sender, draftId, cancellationToken) is not { } draft)
        {
            return [];
        }

        var choices = new List<EarlierChoice>();
        foreach (var pack in await store.ListAsync<BatteryPack>(cancellationToken))
        {
            if (await IsCandidateAsync(sender, draft.Draft, draft.Status, pack, cancellationToken))
            {
                choices.Add(new EarlierChoice(pack.Id, Serial(pack), pack.Succession!.StartedAtUtc));
            }
        }

        return choices.OrderBy(choice => choice.SerialNumber, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>
    /// Adds a battery the new passport's draft is also made from (finding D17): it waits for this new passport now, and
    /// publishing it makes its passport inactive too. The team only. Null when done.
    /// </summary>
    public async Task<string?> AddEarlierAsync(ChangeSender sender, string draftId, string? earlierId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        if (await NewDraftAsync(sender, draftId, cancellationToken) is not { } draft)
        {
            return sender.Kind != SenderKind.Team ? TeamMakesIt : NotANewDraft;
        }

        if (string.IsNullOrWhiteSpace(earlierId) || await store.GetAsync<BatteryPack>(earlierId.Trim(), cancellationToken) is not { } earlier
            || !await IsCandidateAsync(sender, draft.Draft, draft.Status, earlier, cancellationToken))
        {
            return NotACandidate;
        }

        // Claimed in one conditional write (only while it still waits, with no draft), then added to the list once: two
        // drafts can never both take it, and two adds at once never lose one (the manager's review).
        if (!await store.ClaimEarlierPackAsync(earlier.Id, draft.Draft.Id, draft.Status, cancellationToken))
        {
            return NotACandidate;
        }

        if (!await store.AddEarlierPackAsync(draft.Draft.Id, earlier.Id, CancellationToken.None))
        {
            await store.ReleaseEarlierPackAsync(earlier.Id, draft.Draft.Id, CancellationToken.None); // the draft went meanwhile
            return NotANewDraft;
        }

        await LogEarlierAsync(EarlierAddedEvent, sender, draft.Draft, earlier, $"New passport {Serial(draft.Draft)} is also made from battery {Serial(earlier)}", cancellationToken);
        return null;
    }

    /// <summary>Takes a battery off the new passport's draft (finding D17): it waits for a new passport again. Null when done.</summary>
    public async Task<string?> RemoveEarlierAsync(ChangeSender sender, string draftId, string? earlierId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        if (await NewDraftAsync(sender, draftId, cancellationToken) is not { } draft)
        {
            return sender.Kind != SenderKind.Team ? TeamMakesIt : NotANewDraft;
        }

        var id = earlierId?.Trim();
        if (id is null || draft.Draft.EarlierPacks?.Contains(id) != true)
        {
            return NotAnEarlier;
        }

        await store.RemoveEarlierPackAsync(draft.Draft.Id, id, cancellationToken);
        await store.ReleaseEarlierPackAsync(id, draft.Draft.Id, CancellationToken.None);
        if (await store.GetAsync<BatteryPack>(id, CancellationToken.None) is { } earlier)
        {
            await LogEarlierAsync(EarlierRemovedEvent, sender, draft.Draft, earlier, $"New passport {Serial(draft.Draft)} is no longer made from battery {Serial(earlier)}", cancellationToken);
        }

        return null;
    }

    /// <summary>
    /// A removed or cancelled new passport's other earlier batteries wait for a new passport again (finding D17): each
    /// still pointing at it, and not yet linked, forgets it, with an audit line on that battery.
    /// </summary>
    public static async Task FreeEarlierPacksAsync(DppStore store, ApplicationAuditService audit, BatteryPack? successor, string who, string role, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(audit);
        foreach (var id in successor?.EarlierPacks ?? [])
        {
            if (await store.ReleaseEarlierPackAsync(id, successor!.Id, cancellationToken) && await store.GetAsync<BatteryPack>(id, cancellationToken) is { } freed)
            {
                await audit.AppendApplicationAuditEventAsync(
                    EarlierFreedEvent,
                    who,
                    role,
                    "app",
                    $"Battery {Serial(freed)} waits for a new passport again: the draft new passport {Serial(successor)} it was added to is gone",
                    new BsonDocument { ["successor"] = successor.Id, ["earlier"] = id },
                    entityType: "dpp-pack",
                    entityId: id,
                    cancellationToken: cancellationToken);
            }
        }
    }

    private Task FreeEarlierPacksAsync(ChangeSender sender, BatteryPack? successor, CancellationToken cancellationToken) =>
        FreeEarlierPacksAsync(store, audit, successor, sender.Who, sender.Kind.ToString(), cancellationToken);

    /// <summary>The new passport's draft, for the team, with the status its first earlier battery was placed on the market again with.</summary>
    private async Task<(BatteryPack Draft, string Status)?> NewDraftAsync(ChangeSender sender, string draftId, CancellationToken cancellationToken)
    {
        if (sender.Kind != SenderKind.Team
            || await store.GetAsync<BatteryPack>(draftId, cancellationToken) is not { SuccessorOf: { } firstId } draft
            || !await demo.ReachesAsync(sender, draft, cancellationToken)
            || await store.GetLatestVersionNumberAsync(draftId, cancellationToken) > 0
            || await store.GetAsync<BatteryPack>(firstId, cancellationToken) is not { Succession: { } first })
        {
            return null;
        }

        return (draft, first.Status);
    }

    private async Task<bool> IsCandidateAsync(ChangeSender sender, BatteryPack draft, string status, BatteryPack pack, CancellationToken cancellationToken) =>
        pack.Id != draft.Id
        && pack.Id != draft.SuccessorOf
        && draft.EarlierPacks?.Contains(pack.Id) != true
        && pack.IsDemo == draft.IsDemo
        && (pack.ClusterId is null || pack.ClusterId == draft.ClusterId) // the same customer's, or none (the manager's decision)
        && pack.Succession is { LinkedAtUtc: null, SuccessorPackId: null, OtherPassport: null } waiting
        && waiting.Status == status
        && await store.GetActiveVersionAsync(pack.Id, cancellationToken) is not null
        && await demo.ReachesAsync(sender, pack, cancellationToken);

    private async Task LogEarlierAsync(string eventType, ChangeSender sender, BatteryPack draft, BatteryPack earlier, string message, CancellationToken cancellationToken)
    {
        foreach (var entity in new[] { draft.Id, earlier.Id })
        {
            await audit.AppendApplicationAuditEventAsync(
                eventType,
                sender.Who,
                sender.Kind.ToString(),
                "form",
                message,
                new BsonDocument { ["successor"] = draft.Id, ["earlier"] = earlier.Id },
                entityType: "dpp-pack",
                entityId: entity,
                cancellationToken: cancellationToken);
        }
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string Serial(BatteryPack pack) =>
        pack.Values.GetValueOrDefault("batterySerialNumber")?.Value is JsonValue value && value.TryGetValue<string>(out var text) ? text : pack.Id;
}
