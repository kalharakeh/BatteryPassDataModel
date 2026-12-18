// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Globalization;
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using MongoDB.Bson;

namespace BatteryPassWeb.Dpp.Api;

/// <summary>Why a battery can't be written to by this sender; <see cref="None"/> when it can.</summary>
public enum WriteRefusal
{
    // Part of Battery Pass, by Kassem Al-Harakeh.
    None,

    /// <summary>No battery this sender may know of has the ID: unknown, or a draft for a cluster token (J-6).</summary>
    NotFound,

    /// <summary>A published battery outside the token's clusters.</summary>
    NotYours,

    /// <summary>A serial number that more than one battery the sender may change has.</summary>
    Ambiguous,

    /// <summary>The battery's cluster isn't authorised in writing to update passport data (finding R20).</summary>
    NotAuthorised,

    /// <summary>The battery's passport was removed, or its removal has started (finding R08): as gone, 410.</summary>
    Gone,
}

/// <summary>The battery a write names, or why there is none.</summary>
public sealed record WriteTarget(BatteryPack? Pack, WriteRefusal Refusal)
{
    // This type belongs to Battery Pass (Kassem Al Harakeh).
    public string Identifier => Pack?.Values.GetValueOrDefault("uniqueProductIdentifier")?.Value?.GetValue<string>() ?? string.Empty;
}

/// <summary>One saved live value from the change log, as a reader may see it.</summary>
public sealed record LiveHistoryEntry(AttributeDefinition Attribute, JsonNode Value, DateTime MeasuredAtUtc, DateTime SavedAtUtc, string Source)
{
    // Designed and written by Kassem Al-Harakeh.
    /// <summary>A temperature typed in #87 before the owner's decision of 7 Dec 2026: an old reading, kept in the history.</summary>
    public bool IsOldTemperatureReading =>
        Attribute.Property == AttributeCatalog.TemperatureInformation && BatteryPassWeb.Dpp.Assembly.TemperatureInformation.IsOldReading(Value);

    /// <summary>The value's name as the history shows it: "Old temperature reading" for such a reading.</summary>
    public string Name => IsOldTemperatureReading ? BatteryPassWeb.Dpp.Assembly.TemperatureInformation.OldReadingLabel : BatteryPassWeb.Dpp.Catalog.AttributeCatalog.ApiName(Attribute);

    /// <summary>The value's unit as the history shows it: °C for an old temperature reading (#87's own unit is minutes now).</summary>
    public string? Unit => IsOldTemperatureReading ? "°C" : Attribute.Unit;
}

/// <summary>A batch a new battery can be made in, and the economic operators that can place it on the market.</summary>
public sealed record CreationChoices(IReadOnlyList<BatchChoice> Batches, IReadOnlyList<EconomicOperator> Operators);

/// <summary>
/// The external API's writing side (decision 29, step 3c-2), on the same services as the team's pages: creating a
/// battery (<see cref="PackCreationService"/>), publishing (<see cref="PublicationService"/>) and the live values
/// (<see cref="SavePipeline"/>). Who may change what is the pipeline's rule (design 6.1, J-10); this class only finds the
/// battery and keeps the live-value call to the live values. Their history is read from the pipeline's change log.
/// </summary>
public sealed class BatteryApi(
    DppStore store,
    SavePipeline pipeline,
    PackCreationService creation,
    PublicationService publication,
    BatteryPages batteries,
    ClusterRepository clusters,
    ApplicationAuditService audit,
    TimeProvider clock,
    Identifiers.BatteryIdPool? pool = null)
{
    /* Battery Pass - Kassem Al-Harakeh */
    private readonly DemoBoundary demo = new(store, clusters);

    /// <summary>Decision 127: whether the software versions are shown; hidden, the answers leave softwareVersion out.</summary>
    public SoftwareVersionsSwitch SoftwareVersions => creation.SoftwareVersions;

    /// <summary>The source stored with values a battery system sends through the API ("battery system" on the pages).</summary>
    public const string FeedSource = "feed";

    /// <summary>The source stored with values the API sends when it creates a battery.</summary>
    public const string ApiSource = "api";

    /// <summary>
    /// The live values (design 7.3): the attributes that change in place and that a battery system feeds, from the
    /// catalogue. Today #63, #83 and the histograms E21 and E22 (package HI); E1–E4 are no longer kept and #87 shows E21 (decision 120).
    /// </summary>
    public static IReadOnlyList<AttributeDefinition> LiveSet { get; } = AttributeCatalog.All
        .Where(attribute => attribute.Change == ChangeRule.Live && attribute.Editors.HasFlag(AttributeEditors.BatterySystemFeed))
        .ToArray();

    /// <summary>How far ahead of the app's clock a measurement time may be, for clocks slightly apart.</summary>
    public static readonly TimeSpan ClockTolerance = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The values the live history lists: the live set, and #87, whose readings typed before the owner's decision of
    /// 7 Dec 2026 stay in the history as old temperature readings (T87 review, 2). Nothing new is saved in #87.
    /// </summary>
    private static readonly IReadOnlyList<AttributeDefinition> HistorySet = [.. LiveSet, AttributeCatalog.ByNumber(87)];

    /// <summary>The longest history one call reads, in hours (one week, as the telemetry history did).</summary>
    public const int MaxHistoryHours = 168;

    /// <summary>"#63, #83, E1, E2, E3, E4, E21 and E22", for messages.</summary>
    public static string LiveSetWords { get; } =
        $"{string.Join(", ", LiveSet.SkipLast(1).Select(attribute => attribute.Label))} and {LiveSet[^1].Label}";

    /// <summary>
    /// The battery a write names: its battery ID (#6), a passport ID (#5) or its serial number, as the reading calls take
    /// them. The team may change any battery, drafts included; any other sender only the published batteries of its own
    /// clusters, and a draft is unknown to it (J-6).
    /// </summary>
    public async Task<WriteTarget> FindAsync(ChangeSender sender, string? id, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        var text = Uri.UnescapeDataString(id?.Trim() ?? string.Empty); // a web-form ID's slashes arrive encoded (%2F) in an address (6d)
        if (text.Length == 0)
        {
            return new WriteTarget(null, WriteRefusal.NotFound);
        }

        // A removed passport's ID, or a battery whose removal has started: gone, before anything is looked up (finding R08).
        if (await store.FindRemovedAsync(text, cancellationToken) is not null)
        {
            return new WriteTarget(null, WriteRefusal.Gone);
        }

        var candidates = new List<BatteryPack>();
        if (await store.FindPackByUniqueProductIdentifierAsync(text, cancellationToken) is { } byIdentifier)
        {
            candidates.Add(byIdentifier);
        }
        else if (await store.GetVersionByPassportIdAsync(text, cancellationToken) is { } version
            && await store.GetAsync<BatteryPack>(version.PackId, cancellationToken) is { } byPassport)
        {
            candidates.Add(byPassport);
        }
        else
        {
            candidates.AddRange(await store.FindPacksBySerialNumberAsync(text, cancellationToken));
        }

        var known = new List<BatteryPack>();
        foreach (var pack in candidates)
        {
            // A demo token knows only batteries inside the demo; any other is as unknown to it (finding R03).
            if (await demo.ReachesAsync(sender, pack, cancellationToken)
                && (sender.Kind == SenderKind.Team || await store.GetActiveVersionAsync(pack.Id, cancellationToken) is not null))
            {
                known.Add(pack);
            }
        }

        // A serial number names the battery whose passport isn't inactive: its new linked passport (step 4c-1, decision 34).
        if (known.Count > 1)
        {
            var current = new List<BatteryPack>();
            foreach (var pack in known)
            {
                if (await store.PassportStatusAsync(pack.Id, cancellationToken) != DppStatuses.Inactive)
                {
                    current.Add(pack);
                }
            }

            known = current;
        }

        // A battery being removed is gone to every write, also when named by its serial number (round four).
        var removing = new List<BatteryPack>();
        foreach (var pack in known)
        {
            if (await store.GetAsync<RemovedPassport>(pack.Id, cancellationToken) is not null)
            {
                removing.Add(pack);
            }
        }

        if (removing.Count > 0 && removing.Count == known.Count)
        {
            return new WriteTarget(null, WriteRefusal.Gone);
        }

        known.RemoveAll(removing.Contains);
        var mine = known.Where(pack => MayChange(sender, pack)).ToArray();
        if (mine.Length == 1 && await demo.WriteProblemAsync(sender, mine[0], cancellationToken) is not null)
        {
            return new WriteTarget(mine[0], WriteRefusal.NotAuthorised); // finding R20: the battery is known, the change refused
        }

        return mine.Length switch
        {
            1 => new WriteTarget(mine[0], WriteRefusal.None),
            > 1 => new WriteTarget(null, WriteRefusal.Ambiguous),
            _ => new WriteTarget(null, known.Count > 0 ? WriteRefusal.NotYours : WriteRefusal.NotFound),
        };
    }

    /// <summary>
    /// Saves live values measured at one moment, through the save pipeline (design 6.2): each key is judged on its own
    /// and a refused key doesn't block the others (J-12). A key outside the live set is refused here, whoever sends it:
    /// static values change on the team's pages and, from step 5, by upload.
    /// </summary>
    public async Task<SaveResult> WriteLiveValuesAsync(
        ChangeSender sender,
        BatteryPack pack,
        IReadOnlyDictionary<string, JsonNode?> values,
        DateTime? measuredAtUtc,
        bool preview,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        ArgumentNullException.ThrowIfNull(pack);
        ArgumentNullException.ThrowIfNull(values);
        // #87 goes on to the save pipeline, which refuses it with its own reason (package T87).
        var notLive = values.Keys
            .Where(key => AttributeCatalog.FindByProperty(key) is { } attribute && !LiveSet.Contains(attribute) && attribute.Property != AttributeCatalog.TemperatureInformation)
            .ToHashSet(StringComparer.Ordinal);
        var live = values.Where(entry => !notLive.Contains(entry.Key)).ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        var saved = live.Count == 0
            ? new SaveResult(true, false, [])
            : await pipeline.SaveAsync(sender, new ChangeSet(TargetKind.Pack, pack.Id, live, FeedSource, measuredAtUtc), preview, cancellationToken);
        var results = saved.Keys.ToDictionary(result => result.Key, StringComparer.Ordinal);
        var keys = values.Keys
            .Select(key => notLive.Contains(key)
                ? new KeyResult(key, KeyOutcome.Rejected, $"{AttributeCatalog.FindByProperty(key)!.Label} is not a live value; this call takes {LiveSetWords}")
                : results[key])
            .ToArray();
        return saved with { Keys = keys };
    }

    /// <summary>
    /// The live values saved for a battery since a moment, newest measurement first, as the reader may see them: the one
    /// rule (<see cref="AudienceRules.MaySee"/>) for the battery's published cluster, so a change to who sees what
    /// changes the history too. <paramref name="hours"/> counts back from now, by measurement time. Read from the change
    /// log, which keeps every saved value with its measurement time; an entry written before 3c-2 has none, and its save
    /// time stands in.
    /// </summary>
    public Task<IReadOnlyList<LiveHistoryEntry>> HistoryAsync(Reader reader, string packId, int hours, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentOutOfRangeException.ThrowIfLessThan(hours, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(hours, MaxHistoryHours);
        return ReadAsync(reader, packId, clock.GetUtcNow().UtcDateTime.AddHours(-hours), null, cancellationToken);
    }

    /// <summary>
    /// The detail page's week of live values (redesign R7, the owner's choice "Latest week with data"): the last 7 days
    /// while the battery reported in them; otherwise the 7 days ending at <paramref name="lastReadingUtc"/>, its last
    /// reading (from its stored values: no history scan). One query from the week's start; the same rule of who sees what.
    /// </summary>
    public async Task<(IReadOnlyList<LiveHistoryEntry> Week, DateTime EndUtc)> LatestWeekAsync(Reader reader, string packId, DateTime? lastReadingUtc, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var endUtc = BatteryPassWeb.Dpp.Pages.LiveTrends.WeekEnd(lastReadingUtc, clock.GetUtcNow().UtcDateTime);
        return (await ReadAsync(reader, packId, endUtc.AddHours(-MaxHistoryHours), endUtc, cancellationToken), endUtc);
    }

    /// <summary>
    /// Every reading of the battery's live values the reader may see (the Live values tab, decision 131): the same change
    /// log and the same rule as <see cref="HistoryAsync"/>, from the battery's first reading on.
    /// </summary>
    public Task<IReadOnlyList<LiveHistoryEntry>> AllReadingsAsync(Reader reader, string packId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return ReadAsync(reader, packId, new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc), null, cancellationToken);
    }

    private async Task<IReadOnlyList<LiveHistoryEntry>> ReadAsync(Reader reader, string packId, DateTime sinceUtc, DateTime? untilUtc, CancellationToken cancellationToken)
    {
        reader = await demo.OnAsync(reader, packId, cancellationToken); // finding R03
        var batteryClusters = await store.FindPublishedClusterIdsUsingAsync(packId: packId, cancellationToken: cancellationToken);
        var visible = HistorySet.Where(attribute => AudienceRules.MaySee(reader, attribute, batteryClusters)).ToDictionary(attribute => attribute.Property, StringComparer.Ordinal);
        if (visible.Count == 0)
        {
            return [];
        }

        var entries = new List<LiveHistoryEntry>();
        var events = await audit.ListEntityEventsAsync(SavePipeline.AuditEventType, "dpp-pack", packId, sinceUtc, cancellationToken);
        foreach (var change in events)
        {
            var savedAt = Moment(BsonHelpers.GetString(change, "createdAt")) ?? sinceUtc;
            var keys = change.GetValue("metadata", new BsonDocument()).AsBsonDocument.GetValue("keys", new BsonArray()).AsBsonArray;
            foreach (var key in keys.OfType<BsonDocument>())
            {
                if (key.GetValue("outcome", string.Empty).ToString() is not (nameof(KeyOutcome.Saved) or nameof(KeyOutcome.HistoryOnly))
                    || !visible.TryGetValue(key.GetValue("key", string.Empty).ToString()!, out var attribute)
                    || key.GetValue("value", BsonNull.Value) is not BsonString text
                    || JsonNode.Parse(text.Value) is not { } value)
                {
                    continue;
                }

                var measuredAt = Moment(key.GetValue("generatedAt", BsonNull.Value) is BsonString generated ? generated.Value : null) ?? savedAt;
                if (measuredAt >= sinceUtc && (untilUtc is null || measuredAt <= untilUtc))
                {
                    entries.Add(new LiveHistoryEntry(attribute, value, measuredAt, savedAt, change.GetValue("source", string.Empty).ToString()!));
                }
            }
        }

        return entries.OrderByDescending(entry => entry.MeasuredAtUtc).ThenByDescending(entry => entry.SavedAtUtc).ToArray();
    }

    /// <summary>True when a measurement time lies ahead of the app's clock by more than <see cref="ClockTolerance"/>.</summary>
    public bool InTheFuture(DateTime measuredAtUtc) => measuredAtUtc.ToUniversalTime() > clock.GetUtcNow().UtcDateTime + ClockTolerance;

    /// <summary>The batches and economic operators a new battery can name, as the team's New battery page offers them.</summary>
    public async Task<CreationChoices> ChoicesAsync(CancellationToken cancellationToken = default)
    {
        var page = await batteries.NewAsync(cancellationToken: cancellationToken);
        return new CreationChoices(page.Batches, page.Operators);
    }

    /// <summary>
    /// Creates a draft battery (design 7.1), for the team only: the same rules as the New battery page. The cluster is
    /// optional but must exist. The software version is named by its number (package SV1); left out, the model's only
    /// version is used, and with none or several the call is refused.
    /// </summary>
    public async Task<PackCreationResult> CreateAsync(
        ChangeSender sender,
        string? batchId,
        string? operatorId,
        string? clusterId,
        IReadOnlyDictionary<string, JsonNode?> values,
        string? softwareVersion = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        ArgumentNullException.ThrowIfNull(values);
        if (sender.Kind != SenderKind.Team)
        {
            return Problem("only the team creates batteries");
        }

        if (string.IsNullOrWhiteSpace(batchId) || string.IsNullOrWhiteSpace(operatorId))
        {
            return Problem("batchId and operatorId are required; GET batches and GET operators list them");
        }

        var cluster = string.IsNullOrWhiteSpace(clusterId) ? null : ClusterRepository.NormalizeClusterId(clusterId);
        if (cluster is not null && (await clusters.GetClusterByIdAsync(cluster, cancellationToken) is not { } found
            || (sender.DemoOnly && !ClusterRepository.IsDemo(found)))) // to a demo token a real cluster is as unknown (finding R03)
        {
            return Problem($"cluster {cluster} doesn't exist; name a registered cluster or none");
        }

        var (versionId, versionProblem) = await SoftwareVersionIdAsync(sender, batchId.Trim(), softwareVersion, cancellationToken);
        if (versionProblem is not null)
        {
            return Problem(versionProblem);
        }

        return await creation.CreateAsync(sender, new NewPack(batchId.Trim(), operatorId.Trim(), cluster, values, ApiSource, FromPool: pool is not null, SoftwareVersionId: versionId), cancellationToken);

        static PackCreationResult Problem(string problem) => new(null, [], problem);
    }

    /// <summary>
    /// The version a create call names by its number, among the batch's model's versions; left out, the model's only one.
    /// An unknown batch is left to the creation's own refusal, and so is a real batch to a demo-only token: it learns
    /// nothing of the model's versions and gets the answer of a batch it can't see (finding R03).
    /// </summary>
    private async Task<(string? Id, string? Problem)> SoftwareVersionIdAsync(ChangeSender sender, string batchId, string? number, CancellationToken cancellationToken)
    {
        // Decision 127: with the versions hidden, softwareVersion is never asked for nor refused; the battery gets its model's.
        if (creation.SoftwareVersions.IsOff
            || await store.GetAsync<ProductionBatch>(batchId, cancellationToken) is not { } batch
            || await store.GetAsync<BatteryModel>(batch.ModelId, cancellationToken) is not { } model
            || (sender.DemoOnly && !(batch.IsDemo && model.IsDemo)))
        {
            return (null, null);
        }

        var versions = await store.ListSoftwareVersionsAsync(model.Id, cancellationToken);
        var numbers = string.Join(", ", versions.Select(version => version.Number));
        if (string.IsNullOrWhiteSpace(number))
        {
            return versions.Count == 1
                ? (versions[0].Id, null)
                : (null, versions.Count == 0
                    ? $"softwareVersion is required, but model {model.Name} has no software version yet; the team adds one on the model's page"
                    : $"softwareVersion is required: model {model.Name} has {numbers}");
        }

        return versions.FirstOrDefault(version => string.Equals(version.Number, number.Trim(), StringComparison.OrdinalIgnoreCase)) is { } found
            ? (found.Id, null)
            : (null, versions.Count == 0
                ? $"model {model.Name} has no software version {number.Trim()}; it has none yet"
                : $"model {model.Name} has no software version {number.Trim()}; it has {numbers}");
    }

    /// <summary>Publishes the battery's passport, or a new version of it (design 7.1, 7.2); the team only.</summary>
    public Task<PublicationResult> PublishAsync(ChangeSender sender, BatteryPack pack, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pack);
        return publication.PublishAsync(sender, pack.Id, cancellationToken);
    }

    /// <summary>The team changes every battery; a cluster admin or feed only those of its clusters, as the save pipeline checks again.</summary>
    private static bool MayChange(ChangeSender sender, BatteryPack pack) =>
        sender.Kind == SenderKind.Team || (pack.ClusterId is not null && sender.ClusterIds.Contains(pack.ClusterId));

    private static DateTime? Moment(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var moment) ? moment.UtcDateTime : null;
}
