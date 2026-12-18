// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BatteryPassWeb.Dpp.Catalog;

namespace BatteryPassWeb.Dpp.EuView;

/// <summary>One EU field the view couldn't fill as the EU's schema wants it, and why, in the app's words.</summary>
/// <param name="Whole">True when <paramref name="Why"/> is a whole sentence that stands without the field's name before it.</param>
public sealed record EuGap(EuField Field, string Why, bool Whole = false);

/// <summary>
/// A passport in the EU's battery format 1.0.0, IND sub-group (decision 94, package R2): the four views as the EU's
/// schemas lay them out, and what couldn't be filled. Each restricted view carries its fields and the release addresses,
/// as the EU's own examples do; <see cref="Combined"/> puts the four in one object, as the EU's <c>batteries-ind.json</c>.
/// </summary>
public sealed record EuDocument(JsonObject Pub, JsonObject Res1, JsonObject Res2, JsonObject Res3, IReadOnlyList<EuGap> Gaps)
{
    // Original work of Kassem Al-Harakeh.
    public JsonObject View(EuViewName view) => view switch
    {
        EuViewName.Pub => Pub,
        EuViewName.Res1 => Res1,
        EuViewName.Res2 => Res2,
        EuViewName.Res3 => Res3,
        _ => throw new ArgumentOutOfRangeException(nameof(view)),
    };

    /// <summary>
    /// The gaps of required fields the view doesn't carry: what keeps a view from passing the EU's schema. A required field
    /// that is sent with a note (the spare-parts document when two were held) isn't missing.
    /// </summary>
    public IReadOnlyList<EuGap> Missing => Gaps.Where(gap => gap.Field.Required && !View(gap.Field.View ?? EuViewName.Pub).ContainsKey(gap.Field.Name)).ToArray();

    /// <summary>The four views in one object: the public view, then each restricted view's fields.</summary>
    public JsonObject Combined()
    {
        var combined = Pub.DeepClone().AsObject();
        foreach (var view in new[] { Res1, Res2, Res3 })
        {
            foreach (var (name, value) in view)
            {
                if (name != EuFields.ContentSpecificationIds)
                {
                    combined[name] = value?.DeepClone();
                }
            }
        }

        return combined;
    }
}

/// <summary>
/// What a field's mapping reads: the passport as the app keeps it (BatteryPass-Ready v2.0.1, cut for the reader) and the
/// model's answers, and where it notes what it couldn't use. Reads never throw: a value in another shape is "not usable".
/// </summary>
public sealed class EuSource(JsonObject passport, ModelAnswers answers)
{
    // Kassem Al-Harakeh, Battery Pass, 2026.
    private readonly List<string> _notes = [];

    public ModelAnswers Answers { get; } = answers;

    internal IReadOnlyList<string> Notes => _notes;

    internal void Begin()
    {
        _notes.Clear();
        WholeLine = null;
    }

    /// <summary>A note that is a whole sentence, listed without the field's name before it (the four per-battery values after a status change).</summary>
    internal string? WholeLine { get; private set; }

    /// <summary>Notes a whole sentence about the field, to be listed as it is.</summary>
    public void LacksLine(string line) => WholeLine = line;

    /// <summary>Notes why the field can't be filled (or filled only in part).</summary>
    public void Lacks(string why) => _notes.Add(why);

    /// <summary>The value of an attribute (by its catalogue number) as the passport carries it; null when the reader doesn't see one.</summary>
    public JsonNode? Value(int number)
    {
        JsonNode? node = passport;
        foreach (var name in AttributeCatalog.ByNumber(number).Path.Split('.'))
        {
            node = node is JsonObject parent && parent.TryGetPropertyValue(name, out var child) ? child : null;
        }

        return node;
    }

    /// <summary>The attribute's label and name, as the pages write it: "#64 Minimum voltage", "E7 Manufacturing country".</summary>
    public static string Named(int number)
    {
        var attribute = AttributeCatalog.ByNumber(number);
        return $"{attribute.Label} {attribute.Name}";
    }
}

/// <summary>
/// Turns a passport, as the app keeps it, into the EU view (decision 94, package R2, item 1), field by field from
/// <see cref="EuFields"/>. It only reads what the passport it is given carries, so a passport cut for a reader gives only
/// that reader's views; it never adds a value the EU's schema for the view doesn't name (item 2). It never throws on a
/// stored value it can't use: it leaves the field out and says why.
/// </summary>
public static partial class EuViewMapper
{
    // Battery Pass code by Kassem Al-Harakeh - see LICENSE.
    public static EuDocument Map(JsonObject passport, ModelAnswers answers)
    {
        ArgumentNullException.ThrowIfNull(passport);
        ArgumentNullException.ThrowIfNull(answers);
        var source = new EuSource(passport, answers);
        var views = Enum.GetValues<EuViewName>().ToDictionary(view => view, _ => new JsonObject());
        var gaps = new List<EuGap>();
        foreach (var field in EuFields.All)
        {
            source.Begin();
            JsonNode? value;
            try
            {
                value = field.Map(source);
            }
            catch (Exception exception) when (exception is InvalidOperationException or FormatException or OverflowException or ArgumentException or KeyNotFoundException)
            {
                value = null;
                source.Lacks($"{string.Join(", ", field.Sources.Select(EuSource.Named))} isn't in a form the EU view can read");
            }

            foreach (var target in field.View is { } one ? [one] : Enum.GetValues<EuViewName>())
            {
                if (value is not null)
                {
                    views[target][field.Name] = value.DeepClone();
                }
            }

            if (source.WholeLine is { } whole)
            {
                gaps.Add(new EuGap(field, whole, Whole: true));
            }
            else if (source.Notes.Count > 0)
            {
                gaps.Add(new EuGap(field, string.Join("; ", source.Notes)));
            }
            else if (value is null && field.Required)
            {
                gaps.Add(new EuGap(field, field.Sources.Count == 0 ? "no value" : $"no value in {string.Join(", ", field.Sources.Select(EuSource.Named))}"));
            }
        }

        return new EuDocument(views[EuViewName.Pub], views[EuViewName.Res1], views[EuViewName.Res2], views[EuViewName.Res3], gaps);
    }

    // ---- Reading the app's values (never throwing) ----

    internal static string? Text(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String && value.GetValue<string>().Trim() is { Length: > 0 } text ? text : null;

    internal static string? Text(JsonNode? node, string name) => Text(node is JsonObject parent ? parent[name] : null);

    internal static decimal? Number(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.Number
            && decimal.TryParse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;

    internal static decimal? Number(JsonNode? node, string name) => Number(node is JsonObject parent ? parent[name] : null);

    // ---- Writing the EU's shapes ----

    /// <summary>A value with its unit's address (the EU's <c>unitValue</c>).</summary>
    internal static JsonObject UnitValue(string unit, decimal value) => new() { ["unit"] = EuFormat.Unit(unit), ["value"] = value };

    /// <summary>A temperature range (the EU's <c>valueRange</c>).</summary>
    internal static JsonObject TemperatureRange(decimal lower, decimal upper) => new()
    {
        ["observedCharacteristic"] = EuFormat.Temperature,
        ["lowerBound"] = lower,
        ["upperBound"] = upper,
        ["unit"] = EuFormat.Unit("degreeCelsius"),
    };

    /// <summary>
    /// A text as the EU view sends it: in the passport's language only (O3), one text per field, as the EU's shapes take
    /// it (<c>sh:maxCount 1</c>, tags <c>xx-YY</c>). A plain text gets the passport's language. R2 round two, L7: a map
    /// without a text in that language is a gap naming the tags it has, and other languages left out are named; nothing
    /// is dropped silently.
    /// </summary>
    internal static JsonObject? LanguageText(EuSource s, int number, JsonNode? node)
    {
        if (Text(node) is { } plain)
        {
            return PassportLanguage.Map(plain);
        }

        if (node is not JsonObject map)
        {
            return null;
        }

        var tag = PassportLanguage.Tag;
        var others = map.Where(pair => pair.Key != tag).Select(pair => pair.Key).ToArray();
        if (map.TryGetPropertyValue(tag, out var text) && Text(text) is { } own)
        {
            if (others.Length > 0)
            {
                s.Lacks($"{EuSource.Named(number)} is sent in {tag} only; also held: {string.Join(", ", others)}");
            }

            return PassportLanguage.Map(own);
        }

        s.Lacks($"{EuSource.Named(number)} has no text in {tag} (it has: {(map.Count == 0 ? "nothing" : string.Join(", ", map.Select(pair => pair.Key)))})");
        return null;
    }

    /// <summary>A document link (the EU's <c>relatedResource</c>): content type and absolute web address, title and language when held.</summary>
    internal static JsonObject? Document(EuSource source, int number)
    {
        var stored = source.Value(number);
        if (stored is null)
        {
            return null;
        }

        var contentType = Text(stored, "contentType");
        var url = Text(stored, "url");
        if (contentType is null || !IsWebAddress(url))
        {
            source.Lacks($"{EuSource.Named(number)} has no {(contentType is null ? "document type" : "full web address")}");
            return null;
        }

        var document = new JsonObject { ["contentType"] = contentType, ["url"] = url };
        if (Text(stored, "resourceTitle") is { } title)
        {
            document["resourceTitle"] = title;
        }

        if (Text(stored, "language") is { } language && LanguageTag().IsMatch(language))
        {
            document["language"] = language;
        }

        return document;
    }

    internal static bool IsWebAddress(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var address) && (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp);

    /// <summary>
    /// An ISO 8601 duration as whole months (G25): years × 12 + months. Null for anything else, a duration with weeks, days
    /// or a time part that isn't zero included: the EU counts the warranty in months only.
    /// </summary>
    internal static int? Months(string? duration)
    {
        var match = Duration().Match(duration ?? string.Empty);
        if (!match.Success || !match.Value.Any(char.IsAsciiDigit))
        {
            return null;
        }

        int Part(string name) => match.Groups[name].Success ? int.Parse(match.Groups[name].Value, CultureInfo.InvariantCulture) : 0;
        if (Part("w") != 0 || Part("d") != 0 || match.Groups["t"].Value.Any(c => c is >= '1' and <= '9'))
        {
            return null;
        }

        return checked((Part("y") * 12) + Part("m"));
    }

    [GeneratedRegex("^[A-Za-z]{2}-[A-Za-z]{2}$", RegexOptions.CultureInvariant)]
    internal static partial Regex LanguageTag();

    [GeneratedRegex(@"^P(?:(?<y>\d{1,4})Y)?(?:(?<m>\d{1,5})M)?(?:(?<w>\d{1,5})W)?(?:(?<d>\d{1,6})D)?(?<t>T(?:\d+H)?(?:\d+M)?(?:\d+(?:\.\d+)?S)?)?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Duration();
}
