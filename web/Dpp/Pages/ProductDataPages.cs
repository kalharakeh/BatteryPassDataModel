// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Configuration;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;
using BatteryPassWeb.Services;
using Microsoft.Extensions.Options;
using MongoDB.Driver;

namespace BatteryPassWeb.Dpp.Pages;

/// <summary>The records the team pages create, rename and remove.</summary>
public enum RecordKind
{
    // K. Al-Harakeh / Battery Pass
    Family,
    Model,
    Batch,
    Site,
    Operator,

    /// <summary>A model's software version (package SV1).</summary>
    Version,
}

/// <summary>Where a record is removed, and why it can't be yet (null when it can).</summary>
public sealed record RemovalView(string Action, string? Blocked);

/// <summary>A model a new one can start from, with its family's name for grouping.</summary>
public sealed record CopySource(string FamilyName, BatteryModel Model);

/// <summary>One record's editor on a page: where it saves, what it shows, and the republish question when there is one.</summary>
public sealed record RecordEditorView(
    TargetKind Kind,
    string Id,
    string Name,
    string SaveAction,
    string CancelHref,
    IReadOnlyList<EditorSection> Sections,
    IReadOnlyList<AffectedPassport> Confirm,
    int PublishedPassports,
    IReadOnlyList<string> Languages,
    string Stamp,
    RemovalView Removal)
{
    // Kassem Al-Harakeh, Battery Pass, 2026.
    /// <summary>Shown to the team (the default); false on the cluster admin's battery page (step 4a), which says "the team".</summary>
    public bool ForTeam { get; init; } = true;

    /// <summary>Why nothing can be saved (a battery whose passport is no longer active, redesign R1); null when it can.</summary>
    public string? FrozenNote { get; init; }

    public string UploadAction(string property) => $"{SaveAction}/documents/{Uri.EscapeDataString(property)}";

    public string KindLabel => Kind switch
    {
        TargetKind.Model => "Battery model",
        TargetKind.Batch => "Batch",
        TargetKind.Site => "Manufacturing site",
        TargetKind.Operator => "Economic operator",
        TargetKind.Pack => "Battery",
        TargetKind.Version => "Software version",
        _ => "Record",
    };

    public int Filled => Sections.Sum(section => section.Filled);

    public int Total => Sections.Sum(section => section.Fields.Count);

    /// <summary>Values the passport needs by February 2027 that are still empty.</summary>
    public int Missing => Sections.Sum(section => section.Missing);

    /// <summary>For a model's or a battery's editor: the model's three questions aren't all answered (R01), so it isn't complete.</summary>
    public bool QuestionsUnanswered { get; init; }

    /// <summary>Nothing the passport needs is missing and the model's questions are answered (round two, B): the one "complete".</summary>
    public bool IsComplete => Missing == 0 && !QuestionsUnanswered;
}

/// <summary>One field as its editor shows it.</summary>
public sealed record EditorFieldView(RecordEditorView Editor, EditorField Field);

/// <summary>An editor shown again after a post: what was typed and how the save went.</summary>
public sealed record EditorState(EditorPost Post, EditorSave Save);

/// <summary>What saving a model's answers did: <see cref="Saved"/>, or nothing yet because <see cref="Affected"/> published batteries would lack a value.</summary>
public sealed record AnswersSave(bool Saved, int Affected, bool NeedsConfirmation = false)
{
    // This type belongs to Battery Pass (Kassem Al Harakeh).
    /// <summary>What the published passports with waiting changes got once the answers were saved (round two, A3).</summary>
    public IReadOnlyList<(PassportOutcome Outcome, string SerialNumber)> Outcomes { get; init; } = [];
}

/// <param name="Unanswered">How many of its models haven't answered their three questions yet (R01).</param>
public sealed record FamilyRow(BatteryFamily Family, int Models, int Batches, int Packs, int Published, int Missing, int Unanswered = 0);

/// <summary>How complete a record is: values filled in, of how many, and how many the passport needs by Feb 2027 that are still empty.</summary>
public sealed record Completeness(int Filled, int Total, int Missing)
{
    // Author: Kassem Al-Harakeh.
    /// <summary>
    /// A model's state in a line (round two, B): its missing count, else "questions to answer" while its three questions
    /// aren't answered, else complete. The family chip, the batch page and the editors say the same.
    /// </summary>
    public static (bool Done, string Words) OfModel(BatteryModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return OfModel(model, RecordEditor.CountMissing(TargetKind.Model, model.Values, model.Answers()));
    }

    /// <summary>The same, with the model's missing count worked out by the caller (package SVS: with the software versions
    /// hidden it includes the model's version's Performance values, as before SV1).</summary>
    public static (bool Done, string Words) OfModel(BatteryModel model, int missing)
    {
        ArgumentNullException.ThrowIfNull(model);
        return missing > 0 ? (false, $"{missing} missing")
            : !model.Answers().AllAnswered ? (false, "Questions to answer")
            : (true, "Complete");
    }
}

public sealed record ModelChip(BatteryModel Model, int Filled, int Total, int Missing)
{
    // This type belongs to Battery Pass (Kassem Al Harakeh).
    /// <summary>The model has answered its three questions (R01); until then its batteries can't be published.</summary>
    public bool Answered => Model.Answers().AllAnswered;
}

public sealed record BatchRow(ProductionBatch Batch, string SiteName, int Filled, int Total, int Missing, int Packs, int Published);

public sealed record SiteRow(ManufacturingSite Site, int Filled, int Total, int Missing, int Batches);

public sealed record OperatorRow(EconomicOperator Operator, int Filled, int Total, int Missing, int Packs);

public sealed record FamiliesPage(IReadOnlyList<FamilyRow> Families);

public sealed record FamilyPage(
    BatteryFamily Family,
    IReadOnlyList<ModelChip> Models,
    BatteryModel? SelectedModel,
    IReadOnlyList<BatchRow> Batches,
    IReadOnlyList<ManufacturingSite> Sites,
    RecordEditorView? ModelEditor)
{
    // Part of Battery Pass, by Kassem Al-Harakeh.
    /// <summary>Removing the family: possible once it has no models.</summary>
    public RemovalView Removal { get; init; } = new(string.Empty, null);

    /// <summary>The models a new model can start from: this family's first, then the others by family.</summary>
    public IReadOnlyList<CopySource> CopySources { get; init; } = [];

    /// <summary>What is still the demo's example in this real family's models and batches (decision 70).</summary>
    public IReadOnlyList<ExampleGroup> Examples { get; init; } = [];

    /// <summary>The other models with the very same serial number format as the selected one (decision 81): allowed, and named on the page.</summary>
    public IReadOnlyList<string> SerialFormatSharedWith { get; init; } = [];

    /// <summary>The selected model's software versions, newest first, with how many batteries run each (package SV1).</summary>
    public IReadOnlyList<SoftwareVersionRow> SoftwareVersions { get; init; } = [];

    /// <summary>False while the software versions are hidden (decision 127): no versions list, no "Add version".</summary>
    public bool ShowsSoftwareVersions { get; init; } = true;
}

/// <summary>
/// What saving a model's serial number format did (decision 81): refused (<see cref="Problem"/>), waiting for the team's
/// yes because <see cref="Misfits"/> of the model's batteries don't fit it, or saved.
/// </summary>
public sealed record SerialFormatSave(string? Problem, bool Saved, bool Changed, string? Format, int Misfits, IReadOnlyList<string> Examples, IReadOnlyList<string> SharedWith)
{
    // Battery Pass code by Kassem Al-Harakeh - see LICENSE.
    /// <summary>What the save did to the batch labels the app makes (E8, round two L1), one sentence each; empty when nothing.</summary>
    public IReadOnlyList<string> Labels { get; init; } = [];

    /// <summary>Nothing is saved yet: the page says how many batteries don't fit and asks.</summary>
    public bool NeedsConfirmation => Problem is null && !Saved;
}

/// <summary>One software version on its model's page (package SV1): its number, its missing values and its batteries.</summary>
public sealed record SoftwareVersionRow(SoftwareVersion Version, int Filled, int Total, int Missing, int Packs);

/// <summary>A software version's page (package SV1): its Performance and durability values, edited as a model's were.</summary>
public sealed record SoftwareVersionPage(SoftwareVersion Version, BatteryModel Model, BatteryFamily Family, RecordEditorView Editor, int Packs);

public sealed record BatchPage(ProductionBatch Batch, BatteryModel Model, BatteryFamily Family, ManufacturingSite Site, RecordEditorView Editor)
{
    // Written by Kassem Al-Harakeh for Battery Pass.
    /// <summary>The model's state in a line, as its chip on the family page says it (round two, B; package SVS).</summary>
    public (bool Done, string Words) ModelState { get; init; } = Completeness.OfModel(Model);

    /// <summary>What is still the demo's example in this batch (decision 70).</summary>
    public IReadOnlyList<ExampleGroup> Examples { get; init; } = [];
}

public sealed record SitesAndOperatorsPage(IReadOnlyList<SiteRow> Sites, IReadOnlyList<OperatorRow> Operators, RecordEditorView? Editor)
{
    // Part of Battery Pass, by Kassem Al-Harakeh.
    /// <summary>"Copy as real" for the chosen site or operator when it is demo data (decision 66); null otherwise.</summary>
    public RealCopyView? RealCopy { get; init; }

    /// <summary>What is still the demo's example in the chosen real site or operator (decision 70).</summary>
    public IReadOnlyList<ExampleGroup> Examples { get; init; } = [];
}

/// <summary>
/// The team's product data pages (decision 23): battery families with their models and batches, and the shared
/// manufacturing sites and economic operators. Passport values are saved by <see cref="RecordEditor"/>; this class
/// loads the pages and makes the changes that aren't passport data (new records, names, the family picture).
/// </summary>
public sealed partial class ProductDataPages(
    DppStore store,
    RecordEditor editor,
    DocumentStore documents,
    ApplicationAuditService audit,
    IOptions<BatteryPassOptions> options,
    TimeProvider clock,
    PublicationService? publication = null)
{
    // Battery Pass · Kassem Al-Harakeh
    public const string CreatedEvent = "dpp.record-created";
    public const string RenamedEvent = "dpp.record-renamed";
    public const string PictureEvent = "dpp.family-picture-set";
    public const string ModuleDescriptionEvent = "dpp.model-module-description-set";
    public const string AnswersEvent = "dpp.model-answers-set";
    public const string RemovedEvent = "dpp.record-removed";

    public async Task<FamiliesPage> FamiliesAsync(CancellationToken cancellationToken = default)
    {
        var rows = new List<FamilyRow>();
        foreach (var family in (await store.ListAsync<BatteryFamily>(cancellationToken)).OrderBy(family => family.Name, StringComparer.OrdinalIgnoreCase))
        {
            var models = await store.ListModelsAsync(family.Id, cancellationToken);
            var batches = new List<ProductionBatch>();
            foreach (var model in models)
            {
                batches.AddRange(await store.ListBatchesAsync(model.Id, cancellationToken));
            }

            var counts = (await store.CountPacksByBatchAsync(batches.Select(batch => batch.Id), cancellationToken)).Values;
            var missing = 0;
            foreach (var model in models)
            {
                missing += await ModelMissingAsync(model, cancellationToken);
            }

            missing += batches.Sum(batch => RecordEditor.CountMissing(TargetKind.Batch, batch.Values, ModelAnswers.NotAnswered));
            var unanswered = models.Count(model => !model.Answers().AllAnswered);
            rows.Add(new FamilyRow(family, models.Count, batches.Count, counts.Sum(count => count.Packs), counts.Sum(count => count.Published), missing, unanswered));
        }

        return new FamiliesPage(rows);
    }

    /// <summary>
    /// How many values a model still needs by Feb 2027. Decision 127: with the software versions hidden the model's
    /// Performance values are its own again, so its one version's missing ones count (none yet counts them all), as
    /// before SV1; the family chip, the batch page and the families list say the same.
    /// </summary>
    private async Task<int> ModelMissingAsync(BatteryModel model, CancellationToken cancellationToken)
    {
        var missing = RecordEditor.CountMissing(TargetKind.Model, model.Values, model.Answers());
        if (editor.SoftwareVersions.IsOn)
        {
            return missing;
        }

        var version = await ModelSoftwareVersion.CurrentAsync(store, model.Id, cancellationToken);
        return missing + RecordEditor.CountMissing(TargetKind.Version, version?.Values ?? new Dictionary<string, AttributeValue>(StringComparer.Ordinal), model.Answers());
    }

    /// <summary>A family with its models; the selected model (the first one if none is asked for) with its batches and editor.</summary>
    public async Task<FamilyPage?> FamilyAsync(string familyId, string? modelId, EditorState? state = null, CancellationToken cancellationToken = default)
    {
        var family = await store.GetAsync<BatteryFamily>(familyId, cancellationToken);
        if (family is null)
        {
            return null;
        }

        var models = await store.ListModelsAsync(familyId, cancellationToken);
        var hidden = editor.SoftwareVersions.IsOff;
        var total = RecordEditor.AttributesOf(TargetKind.Model).Count + (hidden ? RecordEditor.AttributesOf(TargetKind.Version).Count : 0);
        var chips = new List<ModelChip>();
        foreach (var model in models)
        {
            // Decision 127: with the versions hidden a model's count includes its one version's Performance values.
            var version = hidden ? await ModelSoftwareVersion.CurrentAsync(store, model.Id, cancellationToken) : null;
            chips.Add(new ModelChip(
                model,
                RecordEditor.CountFilled(TargetKind.Model, model.Values) + (version is null ? 0 : RecordEditor.CountFilled(TargetKind.Version, version.Values)),
                total,
                await ModelMissingAsync(model, cancellationToken)));
        }

        var selected = models.FirstOrDefault(model => model.Id == modelId) ?? models.FirstOrDefault();
        var sites = (await store.ListAsync<ManufacturingSite>(cancellationToken)).OrderBy(site => site.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        var removal = new RemovalView($"/admin/families/{Uri.EscapeDataString(familyId)}/remove", await WhyNotRemovableAsync(RecordKind.Family, familyId, cancellationToken));
        var copySources = await CopySourcesAsync(family, models, cancellationToken);
        if (selected is null)
        {
            return new FamilyPage(family, chips, null, [], sites, null) { Removal = removal, CopySources = copySources, Examples = await ExamplesOfAsync(family, models, cancellationToken) };
        }

        var batches = await store.ListBatchesAsync(selected.Id, cancellationToken);
        var counts = await store.CountPacksByBatchAsync(batches.Select(batch => batch.Id), cancellationToken);
        var siteNames = sites.ToDictionary(site => site.Id, site => site.Name, StringComparer.Ordinal);
        var batchTotal = RecordEditor.AttributesOf(TargetKind.Batch).Count;
        var rows = batches
            .Select(batch => new BatchRow(
                batch,
                siteNames.GetValueOrDefault(batch.SiteId, batch.SiteId),
                RecordEditor.CountFilled(TargetKind.Batch, batch.Values),
                batchTotal,
                RecordEditor.CountMissing(TargetKind.Batch, batch.Values, ModelAnswers.NotAnswered),
                counts[batch.Id].Packs,
                counts[batch.Id].Published))
            .ToArray();
        var modelValues = await ModelEditorValuesAsync(selected, cancellationToken);
        var view = await EditorAsync(TargetKind.Model, selected.Id, selected.Name, modelValues, $"/admin/models/{Uri.EscapeDataString(selected.Id)}", FamilyHref(familyId, selected.Id), state, cancellationToken, selected.Answers(), family.IsDemo || selected.IsDemo ? null : ExampleValues.ByProperty(modelValues, selected.ExampleDocumentIds));
        return new FamilyPage(family, chips, selected, rows, sites, view)
        {
            Removal = removal,
            CopySources = copySources,
            Examples = await ExamplesOfAsync(family, models, cancellationToken),
            SerialFormatSharedWith = await SerialFormatSharedWithAsync(selected.Id, selected.SerialFormat, cancellationToken),
            SoftwareVersions = hidden ? [] : await SoftwareVersionRowsAsync(selected, cancellationToken),
            ShowsSoftwareVersions = !hidden,
        };
    }

    private async Task<IReadOnlyList<CopySource>> CopySourcesAsync(BatteryFamily family, IReadOnlyList<BatteryModel> own, CancellationToken cancellationToken)
    {
        var families = (await store.ListAsync<BatteryFamily>(cancellationToken)).ToDictionary(item => item.Id, item => item.Name, StringComparer.Ordinal);
        var others = (await store.ListAsync<BatteryModel>(cancellationToken))
            .Where(model => model.FamilyId != family.Id && families.ContainsKey(model.FamilyId))
            .Select(model => new CopySource(families[model.FamilyId], model))
            .OrderBy(source => source.FamilyName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(source => source.Model.Name, StringComparer.OrdinalIgnoreCase);
        return own.Select(model => new CopySource(family.Name, model)).Concat(others).ToArray();
    }

    /// <summary>
    /// The values a model's editor shows: its own, and while the software versions are hidden its one version's
    /// Performance and durability values as well (decision 127). The two sets never share a key.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, AttributeValue>> ModelEditorValuesAsync(BatteryModel model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (editor.SoftwareVersions.IsOn || await ModelSoftwareVersion.CurrentAsync(store, model.Id, cancellationToken) is not { } version)
        {
            return model.Values;
        }

        var values = new Dictionary<string, AttributeValue>(model.Values.Where(entry => !RecordEditor.IsVersionProperty(entry.Key)), StringComparer.Ordinal);
        foreach (var (key, value) in version.Values.Where(entry => RecordEditor.IsVersionProperty(entry.Key)))
        {
            values[key] = value;
        }

        return values;
    }

    private async Task<IReadOnlyList<SoftwareVersionRow>> SoftwareVersionRowsAsync(BatteryModel model, CancellationToken cancellationToken)
    {
        var total = RecordEditor.AttributesOf(TargetKind.Version).Count;
        var rows = new List<SoftwareVersionRow>();
        foreach (var version in await store.ListSoftwareVersionsAsync(model.Id, cancellationToken))
        {
            rows.Add(new SoftwareVersionRow(
                version,
                RecordEditor.CountFilled(TargetKind.Version, version.Values),
                total,
                RecordEditor.CountMissing(TargetKind.Version, version.Values, model.Answers()),
                (await store.FindPackIdsOnVersionAsync(version.Id, cancellationToken)).Count));
        }

        return rows;
    }

    /// <summary>A software version's page with its editor (package SV1); null when the version or its model is missing.</summary>
    public async Task<SoftwareVersionPage?> SoftwareVersionAsync(string versionId, EditorState? state = null, CancellationToken cancellationToken = default)
    {
        var version = await store.GetAsync<SoftwareVersion>(versionId, cancellationToken);
        var model = version is null ? null : await store.GetAsync<BatteryModel>(version.ModelId, cancellationToken);
        var family = model is null ? null : await store.GetAsync<BatteryFamily>(model.FamilyId, cancellationToken);
        if (version is null || model is null || family is null)
        {
            return null;
        }

        var href = SoftwareVersionHref(version.Id);
        var view = await EditorAsync(TargetKind.Version, version.Id, $"Software version {version.Number}", version.Values, href, href, state, cancellationToken, model.Answers(), family.IsDemo || version.IsDemo ? null : ExampleValues.ByProperty(version.Values));
        return new SoftwareVersionPage(version, model, family, view, (await store.FindPackIdsOnVersionAsync(version.Id, cancellationToken)).Count);
    }

    /// <summary>Why a version number can't be used, or null: it must be given, short, and new within its model (package SV1).</summary>
    public static string? VersionNumberProblem(string? number, IReadOnlyList<SoftwareVersion> existing)
    {
        var wanted = number?.Trim() ?? string.Empty;
        return wanted.Length == 0 ? "type the software version's number, such as 01.32.07"
            : wanted.Length > MaxVersionNumber ? $"a software version's number has at most {MaxVersionNumber} characters"
            : existing.Any(version => string.Equals(version.Number, wanted, StringComparison.OrdinalIgnoreCase)) ? $"this model already has software version {wanted}"
            : null;
    }

    /// <summary>
    /// "Add version" on the model page (package SV1): the model's first version starts empty (decision 14), a later one as
    /// a copy of the newest (decisions 4 and 5); a demo model's version is demo data too. Package SV2 shows the copy greyed
    /// with its confirm.
    /// </summary>
    public async Task<(string? VersionId, string? Problem)> AddSoftwareVersionAsync(string who, string modelId, string? number, CancellationToken cancellationToken = default)
    {
        if (await store.GetAsync<BatteryModel>(modelId, cancellationToken) is not { } model)
        {
            return (null, "the battery model was not found");
        }

        var newest = (await store.ListSoftwareVersionsAsync(model.Id, cancellationToken)).FirstOrDefault();
        return await CreateVersionAsync(who, model.Id, number, newest?.Id, model.IsDemo, cancellationToken);
    }

    /// <summary>The longest software version number kept, in characters.</summary>
    public const int MaxVersionNumber = 40;

    /// <summary>
    /// A new software version of a model (package SV1), as a copy of <paramref name="copyFromId"/>'s values (one of the
    /// same model's versions), or empty. Its id, or the problem; the team only makes versions.
    /// </summary>
    public async Task<(string? VersionId, string? Problem)> CreateVersionAsync(string who, string modelId, string? number, string? copyFromId = null, bool isDemo = false, CancellationToken cancellationToken = default)
    {
        if (await store.GetAsync<BatteryModel>(modelId, cancellationToken) is not { } model)
        {
            return (null, "the battery model was not found");
        }

        var existing = await store.ListSoftwareVersionsAsync(model.Id, cancellationToken);
        if (VersionNumberProblem(number, existing) is { } problem)
        {
            return (null, problem);
        }

        var source = copyFromId is { Length: > 0 } ? existing.FirstOrDefault(version => version.Id == copyFromId) : null;
        var now = clock.GetUtcNow().UtcDateTime;
        var values = OneWayValues(TargetKind.Version, who);
        foreach (var (property, value) in source?.Values ?? [])
        {
            values[property] = new AttributeValue { Value = value.Value.DeepClone(), GeneratedAtUtc = now, Source = "form", Who = who };
        }

        var version = new SoftwareVersion
        {
            Id = NewId("version"),
            ModelId = model.Id,
            Number = number!.Trim(),
            Values = values,
            CreatedFrom = source?.Id,
            CreatedAtUtc = now,
            CreatedBy = who,
            IsDemo = isDemo,
        };
        try
        {
            await store.InsertAsync(version, cancellationToken);
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return (null, $"this model already has software version {version.Number}");
        }

        await AuditAsync(
            CreatedEvent,
            who,
            source is null ? $"Software version {version.Number} of model {model.Name} created" : $"Software version {version.Number} of model {model.Name} created as a copy of {source.Number}",
            "dpp-version",
            version.Id,
            cancellationToken);
        return (version.Id, null);
    }

    public async Task<BatchPage?> BatchAsync(string batchId, EditorState? state = null, CancellationToken cancellationToken = default)
    {
        var batch = await store.GetAsync<ProductionBatch>(batchId, cancellationToken);
        var model = batch is null ? null : await store.GetAsync<BatteryModel>(batch.ModelId, cancellationToken);
        var family = model is null ? null : await store.GetAsync<BatteryFamily>(model.FamilyId, cancellationToken);
        var site = batch is null ? null : await store.GetAsync<ManufacturingSite>(batch.SiteId, cancellationToken);
        if (batch is null || model is null || family is null || site is null)
        {
            return null;
        }

        var href = $"/admin/batches/{Uri.EscapeDataString(batch.Id)}";
        var view = await EditorAsync(TargetKind.Batch, batch.Id, $"Batch {batch.Year} · {site.Name}", batch.Values, href, href, state, cancellationToken, examples: batch.IsDemo ? null : ExampleValues.ByProperty(batch.Values, batch.ExampleDocumentIds));
        return new BatchPage(batch, model, family, site, view) { ModelState = Completeness.OfModel(model, await ModelMissingAsync(model, cancellationToken)), Examples = batch.IsDemo ? [] : ExampleGroup.Of($"Batch {batch.Year} · {site.Name}", Editing.ExampleValues.Of(batch.Values, batch.ExampleDocumentIds)) };
    }

    /// <summary>The site and operator lists, with the editor of the one asked for (a site wins over an operator).</summary>
    public async Task<SitesAndOperatorsPage> SitesAndOperatorsAsync(string? siteId, string? operatorId, EditorState? state = null, CancellationToken cancellationToken = default)
    {
        var sites = (await store.ListAsync<ManufacturingSite>(cancellationToken)).OrderBy(site => site.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        var operators = (await store.ListAsync<EconomicOperator>(cancellationToken)).OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        var batchesPerSite = (await store.ListAsync<ProductionBatch>(cancellationToken)).GroupBy(batch => batch.SiteId).ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        var siteRows = sites.Select(site => new SiteRow(site, RecordEditor.CountFilled(TargetKind.Site, site.Values), RecordEditor.AttributesOf(TargetKind.Site).Count, RecordEditor.CountMissing(TargetKind.Site, site.Values, ModelAnswers.NotAnswered), batchesPerSite.GetValueOrDefault(site.Id))).ToArray();
        var operatorRows = new List<OperatorRow>();
        foreach (var item in operators)
        {
            var packs = (await store.FindPackIdsUsingAsync(operatorId: item.Id, cancellationToken: cancellationToken)).Count;
            operatorRows.Add(new OperatorRow(item, RecordEditor.CountFilled(TargetKind.Operator, item.Values), RecordEditor.AttributesOf(TargetKind.Operator).Count, RecordEditor.CountMissing(TargetKind.Operator, item.Values, ModelAnswers.NotAnswered), packs));
        }

        RecordEditorView? view = null;
        IDppRecord? chosen = null;
        if (sites.FirstOrDefault(site => site.Id == siteId) is { } selectedSite)
        {
            var href = $"/admin/sites/{Uri.EscapeDataString(selectedSite.Id)}";
            view = await EditorAsync(TargetKind.Site, selectedSite.Id, selectedSite.Name, selectedSite.Values, href, SitesHref("site", selectedSite.Id), state, cancellationToken, examples: selectedSite.IsDemo ? null : ExampleValues.ByProperty(selectedSite.Values));
            chosen = selectedSite;
        }
        else if (operators.FirstOrDefault(item => item.Id == operatorId) is { } selectedOperator)
        {
            var href = $"/admin/operators/{Uri.EscapeDataString(selectedOperator.Id)}";
            view = await EditorAsync(TargetKind.Operator, selectedOperator.Id, selectedOperator.Name, selectedOperator.Values, href, SitesHref("operator", selectedOperator.Id), state, cancellationToken, examples: selectedOperator.IsDemo ? null : ExampleValues.ByProperty(selectedOperator.Values));
            chosen = selectedOperator;
        }

        return new SitesAndOperatorsPage(siteRows, operatorRows, view) { RealCopy = RealCopyFor(chosen), Examples = ExamplesOf(chosen) };
    }

    public async Task<string> CreateFamilyAsync(string who, string name, CancellationToken cancellationToken = default)
    {
        var family = new BatteryFamily { Id = NewId("family"), Name = name.Trim() };
        await store.InsertAsync(family, cancellationToken);
        await AuditAsync(CreatedEvent, who, $"Battery family {family.Name} created", "dpp-family", family.Id, cancellationToken);
        return family.Id;
    }

    /// <summary>
    /// The new model's id; null when the family doesn't exist. With <paramref name="copyFromId"/>, the model starts with
    /// that model's typed values, as entered by <paramref name="who"/> now; its uploaded documents stay with it.
    /// </summary>
    public async Task<string?> CreateModelAsync(string who, string familyId, string name, string? copyFromId = null, CancellationToken cancellationToken = default)
    {
        if (await store.GetAsync<BatteryFamily>(familyId, cancellationToken) is null)
        {
            return null;
        }

        var values = OneWayValues(TargetKind.Model, who);
        var source = string.IsNullOrEmpty(copyFromId) ? null : await store.GetAsync<BatteryModel>(copyFromId, cancellationToken);
        if (source is not null)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            foreach (var attribute in RecordEditor.AttributesOf(TargetKind.Model))
            {
                if (editor.Forms.For(attribute).Kind is not (Forms.FormKind.Upload or Forms.FormKind.Fixed)
                    && source.Values.TryGetValue(attribute.Property, out var copied))
                {
                    values[attribute.Property] = new AttributeValue { Value = copied.Value.DeepClone(), GeneratedAtUtc = now, Source = "form", Who = who };
                }
            }
        }

        var model = new BatteryModel { Id = NewId("model"), FamilyId = familyId, Name = name.Trim(), Values = values };
        await store.InsertAsync(model, cancellationToken);

        // A copy starts with the source's newest software version as its first one (package SV1).
        if (source is not null && (await store.ListSoftwareVersionsAsync(source.Id, cancellationToken)).FirstOrDefault() is { } newest)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            await store.InsertAsync(
                new SoftwareVersion
                {
                    Id = NewId("version"),
                    ModelId = model.Id,
                    Number = newest.Number,
                    Values = newest.Values.ToDictionary(pair => pair.Key, pair => new AttributeValue { Value = pair.Value.Value.DeepClone(), GeneratedAtUtc = now, Source = "form", Who = who }, StringComparer.Ordinal),
                    CreatedAtUtc = now,
                    CreatedBy = who,
                },
                cancellationToken);
        }
        await AuditAsync(
            CreatedEvent,
            who,
            source is null ? $"Battery model {model.Name} created" : $"Battery model {model.Name} created as a copy of {source.Name} ({Words.Count(values.Count, "value")})",
            "dpp-model",
            model.Id,
            cancellationToken);
        return model.Id;
    }

    /// <summary>
    /// Why a new or renamed record can't take this name: another family, another model of the same family, another
    /// site or another operator already has it (ignoring case). Null when the name is free.
    /// </summary>
    public async Task<string?> NameTakenAsync(RecordKind kind, string name, string? familyId = null, string? exceptId = null, CancellationToken cancellationToken = default)
    {
        var wanted = name.Trim();
        bool Same(string id, string other) => id != exceptId && string.Equals(other.Trim(), wanted, StringComparison.OrdinalIgnoreCase);
        return kind switch
        {
            RecordKind.Family when (await store.ListAsync<BatteryFamily>(cancellationToken)).Any(item => Same(item.Id, item.Name)) => $"another battery family is already called {wanted}",
            RecordKind.Model when (await store.ListModelsAsync(familyId ?? string.Empty, cancellationToken)).Any(item => Same(item.Id, item.Name)) => $"this family already has a model called {wanted}",
            RecordKind.Site when (await store.ListAsync<ManufacturingSite>(cancellationToken)).Any(item => Same(item.Id, item.Name)) => $"another manufacturing site is already called {wanted}",
            RecordKind.Operator when (await store.ListAsync<EconomicOperator>(cancellationToken)).Any(item => Same(item.Id, item.Name)) => $"another economic operator is already called {wanted}",
            _ => null,
        };
    }

    /// <summary>
    /// Why a record can't be removed yet: something still uses it. Only unused records are removed, so no battery or
    /// passport ever loses what it was built from. Null when it can be removed.
    /// </summary>
    public async Task<string?> WhyNotRemovableAsync(RecordKind kind, string id, CancellationToken cancellationToken = default)
    {
        switch (kind)
        {
            case RecordKind.Family:
                var models = (await store.ListModelsAsync(id, cancellationToken)).Count;
                return models > 0 ? $"It still has {Words.Count(models, "battery model")}. Remove them first." : null;
            case RecordKind.Model:
                var modelPacks = (await store.FindPackIdsUsingAsync(modelId: id, cancellationToken: cancellationToken)).Count;
                var batches = (await store.ListBatchesAsync(id, cancellationToken)).Count;
                return modelPacks > 0 ? $"{Words.Count(modelPacks, "battery", "batteries")} {(modelPacks == 1 ? "uses" : "use")} it."
                    : batches > 0 ? $"It still has {Words.Count(batches, "batch", "batches")}. Remove them first." : null;
            case RecordKind.Batch:
                var batchPacks = (await store.FindPackIdsUsingAsync(batchId: id, cancellationToken: cancellationToken)).Count;
                return batchPacks > 0 ? $"{Words.Count(batchPacks, "battery", "batteries")} {(batchPacks == 1 ? "belongs" : "belong")} to it." : null;
            case RecordKind.Site:
                var siteBatches = (await store.ListAsync<ProductionBatch>(cancellationToken)).Count(batch => batch.SiteId == id);
                var sitePacks = (await store.FindPackIdsUsingAsync(siteId: id, cancellationToken: cancellationToken)).Count;
                return siteBatches > 0 ? $"{Words.Count(siteBatches, "batch", "batches")} {(siteBatches == 1 ? "was" : "were")} made there."
                    : sitePacks > 0 ? $"{Words.Count(sitePacks, "battery", "batteries")} {(sitePacks == 1 ? "was" : "were")} made there." : null;
            case RecordKind.Operator:
                var operatorPacks = (await store.FindPackIdsUsingAsync(operatorId: id, cancellationToken: cancellationToken)).Count;
                return operatorPacks > 0 ? $"{Words.Count(operatorPacks, "battery", "batteries")} {(operatorPacks == 1 ? "names" : "name")} it as economic operator." : null;
            case RecordKind.Version:
                // A version that batteries run can't be removed (package SV1).
                var versionPacks = (await store.FindPackIdsOnVersionAsync(id, cancellationToken)).Count;
                return versionPacks > 0 ? $"{Words.Count(versionPacks, "battery", "batteries")} {(versionPacks == 1 ? "runs" : "run")} it." : null;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
        }
    }

    /// <summary>Removes an unused record with its uploaded files; the reason when it can't be removed.</summary>
    public async Task<(bool Removed, string? Problem, string Name)> RemoveAsync(string who, RecordKind kind, string id, CancellationToken cancellationToken = default)
    {
        var name = kind switch
        {
            RecordKind.Family => (await store.GetAsync<BatteryFamily>(id, cancellationToken))?.Name,
            RecordKind.Model => (await store.GetAsync<BatteryModel>(id, cancellationToken))?.Name,
            RecordKind.Batch => await store.GetAsync<ProductionBatch>(id, cancellationToken) is { } batch ? $"Batch {batch.Year}" : null,
            RecordKind.Site => (await store.GetAsync<ManufacturingSite>(id, cancellationToken))?.Name,
            RecordKind.Operator => (await store.GetAsync<EconomicOperator>(id, cancellationToken))?.Name,
            RecordKind.Version => (await store.GetAsync<SoftwareVersion>(id, cancellationToken))?.Number,
            _ => null,
        };
        if (name is null)
        {
            return (false, "it was not found", string.Empty);
        }

        if (await WhyNotRemovableAsync(kind, id, cancellationToken) is { } blocked)
        {
            return (false, blocked, name);
        }

        switch (kind)
        {
            case RecordKind.Family:
                var family = await store.GetAsync<BatteryFamily>(id, cancellationToken);
                await store.DeleteAsync<BatteryFamily>(id, cancellationToken);
                if (family?.PictureFileId is { } pictureId)
                {
                    await documents.DeleteFileAsync(pictureId, cancellationToken);
                }

                break;
            case RecordKind.Model:
                await store.DeleteAsync<BatteryModel>(id, cancellationToken);
                await documents.DeleteOwnedAsync(TargetKind.Model, id, cancellationToken);
                foreach (var version in await store.ListSoftwareVersionsAsync(id, cancellationToken))
                {
                    await store.DeleteAsync<SoftwareVersion>(version.Id, cancellationToken); // no battery runs them: the model has none (SV1)
                }

                break;
            case RecordKind.Version:
                await store.DeleteAsync<SoftwareVersion>(id, cancellationToken);
                break;
            case RecordKind.Batch:
                await store.DeleteAsync<ProductionBatch>(id, cancellationToken);
                await documents.DeleteOwnedAsync(TargetKind.Batch, id, cancellationToken);
                break;
            case RecordKind.Site:
                await store.DeleteAsync<ManufacturingSite>(id, cancellationToken);
                break;
            case RecordKind.Operator:
                await store.DeleteAsync<EconomicOperator>(id, cancellationToken);
                break;
        }

        await AuditAsync(RemovedEvent, who, $"{KindName(kind)} {name} removed", $"dpp-{kind.ToString().ToLowerInvariant()}", id, cancellationToken);
        return (true, null, name);
    }

    public static string KindName(RecordKind kind) => kind switch
    {
        RecordKind.Family => "Battery family",
        RecordKind.Model => "Battery model",
        RecordKind.Batch => "Batch",
        RecordKind.Site => "Manufacturing site",
        RecordKind.Version => "Software version",
        _ => "Economic operator",
    };

    /// <summary>A new, empty batch of a model: one per calendar year and manufacturing site (decision 3).</summary>
    public async Task<(string? BatchId, string? Problem)> CreateBatchAsync(string who, string modelId, int year, string siteId, CancellationToken cancellationToken = default)
    {
        var added = await AddBatchAsync(who, modelId, year, siteId, copyFromId: null, cancellationToken);
        return (added.BatchId, added.Problem);
    }

    /// <summary>
    /// A new batch of a model. With <paramref name="copyFromId"/>, an earlier batch of the same model, it starts with that
    /// batch's values and documents (decision 111); otherwise empty.
    /// </summary>
    public async Task<AddedBatch> AddBatchAsync(string who, string modelId, int year, string siteId, string? copyFromId, CancellationToken cancellationToken = default)
    {
        if (await store.GetAsync<BatteryModel>(modelId, cancellationToken) is not { } model)
        {
            return new(null, "the battery model was not found");
        }

        if (await store.GetAsync<ManufacturingSite>(siteId, cancellationToken) is not { } site)
        {
            return new(null, "choose a manufacturing site; add it under Sites and operators first if it's missing");
        }

        if (BatchYearProblem(year) is { } yearProblem)
        {
            return new(null, yearProblem);
        }

        ProductionBatch? earlier = null;
        if (!string.IsNullOrEmpty(copyFromId))
        {
            earlier = await store.GetAsync<ProductionBatch>(copyFromId, cancellationToken);
            if (earlier is null || earlier.ModelId != modelId)
            {
                return new(null, NotThisModelsBatch);
            }
        }

        var batchId = NewId("batch");
        var start = earlier is null ? null : await StartFromAsync(earlier, batchId, who, cancellationToken);
        var values = OneWayValues(TargetKind.Batch, who);
        foreach (var (property, value) in start?.Values ?? [])
        {
            values[property] = value;
        }

        var batch = new ProductionBatch { Id = batchId, ModelId = modelId, SiteId = siteId, Year = year, Values = values, ExampleDocumentIds = start?.ExampleDocumentIds ?? [] };

        // All or nothing (decision 138, point 5): a copy's document records are staged first, where nothing links them,
        // and the batch is stored last, in one write; a copy that stops before it removes what it staged.
        if (start is not null && !await StageDocumentsAsync(batch.Id, start.Documents))
        {
            return new(null, EarlierBatchChanged);
        }

        // From here the copy finishes even when the browser goes away: a request cancelled while the batch is being stored
        // must not remove the document records of a batch that was stored after all (CL review).
        try
        {
            await store.InsertAsync(batch, CancellationToken.None);
        }
        catch (MongoWriteException exception) when (exception.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            await UnstageDocumentsAsync(batch.Id, start);
            return new(null, $"this model already has a {year} batch from that site");
        }
        catch
        {
            // Only when the batch really isn't there: a write that failed on the way back may have been stored.
            if (await store.GetAsync<ProductionBatch>(batch.Id, CancellationToken.None) is null)
            {
                await UnstageDocumentsAsync(batch.Id, start);
            }

            throw;
        }

        var from = earlier is null ? null : $"{earlier.Year} · {(await store.GetAsync<ManufacturingSite>(earlier.SiteId, CancellationToken.None))?.Name ?? earlier.SiteId}";
        await AuditAsync(CreatedEvent, who, $"Batch {year} of model {modelId} created{(from is null ? string.Empty : $" as a copy of batch {from}")}", "dpp-batch", batch.Id, CancellationToken.None);

        // The batch's label (E8, O4), when the model's serial number format and the site's country make one that is free.
        await editor.FillBatchLabelsAsync(who, [batch.Id], CancellationToken.None);
        return new(batch.Id, null, from is null ? null : $"{model.Name} · {from}", start?.Documents.Count ?? 0);
    }

    /// <summary>Why a batch can't have this year; null when it can.</summary>
    public static string? BatchYearProblem(int year) =>
        year is < 2000 or > 2100 ? "the year must be a calendar year such as 2026" : null;

    public async Task<string> CreateSiteAsync(string who, string name, CancellationToken cancellationToken = default)
    {
        var site = new ManufacturingSite { Id = NewId("site"), Name = name.Trim(), Values = OneWayValues(TargetKind.Site, who) };
        await store.InsertAsync(site, cancellationToken);
        await AuditAsync(CreatedEvent, who, $"Manufacturing site {site.Name} created", "dpp-site", site.Id, cancellationToken);
        return site.Id;
    }

    public async Task<string> CreateOperatorAsync(string who, string name, CancellationToken cancellationToken = default)
    {
        var item = new EconomicOperator { Id = NewId("operator"), Name = name.Trim(), Values = OneWayValues(TargetKind.Operator, who) };
        await store.InsertAsync(item, cancellationToken);
        await AuditAsync(CreatedEvent, who, $"Economic operator {item.Name} created", "dpp-operator", item.Id, cancellationToken);
        return item.Id;
    }

    /// <summary>Renames a family, model, site or operator when the name changed; true when it did.</summary>
    public async Task<bool> RenameAsync<T>(string who, string id, string currentName, string? name, CancellationToken cancellationToken = default)
        where T : class, IDppRecord
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed == currentName || !await store.RenameAsync<T>(id, trimmed, cancellationToken))
        {
            return false;
        }

        var entityType = typeof(T).Name switch
        {
            nameof(BatteryFamily) => "dpp-family",
            nameof(BatteryModel) => "dpp-model",
            nameof(ManufacturingSite) => "dpp-site",
            _ => "dpp-operator",
        };
        await AuditAsync(RenamedEvent, who, $"{currentName} renamed to {trimmed}", entityType, id, cancellationToken);
        return true;
    }

    /// <summary>Stores a PNG or JPEG as the family's picture (decision 20); the problem when it isn't accepted.</summary>
    public async Task<string?> SetFamilyPictureAsync(string who, string familyId, string fileName, byte[] content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (await store.GetAsync<BatteryFamily>(familyId, cancellationToken) is null)
        {
            return "the battery family was not found";
        }

        if (PictureProblem(content) is { } problem)
        {
            return problem;
        }

        var fileId = await documents.UploadFileAsync(Path.GetFileName(fileName), content, cancellationToken);
        await store.SetFamilyPictureAsync(familyId, fileId, FileTypes.Detect(content)!, cancellationToken);
        await AuditAsync(PictureEvent, who, $"Picture of battery family {familyId} set", "dpp-family", familyId, cancellationToken);
        return null;
    }

    /// <summary>
    /// Sets or clears a model's module description (decision 31). App data, not passport data: no new version. Returns
    /// the problem, or null when it was saved or nothing changed.
    /// </summary>
    public async Task<string?> SetModuleDescriptionAsync(string who, BatteryModel model, string? description, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        var wanted = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (wanted?.Length > ModuleList.MaxDescriptionLength)
        {
            return $"keep it to {ModuleList.MaxDescriptionLength} characters";
        }

        if (wanted == model.ModuleDescription)
        {
            return null;
        }

        await store.SetModelModuleDescriptionAsync(model.Id, wanted, cancellationToken);
        await AuditAsync(ModuleDescriptionEvent, who, $"Module description of battery model {model.Name} {(wanted is null ? "cleared" : "set")}", "dpp-model", model.Id, cancellationToken);
        return null;
    }

    public const string SerialFormatEvent = "dpp.model-serial-format-set";

    /// <summary>How many of the batteries that don't fit a new format the page names.</summary>
    public const int SerialFormatExamples = 5;

    /// <summary>
    /// Sets or clears a model's serial number format (decision 81). App data, not passport data: no new version. A format
    /// is checked first (<see cref="Identifiers.SerialFormats.Problem"/>). When some of the model's batteries don't fit a
    /// new format, nothing is saved until <paramref name="confirmed"/>: the page says how many, and they stay as they are.
    /// </summary>
    public async Task<SerialFormatSave> SetSerialFormatAsync(string who, BatteryModel model, string? typed, bool confirmed, Identifiers.IIdentifierScheme identifiers, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        var wanted = Identifiers.SerialFormats.Read(typed);
        if (wanted is not null && Identifiers.SerialFormats.Problem(wanted, identifiers) is { } problem)
        {
            return new SerialFormatSave(problem, false, false, wanted, 0, [], []);
        }

        var sharedWith = await SerialFormatSharedWithAsync(model.Id, wanted, cancellationToken);
        if (wanted == model.SerialFormat)
        {
            return new SerialFormatSave(null, true, false, wanted, 0, [], sharedWith);
        }

        if (wanted is not null && !confirmed && await SerialFormatMisfitsAsync(model.Id, wanted, cancellationToken) is { Count: > 0 } misfits)
        {
            return new SerialFormatSave(null, false, false, wanted, misfits.Count, misfits.Take(SerialFormatExamples).ToArray(), sharedWith);
        }

        await store.SetModelSerialFormatAsync(model.Id, wanted, cancellationToken);
        await AuditAsync(
            SerialFormatEvent,
            who,
            wanted is null ? $"Serial number format of battery model {model.Name} removed" : $"Serial number format of battery model {model.Name} set to {wanted}",
            "dpp-model",
            model.Id,
            cancellationToken);

        // The model's batches without a label get the app's, now that the format makes one (E8, round two L1).
        var unlabelled = (await store.ListBatchesAsync(model.Id, cancellationToken)).Where(batch => BatchLabels.Of(batch) is null).Select(batch => batch.Id);
        var labels = wanted is null ? [] : await editor.FillBatchLabelsAsync(who, unlabelled, CancellationToken.None);
        return new SerialFormatSave(null, true, true, wanted, 0, [], sharedWith) { Labels = labels };
    }

    /// <summary>
    /// What <see cref="SetSerialFormatAsync"/> would say about this format for this model, saving nothing: the rule's
    /// problem, the batteries that wouldn't fit it (all of them, oldest serial first) and the other models with the very
    /// same format. <paramref name="modelId"/> is null for a model that isn't made yet, which has no batteries.
    /// </summary>
    public async Task<SerialFormatSave> PreviewSerialFormatAsync(string? modelId, string? typed, Identifiers.IIdentifierScheme identifiers, CancellationToken cancellationToken = default)
    {
        var wanted = Identifiers.SerialFormats.Read(typed);
        if (wanted is not null && Identifiers.SerialFormats.Problem(wanted, identifiers) is { } problem)
        {
            return new SerialFormatSave(problem, false, false, wanted, 0, [], []);
        }

        var sharedWith = await SerialFormatSharedWithAsync(modelId ?? string.Empty, wanted, cancellationToken);
        var misfits = wanted is null || modelId is null ? [] : await SerialFormatMisfitsAsync(modelId, wanted, cancellationToken);
        return new SerialFormatSave(null, false, false, wanted, misfits.Count, misfits, sharedWith);
    }

    /// <summary>The names of the other models whose format is the very same (letters without regard to case).</summary>
    private async Task<IReadOnlyList<string>> SerialFormatSharedWithAsync(string modelId, string? format, CancellationToken cancellationToken) =>
        string.IsNullOrEmpty(format)
            ? []
            : (await store.ListAsync<BatteryModel>(cancellationToken))
                .Where(other => other.Id != modelId && Identifiers.SerialFormats.Same(other.SerialFormat, format))
                .Select(other => other.Name)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToArray();

    /// <summary>
    /// The serial numbers of this model's batteries that don't fit <paramref name="format"/>: each battery once (its
    /// first passport), test batteries left out, as test IDs are free of the format.
    /// </summary>
    private async Task<IReadOnlyList<string>> SerialFormatMisfitsAsync(string modelId, string format, CancellationToken cancellationToken)
    {
        // Only this model's batteries, and of each only its serial number, ID and marks (X1 round three).
        var batches = (await store.ListBatchesAsync(modelId, cancellationToken)).Select(batch => batch.Id).ToArray();
        return (await store.ListSerialsOfBatchesAsync(batches, cancellationToken))
            .Where(pack => pack.SuccessorOf is null && !pack.IsDemo && !Identifiers.IdentifierForms.IsTest(pack.BatteryId))
            .Select(pack => pack.SerialNumber)
            .Where(serial => serial is not null && !Identifiers.SerialFormats.Fits(format, serial))
            .Select(serial => serial!)
            .OrderBy(serial => serial, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>
    /// Saves a model's answers to its three questions (R01). A question left without an answer keeps the one it has: an
    /// answer is changed, never taken back. When a new "yes" asks for values that published batteries of this model lack,
    /// nothing is saved until <paramref name="confirmed"/>: those batteries can't get a new version until the values are
    /// filled in. The answers aren't passport data, so no passport changes.
    /// </summary>
    public async Task<AnswersSave> SetModelAnswersAsync(string who, BatteryModel model, ModelAnswers posted, bool confirmed, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(posted);
        var before = model.Answers();
        var after = AnswersAfter(before, posted);
        if (after == before)
        {
            return new AnswersSave(false, 0);
        }

        var affected = await BatteriesLackingAsync(model, before, after, cancellationToken);
        if (affected > 0 && !confirmed)
        {
            return new AnswersSave(false, affected, NeedsConfirmation: true);
        }

        await store.SetModelAnswersAsync(model.Id, after.CommercialWarranty, after.CyclingUse, after.CadmiumOrLeadAboveLimit, cancellationToken);
        var words = string.Join("; ", ModelQuestions.All.Select(question => $"{ModelQuestions.Text(question)} {Answer(after.Of(question))}"));
        await AuditAsync(AnswersEvent, who, $"Answers of battery model {model.Name} saved: {words}", "dpp-model", model.Id, cancellationToken);

        // A change saved while the model couldn't publish is in its published passports once they can (decision 9). The
        // answers say, per passport that had a change waiting, what it got (round two, A3).
        IReadOnlyList<(PassportOutcome, string)> outcomes = [];
        if (publication is not null && after.AllAnswered)
        {
            var reached = await editor.AffectedAsync(TargetKind.Model, model.Id, cancellationToken);
            var marked = (await store.GetManyAsync<BatteryPack>(reached.Select(passport => passport.PackId), cancellationToken))
                .Where(pack => pack.ChangesWaitingSinceUtc is not null)
                .Select(pack => pack.Id)
                .ToHashSet(StringComparer.Ordinal);
            var waiting = reached.Where(passport => marked.Contains(passport.PackId)).ToList(); // the stored markers (round three, 1)

            await publication.RepublishAsync(ChangeSender.Team(who), waiting.Select(passport => passport.PackId), cancellationToken);
            outcomes = await editor.OutcomesAsync(waiting, cancellationToken);
        }

        return new AnswersSave(true, affected) { Outcomes = outcomes };
    }

    /// <summary>The answers once these are saved: a question left without an answer keeps the one it has.</summary>
    private static ModelAnswers AnswersAfter(ModelAnswers before, ModelAnswers posted)
    {
        var after = before;
        foreach (var question in ModelQuestions.All)
        {
            if (posted.Of(question) is { } answer)
            {
                after = after.With(question, answer);
            }
        }

        return after;
    }

    /// <summary>
    /// What <see cref="SetModelAnswersAsync"/> would do with these answers, without saving anything: whether an answer
    /// changes, and how many published batteries would then lack a value the new answers ask for.
    /// </summary>
    public async Task<(bool Changes, int Affected)> PreviewModelAnswersAsync(BatteryModel model, ModelAnswers posted, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(posted);
        var before = model.Answers();
        var after = AnswersAfter(before, posted);
        return after == before ? (false, 0) : (true, await BatteriesLackingAsync(model, before, after, cancellationToken));
    }

    /// <summary>An answer in words, as the audit log and the page say it.</summary>
    public static string Answer(bool? answer) => answer switch
    {
        true => "Yes",
        false => "No",
        null => "Not answered yet",
    };

    /// <summary>
    /// How many published batteries of the model lack a value that the <paramref name="after"/> answers ask for and the
    /// <paramref name="before"/> answers didn't (the model's own value, or the battery's own for #19 and #83).
    /// </summary>
    private async Task<int> BatteriesLackingAsync(BatteryModel model, ModelAnswers before, ModelAnswers after, CancellationToken cancellationToken)
    {
        var newlyNeeded = AttributeCatalog.All
            .Where(attribute => PassportNeeds.NeedOf(attribute, after) == Need.Required && PassportNeeds.NeedOf(attribute, before) != Need.Required)
            .ToArray();
        if (newlyNeeded.Length == 0)
        {
            return 0;
        }

        var packIds = await store.FindPackIdsUsingAsync(modelId: model.Id, cancellationToken: cancellationToken);
        var published = (await store.ListActiveVersionsAsync(packIds, cancellationToken)).Select(version => version.PackId).ToHashSet(StringComparer.Ordinal);
        var packs = await store.GetManyAsync<BatteryPack>(published, cancellationToken);
        var versions = (await store.ListSoftwareVersionsAsync(model.Id, cancellationToken)).ToDictionary(version => version.Id, StringComparer.Ordinal);
        return packs.Count(pack => newlyNeeded.Any(attribute => SourceValues.IsVersionValue(attribute)
            ? SourceValues.Performance(attribute, pack, pack.SoftwareVersionId is { } versionId ? versions.GetValueOrDefault(versionId) : null) is null // the battery's software version's (SV1)
            : !pack.Values.ContainsKey(attribute.Property) && !model.Values.ContainsKey(attribute.Property)));
    }

    /// <summary>The family's picture; null when the family or its picture doesn't exist.</summary>
    /// <summary>Stores a PNG or JPEG as a model's own picture, shown instead of its family's (redesign R2); the problem when it isn't accepted.</summary>
    public async Task<string?> SetModelPictureAsync(string who, string modelId, string fileName, byte[] content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (await store.GetAsync<BatteryModel>(modelId, cancellationToken) is not { } model)
        {
            return "the battery model was not found";
        }

        if (PictureProblem(content) is { } problem)
        {
            return problem;
        }

        var fileId = await documents.UploadFileAsync(Path.GetFileName(fileName), content, cancellationToken);
        await store.SetModelPictureAsync(modelId, fileId, FileTypes.Detect(content)!, cancellationToken);
        if (model.PictureFileId is { } replaced)
        {
            await documents.DeleteFileAsync(replaced, cancellationToken);
        }

        await AuditAsync(PictureEvent, who, $"Picture of battery model {model.Name} set", "dpp-model", modelId, cancellationToken);
        return null;
    }

    /// <summary>Removes a model's own picture, so its batteries show the family's again (redesign R2); false when it had none.</summary>
    public async Task<bool> RemoveModelPictureAsync(string who, string modelId, CancellationToken cancellationToken = default)
    {
        if (await store.GetAsync<BatteryModel>(modelId, cancellationToken) is not { PictureFileId: { } fileId } model)
        {
            return false;
        }

        await store.SetModelPictureAsync(modelId, null, null, cancellationToken);
        await documents.DeleteFileAsync(fileId, cancellationToken);
        await AuditAsync(PictureEvent, who, $"Picture of battery model {model.Name} removed", "dpp-model", modelId, cancellationToken);
        return true;
    }

    public async Task<(byte[] Content, string ContentType)?> ModelPictureAsync(string modelId, CancellationToken cancellationToken = default)
    {
        var model = await store.GetAsync<BatteryModel>(modelId, cancellationToken);
        if (model?.PictureFileId is null || model.PictureContentType is null)
        {
            return null;
        }

        return (await documents.DownloadFileAsync(model.PictureFileId, cancellationToken), model.PictureContentType);
    }

    /// <summary>Why a picture isn't accepted (not a PNG or JPEG, or over the upload limit); null when it is.</summary>
    public string? PictureProblem(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var limit = options.Value.MaxUploadBytes;
        if ((content.Length == 0 ? null : FileTypes.Detect(content)) is not (FileTypes.Png or FileTypes.Jpeg))
        {
            return "the picture must be a PNG or JPEG file";
        }

        return limit > 0 && content.LongLength > limit ? UploadLimitWords.FileTooLarge("picture", limit) : null;
    }

    public async Task<(byte[] Content, string ContentType)?> FamilyPictureAsync(string familyId, CancellationToken cancellationToken = default)
    {
        var family = await store.GetAsync<BatteryFamily>(familyId, cancellationToken);
        if (family?.PictureFileId is null || family.PictureContentType is null)
        {
            return null;
        }

        return (await documents.DownloadFileAsync(family.PictureFileId, cancellationToken), family.PictureContentType);
    }

    /// <summary>The file name a family's or a model's picture was uploaded under; null when it has no picture.</summary>
    public Task<string?> PictureFileNameAsync(string? pictureFileId, CancellationToken cancellationToken = default) =>
        pictureFileId is null ? Task.FromResult<string?>(null) : documents.FileNameAsync(pictureFileId, cancellationToken);

    public static string FamilyHref(string familyId, string? modelId = null) =>
        modelId is null
            ? $"/admin/families/{Uri.EscapeDataString(familyId)}"
            : $"/admin/families/{Uri.EscapeDataString(familyId)}?model={Uri.EscapeDataString(modelId)}";

    /// <summary>A software version's page (package SV1), where the team edits its Performance and durability values.</summary>
    public static string SoftwareVersionHref(string versionId) => $"/admin/versions/{Uri.EscapeDataString(versionId)}";

    public static string SitesHref(string kind, string id) => $"/admin/sites-and-operators?{kind}={Uri.EscapeDataString(id)}";

    /// <summary>A link back to a family page, passed along when the team goes to add a site; anything else is dropped.</summary>
    public static string? SafeReturn(string? href) =>
        href is { Length: > 0 } && href.StartsWith("/admin/families/", StringComparison.Ordinal) && !href.Contains("//", StringComparison.Ordinal) && !href.Contains('\\')
            ? href
            : null;

    private async Task<RecordEditorView> EditorAsync(
        TargetKind kind,
        string id,
        string name,
        IReadOnlyDictionary<string, Values.AttributeValue> stored,
        string saveAction,
        string cancelHref,
        EditorState? state,
        CancellationToken cancellationToken,
        ModelAnswers? answers = null,
        IReadOnlyDictionary<string, ExampleItem>? examples = null)
    {
        var refusals = state?.Save.Refusals(editor.Forms);
        var sections = await editor.SectionsAsync(kind, id, editor.EditedAttributes(kind), stored, answers ?? ModelAnswers.NotAnswered, state?.Post, refusals, cancellationToken);
        if (examples is { Count: > 0 })
        {
            // The demo's example values and files, marked at their fields as the list above names them (decision 138).
            sections = sections.Select(section => section with
            {
                Fields = section.Fields.Select(field => examples.TryGetValue(field.Attribute.Property, out var example)
                    ? field with { DemoMarker = example.IsFile ? ExampleValues.DemoFileWords : ExampleValues.DemoValueWords }
                    : field).ToArray(),
            }).ToArray();
        }

        var published = await editor.AffectedAsync(kind, id, cancellationToken);
        var recordKind = kind switch
        {
            TargetKind.Model => RecordKind.Model,
            TargetKind.Batch => RecordKind.Batch,
            TargetKind.Site => RecordKind.Site,
            TargetKind.Version => RecordKind.Version,
            _ => RecordKind.Operator,
        };
        return new RecordEditorView(
            kind,
            id,
            name,
            saveAction,
            cancelHref,
            sections,
            state?.Save.Outcome == EditorOutcome.NeedsConfirmation ? state.Save.Affected : [],
            published.Count,
            editor.Forms.Languages,
            editor.Stamp(editor.EditedAttributes(kind), stored, kind == TargetKind.Batch ? null : name),
            new RemovalView($"{saveAction}/remove", await WhyNotRemovableAsync(recordKind, id, cancellationToken)))
        {
            QuestionsUnanswered = kind == TargetKind.Model && answers is { AllAnswered: false },
        };
    }

    private Task AuditAsync(string eventType, string who, string summary, string entityType, string entityId, CancellationToken cancellationToken) =>
        audit.AppendApplicationAuditEventAsync(eventType, who, "Team", "form", summary, entityType: entityType, entityId: entityId, cancellationToken: cancellationToken);

    private static string NewId(string prefix) => $"{prefix}-{Guid.NewGuid():N}";

    // A new record starts with the values the schema allows only one way (see RecordEditor.OneWayValues).
    private Dictionary<string, AttributeValue> OneWayValues(TargetKind kind, string who)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return editor.OneWayValues(kind).ToDictionary(
            entry => entry.Key,
            entry => new AttributeValue { Value = entry.Value.DeepClone(), GeneratedAtUtc = now, Source = "form", Who = who },
            StringComparer.Ordinal);
    }
}
