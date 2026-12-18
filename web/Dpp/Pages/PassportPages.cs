// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Forms;
using BatteryPassWeb.Dpp.Identifiers;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;

namespace BatteryPassWeb.Dpp.Pages;

/// <summary>When a stored value was generated (design 4.1) and where it came from: "form", "upload", "feed" or "seed".</summary>
public sealed record ValueOrigin(DateTime GeneratedAtUtc, string Source, bool Measured);

/// <summary>One attribute on a passport page: its value in words and, on the detail page, its origin.</summary>
public sealed record ShownValue(AttributeDefinition Attribute, IReadOnlyList<ValueLine> Lines, ValueOrigin? Origin)
{
    // Part of Battery Pass, by Kassem Al-Harakeh.
    /// <summary>
    /// A histogram (E21, E22, package HI; #87 showing E21, decision 120): the seconds in each band, for the bars; null for
    /// every other value.
    /// </summary>
    public IReadOnlyList<decimal>? Histogram { get; init; }
}

/// <summary>
/// A tab of the passport pages: a schema section of public data, or one audience's data (detail page). <paramref name="Tab"/>
/// is the tab's short name, <paramref name="Title"/> the heading inside it.
/// </summary>
public sealed record PassportSection(string Key, string Title, string Tab, string Note, IReadOnlyList<ShownValue> Values);

/// <summary>One part of a chart on the summary report: a carbon footprint stage or a recycled content share.</summary>
public sealed record ChartPart(string Label, decimal Value, string Unit);

/// <summary>
/// A published passport version as one reader sees it (design 12): the public data by schema section and, on the
/// detail page, one section per audience the reader may see. Everything shown went through <see cref="PassportFilter"/>.
/// </summary>
public sealed record PassportPage(
    PassportVersion Version,
    PassportVersion? Current,
    string Identifier,
    string? FamilyName,
    string? PictureHref,
    bool IsTest,
    BatteryPassWeb.Dpp.Signing.SignatureCheck Signature,
    bool ReaderSeesMore,
    IReadOnlyList<PassportSection> Sections,
    IReadOnlyList<PassportSection> Audiences,
    IReadOnlyList<ChartPart> Carbon,
    IReadOnlyList<ChartPart> Recycled)
{
    // Battery Pass code by Kassem Al-Harakeh - see LICENSE.
    /// <summary>The data matches the signature and the key is one the app trusts (finding R23).</summary>
    public bool SignatureHolds => Signature.Holds;

    /// <summary>True for the active version; an archived one links to <see cref="Current"/>.</summary>
    public bool IsCurrent => Version.DppStatus == DppStatuses.Active;

    /// <summary>The address of this page: the battery ID for the current version, the version's own passport ID otherwise.</summary>
    public string Address => IsCurrent ? Identifier : Version.DigitalProductPassportId;

    /// <summary>A public value shown on the page by its number, e.g. #11 for the hero's title; null when it has none.</summary>
    public ShownValue? Value(int number) =>
        Sections.SelectMany(section => section.Values).FirstOrDefault(value => value.Attribute.Number == number);

    /// <summary>The first line of a public value in words, or "-".</summary>
    public string Text(int number) => Value(number)?.Lines.FirstOrDefault()?.Text ?? "-";

    /// <summary>
    /// The battery status (#22) in words for the badge (redesign R3); null unless the reader may see it. It is purchaser
    /// data, so it comes only from the detail page's audience sections, never from the public ones.
    /// </summary>
    public string? BatteryStatus => Audiences.SelectMany(section => section.Values).FirstOrDefault(value => value.Attribute.Number == 22)?.Lines.FirstOrDefault()?.Text;

    /// <summary>
    /// The battery has a customer and the reader belongs to customers, none of them its (finding W10, review 1 point 2): the
    /// summary then says the battery is another customer's. A demo reader outside the demo counts as a visitor here.
    /// </summary>
    public bool AnotherCustomers { get; init; }

    /// <summary>The model's name ("Compact 7M") for the header (W09); its identifier (#10) stays under Identifiers. App data, not signed.</summary>
    public string? ModelName { get; init; }

    /// <summary>How many modules the battery has (decision 31): app data, public, not part of the signed passport.</summary>
    public int ModuleCount { get; init; }

    /// <summary>The model's module description (decision 31); null when not typed.</summary>
    public string? ModuleDescription { get; init; }

    /// <summary>The line about an inactive passport or one that replaces an earlier passport (S7); null otherwise.</summary>
    public PassportNotice? Notice { get; init; }

    /// <summary>The key figures card (redesign R5): public values only, the same on the summary and the detail page.</summary>
    public KeyFigures? KeyFigures { get; init; }

    /// <summary>
    /// The battery's passports, oldest first, on the detail page for the team and market surveillance (redesign R6, the
    /// owner's item 12); empty for everyone else, who read "replaces an earlier passport" as before.
    /// </summary>
    public IReadOnlyList<ChainLink> Chain { get; init; } = [];

    /// <summary>Why the passport is invalid and who said so, for the team and market surveillance only (decision 34); null otherwise.</summary>
    public string? MarkReason { get; init; }

    /// <summary>The reader may mark this passport invalid here: market surveillance on an active passport's detail page (S6).</summary>
    public bool MayMarkInvalid { get; init; }

    /// <summary>The window "Mark as invalid…" opens for market surveillance (the team's own, U11); null for everyone else.</summary>
    public PassportMarkView? Marking => MayMarkInvalid
        ? new PassportMarkView(DppStatuses.Active, null, false, $"{PassportPages.DetailHref(Address)}/invalid", Text(11), BySurveillance: true)
        : null;

    /// <summary>
    /// The public part as data (finding R07): exactly the public values this page shows, cut by the same rule, in the
    /// official format's names, with the proof over the public part (null for a version published before it existed).
    /// </summary>
    public JsonObject? PublicData { get; init; }

    /// <summary>
    /// The public part in the EU's battery format 1.0.0, IND (decision 94, package R2): the EU public view made from the
    /// same public values as <see cref="PublicData"/>, served at the page's own address to a request for data.
    /// </summary>
    public JsonObject? EuPublicData { get; init; }

    /// <summary>The version's detached proof over <see cref="EuPublicData"/> when it holds for it; null otherwise (package R2, item 5).</summary>
    public BatteryPassWeb.Dpp.Signing.SignatureProof? EuPublicProof { get; init; }

    /// <summary>
    /// The content specification IDs the EU view sends in <c>contentSpecificationIds</c> (package ET, item 7): the EU
    /// format's releases this passport follows, shown in the header to everyone.
    /// </summary>
    public IReadOnlyList<string> ContentSpecificationIds { get; init; } = BatteryPassWeb.Dpp.EuView.EuFormat.ContentSpecificationIds;

    /// <summary>The address of <see cref="PublicData"/>: this page's address with ".json".</summary>
    public string DataHref => $"{PassportPages.SummaryHref(Address)}.json";

    /// <summary>This version's DPP status (#2) in words, for the hero's pill.</summary>
    public string StatusWords => DppStatuses.Words(Version.DppStatus);
}

/// <summary>
/// One line at the top of both passport pages when the passport isn't simply active, or replaces an earlier one (mock-up
/// S7, step 4c): what it says, and where it leads (a passport page, or another operator's address).
/// </summary>
public sealed record PassportNotice(string Pill, string Text, string? Href, string? LinkText)
{
    // Designed and written by Kassem Al-Harakeh.
    /// <summary>
    /// An earlier or newer passport of the same battery: drawn calmly, as a small chip beside the passport badge and one
    /// plain line (redesign R3, owner's answer to Q4), not as a warning.
    /// </summary>
    public bool Calm { get; init; }

    /// <summary>
    /// Finding D17: the other batteries a new passport is made from, by serial number, each with its passport's address;
    /// empty for a passport made from one battery.
    /// </summary>
    public IReadOnlyList<(string SerialNumber, string Href)> AlsoFrom { get; init; } = [];
}

/// <summary>Where a published passport is: its version, and the battery's ID (#6) and serial number (#11).</summary>
public sealed record PassportLocation(PassportVersion Version, string Identifier, string SerialNumber)
{
    // Battery Pass · Kassem Al-Harakeh
    /// <summary>The pages' address: the battery ID for the current version, the version's own passport ID otherwise.</summary>
    public string Address => Version.DppStatus == DppStatuses.Active ? Identifier : Version.DigitalProductPassportId;
}

/// <summary>
/// The public summary and the detail page (design 12, step 3b). A passport is found by its battery ID (#6, the
/// current version), its passport ID (#5, that version) or the battery's serial number (#11). Only published
/// versions are shown: drafts stay with the team (J-6).
/// </summary>
public sealed class PassportPages(DppStore store, DemoBoundary demo, PassportReader reader, AttributeForms forms, IIdentifierScheme identifiers)
{
    /* Battery Pass - Kassem Al-Harakeh */
    /// <summary>The reader-facing title and line of each schema section, in the schema's order.</summary>
    private static readonly (string Key, string Title, string Tab, string Note)[] SectionTexts =
    [
        // "This passport", not "Passport", beside the Passport badge (W08).
        (AttributeDefinition.HeaderSection, "This passport", "This passport", "This passport and the battery it belongs to."),
        ("identifiersAndProductData", "Identifiers and product data", "Identifiers", "What the battery is and who makes it."),
        ("symbolsLabelsAndDocumentationOfConformity", "Symbols, labels and conformity", "Symbols and conformity", "The battery's symbols and its declaration of conformity."),
        ("batteryCarbonFootprint", "Carbon footprint", "Carbon footprint", "Per functional unit and per life-cycle stage."),
        ("supplyChainDueDiligence", "Due diligence", "Due diligence", "The supply chain due diligence report."),
        ("batteryMaterialsAndComposition", "Materials and composition", "Materials", "Chemistry, critical raw materials and hazardous substances."),
        ("circularityAndResourceEfficiency", "Circularity", "Circularity", "Recycled and renewable content, and the end user's role in collection and waste prevention."),
        ("performanceAndDurability", "Performance and durability", "Performance", "Capacity, voltage, power, efficiency and expected lifetime."),
    ];

    /// <summary>
    /// The passport ID (#5) and the battery ID (#6): shown once, in the header card, short, with the full address behind
    /// Copy (U21); the tabs leave them out.
    /// </summary>
    private static bool InTheHeaderCard(AttributeDefinition attribute) => attribute.Number is 5 or 6;

    /// <summary>
    /// The detail page's audience sections (design 5.1), with who sees each, named by what they hold (W02, decisions 113
    /// and 138a); their keys stay, so links to a tab keep working.
    /// </summary>
    private static readonly (Audience Audience, string Key, string Title, string Note)[] AudienceTexts =
    [
        (Audience.Purchaser, "purchaser", "Condition and use", "Seen by the battery's customer and market surveillance."),
        (Audience.Shared, "shared", "Dismantling and safety", "Seen by the battery's customer, notified bodies, market surveillance, the Commission and, per value, repairers, recyclers and treatment facilities with a legitimate interest."),
        (Audience.Authorities, "authorities", "Test reports", "Seen by notified bodies, market surveillance and the Commission."),
    ];

    private static readonly (int Number, string Label)[] CarbonStages =
    [
        (31, "Raw material acquisition"),
        (32, "Main production"),
        (33, "Distribution"),
        (34, "End of life and recycling"),
    ];

    private static readonly (int Number, string Label)[] RecycledShares = [(49, "Nickel"), (50, "Cobalt"), (51, "Lithium"), (52, "Lead")];

    /// <summary>The public summary's address. Colons stay as they are, so a battery ID reads as written.</summary>
    public static string SummaryHref(string id) => $"/dpp/{Identifiers.IdentifierForms.PagePath(id)}";

    /// <summary>The detail page's address.</summary>
    /// <summary>The public page for a reader who would otherwise be sent to the full page (decision 145).</summary>
    public static string PublicPageHref(string id) => $"{SummaryHref(id)}?public=1";

    public static string DetailHref(string id) => $"/dpp/{Identifiers.IdentifierForms.PagePath(id)}/detail";

    /// <summary>The QR code's picture of a battery, and the same picture as a file to save.</summary>
    public static string QrHref(string id) => $"/qr/{Identifiers.IdentifierForms.PagePath(id)}/svg";

    public static string QrDownloadHref(string id) => $"/qr/{Identifiers.IdentifierForms.PagePath(id)}/download";

    /// <summary>What a reader-facing source is called on the detail page.</summary>
    public static string SourceWord(string source) => source switch
    {
        "form" => "typed in the app",
        "system" => "set by the app",
        "upload" => "upload",
        "feed" => "battery system",
        "api" => "API",
        "seed" => "test data",
        _ => source,
    };

    /// <summary>
    /// The published version a battery ID (#6), passport ID (#5) or serial number (#11) names; null when there is none.
    /// A serial number counts only when exactly one published battery has it: the one with an active passport, else (an
    /// invalid or marked passport, redesign R1) the one whose latest version is published.
    /// </summary>
    public async Task<PassportVersion?> FindAsync(string? id, CancellationToken cancellationToken = default)
    {
        // A web-form ID in an address arrives with its slashes still encoded (%2F): decode it once (6d).
        var text = Uri.UnescapeDataString(id?.Trim() ?? string.Empty);
        if (text.Length == 0)
        {
            return null;
        }

        if (await store.GetVersionByPassportIdAsync(text, cancellationToken) is { } version)
        {
            return version;
        }

        if (await store.FindPackByUniqueProductIdentifierAsync(text, cancellationToken) is { } pack)
        {
            // A passport that is no longer active stays readable by its battery ID (step 4c).
            return await store.GetActiveVersionAsync(pack.Id, cancellationToken) ?? await store.GetLatestVersionAsync(pack.Id, cancellationToken);
        }

        var candidates = await store.FindPacksBySerialNumberAsync(text, cancellationToken);
        var published = new List<PassportVersion>();
        foreach (var candidate in candidates)
        {
            if (await store.GetActiveVersionAsync(candidate.Id, cancellationToken) is { } active)
            {
                published.Add(active);
            }
        }

        if (published.Count == 0)
        {
            // Marking a passport invalid leaves it no active version; it stays findable and says so (owner's point 10b).
            // A battery placed on the market again has older passports with the same serial number, made inactive; the
            // one that isn't inactive is the battery's passport (decision 34; step 6c).
            foreach (var candidate in candidates)
            {
                if (await store.GetLatestVersionAsync(candidate.Id, cancellationToken) is { DppStatus: not DppStatuses.Inactive } latest)
                {
                    published.Add(latest);
                }
            }
        }

        return published.Count == 1 ? published[0] : null;
    }

    /// <summary>The published passport an ID names, with the battery's ID and serial number; null when there is none.</summary>
    public async Task<PassportLocation?> LocateAsync(string? id, CancellationToken cancellationToken = default)
    {
        var version = await FindAsync(id, cancellationToken);
        var pack = version is null ? null : await store.GetAsync<BatteryPack>(version.PackId, cancellationToken);
        return version is null || pack is null
            ? null
            : new PassportLocation(version, PackText(pack, "uniqueProductIdentifier") ?? string.Empty, PackText(pack, "batterySerialNumber") ?? string.Empty);
    }

    /// <summary>The public summary: public data only, whoever is reading. <see cref="PassportPage.ReaderSeesMore"/> says whether the detail page has more for this reader.</summary>
    public Task<PassportPage?> SummaryAsync(Reader who, string id, CancellationToken cancellationToken = default) =>
        PageAsync(who, id, detail: false, cancellationToken);

    /// <summary>The detail page: the public data and each audience section the reader may see, every value with its origin.</summary>
    public Task<PassportPage?> DetailAsync(Reader who, string id, CancellationToken cancellationToken = default) =>
        PageAsync(who, id, detail: true, cancellationToken);

    private async Task<PassportPage?> PageAsync(Reader who, string id, bool detail, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(who);
        var version = await FindAsync(id, cancellationToken);
        var published = version is null ? null : await reader.VersionAsync(version.DigitalProductPassportId, cancellationToken);
        var sources = version is null ? null : await store.LoadSourcesAsync(version.PackId, cancellationToken);
        if (version is null || published is null || sources is null)
        {
            return null;
        }

        who = await demo.OnAsync(who, sources.Pack, cancellationToken); // a demo reader is a visitor outside the demo (finding R03)
        var clusters = await store.FindPublishedClusterIdsUsingAsync(packId: version.PackId, cancellationToken: cancellationToken);
        var everyone = PassportFilter.Cut(published.Passport, Reader.Anonymous, clusters);
        var seen = detail ? PassportFilter.Cut(published.Passport, who, clusters) : everyone;
        var family = await store.GetAsync<BatteryFamily>(sources.Model.FamilyId, cancellationToken);
        var identifier = Text(everyone, AttributeCatalog.ByNumber(6)) ?? string.Empty;
        var current = version.DppStatus == DppStatuses.Active ? null : await store.GetActiveVersionAsync(version.PackId, cancellationToken);

        var sections = SectionTexts
            .Select(section => new PassportSection(
                section.Key,
                section.Title,
                section.Tab,
                section.Note,
                Shown(seen, sources, detail, AttributeCatalog.All.Where(a => a.Audience == Audience.Public && a.Section == section.Key && !InTheHeaderCard(a)))))
            .Where(section => section.Values.Count > 0)
            .ToArray();
        var audiences = detail
            ? AudienceTexts
                .Where(audience => AttributeCatalog.All.Any(a => a.Audience == audience.Audience && AudienceRules.MaySee(who, a, clusters)))
                .Select(audience => new PassportSection(
                    audience.Key,
                    audience.Title,
                    audience.Title,
                    audience.Note,
                    Shown(seen, sources, detail, AttributeCatalog.All.Where(a => a.Audience == audience.Audience))))
                .ToArray()
            : [];

        var euPublic = BatteryPassWeb.Dpp.EuView.EuServedViews.Served(version, everyone, BatteryPassWeb.Dpp.Editing.ModelAnswersOf.Answers(sources.Model)).Document.Pub;
        var carbon = Chart(everyone, CarbonStages, "kgCO2EquivalentPerKilowattHourValue", "kgCO2-eq/kWh");
        var recycled = Chart(everyone, RecycledShares, "percentageValue", "%");
        string? Words(int number) => sections.SelectMany(section => section.Values).FirstOrDefault(value => value.Attribute.Number == number)?.Lines.FirstOrDefault()?.Text;
        return new PassportPage(
            version,
            current,
            identifier,
            family?.Name,
            // The model's own picture, else its family's (redesign R2, decision 20).
            sources.Model.PictureFileId is not null
                ? $"/dpp/models/{Uri.EscapeDataString(sources.Model.Id)}/picture"
                : family?.PictureFileId is null ? null : $"/dpp/families/{Uri.EscapeDataString(family.Id)}/picture",
            identifiers.IsTestIdentifier(identifier) || identifiers.IsTestIdentifier(version.DigitalProductPassportId),
            reader.Check(version),
            AttributeCatalog.All.Any(a => a.Audience != Audience.Public && AudienceRules.MaySee(who, a, clusters)),
            sections,
            audiences,
            carbon,
            recycled)
        {
            ModelName = sources.Model.Name,
            AnotherCustomers = clusters.Count > 0 && who.ClusterIds.Count > 0 && !who.ClusterIds.Any(clusters.Contains),
            KeyFigures = KeyFigures.From(number => Find(everyone, AttributeCatalog.ByNumber(number)), Words, carbon),
            PublicData = PublicPassport.Data(everyone, reader.PublicProof(version, everyone)),
            EuPublicData = euPublic,
            ContentSpecificationIds = euPublic[BatteryPassWeb.Dpp.EuView.EuFields.ContentSpecificationIds] is JsonArray specifications
                ? specifications.Select(specification => specification?.GetValue<string>()).OfType<string>().ToArray()
                : BatteryPassWeb.Dpp.EuView.EuFormat.ContentSpecificationIds,
            EuPublicProof = reader.EuPublicProof(version, euPublic),
            Chain = detail && (who.Roles.Contains(ReaderRole.Team) || who.Roles.Contains(ReaderRole.MarketSurveillance))
                ? await PassportChains.ForAsync(store, sources.Pack, cancellationToken)
                : [],
            ModuleCount = sources.Pack.Modules.Count,
            ModuleDescription = sources.Model.ModuleDescription,
            Notice = await NoticeAsync(version, sources.Pack, detail, detail && AudienceRules.MaySee(who, AttributeCatalog.ByNumber(22), clusters), cancellationToken),
            MarkReason = detail && sources.Pack.Mark is { Reason: { } reason } mark && version.DppStatus == mark.Status
                && (who.Roles.Contains(ReaderRole.Team) || who.Roles.Contains(ReaderRole.MarketSurveillance))
                ? $"{reason} (marked by {(mark.ByRole == "MarketSurveillance" ? "market surveillance" : "the team")}, {mark.By})"
                : null,
            MayMarkInvalid = detail && version.DppStatus == DppStatuses.Active && who.Roles.Contains(ReaderRole.MarketSurveillance),
        };
    }

    /// <summary>
    /// The S7 line: an inactive passport leads to the battery's new one (Scania's page, or another operator's address);
    /// a passport that replaces an earlier one leads back to it (design 7.5, step 4c-1), both calmly and dated (redesign
    /// R3). Only a reader who may see the battery status (#22, purchaser data) reads what happened ("Repurposed on …");
    /// everyone else reads the facts without it. Invalid and marked passports keep a warning. Null for any other passport.
    /// </summary>
    private async Task<PassportNotice?> NoticeAsync(PassportVersion version, BatteryPack pack, bool detail, bool showsStatus, CancellationToken cancellationToken)
    {
        string Href(string identifier) => detail ? DetailHref(identifier) : SummaryHref(identifier);
        if (version.DppStatus == DppStatuses.Invalid)
        {
            return new PassportNotice("Invalid", $"This passport was marked invalid on {ValueWords.Day(version.LastUpdatedUtc.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))}. Its data can't be relied on.", null, null);
        }

        if (version.DppStatus == DppStatuses.MarkedForDeletion)
        {
            return new PassportNotice("Marked for deletion", "The battery was recycled or exported. This passport stays readable until it is deleted.", null, null);
        }

        if (version.DppStatus == DppStatuses.Inactive && pack.Succession is { } succession)
        {
            var what = Happened(succession);
            var since = Day(succession.StartedAtUtc);
            if (succession.SuccessorPackId is { } successorId && await store.GetAsync<BatteryPack>(successorId, cancellationToken) is { } successor
                && PackText(successor, "uniqueProductIdentifier") is { } newIdentifier)
            {
                var text = showsStatus ? $"{what}; the battery continues on its new passport." : $"This battery continues on a new passport since {since}.";
                return new PassportNotice("Inactive", text, Href(newIdentifier), "New passport") { Calm = true };
            }

            if (succession.OtherPassport is { } other)
            {
                var link = BatteryPassWeb.Dpp.Values.WebAddress.Safe(other);
                var issuer = succession.OtherOperatorInfo ?? succession.OtherOperatorId;
                var tail = link is null ? $": {other}" : string.Empty;
                var text = showsStatus
                    ? $"{what} by {issuer}, which issued its new passport{tail}."
                    : $"This battery continues on a new passport issued by {issuer} since {since}{tail}.";
                return new PassportNotice("Inactive", text, link, link is null ? null : "New passport") { Calm = true };
            }

            return new PassportNotice("Inactive", showsStatus ? $"{what}; the battery has a new passport." : $"This battery has a new passport since {since}.", null, null) { Calm = true };
        }

        if (version.DppStatus == DppStatuses.Active && pack.SuccessorOf is { } predecessorId
            && await store.GetAsync<BatteryPack>(predecessorId, cancellationToken) is { } predecessor
            && PackText(predecessor, "uniqueProductIdentifier") is { } oldIdentifier)
        {
            var text = predecessor.Succession is not { } earlier
                ? "This passport replaces an earlier one of the same battery."
                : showsStatus
                    ? $"{Happened(earlier)}. Its earlier passport is inactive and stays readable."
                    : $"Replaces an earlier passport of this battery (since {Day(earlier.StartedAtUtc)}).";
            var also = new List<(string, string)>();
            foreach (var id in pack.EarlierPacks ?? []) // finding D17
            {
                if (await store.GetAsync<BatteryPack>(id, cancellationToken) is { } other && PackText(other, "uniqueProductIdentifier") is { } otherIdentifier)
                {
                    also.Add((PackText(other, "batterySerialNumber") ?? otherIdentifier, Href(otherIdentifier)));
                }
            }

            var notice = new PassportNotice("Active", text, Href(oldIdentifier), "Earlier passport") { Calm = true };
            return also.Count == 0 ? notice : notice with { AlsoFrom = also }; // without others, equal to the notice as before
        }

        return null;
    }

    /// <summary>What happened to the battery and when, in words: "Repurposed on 2 Nov 2026". Only for readers of #22.</summary>
    private static string Happened(Succession succession) =>
        $"{StatusBadge.Battery(succession.Status)?.Words ?? succession.Status} on {Day(succession.StartedAtUtc)}";

    private static string Day(DateTime utc) => ValueWords.Day(utc.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>The attributes' values in the cut passport, in catalogue order; the detail page adds each value's origin.</summary>
    private IReadOnlyList<ShownValue> Shown(JsonObject passport, PassportSources sources, bool detail, IEnumerable<AttributeDefinition> attributes)
    {
        var shown = new List<ShownValue>();
        // #87 shows the temperature histogram (E21; decision 120): E21 isn't listed again on its own.
        var temperatureHistogram = AttributeCatalog.FindByProperty(Histograms.TemperatureProperty)!;
        var histogramAs87 = Find(passport, temperatureHistogram) is not null;
        foreach (var attribute in attributes)
        {
            if (histogramAs87 && attribute == temperatureHistogram)
            {
                continue;
            }

            if (histogramAs87 && attribute.Property == AttributeCatalog.TemperatureInformation)
            {
                var temperatures = Find(passport, temperatureHistogram);
                var histogramLines = ValueWords.Lines(forms.For(temperatureHistogram), temperatures);
                if (histogramLines.Count > 0)
                {
                    shown.Add(new ShownValue(attribute, histogramLines, detail ? Origin(temperatureHistogram, sources, temperatures) : null)
                    {
                        Histogram = Histograms.SecondsPerBand(Histograms.Temperature, temperatures),
                    });
                }

                continue;
            }

            // #83 shows the charging and the discharging cycles on two lines (decision 123): E23 and E24 aren't listed again.
            if (AttributeCatalog.CycleValues.Contains(attribute))
            {
                continue;
            }

            if (attribute.Property == AttributeCatalog.FullCycles)
            {
                if (CycleLines(passport, sources, detail) is { } cycles)
                {
                    shown.Add(cycles);
                }

                continue;
            }

            var value = Find(passport, attribute);
            var lines = EuHeaderLines(attribute, value) ?? ValueWords.Lines(forms.For(attribute), value);
            if (lines.Count == 0)
            {
                continue;
            }

            shown.Add(new ShownValue(attribute, lines, detail ? Origin(attribute, sources, value) : null)
            {
                Histogram = Histograms.Of(attribute.Property) is { } histogram ? Histograms.SecondsPerBand(histogram, value) : null,
            });
        }

        return shown;
    }

    /// <summary>
    /// #83 on two lines (decision 123): "Charging cycles" from E23 and "Discharging cycles" from E24, each falling back
    /// on #83's combined count when the battery hasn't sent it (an export or file with only the combined count, or a
    /// value stored before) or when #83 was measured later (the passport leaves such a count out, see
    /// <see cref="PassportAssembler.OlderThanTheCombinedCount"/>). Dated by the first count shown that is the battery's own (E23, then E24), else by #83.
    /// Null when the battery has none of the three.
    /// </summary>
    private ShownValue? CycleLines(JsonObject passport, PassportSources sources, bool detail)
    {
        var full = AttributeCatalog.ByNumber(83);
        var fullValue = Find(passport, full);
        var lines = new List<ValueLine>();
        AttributeDefinition? dating = null;
        foreach (var count in AttributeCatalog.CycleValues)
        {
            var own = Find(passport, count);
            var (attribute, value) = own is not null ? (count, own) : (full, fullValue);
            if (ValueWords.Lines(forms.For(attribute), value) is [{ } line, ..])
            {
                lines.Add(new ValueLine(count.Name, line.Text));
                dating ??= own is not null ? count : null;
            }
        }

        if (lines.Count == 0)
        {
            return null;
        }

        dating ??= full;
        return new ShownValue(full, lines, detail ? Origin(dating, sources, Find(passport, dating)) : null);
    }

    /// <summary>
    /// #1 and #3 in the EU format's values, as the EU view sends them (decision 125): the EU batteries data format's
    /// release, and "item". Every version shows them so; the signed passport keeps its own #1 and #3. Null for every other
    /// attribute, and for a version that has no #1 or #3.
    /// </summary>
    private static IReadOnlyList<ValueLine>? EuHeaderLines(AttributeDefinition attribute, JsonNode? value) =>
        value is null ? null : attribute.Number switch
        {
            1 => [new ValueLine(null, BatteryPassWeb.Dpp.EuView.EuFormat.BatteriesFormatWords)],
            3 => [new ValueLine(null, BatteryPassWeb.Dpp.EuView.EuFormat.Granularity)],
            _ => null,
        };

    /// <summary>
    /// The stored value's time and source, when the stored value is still the one shown. An archived version may show a
    /// value that has changed since; its origin isn't known any more, so none is given. #1–#5 are set by the app. The
    /// detail page and the API (3c) both show it.
    /// </summary>
    public static ValueOrigin? Origin(AttributeDefinition attribute, PassportSources sources, JsonNode? shown)
    {
        var stored = attribute.Property == AttributeCatalog.TemperatureInformation
            ? TemperatureInformation.Of(sources.Pack.Values) // an old typed temperature (T87, decision 120)
            : SourceValues.Of(attribute, sources); // the software version's Performance values included (SV1)
        // Compared as the passport carries it: #42 and E9 are kept as the EU's addresses and published as words (R1 round two, L7).
        return stored is null || !FormValues.SameValue(PassportAssembler.Published(attribute, stored.Value), shown)
            ? null
            : new ValueOrigin(stored.GeneratedAtUtc, stored.Source, attribute.Change == ChangeRule.Live);
    }

    private static IReadOnlyList<ChartPart> Chart(JsonObject passport, (int Number, string Label)[] parts, string valueName, string unit) =>
        parts
            .Select(part => (part.Label, Value: ValueWords.Decimal(Find(passport, AttributeCatalog.ByNumber(part.Number))?[valueName])))
            .Where(part => part.Value is not null)
            .Select(part => new ChartPart(part.Label, part.Value!.Value, unit))
            .ToArray();

    private static JsonNode? Find(JsonObject passport, AttributeDefinition attribute)
    {
        JsonNode? node = passport;
        foreach (var name in attribute.Path.Split('.'))
        {
            node = node?[name];
        }

        return node;
    }

    private static string? Text(JsonObject passport, AttributeDefinition attribute) =>
        Find(passport, attribute) is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static string? PackText(BatteryPack pack, string property) =>
        pack.Values.GetValueOrDefault(property)?.Value is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static string Escape(string id) => Uri.EscapeDataString(id).Replace("%3A", ":", StringComparison.Ordinal);
}
