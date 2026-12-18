// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Forms;
using BatteryPassWeb.Dpp.Identifiers;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;

namespace BatteryPassWeb.Dpp.Pages;

/// <summary>What was typed into a record's editor: the values that differ from the stored ones, and every text as typed.</summary>
public sealed record EditorPost(
    IReadOnlyDictionary<string, JsonNode> Changed,
    IReadOnlyDictionary<string, string> Texts,
    IReadOnlyDictionary<string, int> Rows)
{
    // Part of Battery Pass, by Kassem Al-Harakeh.
    private static readonly IReadOnlySet<string> None = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Stored values whose fields were emptied on the page: the team removes them.</summary>
    public IReadOnlySet<string> Removals { get; init; } = None;

    /// <summary>Fields edited on the page whose stored value someone else changed after the page was opened.</summary>
    public IReadOnlySet<string> Conflicts { get; init; } = None;

    /// <summary>The fields edited on the page; null when the page sent no stamp, so every field counts as edited.</summary>
    public IReadOnlySet<string>? Edited { get; init; }

    /// <summary>When the typed values were measured (live values, design 7.3); the save time when null.</summary>
    public DateTime? MeasuredAtUtc { get; init; }

    public bool WasEdited(string property) => Edited is null || Edited.Contains(property);
}

/// <summary>A published passport that a change reaches, with the version it is on now.</summary>
public sealed record AffectedPassport(string PackId, string SerialNumber, string? ClusterId, int CurrentVersion);

public enum EditorOutcome
{
    // Author: Kassem Al-Harakeh.
    Saved,
    NothingChanged,
    Refused,
    NeedsConfirmation,
    NotFound,
}

/// <summary>
/// The result of saving an editor. <see cref="EditorOutcome.Refused"/> means some values were refused and the others
/// saved (J-12); <see cref="EditorOutcome.NeedsConfirmation"/> means nothing was saved yet because the change would
/// publish new versions of <see cref="Affected"/>. After a save, <see cref="Affected"/> lists the passports that got one.
/// </summary>
public sealed record EditorSave(EditorOutcome Outcome, IReadOnlyList<KeyResult> Keys, IReadOnlyList<AffectedPassport> Affected)
{
    // Battery Pass code by Kassem Al-Harakeh - see LICENSE.
    /// <summary>
    /// After a save: the published passports the change reached that couldn't get their new version (decision 9, R01):
    /// their published version stays until what they need is filled in. Their battery pages say what.
    /// </summary>
    public IReadOnlyList<AffectedPassport> KeptTheirVersion { get; init; } = [];

    /// <summary>After a save: what each published passport the change reached got (round two, A3), with its serial number.</summary>
    public IReadOnlyList<(PassportOutcome Outcome, string SerialNumber)> Outcomes { get; init; } = [];

    public int SavedCount => Keys.Count(key => key.Outcome == KeyOutcome.Saved);

    /// <summary>The readings measured before the saved ones, kept in the history only (decision 132).</summary>
    public int HistoryOnlyCount => Keys.Count(key => key.Outcome == KeyOutcome.HistoryOnly);

    /// <summary>
    /// "1 value kept in the history only: older than the saved reading." (the shared review's point 2); empty without one.
    /// </summary>
    public string HistoryOnlyWords => HistoryOnlyCount == 0
        ? string.Empty
        : $"{Words.Count(HistoryOnlyCount, "value")} kept in the history only: older than the saved reading.";

    /// <summary>
    /// The live values form's line after a save: what was saved, what went into the history only, then what the passport
    /// got; when only older readings came, only that, since the passport didn't change.
    /// </summary>
    public string LiveSavedWords(string done) => SavedCount == 0 && RemovedCount == 0 && HistoryOnlyCount > 0
        ? HistoryOnlyWords
        : string.Join(" ", new[] { done, HistoryOnlyWords, PublishWords.AfterLiveValues(Outcomes) }.Where(part => part.Length > 0));

    public int RemovedCount => Keys.Count(key => key.Outcome == KeyOutcome.Removed);

    public int RefusedCount => Keys.Count(key => key.Outcome == KeyOutcome.Rejected);

    /// <summary>The refused values in plain words, with the parts of a grouped value they are about, by attribute property.</summary>
    public IReadOnlyDictionary<string, Refusal> Refusals(AttributeForms forms) => Keys
        .Where(key => key.Outcome == KeyOutcome.Rejected && AttributeCatalog.FindByProperty(key.Key) is not null)
        .ToDictionary(
            key => key.Key,
            key =>
            {
                var form = forms.For(AttributeCatalog.FindByProperty(key.Key)!);
                return new Refusal(RefusalWording.Describe(form, key.Message), RefusalWording.Parts(form, key.Message));
            },
            StringComparer.Ordinal);
}

/// <summary>Why a value was refused, in plain words, and which inputs of a grouped value it is about.</summary>
public sealed record Refusal(string Text, IReadOnlySet<string> Parts);

/// <summary>One attribute on an editor page, with what its inputs show and whether the record has a value for it.</summary>
public sealed record EditorField(
    AttributeForm Form,
    IReadOnlyDictionary<string, string> Texts,
    int Rows,
    string? Refusal,
    DppDocument? Document,
    bool HasValue)
{
    /* Battery Pass - Kassem Al-Harakeh */
    public AttributeDefinition Attribute => Form.Attribute;

    /// <summary>The inputs of a grouped value the refusal is about; empty means the whole field.</summary>
    public IReadOnlySet<string> RefusedParts { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>For a document field without an uploaded file in the app: the link its stored value points to.</summary>
    public string? StoredLink { get; init; }

    /// <summary>
    /// A document of a model or batch whose file may be uploaded here: a restricted one always, a public one beside its
    /// web link (decision 101).
    /// </summary>
    public bool TakesAFile { get; init; }

    /// <summary>The model's answers to its three questions (R01), which decide whether a conditional value is needed.</summary>
    public ModelAnswers Answers { get; init; } = ModelAnswers.NotAnswered;

    /// <summary>Whether the passport needs this value before it is published (<see cref="PassportNeeds"/>).</summary>
    public Need Need => PassportNeeds.NeedOf(Attribute, Answers);

    /// <summary>
    /// Empty although the passport needs it before publishing (<see cref="PassportNeeds"/>): what the team still has to
    /// fill in. Values needed only later, and conditional values the model's answers don't ask for, are not counted.
    /// </summary>
    public bool IsMissing => (!HasValue || Lacking is not null) && Need == Need.Required;

    /// <summary>What the stored value still lacks (<see cref="PassportNeeds.Lacking"/>), such as "the test temperatures"; null when nothing.</summary>
    public string? Lacking { get; init; }

    /// <summary>The mark of a missing value: "Missing", or what part of it is missing.</summary>
    public string MissingWords => Lacking is null || !HasValue ? "Missing" : $"Missing {Lacking}";

    /// <summary>For a conditional value, the short line that says whether this model needs it; null for the others.</summary>
    public string? NeedLine => PassportNeeds.EditorLine(Attribute, Answers);

    /// <summary>True on a battery's own editors (its values and live values, and the status window).</summary>
    public bool OnABattery { get; init; }

    /// <summary>
    /// "Demo value" or "Demo file" while the stored value is still the demo's example (decision 138, point 5): set by the
    /// product data pages from the rule of their list (<see cref="Editing.ExampleValues.ByProperty"/>); null otherwise.
    /// </summary>
    public string? DemoMarker { get; init; }

    /// <summary>True when this input of a grouped value should be marked as refused.</summary>
    public bool IsRefused(FormInput input) =>
        Refusal is not null && (RefusedParts.Count == 0 || RefusedParts.Contains(input.Path));

    /// <summary>Who may see the value (or download the document), in words: design 5.2, the rule of <c>AudienceRules.MaySee</c>.</summary>
    public string SeenBy => Attribute.Audience switch
    {
        Audience.Authorities => "notified bodies, market surveillance, the Commission and your team",
        Audience.Shared => $"{SharedGroups()}, the battery's cluster, notified bodies, market surveillance, the Commission and your team",
        Audience.Purchaser => "the battery's cluster, market surveillance and your team",
        _ => "everyone",
    };

    /// <summary><see cref="SeenBy"/> in the words of a reader outside the team, e.g. a customer's admin (step 4a): "customer" in place of "cluster" (W07).</summary>
    public string SeenByOutsideTheTeam => SeenBy.Replace("your team", "the team", StringComparison.Ordinal).Replace("the battery's cluster", "the battery's customer", StringComparison.Ordinal);

    private string SharedGroups()
    {
        var groups = new List<string>();
        if (Attribute.SharedWith.HasFlag(LegitimateInterestGroups.Repair))
        {
            groups.Add("repairers and remanufacturers");
        }

        if (Attribute.SharedWith.HasFlag(LegitimateInterestGroups.Recycling))
        {
            groups.Add("recyclers");
        }

        if (Attribute.SharedWith.HasFlag(LegitimateInterestGroups.Treatment))
        {
            groups.Add("treatment facilities");
        }

        return string.Join(", ", groups);
    }

    public string Text(string fieldName) => Texts.GetValueOrDefault(fieldName, string.Empty);

    /// <summary>The requirement in the grey marker: the file's M, (M) or C, and whether it is needed by February 2027.</summary>
    public string Marker => AttributeCatalog.RecycledContentShares.Contains(Attribute.Number)
        ? "Not needed from Feb 2027"
        : Attribute.Requirement == Requirement.Conditional
            ? "Conditional"
            : Need == Need.Required ? "Required by Feb 2027" : "Required later";

    /// <summary>Who may see the value, shown only when it isn't public.</summary>
    public string? AudienceLabel => Attribute.Audience switch
    {
        Audience.Purchaser => "Purchaser",
        Audience.Shared => "Shared",
        Audience.Authorities => "Authorities",
        _ => null,
    };
}

/// <summary>A group of fields with its side-menu entry and intro line; one per schema section.</summary>
public sealed record EditorSection(string Id, string Title, string Note, IReadOnlyList<EditorField> Fields)
{
    // Battery Pass · Kassem Al-Harakeh
    public int Filled => Fields.Count(item => item.HasValue);

    public int Missing => Fields.Count(item => item.IsMissing);
}

/// <summary>
/// The editor behind the model, batch, site and operator pages (design 6.2, decision 23): it shows a record's attributes
/// grouped by schema section, reads what was typed, keeps only the values that changed, asks before a change publishes
/// new versions, and saves through the save pipeline.
/// </summary>
public sealed class RecordEditor(AttributeForms forms, SavePipeline pipeline, DppStore store, DocumentStore documents, PublicationService? publication = null, DppLinks? links = null, SoftwareVersionsSwitch? softwareVersions = null, TimeProvider? clock = null)
{
    // Written by Kassem Al-Harakeh for Battery Pass.
    /// <summary>
    /// Decision 127: whether the software versions are shown. Off, a model's editor has its Performance and durability
    /// section again, which edits the values of the model's one version behind the scenes. Without the setting (tests
    /// that build the services themselves) it is on, as SV1 built it; the app reads the setting, off when missing.
    /// </summary>
    public SoftwareVersionsSwitch SoftwareVersions => softwareVersions ?? SoftwareVersionsSwitch.On;

    /// <summary>
    /// The attributes a record's editor shows: <see cref="AttributesOf"/>, and for a model while the software versions
    /// are hidden its version's Performance and durability values too, in catalogue order (decision 127).
    /// </summary>
    public IReadOnlyList<AttributeDefinition> EditedAttributes(TargetKind kind) =>
        kind == TargetKind.Model && SoftwareVersions.IsOff ? ModelWithVersionAttributes : AttributesOf(kind);

    /// <summary>A model's own attributes and its software version's, in catalogue order.</summary>
    public static IReadOnlyList<AttributeDefinition> ModelWithVersionAttributes { get; } = AttributeCatalog.All
        .Where(attribute => attribute.Storage is StorageLocation.Model or StorageLocation.Version or StorageLocation.VersionWithPackOverride)
        .ToArray();

    /// <summary>True for a value that a model's software version holds (package SV1).</summary>
    public static bool IsVersionProperty(string property) =>
        AttributeCatalog.FindByProperty(property)?.Storage is StorageLocation.Version or StorageLocation.VersionWithPackOverride;

    /// <summary>The title and intro line of each schema section.</summary>
    private static readonly Dictionary<string, (string Title, string Note)> SectionTexts = new(StringComparer.Ordinal)
    {
        [AttributeDefinition.HeaderSection] = ("Identifiers", "The operator's unique identifier, as registered."),
        ["identifiersAndProductData"] = ("Identifiers and product data", "What the battery is and who makes it."),
        ["symbolsLabelsAndDocumentationOfConformity"] = ("Symbols, labels and conformity", "Public documents are a link to your website or a file you upload here; test reports are uploaded and shown only to authorities."),
        ["batteryCarbonFootprint"] = ("Carbon footprint", "Per functional unit and per life-cycle stage. Not needed until after February 2027; the EU's format for it is still to come in an implementing act."),
        ["supplyChainDueDiligence"] = ("Due diligence", "A link to your supply chain due diligence report, or the report as a file. Required from 18 August 2028."),
        ["batteryMaterialsAndComposition"] = ("Materials and composition", "Chemistry, critical raw materials and hazardous substances."),
        ["circularityAndResourceEfficiency"] = ("Circularity", "Recycled and renewable content, and what repairers, recyclers and end users need to know."),
        ["performanceAndDurability"] = ("Performance and durability", "Fades and expected lifetime are starting values; each battery re-states them when its status changes."),
    };

    public AttributeForms Forms => forms;

    /// <summary>A section's intro line on a record's editor (the date notes of decision 140 among them).</summary>
    public static string SectionNote(TargetKind kind, string section) => Note(kind, section);

    // A site's and an operator's few values sit in the model's sections; their intro says what they are about.
    private static string Note(TargetKind kind, string section) => (kind, section) switch
    {
        (TargetKind.Site, "identifiersAndProductData") => "The manufacturer and the place where the batteries are made.",
        (TargetKind.Operator, "identifiersAndProductData") => "The economic operator that places the batteries on the market.",
        (TargetKind.Pack, "identifiersAndProductData") => "This battery's own values. The serial number, manufacturing date and warranty are fixed once its passport is published.",
        (TargetKind.Version, "performanceAndDurability") => "This software version's values. Fades and expected lifetime are starting values; each battery re-states them when its status changes.",
        (TargetKind.Pack, "performanceAndDurability") => "Measured on the battery. Its battery system sends them; type them here before it does, for example the end-of-line values, or to correct one.",
        _ => SectionTexts[section].Note,
    };

    /// <summary>
    /// The attributes the team edits on a model, batch, site or operator, in catalogue order; for a pack, the values the
    /// team types (#11, #13, #17, #19). A pack's live values have their own form (<see cref="LiveAttributes"/>).
    /// </summary>
    public static IReadOnlyList<AttributeDefinition> AttributesOf(TargetKind kind) => AttributeCatalog.All
        .Where(attribute => kind switch
        {
            TargetKind.Model => attribute.Storage == StorageLocation.Model,
            TargetKind.Version => attribute.Storage is StorageLocation.Version or StorageLocation.VersionWithPackOverride,
            TargetKind.Batch => attribute.Storage == StorageLocation.Batch,
            TargetKind.Site => attribute.Storage == StorageLocation.Site,
            TargetKind.Operator => attribute.Storage == StorageLocation.Operator,
            TargetKind.Pack => IsTypedPackValue(attribute),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        })
        .ToArray();

    /// <summary>
    /// The live values (#63, E23, E24): the battery system feeds them, and the team types them too, for example the
    /// end-of-line values a draft needs before publication (design 7.1). They change in place, without a new version. #87
    /// isn't among them: the pages show the temperature histogram E21 there (decision 120). Nor are the histograms E21 and E22: nobody types 24
    /// numbers, they come with the battery system's export (package HI). Nor is #83, the combined count: the form takes the
    /// charging and the discharging cycles (E23, E24; decision 123), which #83 shows; feeds, calls and files still send #83.
    /// </summary>
    public static IReadOnlyList<AttributeDefinition> LiveAttributes { get; } = AttributeCatalog.All
        .Where(attribute => attribute.Change == ChangeRule.Live && attribute.Editors.HasFlag(AttributeEditors.BatterySystemFeed))
        .Where(attribute => !Histograms.IsHistogram(attribute.Property) && attribute.Property != AttributeCatalog.FullCycles)
        .ToArray();

    // #6 and #92 are the app's, #22 changes only through the status change (step 4), the live values have their own form.
    private static bool IsTypedPackValue(AttributeDefinition attribute) =>
        attribute.Storage == StorageLocation.Pack
        && attribute.Editors.HasFlag(AttributeEditors.Team)
        && attribute.Change is ChangeRule.Fixed or ChangeRule.IfProviderChanges;

    /// <summary>How many of the record's attributes have a value.</summary>
    public static int CountFilled(TargetKind kind, IReadOnlyDictionary<string, AttributeValue> stored) =>
        AttributesOf(kind).Count(attribute => stored.ContainsKey(attribute.Property));

    /// <summary>
    /// How many of the record's values the passport needs before publishing are still empty (see <see cref="EditorField.IsMissing"/>).
    /// <paramref name="answers"/> are the model's (for a model, or a battery of it); a batch, site or operator has no value they decide.
    /// </summary>
    public static int CountMissing(TargetKind kind, IReadOnlyDictionary<string, AttributeValue> stored, ModelAnswers answers) =>
        AttributesOf(kind).Count(attribute => PassportNeeds.IsMissing(attribute, stored.GetValueOrDefault(attribute.Property)?.Value, answers));

    /// <summary>
    /// The values the schema allows only one way, which have no input (#20 battery category). A new record starts with
    /// them, so they never show as missing and a save counts only what was typed.
    /// </summary>
    public IReadOnlyDictionary<string, JsonNode> OneWayValues(TargetKind kind) =>
        AttributesOf(kind)
            .Select(forms.For)
            .Where(form => form.Kind == FormKind.Fixed)
            .ToDictionary(form => form.Attribute.Property, form => FormValues.Read(form, _ => null)!, StringComparer.Ordinal);

    /// <summary>
    /// What the page shows, as a short fingerprint per field (and one for the name): the page posts it back, so a save
    /// can tell the fields edited on the page from those it only showed. A page left open then never undoes a newer
    /// value saved by someone else, an upload or a feed.
    /// </summary>
    public string Stamp(TargetKind kind, IReadOnlyDictionary<string, AttributeValue> stored, string? name) =>
        Stamp(AttributesOf(kind), stored, name);

    /// <summary>The stamp of a form that shows only these <paramref name="attributes"/> (e.g. a pack's live values).</summary>
    public string Stamp(IReadOnlyList<AttributeDefinition> attributes, IReadOnlyDictionary<string, AttributeValue> stored, string? name)
    {
        ArgumentNullException.ThrowIfNull(attributes);
        ArgumentNullException.ThrowIfNull(stored);
        var parts = attributes
            .Select(forms.For)
            .Where(form => form.Kind is not (FormKind.Upload or FormKind.Fixed))
            .Select(form => $"{form.Attribute.Property}:{Fingerprint(FormValues.Show(form, stored.GetValueOrDefault(form.Attribute.Property)?.Value))}");
        return string.Join(',', name is null ? parts : parts.Prepend($"{NameKey}:{Fingerprint([new(NameKey, name)])}"));
    }

    /// <summary>True when the posted name differs from the one the page showed (always, when the page sent no stamp).</summary>
    public static bool NameEdited(string? stamp, string? postedName) =>
        ParseStamp(stamp)?.GetValueOrDefault(NameKey) is not { } shown || shown != Fingerprint([new(NameKey, postedName ?? string.Empty)]);

    /// <summary>
    /// Reads the posted form. With the page's <paramref name="stamp"/>, only the fields edited on the page count: an
    /// edited field that differs from the stored value is a change, an emptied one a removal, and one whose stored value
    /// someone else changed meanwhile a conflict. Without a stamp, every non-blank value that differs is a change and
    /// nothing is removed.
    /// </summary>
    /// <param name="field">Gives the posted text of a field name, or null when it wasn't posted.</param>
    public EditorPost Read(TargetKind kind, IReadOnlyDictionary<string, AttributeValue> stored, Func<string, string?> field, string? stamp = null) =>
        Read(AttributesOf(kind), stored, field, stamp);

    /// <summary>Reads a form that shows only these <paramref name="attributes"/>, by the rules above.</summary>
    public EditorPost Read(IReadOnlyList<AttributeDefinition> attributes, IReadOnlyDictionary<string, AttributeValue> stored, Func<string, string?> field, string? stamp = null)
    {
        ArgumentNullException.ThrowIfNull(attributes);
        ArgumentNullException.ThrowIfNull(stored);
        ArgumentNullException.ThrowIfNull(field);
        field = WithActorIdsJoined(attributes, field);
        var shown = ParseStamp(stamp);
        var changed = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        var rows = new Dictionary<string, int>(StringComparer.Ordinal);
        var edited = new HashSet<string>(StringComparer.Ordinal);
        var removals = new HashSet<string>(StringComparer.Ordinal);
        var conflicts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var attribute in attributes)
        {
            var form = forms.For(attribute);
            var count = form.Kind == FormKind.Rows && int.TryParse(field(form.RowCountField), out var posted) ? posted : 0;
            rows[attribute.Property] = count;
            var names = FieldNames(form, count).ToArray();
            foreach (var name in names)
            {
                texts[name] = field(name) ?? string.Empty;
            }

            // A period's unit without a number is no value (W05): the page always posts a unit.
            foreach (var input in form.Inputs.Where(input => input.Kind == InputKind.Duration && form.Kind == FormKind.Single))
            {
                if (string.IsNullOrWhiteSpace(texts[form.FieldName(input)]))
                {
                    texts[AttributeForm.UnitField(form.FieldName(input))] = string.Empty;
                }
            }

            var current = stored.GetValueOrDefault(attribute.Property)?.Value;
            var wasShown = shown?.GetValueOrDefault(attribute.Property);
            if (wasShown is not null)
            {
                if (Fingerprint(names.Select(name => new KeyValuePair<string, string>(name, texts[name]))) == wasShown)
                {
                    continue; // not edited on the page: whatever is stored now stays
                }

                edited.Add(attribute.Property);
            }

            var changedMeanwhile = wasShown is not null && Fingerprint(FormValues.Show(form, current)) != wasShown;
            var value = FormValues.Merge(form, current, FormValues.Read(form, field));
            if (value is null)
            {
                // Emptied on the page: a removal, only when the page says it was edited there.
                if (wasShown is not null && current is not null && names.All(name => string.IsNullOrWhiteSpace(texts[name])))
                {
                    (changedMeanwhile ? conflicts : removals).Add(attribute.Property);
                }

                continue;
            }

            if (FormValues.Same(form, current, value))
            {
                continue;
            }

            if (changedMeanwhile)
            {
                conflicts.Add(attribute.Property);
                continue;
            }

            changed[attribute.Property] = value;
        }

        return new EditorPost(changed, texts, rows)
        {
            Edited = shown is null ? null : edited,
            Removals = removals,
            Conflicts = conflicts,
        };
    }

    /// <summary>Gives these batches the app's label where they have none (E8; see <see cref="SavePipeline.FillBatchLabelsAsync"/>).</summary>
    public Task<IReadOnlyList<string>> FillBatchLabelsAsync(string who, IEnumerable<string> batchIds, CancellationToken cancellationToken = default) =>
        pipeline.FillBatchLabelsAsync(ChangeSender.Team(who), batchIds, cancellationToken);

    /// <summary>
    /// The values a field was posted with, one per line, for <see cref="Read(TargetKind, IReadOnlyDictionary{string, AttributeValue}, Func{string, string?}, string?)"/>:
    /// a choice of the EU's lists posts each ticked box as a value of its own, and a name may hold a comma (round two, L3).
    /// A field posted once is its value.
    /// </summary>
    public static string Posted(IEnumerable<string?> values) => string.Join('\n', values);

    private const string NameKey = "@name";

    private static Dictionary<string, string>? ParseStamp(string? stamp)
    {
        if (string.IsNullOrWhiteSpace(stamp))
        {
            return null;
        }

        var parsed = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in stamp.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var colon = part.LastIndexOf(':');
            if (colon > 0)
            {
                parsed[part[..colon]] = part[(colon + 1)..];
            }
        }

        return parsed;
    }

    /// <summary>
    /// A short fingerprint of a field's texts: the non-blank ones, trimmed, with browser line endings evened out, so
    /// an untouched field posts back exactly the fingerprint it was shown with.
    /// </summary>
    private static string Fingerprint(IEnumerable<KeyValuePair<string, string>> texts)
    {
        var canonical = new StringBuilder();
        foreach (var (name, text) in texts
            .Select(entry => (entry.Key, Text: entry.Value.Replace("\r\n", "\n", StringComparison.Ordinal).Trim()))
            .Where(entry => entry.Text.Length > 0)
            .OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            canonical.Append(name).Append('\u001f').Append(text).Append('\u001e');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString())), 0, 6).ToLower(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The editor's sections. Without <paramref name="post"/> the fields show the stored values; with it, what was typed,
    /// so a refused value can be corrected in place.
    /// </summary>
    /// <param name="answers">The model's answers (for a model, or a battery of it); a batch, site or operator has no value they decide.</param>
    public Task<IReadOnlyList<EditorSection>> SectionsAsync(
        TargetKind kind,
        string id,
        IReadOnlyDictionary<string, AttributeValue> stored,
        ModelAnswers answers,
        EditorPost? post = null,
        IReadOnlyDictionary<string, Refusal>? refusals = null,
        CancellationToken cancellationToken = default) =>
        SectionsAsync(kind, id, AttributesOf(kind), stored, answers, post, refusals, cancellationToken);

    /// <summary>The sections of a form that shows only these <paramref name="attributes"/> of the record.</summary>
    public async Task<IReadOnlyList<EditorSection>> SectionsAsync(
        TargetKind kind,
        string id,
        IReadOnlyList<AttributeDefinition> attributes,
        IReadOnlyDictionary<string, AttributeValue> stored,
        ModelAnswers answers,
        EditorPost? post = null,
        IReadOnlyDictionary<string, Refusal>? refusals = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(attributes);
        ArgumentNullException.ThrowIfNull(stored);
        ArgumentNullException.ThrowIfNull(answers);
        var fields = new List<EditorField>();
        foreach (var attribute in attributes)
        {
            var form = forms.For(attribute);
            var value = stored.GetValueOrDefault(attribute.Property)?.Value;

            // After a post, a field edited on the page shows what was typed; the others show what is stored now.
            var typed = post is not null && post.WasEdited(attribute.Property);
            var texts = typed ? post!.Texts : FormValues.Show(form, value);

            // Rows show the stored ones plus one blank row to add another; as typed, exactly the rows that were posted.
            var rows = typed ? post!.Rows.GetValueOrDefault(attribute.Property) : FormValues.RowCount(value) + 1;
            var takesAFile = form.Kind == FormKind.Upload
                || (kind is TargetKind.Model or TargetKind.Batch && DppLinks.PublicDocumentProperties.Contains(attribute.Property));
            var document = form.Kind == FormKind.Upload
                ? (await documents.ListAsync(kind, id, attribute.Property, cancellationToken)).FirstOrDefault()
                : takesAFile ? await LinkedFileAsync(kind, id, attribute.Property, value, cancellationToken) : null;
            var refusal = refusals?.GetValueOrDefault(attribute.Property);
            fields.Add(new EditorField(form, texts, rows, refusal?.Text, document, value is not null)
            {
                RefusedParts = refusal?.Parts ?? new HashSet<string>(StringComparer.Ordinal),
                Answers = answers,
                OnABattery = kind == TargetKind.Pack,
                Lacking = PassportNeeds.Lacking(attribute, value),
                StoredLink = form.Kind == FormKind.Upload && value?["url"] is JsonValue url && url.TryGetValue<string>(out var link) ? link : null,
                TakesAFile = takesAFile,
            });
        }

        return fields
            .GroupBy(field => field.Attribute.Section)
            .Select(group => new EditorSection($"section-{group.Key}", SectionTexts[group.Key].Title, Note(kind, group.Key), group.ToArray()))
            .ToArray();
    }

    /// <summary>
    /// Saves the changed values. A change that would publish new versions of published passports is only saved once
    /// <paramref name="confirmed"/>; until then the result lists those passports and nothing is stored.
    /// </summary>
    public async Task<EditorSave> SaveAsync(ChangeSender sender, TargetKind kind, string id, EditorPost post, bool confirmed, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(post);
        if (kind == TargetKind.Model && SoftwareVersions.IsOff && Touches(post, IsVersionProperty))
        {
            return await SaveModelWithVersionAsync(sender, id, post, confirmed, cancellationToken);
        }

        var conflicts = post.Conflicts.Select(key => new KeyResult(key, KeyOutcome.Rejected, ConflictMessage)).ToArray();
        if (post.Changed.Count == 0 && post.Removals.Count == 0)
        {
            return conflicts.Length > 0
                ? new EditorSave(EditorOutcome.Refused, conflicts, [])
                : new EditorSave(EditorOutcome.NothingChanged, [], []);
        }

        var changes = new ChangeSet(
            kind,
            id,
            post.Changed.ToDictionary(entry => entry.Key, entry => (JsonNode?)entry.Value.DeepClone(), StringComparer.Ordinal),
            "form",
            post.MeasuredAtUtc,
            post.Removals.ToArray());
        var preview = await pipeline.SaveAsync(sender, changes, preview: true, cancellationToken);
        if (!preview.Found)
        {
            return new EditorSave(EditorOutcome.NotFound, [], []);
        }

        var publishes = preview.Keys.Any(key => key.Outcome is KeyOutcome.Saved or KeyOutcome.Removed && AttributeCatalog.FindByProperty(key.Key)?.Change != ChangeRule.Live);
        var affected = publishes ? await AffectedAsync(kind, id, cancellationToken) : [];
        if (affected.Count > 0 && !confirmed)
        {
            return new EditorSave(EditorOutcome.NeedsConfirmation, [.. preview.Keys, .. conflicts], affected);
        }

        // Saved or refused: Affected now lists the passports that got a new version, KeptTheirVersion those that couldn't.
        // A battery's live values reach its own passport too: a change waiting there may follow them (round two, A1).
        var reached = kind == TargetKind.Pack && affected.Count == 0 ? await AffectedAsync(kind, id, cancellationToken) : affected;
        var result = await pipeline.SaveAsync(sender, changes, preview: false, cancellationToken);
        IReadOnlyList<KeyResult> keys = [.. result.Keys, .. conflicts];
        var outcomes = result.Saved ? await OutcomesAsync(reached, cancellationToken) : [];
        var outcome = keys.Any(key => key.Outcome == KeyOutcome.Rejected) ? EditorOutcome.Refused : EditorOutcome.Saved;
        return new EditorSave(outcome, keys, Having(PublishOutcome.NewVersion))
        {
            KeptTheirVersion = Having(PublishOutcome.HeldBack),
            Outcomes = outcomes,
        };

        AffectedPassport[] Having(PublishOutcome kind) =>
            reached.Where(passport => outcomes.Any(item => item.Outcome.PackId == passport.PackId && item.Outcome.Outcome == kind)).ToArray();
    }

    private static bool Touches(EditorPost post, Func<string, bool> which) =>
        post.Changed.Keys.Any(which) || post.Removals.Any(which) || post.Conflicts.Any(which);

    /// <summary>The part of a post about these values; what was typed stays whole, for showing the page again.</summary>
    private static EditorPost Part(EditorPost post, Func<string, bool> which) => post with
    {
        Changed = post.Changed.Where(entry => which(entry.Key)).ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal),
        Removals = post.Removals.Where(which).ToHashSet(StringComparer.Ordinal),
        Conflicts = post.Conflicts.Where(which).ToHashSet(StringComparer.Ordinal),
    };

    /// <summary>
    /// Decision 127: a model's editor while the software versions are hidden. Its own values go to the model, its
    /// Performance and durability values to its one software version (made now if it has none). Both parts are judged
    /// before either is stored, one confirmation covers the passports either reaches, and each battery gets one new
    /// version for the two saves.
    /// </summary>
    private async Task<EditorSave> SaveModelWithVersionAsync(ChangeSender sender, string modelId, EditorPost post, bool confirmed, CancellationToken cancellationToken)
    {
        if (await store.GetAsync<BatteryModel>(modelId, cancellationToken) is not { } model)
        {
            return new EditorSave(EditorOutcome.NotFound, [], []);
        }

        var version = await ModelSoftwareVersion.EnsureAsync(store, forms, model, sender.Who, (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime, cancellationToken);
        var parts = new[] { (Kind: TargetKind.Model, Id: model.Id, Post: Part(post, key => !IsVersionProperty(key))), (Kind: TargetKind.Version, Id: version.Id, Post: Part(post, IsVersionProperty)) }
            .Where(part => part.Post.Changed.Count > 0 || part.Post.Removals.Count > 0)
            .ToArray();
        var conflicts = post.Conflicts.Select(key => new KeyResult(key, KeyOutcome.Rejected, ConflictMessage)).ToArray();
        if (parts.Length == 0)
        {
            return conflicts.Length > 0 ? new EditorSave(EditorOutcome.Refused, conflicts, []) : new EditorSave(EditorOutcome.NothingChanged, [], []);
        }

        var changes = parts.Select(part => new ChangeSet(
            part.Kind,
            part.Id,
            part.Post.Changed.ToDictionary(entry => entry.Key, entry => (JsonNode?)entry.Value.DeepClone(), StringComparer.Ordinal),
            "form",
            post.MeasuredAtUtc,
            part.Post.Removals.ToArray())).ToArray();
        var previews = new List<KeyResult>();
        var publishesOnModel = false;
        var publishesOnVersion = false;
        foreach (var change in changes)
        {
            var preview = await pipeline.SaveAsync(sender, change, preview: true, cancellationToken);
            if (!preview.Found)
            {
                return new EditorSave(EditorOutcome.NotFound, [], []);
            }

            previews.AddRange(preview.Keys);
            var publishes = preview.Keys.Any(key => key.Outcome is KeyOutcome.Saved or KeyOutcome.Removed && AttributeCatalog.FindByProperty(key.Key)?.Change != ChangeRule.Live);
            publishesOnModel |= publishes && change.Target == TargetKind.Model;
            publishesOnVersion |= publishes && change.Target == TargetKind.Version;
        }

        // The version's batteries are among the model's: the model's list covers both.
        var affected = publishesOnModel ? await AffectedAsync(TargetKind.Model, model.Id, cancellationToken)
            : publishesOnVersion ? await AffectedAsync(TargetKind.Version, version.Id, cancellationToken)
            : [];
        if (affected.Count > 0 && !confirmed)
        {
            return new EditorSave(EditorOutcome.NeedsConfirmation, [.. previews, .. conflicts], affected);
        }

        // One new version per battery for the two saves; a load that holds the publications already keeps its own hold.
        var keys = new List<KeyResult>();
        var saved = false;
        using (var hold = publication is { IsHolding: false } ? publication.HoldPublications() : null)
        {
            foreach (var change in changes)
            {
                var result = await pipeline.SaveAsync(sender, change, preview: false, cancellationToken);
                keys.AddRange(result.Keys);
                saved |= result.Saved;
            }

            if (hold is not null)
            {
                await publication!.PublishHeldAsync(hold, sender);
            }
        }

        keys.AddRange(conflicts);
        var outcomes = saved ? await OutcomesAsync(affected, cancellationToken) : [];
        var outcome = keys.Any(key => key.Outcome == KeyOutcome.Rejected) ? EditorOutcome.Refused : EditorOutcome.Saved;
        return new EditorSave(outcome, keys, Having(PublishOutcome.NewVersion))
        {
            KeptTheirVersion = Having(PublishOutcome.HeldBack),
            Outcomes = outcomes,
        };

        AffectedPassport[] Having(PublishOutcome kind) =>
            affected.Where(passport => outcomes.Any(item => item.Outcome.PackId == passport.PackId && item.Outcome.Outcome == kind)).ToArray();
    }

    /// <summary>
    /// Holds back the new versions of the saves made by the caller, until <see cref="PublishHeldAsync"/> (FU1: a product
    /// data load gives each battery one version). Null without the publication service (some tests).
    /// </summary>
    public PublicationHold? HoldPublications() => publication?.HoldPublications();

    /// <summary>Publishes what a hold noted, once for each battery.</summary>
    public Task PublishHeldAsync(PublicationHold? hold, ChangeSender sender) =>
        hold is null || publication is null ? Task.CompletedTask : publication.PublishHeldAsync(hold, sender);

    /// <summary>
    /// What each of these published passports got from a change just made (round two, A3): a new version, nothing to
    /// publish, or held back with what blocks it. Empty without the publication service (some tests).
    /// </summary>
    public async Task<IReadOnlyList<(PassportOutcome Outcome, string SerialNumber)>> OutcomesAsync(IReadOnlyList<AffectedPassport> passports, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(passports);
        if (publication is null || passports.Count == 0)
        {
            return [];
        }

        var outcomes = await publication.OutcomesAsync(passports.Select(passport => (passport.PackId, passport.CurrentVersion)), cancellationToken);
        return outcomes.Select(outcome => (outcome, passports.First(passport => passport.PackId == outcome.PackId).SerialNumber)).ToArray();
    }

    /// <summary>Why an edit made on a page that was open while someone else saved the same value is refused.</summary>
    public const string ConflictMessage =
        "Someone else saved this value after you opened this page. What you typed is still here: save again to use it, or Cancel edits to see theirs.";

    /// <summary>The published passports built from this record, which a static change gives a new version.</summary>
    public async Task<IReadOnlyList<AffectedPassport>> AffectedAsync(TargetKind kind, string id, CancellationToken cancellationToken = default)
    {
        var packIds = kind switch
        {
            TargetKind.Model => await store.FindPackIdsUsingAsync(modelId: id, cancellationToken: cancellationToken),
            TargetKind.Site => await store.FindPackIdsUsingAsync(siteId: id, cancellationToken: cancellationToken),
            TargetKind.Batch => await store.FindPackIdsUsingAsync(batchId: id, cancellationToken: cancellationToken),
            TargetKind.Operator => await store.FindPackIdsUsingAsync(operatorId: id, cancellationToken: cancellationToken),
            TargetKind.Version => await store.FindPackIdsOnVersionAsync(id, cancellationToken), // only the batteries that run it (SV1)
            _ => [id],
        };
        var versions = (await store.ListActiveVersionsAsync(packIds, cancellationToken)).ToDictionary(version => version.PackId, StringComparer.Ordinal);
        var packs = await store.GetManyAsync<BatteryPack>(versions.Keys, cancellationToken);
        return packs
            .Select(pack => new AffectedPassport(
                pack.Id,
                pack.Values.GetValueOrDefault("batterySerialNumber")?.Value?.GetValue<string>() ?? pack.Id,
                pack.ClusterId,
                versions[pack.Id].Number))
            .OrderBy(passport => passport.SerialNumber, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// The uploaded file a public document's value links (decision 101): a document of this record and attribute. Null
    /// for a web link elsewhere, or an address of another record's file.
    /// </summary>
    /// <summary>The record's own file that a public document's value links, at the app's address (D5 review, F7); otherwise null.</summary>
    private async Task<DppDocument?> LinkedFileAsync(TargetKind kind, string id, string property, JsonNode? value, CancellationToken cancellationToken) =>
        value?["url"] is JsonValue url && url.TryGetValue<string>(out var address) && (links?.IsAppUrl(address) ?? true)
        && DppLinks.DocumentIdOf(value) is { } documentId
        && await documents.GetAsync(documentId, cancellationToken) is { } document
        && document.OwnerKind == kind && document.OwnerId == id && document.Property == property
            ? document
            : null;

    /// <summary>
    /// #7 and #12 show their fixed start as text and post only the number (W11): the number is joined to the start before
    /// anything else looks at the post, so the stamp, the change and the page after a refusal all see the whole string.
    /// </summary>
    private Func<string, string?> WithActorIdsJoined(IReadOnlyList<AttributeDefinition> attributes, Func<string, string?> field)
    {
        var names = attributes.Where(attribute => attribute.Number is 7 or 12).Select(forms.For).Where(form => form.Kind == FormKind.Single)
            .Select(form => form.FieldName(form.Inputs[0])).ToHashSet(StringComparer.Ordinal);
        return names.Count == 0 ? field : name => names.Contains(name) ? IdentifierForms.JoinActorId(field(name), field(IdentifierForms.ActorIdPrefixField(name))) : field(name);
    }

    private static IEnumerable<string> FieldNames(AttributeForm form, int rows) => form.Kind switch
    {
        FormKind.Upload or FormKind.Fixed => [],
        FormKind.Rows => Enumerable.Range(0, rows).SelectMany(row => form.Inputs.Select(input => form.FieldName(input, row))),
        _ => form.Inputs.SelectMany(input => input.Kind == InputKind.Duration
            ? new[] { form.FieldName(input), AttributeForm.UnitField(form.FieldName(input)) }
            : [form.FieldName(input)]),
    };
}
