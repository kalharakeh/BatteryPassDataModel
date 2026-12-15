// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Store;

namespace BatteryPassWeb.Dpp.EuView;

/// <summary>A version's EU views as served, and whether they were built on read (a version published before they were stored).</summary>
public sealed record EuServed(EuDocument Document, bool BuiltOnRead);

/// <summary>
/// R2 round two, M2: a published version's EU views are fixed at publication. <see cref="Build"/> makes the four once, at
/// publication, for the version to store (<see cref="PassportVersion.EuViews"/>); <see cref="Served"/> serves them as
/// stored, filling in only the fields that change without a new version (the status, the last update and the live values,
/// <see cref="PassportStaticCore.NotSigned"/>). A later change to the mapping or to the model's answers changes only
/// versions published after it. A version published before has nothing stored: its views are built on read, marked so,
/// and carry no proof. A read never writes.
/// </summary>
public static class EuServedViews
{
    // This type belongs to Battery Pass (Kassem Al Harakeh).
    private static readonly HashSet<int> ChangeWithoutAVersion = PassportStaticCore.NotSigned.Select(attribute => attribute.Number).ToHashSet();

    /// <summary>The fields whose every source changes without a new version: filled in at each read.</summary>
    public static IReadOnlyList<EuField> FilledOnRead { get; } =
        EuFields.All.Where(field => field.Sources.Count > 0 && field.Sources.All(ChangeWithoutAVersion.Contains)).ToArray();

    /// <summary>The four views to store with a version at publication, from its whole passport.</summary>
    public static JsonObject Build(JsonObject passport, ModelAnswers answers)
    {
        var document = EuViewMapper.Map(passport, answers);
        return new JsonObject
        {
            ["pub"] = document.Pub.DeepClone(),
            ["res1"] = document.Res1.DeepClone(),
            ["res2"] = document.Res2.DeepClone(),
            ["res3"] = document.Res3.DeepClone(),
        };
    }

    /// <summary>
    /// The version's EU views for a reader: <paramref name="passport"/> is the version's passport cut for that reader. A
    /// restricted view the reader doesn't see (nothing of it in their cut) keeps only its release addresses. The gaps are
    /// those of the views as the mapping would make them now, for the team's battery page.
    /// </summary>
    public static EuServed Served(PassportVersion version, JsonObject passport, ModelAnswers answers)
    {
        ArgumentNullException.ThrowIfNull(version);
        var now = EuViewMapper.Map(passport, answers);
        if (version.EuViews is not JsonObject stored)
        {
            return new EuServed(now, BuiltOnRead: true); // built on read: published before the views were stored
        }

        var views = Enum.GetValues<EuViewName>().ToDictionary(view => view, view =>
        {
            var seen = now.View(view).Any(pair => pair.Key != EuFields.ContentSpecificationIds);
            return view == EuViewName.Pub || seen
                ? (stored[Key(view)] as JsonObject)?.DeepClone().AsObject() ?? now.View(view)
                : now.View(view);
        });
        foreach (var field in FilledOnRead)
        {
            if (field.View is not { } view || (view != EuViewName.Pub && !now.View(view).Any(pair => pair.Key != EuFields.ContentSpecificationIds)))
            {
                continue;
            }

            if (now.View(view)[field.Name] is { } value)
            {
                views[view][field.Name] = value.DeepClone(); // an existing key keeps its place
            }
            else
            {
                views[view].Remove(field.Name);
            }
        }

        return new EuServed(new EuDocument(views[EuViewName.Pub], views[EuViewName.Res1], views[EuViewName.Res2], views[EuViewName.Res3], now.Gaps), BuiltOnRead: false);
    }

    private static string Key(EuViewName view) => view.ToString().ToLowerInvariant();
}
