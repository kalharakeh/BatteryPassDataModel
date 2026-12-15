// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Access;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;
using BatteryPassWeb.Services;
using MongoDB.Bson;
using System.Text.Json.Nodes;

namespace BatteryPassWeb.Dpp.Pages;

/// <summary>A registered cluster a battery can belong to.</summary>
/// <param name="IsDemo">A demo customer (round two D): a battery with a real ID can't go there.</param>
public sealed record ClusterChoice(string Id, string Name, bool IsDemo = false);

/// <summary>One battery in the list: what it is, where it belongs and how far its passport is.</summary>
public sealed record BatteryRow(
    string PackId,
    string SerialNumber,
    string Identifier,
    string FamilyName,
    string ModelName,
    string BatchLabel,
    string? ClusterId,
    string ClusterLabel,
    PassportVersion? Active)
{
    // Original work of Kassem Al-Harakeh.
    /// <summary>The newest version, whatever its status: the active one, or an inactive one (step 4c); null for a draft.</summary>
    public PassportVersion? Latest { get; init; }

    public bool IsDraft => Active is null && Latest is null;

    /// <summary>The passport's DPP status (#2), or "draft".</summary>
    public string StatusName => (Active ?? Latest)?.DppStatus ?? "draft";

    /// <summary>The battery status (#22), shown as a badge only to its readers (redesign R3); null before it has one.</summary>
    public string? BatteryStatus { get; init; }

    /// <summary>The pack whose passport this one replaces (design 7.5); null for a battery placed on the market new.</summary>
    public string? SuccessorOf { get; init; }

    /// <summary>Whether the battery is inside the demo (<see cref="DemoScope.Inside"/>), from the stored records, so lists keep demo readers inside it (finding R03).</summary>
    public bool IsDemo { get; init; }

    /// <summary>A saved change waits for its published passport: the battery's stored marker (round three, 1).</summary>
    public bool ChangesWaiting { get; init; }

    /// <summary>The battery's EU registry registration as recorded by the team (finding R02); null until then.</summary>
    public RegistryRecord? Registry { get; init; }

    /// <summary>A published real battery the team hasn't recorded in the EU registry yet (finding R02).</summary>
    public bool NotInTheRegistry => BatteryPages.InRegistryScope(Active is not null, IsDemo, Identifier) && Registry is null;
}

public sealed record BatteriesPage(IReadOnlyList<BatteryRow> Rows, string Query, int Total)
{
    /* Battery Pass - Kassem Al-Harakeh */
    /// <summary>The one-row-per-battery lists only: the batteries before the search, so a filter keeps its choices (finding U10).</summary>
    public IReadOnlyList<BatteryRow> All { get; init; } = [];

    /// <summary>The page's filters and the rows of the page shown (finding U10); null where a page doesn't filter.</summary>
    public BatteryFiltering? Filtering { get; init; }

    /// <summary>The team's list only: published batteries whose saved changes their public passport doesn't show yet (round two, A2).</summary>
    public IReadOnlyList<BatteryRow> Waiting { get; init; } = [];

    /// <summary>The team's list only: how many published real batteries aren't recorded in the EU registry yet (finding R02).</summary>
    public int NotInTheRegistry { get; init; }

    /// <summary>The list shows only those batteries ("?registry=missing").</summary>
    public bool OnlyNotInTheRegistry { get; init; }

    /// <summary>The team's list only: how many files the EU upload takes for those batteries (50 each; none when no battery can go in one).</summary>
    public int RegistrationFiles { get; init; }

    /// <summary>The team's list only: how many of them can't go in the file because their battery ID isn't an https address.</summary>
    public int RegistrationSkipped { get; init; }
}

/// <summary>The "EU registry" section of a published real battery's page (finding R02): the record, and where the form posts.</summary>
public sealed record RegistryCardView(string Action, RegistryRecord? Record, string Today);

/// <summary>A batch a new battery can be made in, named by its family, model, year and site.</summary>
/// <summary>One choice in a draft's "Change the batch" or "Change the economic operator" window (finding U17).</summary>
public sealed record DraftChoice(string Id, string Label);

public sealed record BatchChoice(string BatchId, string FamilyName, string ModelName, int Year, string SiteName)
{
    // Original work of Kassem Al-Harakeh.
    public string Label => $"{ModelName} · {Year} · {SiteName}";

    /// <summary>The batch's model, so the create page offers that model's released IDs (6d).</summary>
    public string ModelId { get; init; } = string.Empty;

    /// <summary>Whether the stored batch and its model are demo data, so a demo token lists only those batches (finding R03).</summary>
    public bool IsDemo { get; init; }
}

/// <summary>One software version the "new battery" page offers (package SV1).</summary>
public sealed record SoftwareVersionChoice(string Id, string ModelId, string Number);

/// <summary>The form for a new battery: where it comes from, and its own values as typed.</summary>
public sealed record NewBatteryPage(
    IReadOnlyList<BatchChoice> Batches,
    IReadOnlyList<EconomicOperator> Operators,
    IReadOnlyList<ClusterChoice> Clusters,
    RecordEditorView Values,
    string? BatchId,
    string? OperatorId,
    string? ClusterId,
    bool LinksConfigured)
{
    // Part of Battery Pass, by Kassem Al-Harakeh.
    /// <summary>The released IDs a new battery may take (6d); the page offers its batch's model's first, then any model's.</summary>
    public IReadOnlyList<Identifiers.ReleasedBatteryId> AvailableIds { get; init; } = [];

    /// <summary>True when batteries are created by picking a released ID (the app); false on a rig without the pool.</summary>
    public bool Picks { get; init; }

    public IReadOnlyDictionary<string, string> ModelNames { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Package SV1: every model's software versions, newest first, for the required picker.</summary>
    public IReadOnlyList<SoftwareVersionChoice> SoftwareVersions { get; init; } = [];

    /// <summary>The software version chosen (as typed after a refusal), or the chosen batch's model's only one.</summary>
    public string? SoftwareVersionId { get; init; }

    /// <summary>False while the software versions are hidden (decision 127): the page has no picker.</summary>
    public bool ShowsSoftwareVersions { get; init; } = true;

    /// <summary>The serial number format of each model that has one (decision 81): for a batch, the form offers only the serials that fit its model's.</summary>
    public IReadOnlyDictionary<string, string> ModelFormats { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The serial number picked before a refused create, so the page keeps it.</summary>
    public string? PickedSerial { get; init; }
}

/// <summary>Values the passport still needs, grouped by the record that holds them, with a link to its editor.</summary>
/// <param name="Reasons">Why a value is needed when only the model's answer makes it so, by attribute number (R01).</param>
public sealed record MissingGroup(string Record, string Href, IReadOnlyList<AttributeDefinition> Attributes, IReadOnlyDictionary<int, string>? Reasons = null)
{
    // K. Al-Harakeh / Battery Pass
    /// <summary>"#82 Expected lifetime … (needed because this model is made for cycling use)".</summary>
    public string Line(AttributeDefinition attribute)
    {
        ArgumentNullException.ThrowIfNull(attribute);
        return Reasons?.GetValueOrDefault(attribute.Number) is { } reason
            ? $"{attribute.Label} {attribute.Name} ({reason})"
            : $"{attribute.Label} {attribute.Name}";
    }
}

/// <summary>An uploaded file the passport uses, and whether its bytes still match the SHA-256 taken at upload.</summary>
public sealed record FileCheck(DppDocument Document, string Owner, bool Unchanged);

/// <summary>Where the battery's passport stands: published or not, what blocks it, what is needed later, and its files.</summary>
public sealed record PublicationView(
    PassportVersion? Active,
    PassportVersion? Latest,
    IReadOnlyList<MissingGroup> Missing,
    IReadOnlyList<string> Problems,
    IReadOnlyList<AttributeDefinition> NeededLater,
    IReadOnlyList<FileCheck> Files,
    IReadOnlyList<string>? Notes = null)
{
    // Author: Kassem Al-Harakeh.
    /// <summary>Where the model's three questions are answered, while they aren't (R01); null once they are.</summary>
    public string? QuestionsHref { get; init; }

    /// <summary>The model's name, for the line that asks for its answers.</summary>
    public string? ModelName { get; init; }

    /// <summary>Saved changes the public passport doesn't show yet, and what holds them back (round two, A2); null when none.</summary>
    public WaitingChange? Waiting { get; init; }

    public bool IsPublished => Latest is not null;

    /// <summary>Published once and no longer active: inactive, invalid or marked for deletion (step 4c).</summary>
    public bool NoLongerActive => Active is null && Latest is not null;

    /// <summary>An earlier passport, replaced by a newer one (redesign R7): kept as it was.</summary>
    public bool Replaced => Active is null && Latest?.DppStatus == DppStatuses.Inactive;

    public bool Ready => Missing.Count == 0 && Problems.Count == 0 && QuestionsHref is null;

    public int MissingCount => Missing.Sum(group => group.Attributes.Count);
}

/// <summary>A row of the home search (review 2 of N1, point 5): the battery, and whether the text is part of its IDs.</summary>
public sealed record SearchRow(BatteryRow Row, bool Matches);

/// <summary>The team's "Passport status" card (S5): the passport's DPP status, its mark, whether the battery is waste.</summary>
/// <param name="Status">The DPP status (#2) of the passport's newest version; null for a draft.</param>
/// <param name="BatteryName">The battery's serial number, which the confirm step names.</param>
/// <param name="BySurveillance">The window as market surveillance has it on the detail page: "invalid" only.</param>
public sealed record PassportMarkView(string? Status, PassportMark? Mark, bool Waste, string Action, string? BatteryName = null, bool BySurveillance = false)
{
    // Original work of Kassem Al-Harakeh.
    public bool Active => Status == DppStatuses.Active;

    public bool Marked => Status is DppStatuses.Invalid or DppStatuses.MarkedForDeletion;
}

/// <summary>One published version of the passport and whether its signature still holds.</summary>
public sealed record VersionRow(PassportVersion Version, BatteryPassWeb.Dpp.Signing.SignatureCheck Signature)
{
    /* Battery Pass - Kassem Al-Harakeh */
    /// <summary>The data matches the signature and the key is one the app trusts (finding R23).</summary>
    public bool SignatureHolds => Signature.Holds;
}

/// <summary>Everything the battery page shows.</summary>
public sealed record BatteryPage(
    BatteryPack Pack,
    PassportSources Sources,
    BatteryFamily Family,
    string SerialNumber,
    string Identifier,
    string ClusterLabel,
    IReadOnlyList<ClusterChoice> Clusters,
    RecordEditorView Values,
    RecordEditorView Live,
    PublicationView Publication,
    IReadOnlyList<VersionRow> Versions,
    IReadOnlyList<DppDocument> AccidentReports,
    RemovalView Removal)
{
    // Part of Battery Pass, by Kassem Al-Harakeh.
    public string BatchLabel => $"{Sources.Batch.Year} · {Sources.Site.Name}";

    /// <summary>The battery status card (step 4b), shared with the cluster admin's page.</summary>
    public StatusCardView? Status { get; init; }

    /// <summary>The receiving cluster's name while a hand-over waits for its answer (step 4d); null otherwise.</summary>
    public string? HandOverTo { get; init; }

    /// <summary>
    /// Finding R08: what "Remove the passport" takes (this passport and its earlier ones), for a passport marked for
    /// deletion; null otherwise.
    /// </summary>
    public RemovalPlan? RemovePassport { get; init; }

    /// <summary>Why a passport marked for deletion can't be removed yet (an earlier one still active); null otherwise.</summary>
    public string? RemovePassportProblem { get; init; }

    /// <summary>Finding R08: a removal of this battery started and stopped half way; the page offers "Finish removing".</summary>
    public bool RemovalStarted { get; init; }

    /// <summary>Where "Remove the passport" and "Finish removing" post.</summary>
    public string RemovePassportAction => $"{BatteryPages.BatteryHref(Pack.Id)}/remove-passport";

    /// <summary>The "EU registry" section (finding R02), for a published real battery only; null for drafts and demo batteries.</summary>
    public RegistryCardView? Registry { get; init; }

    /// <summary>R06: a soft hint under the values when #13 says "None" or is empty; null otherwise. It blocks nothing.</summary>
    public string? ServiceProviderHint { get; init; }

    /// <summary>False while the software versions are hidden (decision 127): no "Software version" fact.</summary>
    public bool ShowsSoftwareVersion { get; init; } = true;

    /// <summary>Whether the battery's EU view passes the EU's checks, and what it lacks (decision 94, package R2); null when it can't be read.</summary>
    public BatteryPassWeb.Dpp.EuView.EuViewCheck? EuView { get; init; }

    /// <summary>The "Upload a file" section (step 5c); the controller adds it, never to a read-only page.</summary>
    public UploadCardView? Upload { get; init; }

    /// <summary>The overview's tiles: state of charge, cycles, temperature and capacity fade, with their last 7 days (redesign R4).</summary>
    public IReadOnlyList<LiveTile> Tiles { get; init; } = [];

    /// <summary>The battery's passports, oldest first, when it was placed on the market again (redesign R6); empty otherwise.</summary>
    public IReadOnlyList<ChainLink> Chain { get; init; } = [];

    /// <summary>
    /// A draft's batches to change to (finding U17): those of its own model; empty once published, and for a new
    /// passport's draft, which keeps its battery's batch (decision 34).
    /// </summary>
    public IReadOnlyList<DraftChoice> BatchChoices { get; init; } = [];

    /// <summary>A draft's economic operators to change to (finding U17), as the create page lists them; empty once published.</summary>
    public IReadOnlyList<DraftChoice> OperatorChoices { get; init; } = [];

    /// <summary>The team's "Passport status" card (mock-up S5, step 4c-2): invalid, marked for deletion, and their undo.</summary>
    public PassportMarkView Marks => new(
        Publication.Active is not null ? DppStatuses.Active : Publication.Latest?.DppStatus,
        Pack.Mark,
        StatusChangeService.CurrentStatus(Pack) == "waste",
        $"{BatteryPages.BatteryHref(Pack.Id)}/mark",
        SerialNumber);

    /// <summary>The cards this page shares with the cluster admin's battery page (step 4a).</summary>
    public BatteryCards Cards => new(
        Pack,
        BatteryPages.BatteryHref(Pack.Id),
        Live,
        AccidentReports,
        Versions,
        Values.Languages,
        ForTeam: true,
        FamilySections.Href(Sources.Model.FamilyId, Sources.Model.Id, FamilySections.Modules),
        !string.IsNullOrWhiteSpace(Sources.Model.ModuleDescription),
        FrozenAs: Publication.NoLongerActive ? Publication.Latest!.DppStatus : null,
        NewPassportHref: Status?.Succession is { Linked: true } next ? next.NewPassportLink : null);

    /// <summary>The passport values editor as the page shows it: read-only, with the reason, once nothing changes (redesign R1).</summary>
    public RecordEditorView Editor => Cards.FrozenNote is { } note ? Values with { FrozenNote = note } : Values;

    /// <summary>
    /// U13: once the passport is published the battery's own values are few (#13; the others are fixed and shown at the
    /// top), so they sit in the overview instead of a section of their own. A values save then comes back to the overview.
    /// </summary>
    public bool ValuesInTheOverview => Publication.IsPublished;

    /// <summary>What the overview asks the team to do: the missing values by group, the problems, and publishing once ready.</summary>
    public int NeedsYou => Publication.Missing.Count + Publication.Problems.Count + (Publication.QuestionsHref is null ? 0 : 1)
        + (!Publication.IsPublished && Publication.Ready ? 1 : 0);

    /// <summary>The header's thumbnail: the model's own picture, else its family's; null when neither has one (redesign R4).</summary>
    public string? PictureHref => BatteryPages.PictureHref(Sources.Model, Family);

    /// <summary>The page's side menu (redesign R4, option B): every card, in the order of the work, with a hint or a count.</summary>
    public IReadOnlyList<BatterySection> Sections
    {
        get
        {
            // W06: a draft's count of missing values is in its overview only; the menu says where it stands in words.
            var sections = new List<BatterySection>
            {
                new(BatterySections.Overview, "Overview", "overview", !Publication.IsPublished
                    ? Publication.Ready ? "Ready to publish" : "Not ready to publish"
                    : NeedsYou == 0 ? "Nothing needs you" : $"{Words.Count(NeedsYou, "thing")} to do"),
            };
            if (!ValuesInTheOverview)
            {
                sections.Add(new("values", "Passport values", "values", Editor.Missing > 0 ? "To fill in" : Editor.QuestionsUnanswered ? "Model questions to answer" : "All filled in"));
            }

            if (Status is { } status)
            {
                sections.Add(new("status", "Status", "swap", BatterySections.StatusHint(status)));
            }

            sections.Add(new("live", "Live values", "live", BatterySections.LiveHint(Pack, Live)));
            if (Upload is { } upload)
            {
                sections.Add(new("upload", "Upload a file", "upload", upload.Hint)); // step 5c, mock-up B1
            }

            sections.Add(new("accidents", "Accident reports", "accident", Count: AccidentReports.Count));
            sections.Add(new("modules", "Modules", "modules", Count: Pack.Modules.Count));
            sections.Add(new("versions", "Versions", "versions", Count: Versions.Count));
            if (Registry is { } registry)
            {
                sections.Add(new("registry", "EU registry", "globe", registry.Record is null ? "Not recorded yet" : "Registered")); // finding R02
            }

            // No "Passport status" section (redesign R5, owner's item 2): marking opens a window from "More", and a marked
            // passport's reason and Undo are on the header's red line.
            return sections;
        }
    }
}

/// <summary>
/// The team's batteries pages (design 12 and 14, step 2d-2): the list with its search, a new battery, and the battery
/// page with its values, live values, cluster, publication checks, versions and accident reports. Values are saved by
/// <see cref="RecordEditor"/> through the save pipeline; this class loads the pages and makes the changes that aren't
/// passport values (the cluster, publishing, removing a draft).
/// </summary>
public sealed class BatteryPages(
    DppStore store,
    RecordEditor editor,
    PackCreationService creation,
    PublicationService publication,
    DocumentStore documents,
    DppLinks links,
    ClusterRepository clusters,
    ApplicationAuditService audit,
    StatusPages status,
    LiveTrends? trends = null,
    Identifiers.BatteryIdPool? pool = null,
    PassportReader? passports = null,
    PassportRemoval? removal = null,
    TimeProvider? clock = null)
{
    // Part of Battery Pass, by Kassem Al-Harakeh.
    /// <summary>The files found unchanged, by document, file and hash (see <see cref="UnchangedAsync"/>).</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _unchangedFiles = new(StringComparer.Ordinal);

    /// <summary>The app's clock (finding R02, round two): the registry record's day and time.</summary>
    private DateTime Now => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    /// <summary>
    /// Finding R02, round two, and R4b: the one condition for the EU registry section, the list's count, the to-do box and
    /// the EU upload file: a published passport that is active, outside the demo, whose battery ID isn't a test ID. A
    /// battery with a test ID on real product data isn't demo, but it is never registered (decisions 67 and 82).
    /// </summary>
    public static bool InRegistryScope(bool active, bool demo, string? identifier) => active && !demo && !Identifiers.IdentifierForms.IsTest(identifier);

    /// <summary>Why a battery with a test ID can't be recorded in the EU registry (R4b).</summary>
    public const string TestBatteryNotRegistered = "A battery with a test ID is never registered in the EU registry.";

    public const string ClusterChangedEvent = "dpp.pack-cluster-changed";

    /// <summary>The audit entry of an EU registry record or its correction (finding R02).</summary>
    public const string RegistryRecordedEvent = "dpp.registry-recorded";
    public const string ModulesSetEvent = "dpp.pack-modules-set";

    /// <summary>A battery's picture: its model's own (redesign R2), else its family's (decision 20); null when neither has one.</summary>
    public static string? PictureHref(BatteryModel model, BatteryFamily? family)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.PictureFileId is not null
            ? $"/dpp/models/{Uri.EscapeDataString(model.Id)}/picture"
            : family?.PictureFileId is null ? null : $"/dpp/families/{Uri.EscapeDataString(family.Id)}/picture";
    }

    /// <summary>A long ID shortened in the middle for a header ("urn:x-battery-pass:TES…3c043"); the copy button keeps it whole.</summary>
    public static string ShortId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return Identifiers.IdentifierForms.IsWebAddress(id) ? Identifiers.IdentifierForms.Display(id) : id.Length <= 36 ? id : $"{id[..24]}…{id[^8..]}";
    }

    public static string BatteryHref(string packId) => $"/admin/batteries/{Uri.EscapeDataString(packId)}";

    /// <summary>
    /// Every battery, newest model first by name, filtered by <paramref name="query"/>: a passport ID (#5, any version), a
    /// battery ID (#6), a serial number (#11) or a cluster's ID or name, ignoring case; part of one is enough.
    /// </summary>
    /// <summary>Every battery pack, each with its own row: the API's lists, which name every battery ID (redesign R5 leaves them as they are).</summary>
    public async Task<BatteriesPage> ListAsync(string? query, CancellationToken cancellationToken = default)
    {
        var (rows, versions) = await RowsAsync(cancellationToken);
        var wanted = query?.Trim() ?? string.Empty;
        var shown = Sorted(rows.Where(row => wanted.Length == 0 || Matches(row, wanted, versions[row.PackId])));
        return new BatteriesPage(shown, wanted, rows.Count);
    }

    /// <summary>
    /// The batteries a reader's list shows, one row each (redesign R5, owner's item 3): a battery placed on the market
    /// again has a pack per passport with the same serial number, and only the newest one the reader may see is listed.
    /// Searching for an earlier passport's IDs finds the battery's row; its page links the earlier passport.
    /// </summary>
    /// <param name="mayList">The rows this reader may see (every row for the team; the Registry's rule for the others).</param>
    /// <param name="matchClusters">Whether the search finds batteries by their cluster: only for readers who may see clusters (R6).</param>
    public async Task<BatteriesPage> ListOnePerBatteryAsync(string? query, Func<BatteryRow, bool> mayList, bool matchClusters, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mayList);
        var (rows, versions) = await RowsAsync(cancellationToken);
        return OnePerBatteryPage(rows, versions, query, mayList, matchClusters);
    }

    /// <summary>
    /// The home search's rows, from one read (review 2 of N1, point 5): the batteries <paramref name="mayList"/> keeps, one
    /// row each, sorted as the lists are, and for each whether the search text is part of its IDs by the Registry's own
    /// matching (clusters aside), so the exact steps and the near matches need no second read.
    /// </summary>
    public async Task<IReadOnlyList<SearchRow>> SearchRowsAsync(string query, Func<BatteryRow, bool> mayList, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mayList);
        var (rows, versions) = await RowsAsync(cancellationToken);
        var byPack = rows.ToDictionary(row => row.PackId, StringComparer.Ordinal);
        var wanted = query?.Trim() ?? string.Empty;
        return Sorted(OnePerBattery(rows.Where(mayList).ToArray()))
            .Select(row => new SearchRow(row, wanted.Length > 0 && Earlier(row, byPack).Prepend(row).Any(each => Matches(each, wanted, versions[each.PackId], clusters: false))))
            .ToArray();
    }

    private static BatteriesPage OnePerBatteryPage(List<BatteryRow> rows, ILookup<string, PassportVersion> versions, string? query, Func<BatteryRow, bool> mayList, bool matchClusters)
    {
        var batteries = OnePerBattery(rows.Where(mayList).ToArray());
        var byPack = rows.ToDictionary(row => row.PackId, StringComparer.Ordinal);
        var wanted = query?.Trim() ?? string.Empty;
        var shown = Sorted(batteries.Where(row => wanted.Length == 0 || Earlier(row, byPack).Prepend(row).Any(each => Matches(each, wanted, versions[each.PackId], matchClusters))));
        return new BatteriesPage(shown, wanted, batteries.Count) { All = Sorted(batteries) };
    }

    /// <summary>
    /// The team's list (round two, A2): one row per battery, and the published ones whose saved changes wait for what
    /// holds them back, so the team sees them without opening each battery.
    /// </summary>
    /// <remarks>
    /// The waiting line reads each battery's stored marker from the rows the list loads anyway: no call and no passport
    /// per battery (round three, 1). It sits outside the search, so a search never hides a waiting change.
    /// </remarks>
    /// <param name="onlyNotInTheRegistry">Only the published real batteries not recorded in the EU registry yet (finding R02).</param>
    public async Task<BatteriesPage> TeamListAsync(string? query, CancellationToken cancellationToken = default, bool onlyNotInTheRegistry = false)
    {
        var (rows, versions) = await RowsAsync(cancellationToken);
        var page = OnePerBatteryPage(rows, versions, query, row => !onlyNotInTheRegistry || row.NotInTheRegistry, matchClusters: true);
        var registration = RegistrationOf(rows);
        // Every marked battery, not one row per battery: a predecessor still active while its successor is a draft is
        // named too (round four, 5).
        return page with
        {
            Waiting = Sorted(rows.Where(row => row.ChangesWaiting)),
            NotInTheRegistry = rows.Count(row => row.NotInTheRegistry),
            OnlyNotInTheRegistry = onlyNotInTheRegistry,
            RegistrationFiles = EuRegistrationFile.Split(registration.Items).Count,
            RegistrationSkipped = registration.Skipped,
        };
    }

    /// <summary>
    /// The batteries for the EU's registration file (R4a): the published real batteries not recorded in the EU registry
    /// yet (<see cref="BatteryRow.NotInTheRegistry"/>, so never a test battery), sorted as the lists are, each with its
    /// UPI, model and batch as the active version published them. Those whose UPI isn't an https address are counted, not listed.
    /// </summary>
    public async Task<RegistrationBatch> RegistrationItemsAsync(CancellationToken cancellationToken = default) =>
        RegistrationOf((await RowsAsync(cancellationToken)).Rows);

    private static RegistrationBatch RegistrationOf(IEnumerable<BatteryRow> rows)
    {
        var items = new List<RegistrationItem>();
        var skipped = 0;
        foreach (var row in Sorted(rows.Where(row => row.NotInTheRegistry)))
        {
            var item = EuRegistrationFile.ItemOf(row.Active!.StaticCore);
            if (item is null)
            {
                skipped++; // its battery ID isn't an https address: the EU would refuse the whole file
            }
            else if (!Identifiers.IdentifierForms.IsTest(item.UniqueProductIdentifier)) // the ID as published, as well as the battery's own
            {
                items.Add(item);
            }
        }

        return new RegistrationBatch(items, skipped);
    }

    /// <summary>
    /// Records or corrects a published real battery's EU registry registration (finding R02), in the audit log with what
    /// it was before. Null when saved; otherwise why not, in the page's words.
    /// </summary>
    public async Task<string?> RecordRegistryAsync(string who, string packId, string? registeredOn, string? registrationId, CancellationToken cancellationToken = default)
    {
        if (await store.GetAsync<BatteryPack>(packId, cancellationToken) is not { } pack
            || await store.GetActiveVersionAsync(packId, cancellationToken) is null
            || await new DemoBoundary(store, clusters).InsideAsync(pack, cancellationToken))
        {
            return "Only a battery with an active passport, outside the demo, is recorded in the EU registry.";
        }

        if (Identifiers.IdentifierForms.IsTest(Text(pack, "uniqueProductIdentifier")))
        {
            return TestBatteryNotRegistered;
        }

        if (RegisteredDay(registeredOn) is not { } on)
        {
            return DayProblem;
        }

        var id = registrationId?.Trim() ?? string.Empty;
        // An older ID that isn't a URI may stay as it is while the day changes; a changed ID must be one.
        var keptAsItIs = id.Length > 0 && pack.Registry is { } recorded && string.Equals(recorded.RegistrationId, id, StringComparison.Ordinal);
        if (!keptAsItIs && !RegistryIdPaste.IsRegistryId(id))
        {
            return RegistryIdPaste.TypeAnId;
        }

        await SaveRegistryRecordAsync(who, pack, on, id, pasted: false, cancellationToken);
        return null;
    }

    /// <summary>The day a registration happened, as typed (yyyy-MM-dd): today or before; null when it isn't.</summary>
    private string? RegisteredDay(string? registeredOn) =>
        DateOnly.TryParseExact(registeredOn?.Trim(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var on) && on <= DateOnly.FromDateTime(Now)
            ? on.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
            : null;

    public const string DayProblem = "Give the day it was registered: today or a day before.";

    /// <summary>Today's day as the registry forms offer it (the app's clock).</summary>
    public string TodayText => Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Keeps the registration (R02, R4c) and logs it with what it was before: one audit entry per battery.</summary>
    /// <remarks>A paste only sets a battery that still has no record (the update checks); false, and no audit entry, when it has one by then.</remarks>
    private async Task<bool> SaveRegistryRecordAsync(string who, BatteryPack pack, string on, string id, bool pasted, CancellationToken cancellationToken)
    {
        var record = new RegistryRecord
        {
            RegisteredOn = on,
            RegistrationId = id,
            RecordedBy = who,
            RecordedAtUtc = Now,
        };
        if (pasted ? !await store.SetRegistryIfNoneAsync(pack.Id, record, cancellationToken) : !await store.SetRegistryAsync(pack.Id, record, cancellationToken))
        {
            return false;
        }

        var before = pack.Registry;
        var via = pasted ? " (pasted from the dashboard's export)" : string.Empty;
        await audit.AppendApplicationAuditEventAsync(
            RegistryRecordedEvent,
            who,
            "admin",
            "admin-ui",
            before is null
                ? $"Battery {Text(pack, "batterySerialNumber") ?? pack.Id}: recorded in the EU registry on {record.RegisteredOn}, Registry ID {record.RegistrationId}{via}."
                : $"Battery {Text(pack, "batterySerialNumber") ?? pack.Id}: EU registry record corrected to {record.RegisteredOn}, Registry ID {record.RegistrationId} (was {before.RegisteredOn}, ID {before.RegistrationId}){via}.",
            new BsonDocument
            {
                ["registeredOn"] = record.RegisteredOn,
                ["registrationId"] = record.RegistrationId,
                ["pasted"] = pasted,
                ["before"] = before is null ? BsonNull.Value : new BsonDocument { ["registeredOn"] = before.RegisteredOn, ["registrationId"] = before.RegistrationId },
            },
            entityType: "dpp-pack",
            entityId: pack.Id,
            batteryId: Text(pack, "uniqueProductIdentifier") ?? string.Empty,
            cancellationToken: CancellationToken.None);
        return true;
    }

    /// <summary>
    /// Sets the Registry IDs of a pasted export (R4c): each line's UPI is matched to a battery here, and a battery in the
    /// registry's scope with no Registry ID yet gets the line's ID and <paramref name="registeredOn"/>. A line that can't be
    /// used changes nothing and is listed with its reason: a UPI no battery has (another site's included), a test, demo or
    /// unpublished battery, a battery that already has another ID, an ID another battery has, a line that can't be read.
    /// A bad day, no lines or too many change nothing at all. Each ID set has its audit entry.
    /// </summary>
    public async Task<RegistryPasteResult> RecordRegistryIdsAsync(string who, string? pasted, string? registeredOn, CancellationToken cancellationToken = default)
    {
        if (RegisteredDay(registeredOn) is not { } on)
        {
            return new RegistryPasteResult(DayProblem, []);
        }

        var parsed = RegistryIdPaste.Parse(pasted);
        if (parsed.Count == 0)
        {
            return new RegistryPasteResult(RegistryIdPaste.NothingPasted, []);
        }

        if (parsed.Count > RegistryIdPaste.MostLines)
        {
            return new RegistryPasteResult(RegistryIdPaste.TooManyLines, []);
        }

        var (rows, _) = await RowsAsync(cancellationToken);
        var byUpi = new Dictionary<string, BatteryRow>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows.Where(row => row.Identifier.Length > 0))
        {
            // Two rows with one ID can't be told apart by it: the one with an active passport is the battery.
            if (!byUpi.TryGetValue(row.Identifier, out var known) || (known.Active is null && row.Active is not null))
            {
                byUpi[row.Identifier] = row;
            }
        }

        var current = rows.Where(row => row.Registry is not null).ToDictionary(row => row.PackId, row => row.Registry!.RegistrationId, StringComparer.Ordinal);
        var owners = new Dictionary<string, string>(StringComparer.Ordinal); // a Registry ID, and the battery that has it
        foreach (var (packId, id) in current)
        {
            owners.TryAdd(id, packId);
        }

        var lines = new List<RegistryPasteLine>();
        foreach (var line in parsed)
        {
            if (line.Problem is not null)
            {
                lines.Add(new RegistryPasteLine(line.Number, line.Upi ?? string.Empty, line.RegistryId, RegistryPasteOutcome.NotChanged, line.Problem));
                continue;
            }

            var upi = line.Upi!;
            var id = line.RegistryId!;
            RegistryPasteLine Line(RegistryPasteOutcome outcome, string message) => new(line.Number, upi, id, outcome, message);
            // A bare item ("UN778474481-VPC8C05-00001") is read as this site's own battery ID; another site's address never is.
            var row = byUpi.GetValueOrDefault(upi)
                ?? (Identifiers.IdentifierForms.IsItem(upi) ? byUpi.Values.FirstOrDefault(each => string.Equals(Identifiers.IdentifierForms.Short(each.Identifier), upi, StringComparison.OrdinalIgnoreCase)) : null);
            if (row is null)
            {
                lines.Add(Line(RegistryPasteOutcome.NotChanged, "No battery has this UPI."));
            }
            else if (row.IsDemo)
            {
                lines.Add(Line(RegistryPasteOutcome.NotChanged, RegistryIdPaste.DemoBattery));
            }
            else if (Identifiers.IdentifierForms.IsTest(row.Identifier))
            {
                lines.Add(Line(RegistryPasteOutcome.NotChanged, TestBatteryNotRegistered));
            }
            else if (row.Active is null)
            {
                lines.Add(Line(RegistryPasteOutcome.NotChanged, RegistryIdPaste.NoActivePassport));
            }
            else if (current.TryGetValue(row.PackId, out var has))
            {
                lines.Add(string.Equals(has, id, StringComparison.Ordinal)
                    ? Line(RegistryPasteOutcome.Unchanged, "Already recorded with this ID. Nothing changed.")
                    : Line(RegistryPasteOutcome.NotChanged, $"Already recorded with another ID ({has}). Nothing changed; correct it on the battery's page."));
            }
            else if (owners.ContainsKey(id))
            {
                lines.Add(Line(RegistryPasteOutcome.NotChanged, RegistryIdPaste.IdOnAnotherBattery));
            }
            else if (await store.GetAsync<BatteryPack>(row.PackId, cancellationToken) is not { } pack)
            {
                lines.Add(Line(RegistryPasteOutcome.NotChanged, "This battery was removed a moment ago. Nothing changed."));
            }
            else if (pack.Registry is not null || !await SaveRegistryRecordAsync(who, pack, on, id, pasted: true, cancellationToken))
            {
                lines.Add(Line(RegistryPasteOutcome.Unchanged, RegistryIdPaste.RecordedAMomentAgo));
            }
            else
            {
                current[row.PackId] = id;
                owners[id] = row.PackId;
                lines.Add(Line(RegistryPasteOutcome.Set, $"Registry ID set for battery {row.SerialNumber}."));
            }
        }

        return new RegistryPasteResult(null, lines);
    }

    /// <summary>
    /// The rows left when each battery keeps only its newest pack among them: a row goes when another of the rows replaces
    /// it. A newer pack the reader may not see (a draft, for the Registry) leaves the one they see in place.
    /// </summary>
    public static IReadOnlyList<BatteryRow> OnePerBattery(IReadOnlyList<BatteryRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var replaced = rows.Select(row => row.SuccessorOf).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return rows.Where(row => !replaced.Contains(row.PackId)).ToArray();
    }

    /// <summary>The packs a row's pack replaces, newest first (a chain, guarded against loops).</summary>
    private static IEnumerable<BatteryRow> Earlier(BatteryRow row, IReadOnlyDictionary<string, BatteryRow> byPack)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal) { row.PackId };
        for (var at = row.SuccessorOf; at is not null && seen.Add(at) && byPack.TryGetValue(at, out var earlier); at = earlier.SuccessorOf)
        {
            yield return earlier;
        }
    }

    private static BatteryRow[] Sorted(IEnumerable<BatteryRow> rows) => rows
        .OrderBy(row => row.FamilyName, StringComparer.OrdinalIgnoreCase)
        .ThenBy(row => row.ModelName, StringComparer.OrdinalIgnoreCase)
        .ThenBy(row => row.SerialNumber, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    private async Task<(List<BatteryRow> Rows, ILookup<string, PassportVersion> Versions)> RowsAsync(CancellationToken cancellationToken)
    {
        var packs = await store.ListAsync<BatteryPack>(cancellationToken);
        var batches = (await store.ListAsync<ProductionBatch>(cancellationToken)).ToDictionary(batch => batch.Id, StringComparer.Ordinal);
        var models = (await store.ListAsync<BatteryModel>(cancellationToken)).ToDictionary(model => model.Id, StringComparer.Ordinal);
        var families = (await store.ListAsync<BatteryFamily>(cancellationToken)).ToDictionary(family => family.Id, StringComparer.Ordinal);
        var sites = (await store.ListAsync<ManufacturingSite>(cancellationToken)).ToDictionary(site => site.Id, StringComparer.Ordinal);
        var clusterNames = (await ClustersAsync(cancellationToken)).ToDictionary(cluster => cluster.Id, cluster => cluster.Name, StringComparer.OrdinalIgnoreCase);
        var versions = (await store.ListAsync<PassportVersion>(cancellationToken)).ToLookup(version => version.PackId, StringComparer.Ordinal);
        var operators = (await store.ListAsync<EconomicOperator>(cancellationToken)).ToDictionary(item => item.Id, StringComparer.Ordinal);
        var demoClusters = await clusters.DemoClusterIdsAsync(cancellationToken);

        var rows = new List<BatteryRow>();
        foreach (var pack in packs)
        {
            var batch = batches.GetValueOrDefault(pack.BatchId);
            var model = batch is null ? null : models.GetValueOrDefault(batch.ModelId);
            var family = model is null ? null : families.GetValueOrDefault(model.FamilyId);
            var site = batch is null ? null : sites.GetValueOrDefault(batch.SiteId);
            var active = versions[pack.Id].Where(version => version.DppStatus == DppStatuses.Active).MaxBy(version => version.Number);
            rows.Add(new BatteryRow(
                pack.Id,
                Text(pack, "batterySerialNumber") ?? pack.Id,
                Text(pack, "uniqueProductIdentifier") ?? string.Empty,
                family?.Name ?? "Unknown family",
                model?.Name ?? "Unknown model",
                batch is null ? "Unknown batch" : $"{batch.Year} · {site?.Name ?? batch.SiteId}",
                pack.ClusterId,
                ClusterLabel(pack.ClusterId, clusterNames),
                active)
            {
                Latest = versions[pack.Id].MaxBy(version => version.Number),
                BatteryStatus = StatusChangeService.CurrentStatus(pack),
                SuccessorOf = pack.SuccessorOf,
                IsDemo = DemoScope.Inside(pack, batch, model, operators.GetValueOrDefault(pack.OperatorId), pack.ClusterId is null || demoClusters.Contains(pack.ClusterId)),
                ChangesWaiting = active is not null && pack.ChangesWaitingSinceUtc is not null,
                Registry = pack.Registry,
            });
        }

        return (rows, versions);
    }

    /// <summary>The API help's example battery: a published demo battery's ID, or none. The help is open to everyone, so it
    /// never shows a real battery's ID (product owner, 30 Oct 2026).</summary>
    public async Task<string> ExampleBatteryIdAsync(CancellationToken cancellationToken = default)
    {
        // Only a battery inside the demo (finding R03): a demo-ID battery on real product data or in a real cluster is real.
        return (await ListAsync(null, cancellationToken)).Rows
            .Where(row => row.IsDemo && row.Active is not null)
            .Select(row => row.Identifier)
            .Where(identifier => identifier.Length > 0)
            .Order(StringComparer.Ordinal)
            .FirstOrDefault() ?? string.Empty;
    }

    /// <summary>True when the search text is part of the battery's passport IDs, battery ID, serial number or cluster.</summary>
    /// <param name="clusters">Whether the cluster counts: false for a reader who may not see clusters (redesign R6), or a
    /// search by a customer's name would tell them which batteries are that customer's.</param>
    public static bool Matches(BatteryRow row, string query, IEnumerable<PassportVersion> versions, bool clusters = true)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(versions);
        bool Has(string? text) => text is not null && text.Contains(query, StringComparison.OrdinalIgnoreCase);
        return Has(row.SerialNumber)
            || Has(row.Identifier)
            || (clusters && Has(row.ClusterId))
            || (clusters && row.ClusterId is not null && Has(row.ClusterLabel))
            || versions.Any(version => Has(version.DigitalProductPassportId));
    }

    /// <summary>The new-battery form; with <paramref name="post"/>, as typed, with the refused values marked.</summary>
    public async Task<NewBatteryPage> NewAsync(
        string? batchId = null,
        string? operatorId = null,
        string? clusterId = null,
        EditorState? state = null,
        CancellationToken cancellationToken = default,
        string? softwareVersionId = null)
    {
        var batches = await store.ListAsync<ProductionBatch>(cancellationToken);
        var models = (await store.ListAsync<BatteryModel>(cancellationToken)).ToDictionary(model => model.Id, StringComparer.Ordinal);
        var families = (await store.ListAsync<BatteryFamily>(cancellationToken)).ToDictionary(family => family.Id, StringComparer.Ordinal);
        var sites = (await store.ListAsync<ManufacturingSite>(cancellationToken)).ToDictionary(site => site.Id, StringComparer.Ordinal);
        var choices = batches
            .Where(batch => models.ContainsKey(batch.ModelId))
            .Select(batch =>
            {
                var model = models[batch.ModelId];
                return new BatchChoice(
                    batch.Id,
                    families.GetValueOrDefault(model.FamilyId)?.Name ?? "Unknown family",
                    model.Name,
                    batch.Year,
                    sites.GetValueOrDefault(batch.SiteId)?.Name ?? batch.SiteId)
                {
                    ModelId = batch.ModelId,
                    IsDemo = batch.IsDemo && model.IsDemo,
                };
            })
            .OrderBy(choice => choice.FamilyName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(choice => choice.ModelName, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(choice => choice.Year)
            .ThenBy(choice => choice.SiteName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var operators = (await store.ListAsync<EconomicOperator>(cancellationToken)).OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        // Package SV1: the versions of the models that have batches, newest first; the page offers the chosen batch's model's.
        // Hidden (decision 127): no picker; the battery gets its model's version.
        var softwareVersions = (editor.SoftwareVersions.IsOff ? [] : await store.ListAsync<SoftwareVersion>(cancellationToken))
            .Where(version => choices.Any(choice => choice.ModelId == version.ModelId))
            .OrderBy(version => models[version.ModelId].Name, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(version => version.CreatedAtUtc)
            .Select(version => new SoftwareVersionChoice(version.Id, version.ModelId, version.Number))
            .ToArray();
        // #13 starts filled in with the default the app gives anyway (the owner, 7 Dec 2026), so nobody has to type it.
        var empty = new Dictionary<string, AttributeValue>(StringComparer.Ordinal)
        {
            [PackCreationService.ServiceProviderKey] = new() { Value = System.Text.Json.Nodes.JsonValue.Create(PackCreationService.DefaultServiceProvider), GeneratedAtUtc = Now, Source = "system" },
        };
        var sections = await editor.SectionsAsync(TargetKind.Pack, string.Empty, empty, ModelAnswers.NotAnswered, state?.Post, state?.Save.Refusals(editor.Forms), cancellationToken);
        var values = new RecordEditorView(TargetKind.Pack, string.Empty, string.Empty, "/admin/batteries", "/admin/batteries", sections, [], 0, editor.Forms.Languages, string.Empty, new RemovalView(string.Empty, null));
        return new NewBatteryPage(choices, operators, await ClustersAsync(cancellationToken), values, batchId, operatorId, clusterId, links.IsConfigured)
        {
            Picks = pool is not null,
            AvailableIds = pool is null ? [] : await pool.AvailableAsync(cancellationToken: cancellationToken),
            ModelNames = models.ToDictionary(model => model.Key, model => model.Value.Name, StringComparer.Ordinal),
            ModelFormats = models.Where(model => model.Value.SerialFormat is { Length: > 0 }).ToDictionary(model => model.Key, model => model.Value.SerialFormat!, StringComparer.Ordinal),
            PickedSerial = state?.Post.Texts.GetValueOrDefault("v.batterySerialNumber"),
            SoftwareVersions = softwareVersions,
            ShowsSoftwareVersions = editor.SoftwareVersions.IsOn,
            SoftwareVersionId = editor.SoftwareVersions.IsOff ? null
                : softwareVersionId is { Length: > 0 } ? softwareVersionId
                : choices.FirstOrDefault(choice => choice.BatchId == batchId) is { } chosen && softwareVersions.Count(version => version.ModelId == chosen.ModelId) == 1
                    ? softwareVersions.Single(version => version.ModelId == chosen.ModelId).Id
                    : null,
        };
    }

    /// <summary>Why the "new battery" page refuses a battery without its software version (package SV1).</summary>
    public const string ChooseSoftwareVersion = "choose the battery's software version";

    /// <summary>What was typed on the "new battery" page, read as <see cref="CreateAsync"/> reads it.</summary>
    public EditorPost ReadNew(Func<string, string?> field) =>
        editor.Read(TargetKind.Pack, new Dictionary<string, AttributeValue>(StringComparer.Ordinal), field);

    /// <summary>
    /// Creates a draft battery (design 7.1). The cluster is optional (decision of 29 Oct 2026) but must exist; the
    /// values go through the same checks as any save, and a serial number another battery has is refused.
    /// </summary>
    public async Task<(PackCreationResult Result, EditorPost Post)> CreateAsync(
        string who,
        string? batchId,
        string? operatorId,
        string? clusterId,
        Func<string, string?> field,
        CancellationToken cancellationToken = default,
        string? softwareVersionId = null)
    {
        var post = editor.Read(TargetKind.Pack, new Dictionary<string, AttributeValue>(StringComparer.Ordinal), field);
        if (string.IsNullOrWhiteSpace(batchId))
        {
            return (Problem("choose the batch the battery was made in"), post);
        }

        if (string.IsNullOrWhiteSpace(operatorId))
        {
            return (Problem("choose the economic operator that places it on the market"), post);
        }

        var cluster = string.IsNullOrWhiteSpace(clusterId) ? null : clusterId.Trim();
        if (cluster is not null && await clusters.GetClusterByIdAsync(cluster, cancellationToken) is null)
        {
            return (Problem($"cluster {cluster} doesn't exist; choose a registered cluster or none"), post);
        }

        // Package SV1: the page asks for the battery's software version; it is required. Hidden (decision 127), the
        // battery gets its model's version and nothing is asked.
        var shown = editor.SoftwareVersions.IsOn;
        if (shown && string.IsNullOrWhiteSpace(softwareVersionId))
        {
            return (Problem(ChooseSoftwareVersion), post);
        }

        var values = post.Changed.ToDictionary(entry => entry.Key, entry => (System.Text.Json.Nodes.JsonNode?)entry.Value.DeepClone(), StringComparer.Ordinal);
        return (await creation.CreateAsync(ChangeSender.Team(who), new NewPack(batchId, operatorId, cluster, values, FromPool: pool is not null, SoftwareVersionId: shown ? softwareVersionId!.Trim() : null), cancellationToken), post);

        static PackCreationResult Problem(string problem) => new(null, [], problem);
    }

    /// <summary>The battery page; with <paramref name="values"/> or <paramref name="live"/>, that form as typed after a refused save.</summary>
    public async Task<BatteryPage?> BatteryAsync(string packId, EditorState? values = null, EditorState? live = null, CancellationToken cancellationToken = default)
    {
        var sources = await store.LoadSourcesAsync(packId, cancellationToken);
        var family = sources is null ? null : await store.GetAsync<BatteryFamily>(sources.Model.FamilyId, cancellationToken);
        if (sources is null || family is null)
        {
            return null;
        }

        var pack = sources.Pack;
        var versions = await store.ListVersionsAsync(packId, cancellationToken);
        var active = versions.Where(version => version.DppStatus == DppStatuses.Active).MaxBy(version => version.Number);
        var href = BatteryHref(packId);
        var valueAttributes = ValueAttributes(published: versions.Count > 0);
        var valueSections = await editor.SectionsAsync(TargetKind.Pack, packId, valueAttributes, pack.Values, sources.Model.Answers(), values?.Post, values?.Save.Refusals(editor.Forms), cancellationToken);
        var valuesView = new RecordEditorView(
            TargetKind.Pack,
            packId,
            Text(pack, "batterySerialNumber") ?? packId,
            href,
            href,
            valueSections,
            values?.Save.Outcome == EditorOutcome.NeedsConfirmation ? values.Save.Affected : [],
            active is null ? 0 : 1,
            editor.Forms.Languages,
            editor.Stamp(valueAttributes, pack.Values, null),
            new RemovalView(string.Empty, null))
        {
            QuestionsUnanswered = !sources.Model.Answers().AllAnswered, // round two, B: never "all filled in" then
        };
        var liveSections = await editor.SectionsAsync(TargetKind.Pack, packId, RecordEditor.LiveAttributes, pack.Values, sources.Model.Answers(), live?.Post, live?.Save.Refusals(editor.Forms), cancellationToken);
        var liveView = new RecordEditorView(
            TargetKind.Pack,
            packId,
            Text(pack, "batterySerialNumber") ?? packId,
            $"{href}/live",
            $"{href}#live",
            liveSections,
            [],
            0,
            editor.Forms.Languages,
            editor.Stamp(RecordEditor.LiveAttributes, pack.Values, null),
            new RemovalView(string.Empty, null));
        var clusterChoices = await ClustersAsync(cancellationToken);
        var removalCheck = removal is null ? (Plan: (RemovalPlan?)null, Problem: (string?)null) : await removal.CheckPlanAsync(packId, cancellationToken);
        return new BatteryPage(
            pack,
            sources,
            family,
            Text(pack, "batterySerialNumber") ?? packId,
            Text(pack, "uniqueProductIdentifier") ?? string.Empty,
            ClusterLabel(pack.ClusterId, clusterChoices.ToDictionary(cluster => cluster.Id, cluster => cluster.Name, StringComparer.OrdinalIgnoreCase)),
            clusterChoices,
            valuesView,
            liveView,
            await PublicationAsync(sources, active, cancellationToken),
            versions.OrderByDescending(version => version.Number).Select(version => new VersionRow(version, passports?.Check(version) ?? BatteryPassWeb.Dpp.Signing.SignatureCheck.Unchecked)).ToArray(),
            await documents.ListAsync(TargetKind.Pack, packId, DocumentService.Accidents, cancellationToken),
            new RemovalView($"{href}/remove", versions.Count > 0 ? "its passport is published, so it stays with its versions." : null))
        {
            Status = await status.CardAsync(sources, active is not null, href, forTeam: true, cancellationToken: cancellationToken),
            Tiles = trends is null ? [] : await trends.TilesAsync(sources, cancellationToken),
            Chain = await PassportChains.ForAsync(store, sources.Pack, cancellationToken),
            HandOverTo = await store.FindWaitingHandOverAsync(packId, cancellationToken) is { } waiting
                ? clusterChoices.FirstOrDefault(cluster => string.Equals(cluster.Id, waiting.ToClusterId, StringComparison.OrdinalIgnoreCase))?.Name ?? waiting.ToClusterId
                : null,
            // Finding R08: what removing takes, for a passport marked for deletion; a removal that stopped half way.
            RemovePassport = removalCheck.Plan,
            RemovePassportProblem = removalCheck.Problem == PassportRemoval.EarlierStillActive ? removalCheck.Problem : null,
            RemovalStarted = await store.GetAsync<RemovedPassport>(packId, cancellationToken) is not null,
            EuView = passports is null ? null : await BatteryPassWeb.Dpp.EuView.EuViewCheck.ForBatteryAsync(passports, sources, versions, Now, await SparePartsSameFileAsync(sources, cancellationToken), cancellationToken),
            // Finding R02: the EU registry record of a published real battery; demo batteries and drafts have no section.
            Registry = InRegistryScope(active is not null, await new DemoBoundary(store, clusters).InsideAsync(pack, cancellationToken), Text(pack, "uniqueProductIdentifier"))
                ? new RegistryCardView($"{href}/registry", pack.Registry, Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
                : null,
            ServiceProviderHint = SaysNone(Text(pack, PackCreationService.ServiceProviderKey)) ? ServiceProviderHintWords : null,
            ShowsSoftwareVersion = editor.SoftwareVersions.IsOn,
            BatchChoices = versions.Count > 0 || pack.SuccessorOf is not null ? [] : await BatchChoicesAsync(sources.Model.Id, cancellationToken),
            OperatorChoices = versions.Count > 0 ? [] : await OperatorChoicesAsync(cancellationToken),
        };
    }

    /// <summary>The batches of this model, newest year first, as "2026 · Plant": a draft's batch changes within its model (U17).</summary>
    private async Task<IReadOnlyList<DraftChoice>> BatchChoicesAsync(string modelId, CancellationToken cancellationToken)
    {
        var sites = (await store.ListAsync<ManufacturingSite>(cancellationToken)).ToDictionary(site => site.Id, StringComparer.Ordinal);
        return (await store.ListAsync<ProductionBatch>(cancellationToken))
            .Where(batch => batch.ModelId == modelId)
            .Select(batch => (batch, site: sites.GetValueOrDefault(batch.SiteId)?.Name ?? batch.SiteId))
            .OrderByDescending(each => each.batch.Year)
            .ThenBy(each => each.site, StringComparer.OrdinalIgnoreCase)
            .Select(each => new DraftChoice(each.batch.Id, $"{each.batch.Year} · {each.site}"))
            .ToArray();
    }

    /// <summary>Every economic operator by name, as the create page lists them (U17).</summary>
    private async Task<IReadOnlyList<DraftChoice>> OperatorChoicesAsync(CancellationToken cancellationToken) =>
        (await store.ListAsync<EconomicOperator>(cancellationToken))
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Select(item => new DraftChoice(item.Id, item.Name))
            .ToArray();

    /// <summary>R06 (decision 77): what the battery page says when #13 says "None"; the provider is the one new batteries get.</summary>
    public static readonly string ServiceProviderHintWords =
        $"The EU asks for the provider who keeps a back-up copy of the passport; {PackCreationService.DefaultServiceProvider} keeps it.";

    /// <summary>#13 empty, or "None" in any form ("None (self-hosted by …)" included).</summary>
    private static bool SaysNone(string? provider) =>
        string.IsNullOrWhiteSpace(provider) || provider.Trim().StartsWith("None", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The pack values the battery page edits: all four while the passport is a draft; once published, only those not
    /// fixed (#13), since #11, #17 and #19 can no longer change.
    /// </summary>
    public static IReadOnlyList<AttributeDefinition> ValueAttributes(bool published) =>
        RecordEditor.AttributesOf(TargetKind.Pack).Where(attribute => !published || !SavePipeline.IsFixedPackValue(attribute)).ToArray();

    /// <summary>Saves the battery's own values or its live values, typed on its page.</summary>
    public async Task<(EditorPost Post, EditorSave Save)?> SaveAsync(
        string who,
        string packId,
        bool liveValues,
        Func<string, string?> field,
        string? stamp,
        DateTime? measuredAtUtc,
        bool confirmed,
        CancellationToken cancellationToken = default)
    {
        var pack = await store.GetAsync<BatteryPack>(packId, cancellationToken);
        if (pack is null)
        {
            return null;
        }

        var attributes = liveValues ? RecordEditor.LiveAttributes : ValueAttributes(await store.GetLatestVersionNumberAsync(packId, cancellationToken) > 0);
        var post = editor.Read(attributes, pack.Values, field, stamp) with { MeasuredAtUtc = liveValues ? measuredAtUtc : null };
        return (post, await editor.SaveAsync(ChangeSender.Team(who), TargetKind.Pack, packId, post, confirmed, cancellationToken));
    }

    /// <summary>
    /// Moves a battery to another registered cluster, or out of any (design 7.8, step 4: the team moves a pack directly).
    /// The cluster isn't passport data, so no new version is made; the move is logged. Null when it moved.
    /// </summary>
    public async Task<string?> SetClusterAsync(string who, string packId, string? clusterId, CancellationToken cancellationToken = default)
    {
        var pack = await store.GetAsync<BatteryPack>(packId, cancellationToken);
        if (pack is null)
        {
            return "the battery was not found";
        }

        if (await store.PassportStatusAsync(packId, cancellationToken) == DppStatuses.Inactive)
        {
            return EarlierPassport;
        }

        var wanted = string.IsNullOrWhiteSpace(clusterId) ? null : clusterId.Trim();
        if (string.Equals(wanted, pack.ClusterId, StringComparison.OrdinalIgnoreCase))
        {
            return "it is already there";
        }

        var choices = await ClustersAsync(cancellationToken);
        var names = choices.ToDictionary(cluster => cluster.Id, cluster => cluster.Name, StringComparer.OrdinalIgnoreCase);
        if (wanted is not null && !names.ContainsKey(wanted))
        {
            return $"cluster {wanted} doesn't exist";
        }

        if (wanted is not null && DemoDataRule.HasRealId(pack) && choices.Any(cluster => cluster.IsDemo && string.Equals(cluster.Id, wanted, StringComparison.OrdinalIgnoreCase)))
        {
            return DemoDataRule.DemoCustomer.TrimEnd('.'); // round two D; the page adds the full stop
        }

        await store.SetPackClusterAsync(packId, wanted, cancellationToken);

        // The team's direct move (design 7.8) ends a hand-over that was waiting for this battery (step 4d).
        if (await store.FindWaitingHandOverAsync(packId, cancellationToken) is { } waiting)
        {
            await store.SetHandOverStateAsync(waiting.Id, HandOverStates.Cancelled, who, DateTime.UtcNow, cancellationToken);
        }
        var serial = Text(pack, "batterySerialNumber") ?? packId;
        await audit.AppendApplicationAuditEventAsync(
            ClusterChangedEvent,
            who,
            "Team",
            "form",
            $"Battery {serial} moved from {ClusterLabel(pack.ClusterId, names)} to {ClusterLabel(wanted, names)}",
            new MongoDB.Bson.BsonDocument
            {
                ["from"] = pack.ClusterId is null ? MongoDB.Bson.BsonNull.Value : pack.ClusterId,
                ["to"] = wanted is null ? MongoDB.Bson.BsonNull.Value : wanted,
            },
            entityType: "dpp-pack",
            entityId: packId,
            cancellationToken: cancellationToken);
        return null;
    }

    public const string BatchChangedEvent = "dpp.pack-batch-changed";

    public const string OperatorChangedEvent = "dpp.pack-operator-changed";

    /// <summary>Why a published battery's batch or operator doesn't change (finding U17).</summary>
    public const string OnlyADraft = "only a draft's batch and economic operator change; this passport is published";

    /// <summary>Why a draft's batch must stay within its model (finding U17; the manager, 14 Dec 2026).</summary>
    public const string SameModelOnly = "choose a batch of the same model; for another model, remove the draft and create it again";

    /// <summary>Why a new passport's draft keeps its batch (decision 34: it starts from the old battery's batch).</summary>
    public const string SuccessorKeepsBatch = "a new passport keeps its battery's batch";

    /// <summary>
    /// Moves a draft to another batch of its model (finding U17, decision 138 point 4). Its model, so its values, battery
    /// ID, serial format and software version, stay as they are; the demo rule of the create page applies. Logged. Null
    /// when it changed.
    /// </summary>
    public async Task<string?> SetBatchAsync(string who, string packId, string? batchId, CancellationToken cancellationToken = default)
    {
        if (await store.LoadSourcesAsync(packId, cancellationToken) is not { } sources)
        {
            return "the battery was not found";
        }

        if (await store.GetLatestVersionNumberAsync(packId, cancellationToken) > 0)
        {
            return OnlyADraft;
        }

        if (sources.Pack.SuccessorOf is not null)
        {
            return SuccessorKeepsBatch;
        }

        var wanted = string.IsNullOrWhiteSpace(batchId) ? null : batchId.Trim();
        if (wanted is null || await store.GetAsync<ProductionBatch>(wanted, cancellationToken) is not { } batch)
        {
            return "choose a batch";
        }

        if (batch.Id == sources.Batch.Id)
        {
            return "it is already in this batch";
        }

        if (batch.ModelId != sources.Model.Id)
        {
            return SameModelOnly;
        }

        if (DemoDataRule.HasRealId(sources.Pack) && DemoDataRule.UsesDemoData(batch, sources.Model, sources.Operator))
        {
            return DemoDataRule.MessageFor(batch, sources.Model, sources.Operator).TrimEnd('.');
        }

        // Written only while it is still the batch read and no first publication has marked the pack (finding U17).
        if (!await store.SetPackBatchAsync(packId, sources.Batch.Id, batch.Id, cancellationToken))
        {
            return OnlyADraft;
        }

        await MarkIfPublishedMeanwhileAsync(packId);

        await LogDraftChangeAsync(who, sources.Pack, BatchChangedEvent, "batch", sources.Batch.Id, batch.Id, await BatchWordsAsync(sources.Batch, cancellationToken), await BatchWordsAsync(batch, cancellationToken), cancellationToken);
        return null;
    }

    /// <summary>
    /// Finding U17: a first publication that started and finished between the draft check and the write (it marks the
    /// pack before its version, so the write's filter stops any that is under way) is caught here: the pack is marked as
    /// having changes waiting, as for any save that crosses a publication, and its page compares and says so.
    /// </summary>
    private async Task MarkIfPublishedMeanwhileAsync(string packId)
    {
        if (await store.GetLatestVersionNumberAsync(packId, CancellationToken.None) > 0)
        {
            await store.MarkChangesWaitingAsync([packId], Now, CancellationToken.None);
        }
    }

    /// <summary>
    /// Gives a draft another economic operator (finding U17, decision 138 point 4), from the create page's list; the demo
    /// rule of the create page applies. A new passport's draft may change its operator too (decision 34). Logged. Null when
    /// it changed.
    /// </summary>
    public async Task<string?> SetOperatorAsync(string who, string packId, string? operatorId, CancellationToken cancellationToken = default)
    {
        if (await store.LoadSourcesAsync(packId, cancellationToken) is not { } sources)
        {
            return "the battery was not found";
        }

        if (await store.GetLatestVersionNumberAsync(packId, cancellationToken) > 0)
        {
            return OnlyADraft;
        }

        var wanted = string.IsNullOrWhiteSpace(operatorId) ? null : operatorId.Trim();
        if (wanted is null || await store.GetAsync<EconomicOperator>(wanted, cancellationToken) is not { } economicOperator)
        {
            return "choose an economic operator";
        }

        if (economicOperator.Id == sources.Operator.Id)
        {
            return "it already has this operator";
        }

        if (DemoDataRule.HasRealId(sources.Pack) && DemoDataRule.UsesDemoData(sources.Batch, sources.Model, economicOperator))
        {
            return DemoDataRule.MessageFor(sources.Batch, sources.Model, economicOperator).TrimEnd('.');
        }

        if (!await store.SetPackOperatorAsync(packId, sources.Operator.Id, economicOperator.Id, cancellationToken))
        {
            return OnlyADraft;
        }

        await MarkIfPublishedMeanwhileAsync(packId);

        await LogDraftChangeAsync(who, sources.Pack, OperatorChangedEvent, "economic operator", sources.Operator.Id, economicOperator.Id, sources.Operator.Name, economicOperator.Name, cancellationToken);
        return null;
    }

    private async Task<string> BatchWordsAsync(ProductionBatch batch, CancellationToken cancellationToken) =>
        $"{batch.Year} · {(await store.GetAsync<ManufacturingSite>(batch.SiteId, cancellationToken))?.Name ?? batch.SiteId}";

    private Task LogDraftChangeAsync(string who, BatteryPack pack, string eventType, string what, string fromId, string toId, string fromWords, string toWords, CancellationToken cancellationToken) =>
        audit.AppendApplicationAuditEventAsync(
            eventType,
            who,
            "Team",
            "form",
            $"Draft battery {Text(pack, "batterySerialNumber") ?? pack.Id}: {what} changed from {fromWords} to {toWords}",
            new MongoDB.Bson.BsonDocument { ["from"] = fromId, ["to"] = toId },
            entityType: "dpp-pack",
            entityId: pack.Id,
            cancellationToken: cancellationToken);

    /// <summary>The battery's module list as the team typed it (decision 31). Null when it was saved.</summary>
    /// <summary>Why an earlier passport takes no change (redesign R7): it is kept as it was when it was replaced.</summary>
    public const string EarlierPassport = "it is an earlier passport, kept as it was when it was replaced; change the newest passport instead";

    public Task<string?> SetModulesAsync(string who, string packId, string? text, CancellationToken cancellationToken = default) =>
        SaveModulesAsync(who, packId, _ => ModuleList.FromText(text), "typed", cancellationToken);

    /// <summary>The battery's module list from the battery system's JSON export of this battery (decision 31). Null when it was saved.</summary>
    public Task<string?> ImportModulesAsync(string who, string packId, byte[] export, CancellationToken cancellationToken = default) =>
        SaveModulesAsync(who, packId, serial => serial is null
            ? ([], "type the battery's serial number first; the export is matched to it")
            : ModuleList.FromExport(export, serial), "from the battery system's export", cancellationToken);

    /// <summary>
    /// The module list isn't passport data (decision 31), so no new version is made; the change is logged with the old
    /// and the new count.
    /// </summary>
    private async Task<string?> SaveModulesAsync(
        string who,
        string packId,
        Func<string?, (IReadOnlyList<BatteryModule> Modules, string? Problem)> read,
        string how,
        CancellationToken cancellationToken)
    {
        var pack = await store.GetAsync<BatteryPack>(packId, cancellationToken);
        if (pack is null)
        {
            return "the battery was not found";
        }

        if (await store.PassportStatusAsync(packId, cancellationToken) == DppStatuses.Inactive)
        {
            return EarlierPassport;
        }

        var serial = Text(pack, "batterySerialNumber");
        var (modules, problem) = read(serial);
        if (problem is not null)
        {
            return problem;
        }

        await store.SetPackModulesAsync(packId, modules, cancellationToken);
        await audit.AppendApplicationAuditEventAsync(
            ModulesSetEvent,
            who,
            "Team",
            "form",
            $"Modules of battery {serial ?? packId} set {how}: {Words.Count(modules.Count, "module")}",
            new MongoDB.Bson.BsonDocument { ["from"] = pack.Modules.Count, ["to"] = modules.Count },
            entityType: "dpp-pack",
            entityId: packId,
            cancellationToken: cancellationToken);
        return null;
    }

    /// <summary>
    /// Removes a draft battery, e.g. one made in the wrong batch, with its accident reports. A battery whose passport has
    /// been published stays (design 14). Returns the problem, or null when it was removed.
    /// </summary>
    public async Task<(string? Problem, string SerialNumber)> RemoveDraftAsync(string who, string packId, CancellationToken cancellationToken = default)
    {
        var pack = await store.GetAsync<BatteryPack>(packId, cancellationToken);
        if (pack is null)
        {
            return ("it was not found", string.Empty);
        }

        var serial = Text(pack, "batterySerialNumber") ?? packId;
        if (await store.GetLatestVersionNumberAsync(packId, cancellationToken) > 0)
        {
            return ("its passport is published, so it stays with its versions", serial);
        }

        if (await store.GetAsync<RemovedPassport>(packId, cancellationToken) is not null)
        {
            return ("its passport is being removed; finish removing it instead", serial); // finding R08: its ID never comes back
        }

        await store.DeleteAsync<BatteryPack>(packId, cancellationToken);
        await SuccessionService.FreeEarlierPacksAsync(store, audit, pack, who, "Team", cancellationToken); // finding D17: they wait for a new passport again
        await documents.DeleteOwnedAsync(TargetKind.Pack, packId, cancellationToken);
        if (pool is not null)
        {
            await pool.GiveBackAsync(packId, cancellationToken); // its labelled battery still needs the ID, so it is available again (6d)
        }

        await audit.AppendApplicationAuditEventAsync(
            ProductDataPages.RemovedEvent,
            who,
            "Team",
            "form",
            $"Battery {serial} removed",
            entityType: "dpp-pack",
            entityId: packId,
            cancellationToken: cancellationToken);
        return (null, serial);
    }

    /// <summary>Publishes the draft as version 1 (design 7.1); the result says what blocked it, if anything.</summary>
    public Task<PublicationResult> PublishAsync(string who, string packId, CancellationToken cancellationToken = default) =>
        publication.PublishAsync(ChangeSender.Team(who), packId, cancellationToken);

    public async Task<IReadOnlyList<ClusterChoice>> ClustersAsync(CancellationToken cancellationToken = default) =>
        (await clusters.ListClustersAsync(cancellationToken))
            .Select(cluster => new ClusterChoice(BsonHelpers.GetString(cluster, "clusterId"), BsonHelpers.GetString(cluster, "name"), ClusterRepository.IsDemo(cluster)))
            .Where(cluster => cluster.Id.Length > 0)
            .OrderBy(cluster => cluster.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    /// <summary>
    /// The publication checks in the team's terms: each missing value under the record that holds it (this battery, its
    /// model, batch, site or operator) with a link to that editor, then what the schema refuses, then what is needed only
    /// after February 2027, then the uploaded files the passport uses, checked against their SHA-256.
    /// </summary>
    private async Task<PublicationView> PublicationAsync(PassportSources sources, PassportVersion? active, CancellationToken cancellationToken)
    {
        var report = await publication.CheckAsync(sources.Pack.Id, cancellationToken) ?? new PublicationReport([], []);

        // The truth for this one battery; the stored marker the list reads is put right if it differs (round three, 1).
        var waiting = active is null ? null : await publication.WaitingAsync(sources.Pack.Id, cancellationToken);
        if (active is not null && (waiting is not null) != (sources.Pack.ChangesWaitingSinceUtc is not null))
        {
            await publication.MarkWaitingAsync(sources.Pack.Id, waiting is not null, sources.Pack.ChangesWaitingToken, cancellationToken);
        }

        var missing = new List<AttributeDefinition>();
        var problems = new List<string>();
        var answers = sources.Model.Answers();
        foreach (var item in report.Blocking)
        {
            if (item == PassportNeeds.QuestionsNotAnswered)
            {
                continue; // its own line, with a link to the model (R01)
            }

            if (Numbered(item) is { } attribute)
            {
                missing.Add(attribute);
            }
            else
            {
                problems.Add(item);
            }
        }

        var groups = missing
            .GroupBy(attribute => Holder(attribute, editor.SoftwareVersions.IsOff))
            .OrderBy(group => group.Key)
            .Select(group => Group(group.Key, sources, group.OrderBy(attribute => attribute.Number).ToArray()) with
            {
                Reasons = group
                    .Select(attribute => (attribute.Number, Reason: PassportNeeds.Reason(attribute, answers)))
                    .Where(entry => entry.Reason is not null)
                    .ToDictionary(entry => entry.Number, entry => entry.Reason!),
            })
            .ToArray();
        var later = report.Warnings.Select(Numbered).OfType<AttributeDefinition>().OrderBy(attribute => attribute.Number).ToArray();
        return new PublicationView(active, await store.GetLatestVersionAsync(sources.Pack.Id, cancellationToken), groups, problems, later, await FilesAsync(sources, cancellationToken),
            report.Warnings.Where(warning => Numbered(warning) is null).ToArray())
        {
            QuestionsHref = report.Blocking.Contains(PassportNeeds.QuestionsNotAnswered) ? FamilySections.Href(sources.Model.FamilyId, sources.Model.Id, FamilySections.Questions) : null,
            ModelName = sources.Model.Name,
            Waiting = waiting,
        };
    }

    /// <summary>How many values a publication check finds missing, as the battery page counts them (the "To do" page, U05).</summary>
    public static int MissingCount(PublicationReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return report.Blocking.Count(item => item != PassportNeeds.QuestionsNotAnswered && Numbered(item) is not null);
    }

    /// <summary>The attribute a report line such as "#21 Battery weight is missing" is about.</summary>
    private static AttributeDefinition? Numbered(string item) =>
        Regex.Match(item, @"^(#\d+|E\d+) ") is { Success: true } match
            ? AttributeCatalog.All.FirstOrDefault(attribute => attribute.Label == match.Groups[1].Value)
            : null;

    private enum Record
    {
        Battery,
        Live,
        Model,
        Version,
        Batch,
        Site,
        Operator,
    }

    // Hidden (decision 127): a version's values are listed under the model, whose page edits them.
    private static Record Holder(AttributeDefinition attribute, bool versionsHidden) => attribute.Storage switch
    {
        StorageLocation.Model => Record.Model,
        StorageLocation.Version or StorageLocation.VersionWithPackOverride => versionsHidden ? Record.Model : Record.Version,
        StorageLocation.Batch => Record.Batch,
        StorageLocation.Site => Record.Site,
        StorageLocation.Operator => Record.Operator,
        _ => RecordEditor.LiveAttributes.Contains(attribute) ? Record.Live : Record.Battery,
    };

    private static MissingGroup Group(Record holder, PassportSources sources, IReadOnlyList<AttributeDefinition> attributes)
    {
        var href = BatteryHref(sources.Pack.Id);
        return holder switch
        {
            Record.Model => new($"Model {sources.Model.Name}", $"{FamilySections.Href(sources.Model.FamilyId, sources.Model.Id, FamilySections.Values)}#editor", attributes),
            Record.Version when sources.Version is { } version => new($"Software version {version.Number} of {sources.Model.Name}", $"{ProductDataPages.SoftwareVersionHref(version.Id)}#editor", attributes),
            Record.Version => new($"Model {sources.Model.Name}: this battery has no software version", FamilySections.Href(sources.Model.FamilyId, sources.Model.Id, FamilySections.Versions), attributes),
            Record.Batch => new($"Batch {sources.Batch.Year} · {sources.Site.Name}", $"/admin/batches/{Uri.EscapeDataString(sources.Batch.Id)}#editor", attributes),
            Record.Site => new($"Site {sources.Site.Name}", $"{ProductDataPages.SitesHref("site", sources.Site.Id)}#editor", attributes),
            Record.Operator => new($"Operator {sources.Operator.Name}", $"{ProductDataPages.SitesHref("operator", sources.Operator.Id)}#editor", attributes),
            Record.Live => new("This battery's live values", $"{href}#live", attributes),
            _ => new("This battery", $"{href}#values", attributes),
        };
    }

    /// <summary>
    /// Decision 140 (c): whether the model's #46 and #47 are two uploads of the same file (the same SHA-256 and length), so
    /// that the EU view's spare-parts note doesn't claim a second document was left out. Null when either isn't an upload.
    /// </summary>
    private async Task<bool?> SparePartsSameFileAsync(PassportSources sources, CancellationToken cancellationToken)
    {
        var parts = DppLinks.DocumentIdOf(sources.Model.Values.GetValueOrDefault("partNumbersForComponents")?.Value);
        var spare = DppLinks.DocumentIdOf(sources.Model.Values.GetValueOrDefault("informationOnSourcesOfSpareParts")?.Value);
        if (parts is null || spare is null)
        {
            return null;
        }

        return await documents.GetAsync(parts, cancellationToken) is { } first && await documents.GetAsync(spare, cancellationToken) is { } second
            ? first.Sha256 == second.Sha256 && first.Length == second.Length
            : null;
    }

    /// <summary>
    /// The uploaded files the passport links to: the model's and batch's restricted documents (#45–48, #29), their public
    /// documents kept in the app (decision 101) and the battery's accident reports, each checked against the SHA-256
    /// taken when it was uploaded (the old Conformance page did the same for its evidence).
    /// </summary>
    private async Task<IReadOnlyList<FileCheck>> FilesAsync(PassportSources sources, CancellationToken cancellationToken)
    {
        var checks = new List<FileCheck>();
        foreach (var (owner, ownerId, label, values) in new (TargetKind, string, string, IReadOnlyDictionary<string, AttributeValue>)[]
        {
            (TargetKind.Model, sources.Model.Id, $"Model {sources.Model.Name}", sources.Model.Values),
            (TargetKind.Batch, sources.Batch.Id, $"Batch {sources.Batch.Year} · {sources.Site.Name}", sources.Batch.Values),
        })
        {
            foreach (var property in values.Keys.Where(DppLinks.IsUploadable).Order(StringComparer.Ordinal))
            {
                // A public document may still be a web link elsewhere: only the record's own file at the app's address is
                // checked, not a link typed to another host or to another record's or attribute's file (D5 review, F7).
                var value = values[property].Value;
                var id = value?["url"] is JsonValue url && url.TryGetValue<string>(out var address) && links.IsAppUrl(address) ? DppLinks.DocumentIdOf(value) : null;
                if (id is not null && await documents.GetAsync(id, cancellationToken) is { } document
                    && document.OwnerKind == owner && document.OwnerId == ownerId && document.Property == property)
                {
                    checks.Add(new FileCheck(document, label, await UnchangedAsync(document, cancellationToken)));
                }
            }
        }

        foreach (var report in await documents.ListAsync(TargetKind.Pack, sources.Pack.Id, DocumentService.Accidents, cancellationToken))
        {
            checks.Add(new FileCheck(report, "This battery", await UnchangedAsync(report, cancellationToken)));
        }

        return checks;
    }

    /// <summary>
    /// True when the stored bytes still have the SHA-256 recorded at upload; a missing file counts as changed. A stored file
    /// never changes (a new upload is a new document and a new file), so a file found unchanged is remembered by document,
    /// file and hash, and later views don't pull it from the database again (D5 review, F1). A file found changed or
    /// missing is checked again each time.
    /// </summary>
    public async Task<bool> UnchangedAsync(DppDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        var key = $"{document.Id}|{document.FileId}|{document.Sha256}";
        if (_unchangedFiles.ContainsKey(key))
        {
            return true;
        }

        try
        {
            var bytes = await documents.DownloadAsync(document, cancellationToken);
            var unchanged = string.Equals(Convert.ToHexStringLower(SHA256.HashData(bytes)), document.Sha256, StringComparison.Ordinal);
            if (unchanged)
            {
                _unchangedFiles.TryAdd(key, 0);
            }

            return unchanged;
        }
        catch (Exception exception) when (exception is MongoDB.Driver.GridFS.GridFSFileNotFoundException or FormatException)
        {
            return false;
        }
    }

    internal static string ClusterLabel(string? clusterId, IReadOnlyDictionary<string, string> names) =>
        clusterId is null ? "No cluster yet" : names.TryGetValue(clusterId, out var name) && name.Length > 0 ? name : clusterId;

    internal static string? Text(BatteryPack pack, string property) =>
        pack.Values.GetValueOrDefault(property)?.Value is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
