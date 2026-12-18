// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Access;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Uploads;
using BatteryPassWeb.Services;
using MongoDB.Bson;

namespace BatteryPassWeb.Dpp.Editing;

/// <summary>What happened to the battery, as the status window asks it (decision 34). 4c adds the three that lead to a new passport.</summary>
public enum StatusEvent
{
    // This type belongs to Battery Pass (Kassem Al Harakeh).
    /// <summary>
    /// No longer accepted (decision 135): Regulation (EU) 2023/1542 has no repair status, and a plain repair is no status
    /// change. Kept first so the other members keep their numbers; every way in refuses it with
    /// <see cref="StatusChangeService.RepairIsNoStatus"/>. A value changed by a repair is corrected with "Correct the values".
    /// </summary>
    Repaired,

    /// <summary>Waste (design 7.6): final; the passport stays active until the team marks it for deletion.</summary>
    Waste,

    /// <summary>
    /// The team corrects mistyped re-stated values (decision 34): the status stays, nothing joins the history, and a new
    /// version is published. Cluster admins ask the team.
    /// </summary>
    Corrected,

    /// <summary>Prepared for re-use and placed on the market again (design 7.5): "re-used", and a new linked passport follows.</summary>
    PlacedOnMarketAgain,

    /// <summary>Remanufactured (design 7.5): a new linked passport follows.</summary>
    Remanufactured,

    /// <summary>Repurposed, for a new use (design 7.5): a new linked passport follows.</summary>
    Repurposed,

    /// <summary>
    /// The team undoes a "waste" that was set by mistake (R10): the battery goes back to the status it had before, with a
    /// required reason, and a new version is published. Only the team; the history and the audit log keep both steps.
    /// </summary>
    WasteUndone,
}

/// <summary>One status change: what happened, the re-stated values, and for an undone waste its reason.</summary>
public sealed record StatusChange(
    StatusEvent What,
    IReadOnlyDictionary<string, JsonNode?> Restated,
    string? Reason = null);

/// <summary>The new version, or why nothing changed; <see cref="Keys"/> says which value was refused.</summary>
public sealed record StatusChangeResult(bool Found, PassportVersion? Version, IReadOnlyList<KeyResult> Keys, string? Problem, string? NewStatus = null);

/// <summary>
/// The status change (design 7.4 and 7.6; decisions 15, 19, 34 and 135; step 4b). The team or the battery's cluster
/// admins say what happened; the app sets the battery status (#22) from it, saves it with the re-stated fades and
/// lifetime through the save pipeline's status-change way in, and publication makes the new version. A repair is no
/// status change (decision 135) and is refused. All or nothing: a refused value or a passport that couldn't get a new
/// version now leaves everything as it was.
/// </summary>
public sealed class StatusChangeService(
    DppStore store,
    DemoBoundary demo,
    SavePipeline pipeline,
    PublicationService publication,
    ApplicationAuditService audit,
    TimeProvider clock)
{
    // Battery Pass · Kassem Al-Harakeh
    public const string ChangedEvent = "dpp.status-changed";

    public const string NotYours = "only the team and the battery's customer admins change its status";
    public const string OnlyPublished = "only a published, active passport changes status";
    public const string WasteIsFinal = "the battery is waste, which is final";
    public const string ValuesRefused = "a re-stated value was refused or missing, so nothing was saved";

    /// <summary>
    /// Why "Repaired" is refused (decision 135): Regulation (EU) 2023/1542 knows no repair status (Annex XIII 4(c): original,
    /// repurposed, re-used, remanufactured or waste), so a repair changes no status. A value it changed is corrected by the team.
    /// </summary>
    public const string RepairIsNoStatus = "a repair isn't a status change, so the status stays; if a value changed, the team corrects it with \"Correct the values\"";
    public const string OnlyTheTeamCorrects = "only the team corrects the values; ask the team";
    public const string OnlyTheTeamUndoesWaste = "only the team undoes waste; ask the team";
    public const string UndoNeedsReason = "say why the waste is undone";
    public const string NotWaste = "the battery isn't waste";
    public const string WaitingForSuccessor = "the battery is waiting for its new passport; the team can cancel it";
    public const string WarrantyOnlyByCorrection = "a missing warranty is added only by the team, with Correct the values";
    public const string WarrantyFixed = "the warranty is fixed once the passport is published";
    public const string DateOnlyByCorrection = "the manufacturing date is changed only by the team, with Correct the values";
    public const string NoDateToCorrect = "the battery has no manufacturing date to correct";

    /// <summary>Why a corrected manufacturing date (#17) is refused: the month can't be right (package MD).</summary>
    public static string DateOutOfRange(string thisMonth) => $"the manufacturing date must be a month from {BmsExportFormat.EarliestProductionMonth} to {thisMonth}";

    /// <summary>
    /// Why a status change can't publish its new version, in plain words (R01, decision 9): what is missing, and for a
    /// cluster admin that the Scania team has to add it.
    /// </summary>
    public static string NoNewVersion(PublicationReport? report, bool forTeam) => PublishWords.WhyNoNewVersion(report?.Blocking, forTeam);

    /// <summary>
    /// Why no status change can be made now, before anything is typed (decision 60): a status change publishes a new
    /// version, so a passport that can't get one changes no status, Waste included. The same sentence as the refusal.
    /// Null when it can. For the team, a missing warranty alone isn't a reason: "Correct the values" adds it.
    /// </summary>
    public async Task<string?> BlockedAsync(BatteryPack pack, bool forTeam, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pack);
        if (await publication.CheckAsync(pack.Id, cancellationToken) is not { CanPublish: false } report)
        {
            return null;
        }

        var onlyWarranty = report.Blocking.All(line => PublishWords.Attribute(line)?.Property == SavePipeline.AddedByCorrection);
        if (forTeam && onlyWarranty && !pack.Values.ContainsKey(SavePipeline.AddedByCorrection))
        {
            return null;
        }

        var words = NoNewVersion(report, forTeam);
        return $"No status change can be made now: {words}.";
    }

    /// <summary>Why a passport that is no longer active changes nothing (step 4c).</summary>
    public static string NoLongerActive(string status) => SavePipeline.NoLongerChanges(status);

    /// <summary>What happened that places the battery on the market again, with a new linked passport (design 7.5).</summary>
    public static bool LeadsToNewPassport(StatusEvent what) => what is StatusEvent.PlacedOnMarketAgain or StatusEvent.Remanufactured or StatusEvent.Repurposed;

    /// <summary>
    /// The audit event of a note added to the old repair history (decision 34). No note is added since decision 135; the
    /// name stays so that old audit lines still show in a cluster's history.
    /// </summary>
    public const string NoteAddedEvent = "dpp.history-note-added";

    /// <summary>The longest reason for an undone waste kept, in characters.</summary>
    public const int MaxDescription = 500;

    private const string StatusProperty = "batteryStatus";

    /// <summary>
    /// The values a status change re-states (decision 15): capacity fade, power fade, internal resistance increase and
    /// expected lifetime, and the round trip efficiency fade where the battery's software version has it (#74 is
    /// conditional; the version holds the model's Performance values since package SV1).
    /// </summary>
    public static IReadOnlyList<AttributeDefinition> RestatedAttributes(PassportSources sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        return AttributeCatalog.All
            .Where(attribute => attribute.Change == ChangeRule.RestatedOnStatusChange)
            .Where(attribute => attribute.Requirement != Requirement.Conditional || sources.Version?.Values.ContainsKey(attribute.Property) == true)
            .OrderBy(attribute => attribute.Number)
            .ToArray();
    }

    /// <summary>
    /// The battery status after what happened (design 7.4); null when it can't happen. Waste is final. A repair is no
    /// status change (decision 135): null.
    /// </summary>
    public static string? NewStatus(string current, StatusEvent what)
    {
        string[] inUse = ["original", "re-used", "remanufactured", "repurposed"];
        if (what == StatusEvent.Corrected)
        {
            return inUse.Contains(current) || current == "waste" ? current : null;
        }

        if (!inUse.Contains(current))
        {
            return null;
        }

        return what switch
        {
            StatusEvent.Waste => "waste",
            StatusEvent.PlacedOnMarketAgain => "re-used",
            StatusEvent.Remanufactured => "remanufactured",
            StatusEvent.Repurposed => "repurposed",
            _ => null,
        };
    }

    /// <summary>
    /// The status a waste battery had before the waste: that of its newest published version that isn't waste, read from
    /// the passport's own versions (so also for a waste set long ago). "original" when no version says anything else.
    /// </summary>
    private async Task<string> StatusBeforeWasteAsync(string packId, CancellationToken cancellationToken)
    {
        var attribute = AttributeCatalog.FindByProperty(StatusProperty)!;
        foreach (var version in (await store.ListVersionsAsync(packId, cancellationToken)).OrderByDescending(version => version.Number))
        {
            var parent = attribute.Section == AttributeDefinition.HeaderSection
                ? version.StaticCore[AttributeDefinition.HeaderSection]
                : version.StaticCore[AttributeDefinition.DataRoot]?[attribute.Section];
            if (parent?[attribute.Property]?["batteryStatusValues"]?.GetValue<string>() is { } status && status != "waste")
            {
                return status;
            }
        }

        return "original";
    }

    /// <summary>The battery status stored on a pack, e.g. "original"; null when it has none.</summary>
    public static string? CurrentStatus(BatteryPack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        return pack.Values.GetValueOrDefault(StatusProperty)?.Value?["batteryStatusValues"]?.GetValue<string>();
    }

    /// <param name="preview">True for an upload's check (step 5d): every rule is checked and nothing changes.</param>
    /// <param name="source">"form", or "upload" for a status change in an uploaded file (step 5d).</param>
    public async Task<StatusChangeResult> ChangeAsync(ChangeSender sender, string packId, StatusChange change, CancellationToken cancellationToken = default, bool preview = false, string source = "form")
    {
        ArgumentNullException.ThrowIfNull(sender);
        ArgumentNullException.ThrowIfNull(change);

        var sources = await store.LoadSourcesAsync(packId, cancellationToken);
        if (sources is null)
        {
            return new StatusChangeResult(false, null, [], null);
        }

        var pack = sources.Pack;
        var mayChange = await demo.ReachesAsync(sender, pack, cancellationToken) && (sender.Kind == SenderKind.Team // finding R03
            || (sender.Kind == SenderKind.ClusterAdmin && pack.ClusterId is { } cluster && sender.ClusterIds.Contains(cluster)));
        if (!mayChange)
        {
            return Refused(NotYours);
        }

        // Before every other refusal, so an unauthorised cluster meets this one line first (finding R20).
        if (await demo.WriteProblemAsync(sender, pack, cancellationToken) is { } unauthorised)
        {
            return Refused(unauthorised);
        }

        // Decision 135: a repair is no status change, whatever the battery's status; nothing is saved.
        if (change.What == StatusEvent.Repaired)
        {
            return Refused(RepairIsNoStatus);
        }

        if (change.What == StatusEvent.Corrected && sender.Kind != SenderKind.Team)
        {
            return Refused(OnlyTheTeamCorrects);
        }

        if (await store.GetActiveVersionAsync(packId, cancellationToken) is null)
        {
            return Refused(await store.PassportStatusAsync(packId, cancellationToken) is { } status && DppStatuses.IsNoLongerActive(status) ? NoLongerActive(status) : OnlyPublished);
        }

        if (pack.Succession is { LinkedAtUtc: null } && change.What != StatusEvent.Corrected)
        {
            return Refused(WaitingForSuccessor);
        }

        var from = CurrentStatus(pack) ?? "original";
        var undoReason = change.Reason?.Trim() ?? string.Empty;
        if (change.What == StatusEvent.WasteUndone)
        {
            if (sender.Kind != SenderKind.Team)
            {
                return Refused(OnlyTheTeamUndoesWaste);
            }

            if (from != "waste")
            {
                return Refused(NotWaste);
            }

            if (undoReason.Length == 0)
            {
                return Refused(UndoNeedsReason);
            }

            if (undoReason.Length > MaxDescription)
            {
                undoReason = undoReason[..MaxDescription];
            }
        }
        else if (from == "waste" && change.What != StatusEvent.Corrected)
        {
            return Refused(WasteIsFinal);
        }

        // Back to the status of the last published version before the waste (R10); "original" when there is none.
        var before = change.What == StatusEvent.WasteUndone ? await StatusBeforeWasteAsync(packId, cancellationToken) : null;
        if ((before ?? NewStatus(from, change.What)) is not { } to)
        {
            return Refused($"a battery that is {from} can't become {change.What.ToString().ToLowerInvariant()}");
        }

        // The team's correction may add a missing warranty (#19) once, e.g. after the model's answer became yes (R01).
        Dictionary<string, JsonNode>? added = null;
        if (change.Restated.GetValueOrDefault(SavePipeline.AddedByCorrection) is { } warranty)
        {
            if (change.What != StatusEvent.Corrected || sender.Kind != SenderKind.Team)
            {
                return Refused(WarrantyOnlyByCorrection);
            }

            if (pack.Values.ContainsKey(SavePipeline.AddedByCorrection))
            {
                return Refused(WarrantyFixed);
            }

            added = new Dictionary<string, JsonNode>(StringComparer.Ordinal) { [SavePipeline.AddedByCorrection] = warranty };
        }

        // The team's correction may change the manufacturing date (#17), as often as needed (package MD). The team's window
        // sends the battery's month with every choice: the same month is no change. Another month is refused to everyone
        // else and with every other choice. The month can't be before 2015-01 or after this month; its form is the usual check's.
        string? dateBefore = null;
        string? dateAfter = null;
        if (change.Restated.GetValueOrDefault(SavePipeline.CorrectedByTheTeam) is { } date
            && pack.Values.GetValueOrDefault(SavePipeline.CorrectedByTheTeam)?.Value is var storedDate
            && !string.Equals(Text(date), Text(storedDate), StringComparison.Ordinal))
        {
            if (change.What != StatusEvent.Corrected || sender.Kind != SenderKind.Team)
            {
                return Refused(DateOnlyByCorrection);
            }

            if (storedDate is null)
            {
                return Refused(NoDateToCorrect);
            }

            var thisMonth = clock.GetUtcNow().UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            if (Text(date) is { } month && Regex.IsMatch(month, "^[0-9]{4}-(0[1-9]|1[0-2])$", RegexOptions.CultureInvariant)
                && (string.CompareOrdinal(month, BmsExportFormat.EarliestProductionMonth) < 0 || string.CompareOrdinal(month, thisMonth) > 0))
            {
                return Refused(DateOutOfRange(thisMonth));
            }

            added ??= new Dictionary<string, JsonNode>(StringComparer.Ordinal);
            added[SavePipeline.CorrectedByTheTeam] = date;
            dateBefore = Text(storedDate);
            dateAfter = Text(date);
        }

        // The status change publishes a new version, so a passport that couldn't get one now changes nothing.
        var report = await publication.CheckAsync(packId, added, cancellationToken);
        if (report is not { CanPublish: true })
        {
            return Refused(NoNewVersion(report, sender.Kind == SenderKind.Team));
        }

        var values = new Dictionary<string, JsonNode?>(StringComparer.Ordinal)
        {
            [StatusProperty] = new JsonObject { ["batteryStatusValues"] = to },
        };
        foreach (var attribute in RestatedAttributes(sources))
        {
            values[attribute.Property] = change.Restated.GetValueOrDefault(attribute.Property)?.DeepClone();
        }

        foreach (var (key, value) in added ?? [])
        {
            values[key] = value.DeepClone();
        }

        var saved = await pipeline.SaveStatusChangeAsync(sender, packId, values, cancellationToken, preview, source, correctsManufacturingDate: dateAfter is not null);
        if (preview)
        {
            return saved.Keys.All(key => key.Outcome == KeyOutcome.Saved)
                ? new StatusChangeResult(true, null, saved.Keys, null, to)
                : new StatusChangeResult(true, null, saved.Keys, ValuesRefused);
        }

        if (!saved.Saved)
        {
            return new StatusChangeResult(true, null, saved.Keys, ValuesRefused);
        }

        if (LeadsToNewPassport(change.What))
        {
            await store.SetSuccessionAsync(packId, new Succession { StatusBefore = from, Status = to, StartedAtUtc = clock.GetUtcNow().UtcDateTime }, cancellationToken);
        }

        var version = await store.GetActiveVersionAsync(packId, cancellationToken);
        var serial = pack.Values.GetValueOrDefault("batterySerialNumber")?.Value?.GetValue<string>() ?? packId;
        var metadata = new BsonDocument
        {
            ["what"] = change.What.ToString(),
            ["from"] = from,
            ["to"] = to,
            ["version"] = version?.Number ?? 0,
        };
        if (change.What == StatusEvent.WasteUndone)
        {
            metadata["reason"] = undoReason;
        }

        var dateWords = string.Empty;
        if (dateAfter is not null)
        {
            metadata["manufacturingDateFrom"] = dateBefore ?? string.Empty;
            metadata["manufacturingDateTo"] = dateAfter;
            dateWords = $" manufacturing date {dateBefore} → {dateAfter};";
        }

        await audit.AppendApplicationAuditEventAsync(
            ChangedEvent,
            sender.Who,
            sender.Kind.ToString(),
            source,
            change.What switch
            {
                StatusEvent.Corrected => $"Battery {serial}: values corrected;{dateWords} status {to}.",
                StatusEvent.WasteUndone => $"Battery {serial}: waste undone, back to {to}. {undoReason}",
                _ => $"Battery {serial} is now {to}.",
            },
            metadata,
            entityType: "dpp-pack",
            entityId: packId,
            cancellationToken: cancellationToken);
        return new StatusChangeResult(true, version, saved.Keys, null, to);

        static StatusChangeResult Refused(string problem) => new(true, null, [], problem);
        static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text.Trim() : null;
    }
}
