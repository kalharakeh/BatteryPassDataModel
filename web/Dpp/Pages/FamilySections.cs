// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Editing;

namespace BatteryPassWeb.Dpp.Pages;

/// <summary>A group of the family page's side menu (decision 139): "Family", then "Model ‹name›".</summary>
public sealed record FamilyNavGroup(string Title, IReadOnlyList<BatterySection> Sections);

/// <summary>Another model of the family, linked under the menu ("Other models: …").</summary>
public sealed record FamilyNavModel(string Name, string Href);

/// <summary>The family page's side menu as the page draws it: its groups, the open section and the other models.</summary>
public sealed record FamilyNav(string FamilyId, string? ModelId, IReadOnlyList<FamilyNavGroup> Groups, string Chosen, IReadOnlyList<FamilyNavModel> OtherModels)
{
    // Designed and written by Kassem Al-Harakeh.
    public IEnumerable<BatterySection> Sections => Groups.SelectMany(group => group.Sections);

    /// <summary>The page itself, without a model or section: the phone's section picker sends to it.</summary>
    public string PageHref => ProductDataPages.FamilyHref(FamilyId);

    /// <summary>One section of this page, for this model: a plain link, so the menu works without JavaScript.</summary>
    public string Href(string section) => FamilySections.Href(FamilyId, ModelId, section);
}

/// <summary>
/// Which section of a battery family's page is open (decision 139): the battery page's side menu, one section at a
/// time. The server chooses, so a save comes back to its own section with its message, with or without JavaScript.
/// </summary>
public static class FamilySections
{
    // Designed and written by Kassem Al-Harakeh.
    public const string Family = "family";
    public const string Models = "models";
    public const string Values = "values";
    public const string Questions = "questions";
    public const string Modules = "modules";
    public const string Versions = "versions";
    public const string Batches = "batches";

    /// <summary>ViewData: the section of a page shown again after a post (a refused value, a save that asks first).</summary>
    public const string SectionKey = "FamilySection";

    /// <summary>A section of a family's page: "/admin/families/{id}?model={id}&amp;section={section}".</summary>
    public static string Href(string familyId, string? modelId, string section) =>
        $"{ProductDataPages.FamilyHref(familyId, modelId)}{(modelId is null ? "?" : "&")}section={Uri.EscapeDataString(section)}";

    /// <summary>
    /// The menu's groups: "Family" (the family itself, its models) and, once it has a model, "Model ‹name›" with that
    /// model's passport values, three questions, picture and modules, software versions (while shown) and batches.
    /// </summary>
    public static IReadOnlyList<FamilyNavGroup> Groups(FamilyPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var family = new FamilyNavGroup("Family",
        [
            new BatterySection(Family, "Family", "overview", "Name and picture"),
            new BatterySection(Models, "Models", "battery", "Choose or add a model", page.Models.Count),
        ]);
        if (page.SelectedModel is not { } model)
        {
            return [family];
        }

        var chip = page.Models.FirstOrDefault(item => item.Model.Id == model.Id);
        var filled = page.ModelEditor is { } editor ? (editor.Filled, editor.Total) : (chip?.Filled ?? 0, chip?.Total ?? 0);
        var sections = new List<BatterySection>
        {
            new(Values, "Passport values", "values", $"{filled.Item1} of {filled.Item2} filled"),
            new(Questions, "Three questions", "help", model.Answers().AllAnswered ? "Answered" : "Not answered yet"),
            new(Modules, "Picture and modules", "modules", model.PictureFileId is not null ? "Its own picture" : page.Family.PictureFileId is not null ? "The family's picture" : "No picture yet"),
        };
        if (page.ShowsSoftwareVersions)
        {
            sections.Add(new(Versions, "Software versions", "versions", page.SoftwareVersions.Count == 0 ? "No versions yet" : Words.Count(page.SoftwareVersions.Count, "version")));
        }

        sections.Add(new(Batches, "Batches", "archive", page.Batches.Count == 0 ? "No batches yet" : Words.Count(page.Batches.Count, "batch", "batches")));
        return [family, new FamilyNavGroup($"Model {model.Name}", sections)];
    }

    /// <summary>
    /// The open section: the one asked for (?section=, or the one a post shows again), else the model's passport values
    /// when a model was asked for or the editor has a message, else Models (a family opened without a model).
    /// </summary>
    public static string Chosen(IReadOnlyList<FamilyNavGroup> groups, string? asked, bool modelAsked, bool editorMessage)
    {
        ArgumentNullException.ThrowIfNull(groups);
        bool Has(string? id) => id is not null && groups.Any(group => group.Sections.Any(section => section.Id == id));
        if (Has(asked))
        {
            return asked!;
        }

        return (modelAsked || editorMessage) && Has(Values) ? Values : Models;
    }

    /// <summary>The side menu of a family's page: its groups, the open section and links to the family's other models.</summary>
    public static FamilyNav Nav(FamilyPage page, string? asked, string? modelAsked, bool editorMessage)
    {
        ArgumentNullException.ThrowIfNull(page);
        var groups = Groups(page);
        var selected = page.SelectedModel;
        var others = selected is null
            ? []
            : page.Models.Where(chip => chip.Model.Id != selected.Id)
                .Select(chip => new FamilyNavModel(chip.Model.Name, ProductDataPages.FamilyHref(page.Family.Id, chip.Model.Id)))
                .ToArray();
        // A model asked for that the family hasn't (an old or mistyped link) shows the first model, but opens at Models,
        // with or without a model section asked for: the page doesn't open another model's values as if asked.
        var unknownModel = !string.IsNullOrEmpty(modelAsked) && modelAsked != selected?.Id;
        if (unknownModel && groups.Count > 1 && groups[1].Sections.Any(section => section.Id == asked))
        {
            asked = null;
        }

        var chosen = Chosen(groups, asked, selected is not null && modelAsked == selected.Id, editorMessage && !unknownModel);
        return new FamilyNav(page.Family.Id, selected?.Id, groups, chosen, others);
    }
}
