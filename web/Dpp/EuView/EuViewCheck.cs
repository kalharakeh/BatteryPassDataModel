// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Store;

namespace BatteryPassWeb.Dpp.EuView;

/// <summary>
/// Item 6 of package R2: whether a battery's EU view passes the EU's checks, for the team's battery page, and what it lacks
/// in the app's words. For a published battery it is the newest version as the EU registry reads it (all four views);
/// for a draft, the passport its records would make.
/// </summary>
/// <remarks>
/// The wording rule (R2 round two, L3): <see cref="Lacking"/> holds only required fields the view doesn't carry, so a card
/// that says "passes" never lists one; a field the view carries with something left out is in <see cref="SentInPart"/>;
/// an optional field left out is in <see cref="LeftOut"/>.
/// </remarks>
public sealed record EuViewCheck(bool Published, int? Version, IReadOnlyList<EuViewName> Failing, IReadOnlyList<string> Lacking, IReadOnlyList<string> LeftOut)
{
    // Designed and written by Kassem Al-Harakeh.
    /// <summary>The reader the check reads as: the EU registry, which sees every level (R3).</summary>
    private static readonly Reader Registry = DppReaders.EuRegistry("battery-page-check");

    public bool Passes => Failing.Count == 0 && Lacking.Count == 0;

    /// <summary>Fields the view carries with something left out, such as a raw material that isn't on the EU's list.</summary>
    public IReadOnlyList<string> SentInPart { get; init; } = [];

    /// <summary>The card's first sentence.</summary>
    public string Headline => (Published, Passes) switch
    {
        (true, true) => $"The EU view of version {Version} passes the EU's checks: the public part and the three restricted parts.",
        (true, false) => $"The EU view of version {Version} doesn't pass the EU's checks ({string.Join(", ", Failing.Select(Part))}). It lacks:",
        (false, true) => "Once published, the EU view would pass the EU's checks.",
        (false, false) => "Once published, the EU view would not pass the EU's checks yet. It lacks:",
    };

    /// <summary>A view in the page's words.</summary>
    public static string Part(EuViewName view) => view switch
    {
        EuViewName.Pub => "the public part",
        EuViewName.Res1 => "restricted part 1",
        EuViewName.Res2 => "restricted part 2",
        _ => "restricted part 3",
    };

    /// <summary>The check of a mapped passport: each view against the EU's schema, and no field the EU doesn't name.</summary>
    public static EuViewCheck Of(EuDocument document, int? version)
    {
        ArgumentNullException.ThrowIfNull(document);
        var schemas = EuSchemas.Load();
        var failing = Enum.GetValues<EuViewName>()
            .Where(view => schemas.Check(view, document.View(view)).Count > 0 || schemas.Undeclared(view, document.View(view)).Count > 0)
            .ToArray();
        bool Sent(EuField field) => (field.View is { } view ? document.View(view) : document.Pub).ContainsKey(field.Name);
        // One problem is listed once, whichever field names it (the pack's resistance comes up in three fields): the first
        // list that has it keeps it, in the order lacking, left out, sent in part.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var lacking = document.Gaps.Where(gap => gap.Field.Required && !Sent(gap.Field) && seen.Add(gap.Why)).Select(Line)
            .Concat(Enum.GetValues<EuViewName>().SelectMany(view => schemas.Undeclared(view, document.View(view)).Select(place => $"A field the EU doesn't know: {place}")))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (failing.Length > 0 && lacking.Length == 0)
        {
            lacking = ["A value the EU's checks refuse; the EU view's data shows which."];
        }

        var leftOut = document.Gaps.Where(gap => !gap.Field.Required && !Sent(gap.Field) && seen.Add(gap.Why)).Select(Line).ToArray();
        return new EuViewCheck(version is not null, version, failing, lacking, leftOut)
        {
            SentInPart = document.Gaps.Where(gap => Sent(gap.Field) && seen.Add(gap.Why)).Select(Line).ToArray(),
        };
    }

    /// <summary>
    /// The battery page's check: the newest published version, as the registry would read it at the battery's address, or
    /// the draft's records. Null when it can't be read.
    /// </summary>
    public static async Task<EuViewCheck?> ForBatteryAsync(PassportReader passports, PassportSources sources, IReadOnlyList<PassportVersion> versions, DateTime nowUtc, bool? sparePartsSameFile = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(passports);
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(versions);
        var answers = sources.Model.Answers() with { SparePartsSameFile = sparePartsSameFile };
        if (versions.MaxBy(version => version.Number) is { } newest)
        {
            var published = await passports.VersionAsync(newest.DigitalProductPassportId, cancellationToken);
            return published is null
                ? null
                : Of(EuServedViews.Served(newest, PassportFilter.Cut(published.Passport, Registry, []), answers).Document, newest.Number);
        }

        var draft = PassportAssembler.Assemble(sources, new PassportHeader("(not published yet)", DppStatuses.Active, nowUtc));
        return Of(EuViewMapper.Map(draft, answers), version: null);
    }

    private static string Line(EuGap gap) => gap.Whole ? gap.Why : $"{gap.Field.Words}: {gap.Why}";
}
