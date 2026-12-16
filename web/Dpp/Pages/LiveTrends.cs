// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Globalization;
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Api;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using MongoDB.Bson;

namespace BatteryPassWeb.Dpp.Pages;

/// <summary>The detail page's Live values tab: the reader's latest live values and the last week's readings (redesign R6).</summary>
/// <param name="WeekEndUtc">The end of the 7 days the charts show: the battery's latest reading, or now without one (package ET, item 9).</param>
/// <param name="LatestReadingUtc">The battery's latest reading this reader may see; null when there is none.</param>
public sealed record LiveTab(IReadOnlyList<ShownValue> Latest, IReadOnlyList<LiveHistoryEntry> History, DateTime? WeekEndUtc = null, DateTime? LatestReadingUtc = null, int ReadingsShown = LatestValues.First);

/// <summary>One band of a histogram on the Live values tab: its name, its bar's width (the longest band's is 100) and its time in hours.</summary>
public sealed record HistogramBar(string Label, decimal Width, string Hours);

/// <summary>A histogram on the Live values tab (package HI): its title, one bar per band, the time in all and when it was measured.</summary>
public sealed record HistogramChart(string Property, string Title, IReadOnlyList<HistogramBar> Bars, string Total, string Note);

/// <summary>One reading of a tile's trend line: when it was measured, and the value.</summary>
public sealed record TrendPoint(DateTime AtUtc, decimal Value);

/// <summary>
/// One of the battery overview's tiles (redesign R4, the owner's improvement 4): the value now, and how it went over the
/// last 7 days, drawn as a small line.
/// </summary>
/// <param name="Note">What the small print says under the value: when it was measured, or how the value changes.</param>
public sealed record LiveTile(string Title, string Property, decimal? Value, string Unit, string Note, IReadOnlyList<TrendPoint> Points)
{
    // K. Al-Harakeh / Battery Pass
    /// <summary>The value with its unit; the latest reading in words for a value that isn't a number; a dash before there is one.</summary>
    public string Shown => Value is { } value ? $"{ValueWords.Number(value)}{(Unit.Length == 0 ? string.Empty : $" {Unit}")}" : Latest ?? "—";

    /// <summary>The latest reading in words (the detail page's charts, redesign R5); null on the overview.</summary>
    public string? Latest { get; init; }

    /// <summary>How many readings the last 7 days had (the detail page's charts).</summary>
    public int Readings { get; init; }

    /// <summary>The time axis's ends, the last 7 days (the detail page's charts); null: the readings' own first and last.</summary>
    public DateTime? FromUtc { get; init; }

    public DateTime? ToUtc { get; init; }

    /// <summary>The lowest and highest reading of the last 7 days; null without a number.</summary>
    public decimal? Low => Points.Count > 0 ? Points.Min(point => point.Value) : null;

    public decimal? High => Points.Count > 0 ? Points.Max(point => point.Value) : null;

    /// <summary>The axis's days: where each day starts across the box, and its label ("2 Nov" for the first, then the day).</summary>
    public IReadOnlyList<(double X, string Label)> Days(int width)
    {
        if (FromUtc is not { } from || ToUtc is not { } to || to <= from)
        {
            return [];
        }

        var days = new List<(double X, string Label)>();
        for (var day = from.Date.AddDays(1); day < to; day = day.AddDays(1))
        {
            var x = (double)(day.Ticks - from.Ticks) / (to.Ticks - from.Ticks) * width;
            days.Add((x, days.Count == 0 ? day.ToString("d MMM", CultureInfo.InvariantCulture) : day.Day.ToString(CultureInfo.InvariantCulture)));
        }

        return days;
    }

    /// <summary>The 7 days the line covers, in words: their real dates, "30 Nov – 7 Dec 2026" (package ET, item 9).</summary>
    public string Period { get; init; } = string.Empty;

    /// <summary>The battery sent no reading in the last 7 days, so the line shows the 7 days up to its last one (R7).</summary>
    public bool Older { get; init; }

    /// <summary>
    /// Whether there is a line to draw (decision 145): readings at two or more different times, and a value that changes.
    /// The same export read twice, or readings that never move, would draw a stray dot; the words say it instead.
    /// </summary>
    public bool HasLine => Points.Select(point => point.AtUtc).Distinct().Count() >= 2
        && Points.Select(point => point.Value).Distinct().Count() >= 2;

    /// <summary>The trend in words, for readers who can't see the line.</summary>
    public string TrendWords => !HasLine && Points.Select(point => point.Value).Distinct().Count() < 2
        ? Value is null && Latest is null && Points.Count == 0 ? string.Empty // never measured: "Not measured yet" says it (W06)
        : Period.Length == 0 ? "No change" : $"No change in {Period}"
        : $"From {ValueWords.Number(Points[0].Value)} to {ValueWords.Number(Points[^1].Value)}{(Period.Length == 0 ? string.Empty : $" over {Period}")}";

    /// <summary>
    /// The line's points in a <paramref name="width"/> × <paramref name="height"/> box, oldest on the left and the highest
    /// value at the top; null with fewer than two readings, when there is no line to draw.
    /// </summary>
    public string? Line(int width, int height)
    {
        if (!HasLine)
        {
            return null;
        }

        var first = (FromUtc ?? Points[0].AtUtc).Ticks;
        var span = Math.Max(1, (ToUtc ?? Points[^1].AtUtc).Ticks - first);
        var low = Points.Min(point => point.Value);
        var high = Points.Max(point => point.Value);
        var range = high - low;
        return string.Join(" ", Points.Select(point =>
        {
            var x = (double)(point.AtUtc.Ticks - first) / span * width;
            var y = range == 0 ? height / 2.0 : height - 2 - (double)((point.Value - low) / range) * (height - 4);
            return $"{x.ToString("0.#", CultureInfo.InvariantCulture)},{y.ToString("0.#", CultureInfo.InvariantCulture)}";
        }));
    }
}

/// <summary>
/// The battery overview's tiles: state of charge, full cycles, temperature and capacity fade, each with its last 7 days
/// read from the change log, which keeps every saved value with its measurement time (like the live history, decision 30).
/// They are shown on the team's and the cluster admin's battery pages, whose readers may see these values.
/// </summary>
public sealed class LiveTrends(ApplicationAuditService audit, TimeProvider clock)
{
    // Designed and written by Kassem Al-Harakeh.
    public const int Hours = 168;

    /// <summary>
    /// The end of the 7 days the charts show (package ET, item 9; Jessica's test comments of 10 Dec 2026): the battery's
    /// latest reading, so the charts name real dates; now when it has none yet (or one dated after now). A battery that
    /// stopped reporting still shows its last 7 days of readings (redesign R7).
    /// </summary>
    public static DateTime WeekEnd(DateTime? lastReadingUtc, DateTime nowUtc) =>
        lastReadingUtc is { } last && last < nowUtc ? last : nowUtc;

    /// <summary>Whether the 7 days ending at <paramref name="endUtc"/> lie before the last 7 days: the battery stopped reporting.</summary>
    public static bool IsOlderWeek(DateTime endUtc, DateTime nowUtc) => endUtc < nowUtc.AddHours(-Hours);

    /// <summary>
    /// The 7 days' real dates, in the server's time zone as every time on the pages: "1–7 Dec 2026", "30 Nov – 7 Dec 2026"
    /// across two months, "28 Dec 2026 – 3 Jan 2027" across a year's end.
    /// </summary>
    public static string WeekDates(DateTime endUtc)
    {
        var to = Local(endUtc);
        var from = Local(endUtc.AddHours(-Hours));
        return from.Year != to.Year
            ? $"{Day(from, "d MMM yyyy")} – {Day(to, "d MMM yyyy")}"
            : from.Month != to.Month
                ? $"{Day(from, "d MMM")} – {Day(to, "d MMM yyyy")}"
                : $"{from.Day}–{Day(to, "d MMM yyyy")}";
    }

    /// <summary>A reading's time, short: "7 Dec, 10:06".</summary>
    public static string ReadingTime(DateTime utc) => Day(Local(utc), "d MMM, HH:mm");

    /// <summary>The charts' heading: "30 Nov – 7 Dec 2026 (latest reading 7 Dec, 10:06)"; without a reading, the 7 days to now.</summary>
    public static string WeekTitle(DateTime endUtc, DateTime? latestReadingUtc) =>
        latestReadingUtc is { } latest ? $"{WeekDates(endUtc)} (latest reading {ReadingTime(latest)})" : $"{WeekDates(endUtc)} (no reading yet)";

    private static DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZoneInfo.Local);

    private static string Day(DateTime local, string format) => local.ToString(format, CultureInfo.GetCultureInfo("en-GB"));

    private static readonly (int Number, string Title, string Unit)[] Tiles =
    [
        (63, "State of charge", "%"),
        (83, "Full cycles", ""),
        (59, "Capacity fade", "%"), // no temperature tile: E1–E4 are no longer kept (decision 120)
    ];

    /// <summary>
    /// The detail page's live values as charts (redesign R5, the owner's item 7): one per value in the reader's live
    /// history (so who sees what is unchanged), in the catalogue's order, each with the last 7 days on a fixed time axis.
    /// A value that isn't a number (a document) shows its latest reading in words.
    /// </summary>
    /// <param name="words">A reading in words, as the readings table shows it.</param>
    public static IReadOnlyList<LiveTile> Charts(IReadOnlyList<LiveHistoryEntry> history, DateTime nowUtc, Func<LiveHistoryEntry, string> words)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(words);
        var order = AttributeCatalog.All.Select((attribute, index) => (attribute.Number, index)).ToDictionary(pair => pair.Number, pair => pair.index);
        return history
            .Where(entry => entry.Attribute.Property != AttributeCatalog.TemperatureInformation) // old °C readings: listed, not charted (T87 review, 2)
            .Where(entry => !Catalog.Histograms.IsHistogram(entry.Attribute.Property)) // drawn as bars, not as a line (package HI)
            .GroupBy(entry => entry.Attribute.Number)
            .OrderBy(group => order.GetValueOrDefault(group.Key, int.MaxValue))
            .Select(group =>
            {
                var attribute = group.First().Attribute;
                var latest = group.MaxBy(entry => entry.MeasuredAtUtc)!;
                var unit = attribute.Unit ?? string.Empty;
                var name = attribute.IsExtension ? $"{attribute.Label} {attribute.Name}" : attribute.Name;
                var points = group
                    .Select(entry => (entry.MeasuredAtUtc, Value: Number(entry.Value)))
                    .Where(point => point.Value is not null)
                    .Select(point => new TrendPoint(point.MeasuredAtUtc, point.Value!.Value))
                    .OrderBy(point => point.AtUtc)
                    .ToArray();
                return new LiveTile(
                    unit.Length == 0 ? name : $"{name} ({unit})",
                    attribute.Property,
                    Number(latest.Value),
                    unit,
                    $"Measured {ValueWords.Time(latest.MeasuredAtUtc)} · {PassportPages.SourceWord(latest.Source)}",
                    points)
                {
                    Latest = words(latest),
                    Readings = group.Count(),
                    FromUtc = nowUtc.AddHours(-Hours),
                    ToUtc = nowUtc,
                };
            })
            .ToArray();
    }

    /// <summary>
    /// The detail page's Live values tab (redesign R6, the managing session's rule): one tile per live value the reader
    /// may see (<paramref name="latest"/>, from their passport tabs), each with its latest reading and its date, even when
    /// that is older than the last 7 days, and the week's line when the week had readings (<paramref name="history"/>).
    /// </summary>
    /// <param name="weekEndUtc">The week's end (<see cref="WeekEnd"/>); now when null (redesign R7).</param>
    public static IReadOnlyList<LiveTile> ForTab(IReadOnlyList<ShownValue> latest, IReadOnlyList<LiveHistoryEntry> history, DateTime nowUtc, Func<LiveHistoryEntry, string> words, DateTime? weekEndUtc = null)
    {
        ArgumentNullException.ThrowIfNull(latest);
        ArgumentNullException.ThrowIfNull(history);
        var endUtc = weekEndUtc ?? nowUtc;
        var period = WeekDates(endUtc);
        var older = IsOlderWeek(endUtc, nowUtc);
        var week = Charts(history.Where(entry => entry.MeasuredAtUtc >= endUtc.AddHours(-Hours) && entry.MeasuredAtUtc <= endUtc).ToArray(), endUtc, words)
            .ToDictionary(chart => chart.Property, StringComparer.Ordinal);
        var order = AttributeCatalog.All.Select((attribute, index) => (attribute.Number, index)).ToDictionary(pair => pair.Number, pair => pair.index);
        return latest
            .Where(value => value.Attribute.Change == ChangeRule.Live && !Catalog.Histograms.IsHistogram(value.Attribute.Property) && value.Histogram is null) // bars of their own (package HI; #87, decision 120)
            .OrderBy(value => order.GetValueOrDefault(value.Attribute.Number, int.MaxValue))
            .Select(value =>
            {
                // #87 reaches here only as an old typed temperature, whose words carry their own unit (packages T87 and ET).
                var unit = value.Attribute.Property == AttributeCatalog.TemperatureInformation ? string.Empty : value.Attribute.Unit ?? string.Empty;
                var name = value.Attribute.IsExtension ? $"{value.Attribute.Label} {value.Attribute.Name}" : value.Attribute.Name;
                var note = value.Origin is { } origin
                    ? $"{(origin.Measured ? "Measured" : "Entered")} {ValueWords.Time(origin.GeneratedAtUtc)} · {PassportPages.SourceWord(origin.Source)}"
                    : "When it was measured isn't known";
                // An old typed temperature says so, as on the passport's tabs (package T87); so do #83's two counts (decision 123).
                var shown = string.Join(", ", value.Lines.Select(line => line.Label is { } label && (label == TemperatureInformation.OldReadingLabel || value.Attribute.Property == AttributeCatalog.FullCycles) ? $"{label}: {line.Text}" : line.Text));
                return week.TryGetValue(value.Attribute.Property, out var chart)
                    ? chart with { Value = null, Note = note, Latest = shown, Period = period, Older = older }
                    : new LiveTile(unit.Length == 0 ? name : $"{name} ({unit})", value.Attribute.Property, null, unit, note, [])
                    {
                        Latest = shown,
                        Readings = 0,
                        FromUtc = endUtc.AddHours(-Hours),
                        ToUtc = endUtc,
                        Period = period,
                        Older = older,
                    };
            })
            .ToArray();
    }

    /// <summary>
    /// The Live values tab's histograms (package HI): E21 and E22 as this reader may see them (<paramref name="latest"/>,
    /// from their passport tabs), each band a plain bar as long as its time beside the longest band's, with its time in
    /// hours. The bands are the ones assumed in <see cref="Catalog.Histograms"/>.
    /// </summary>
    public static IReadOnlyList<HistogramChart> Histograms(IReadOnlyList<ShownValue> latest)
    {
        ArgumentNullException.ThrowIfNull(latest);
        return Catalog.Histograms.All
            .Select(shape => latest.FirstOrDefault(value => value.Attribute.Property == shape.Property || (shape == Catalog.Histograms.Temperature && value.Attribute.Property == AttributeCatalog.TemperatureInformation && value.Histogram is not null)))
            .Select(value => value is null ? null : Chart(value))
            .OfType<HistogramChart>()
            .ToArray();
    }

    /// <summary>
    /// One histogram as bars (package HI): E21 or E22, or #87 showing E21 (decision 120, titled "#87 Temperature
    /// information"); null for a value that isn't one, or whose bands don't match the assumed ones.
    /// </summary>
    public static HistogramChart? Chart(ShownValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var shape = value.Attribute.Property == AttributeCatalog.TemperatureInformation ? Catalog.Histograms.Temperature : Catalog.Histograms.Of(value.Attribute.Property);
        if (shape is null || value.Histogram is not { } seconds || seconds.Count != shape.Bands.Count)
        {
            return null;
        }

        var longest = seconds.Max();
        var bars = shape.Bands
            .Select((band, index) => new HistogramBar(band.Label, longest == 0 ? 0 : Math.Round(seconds[index] / longest * 100, 2), Catalog.Histograms.HoursWords(seconds[index])))
            .ToArray();
        var attribute = value.Attribute;
        var note = value.Origin is { } origin
            ? $"{(origin.Measured ? "Measured" : "Entered")} {ValueWords.Time(origin.GeneratedAtUtc)} · {PassportPages.SourceWord(origin.Source)}"
            : "When it was measured isn't known";
        var title = attribute.IsExtension ? $"{attribute.Label} {attribute.Name}" : $"{attribute.Name}: time at each temperature";
        return new HistogramChart(attribute.Property, title, bars, $"{Catalog.Histograms.HoursWords(seconds.Sum())} in all", note);
    }

    /// <param name="sources">The battery's records: its own values, and its software version for #59 until it re-states it (SV1).</param>
    public async Task<IReadOnlyList<LiveTile>> TilesAsync(PassportSources sources, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var pack = sources.Pack;
        // The latest week with readings (R7): the stored live values say when the battery last reported, so no history scan.
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var wanted = Tiles.Select(tile => AttributeCatalog.ByNumber(tile.Number).Property).ToHashSet(StringComparer.Ordinal);
        var lastReading = wanted
            .Where(property => AttributeCatalog.FindByProperty(property)?.Change == ChangeRule.Live)
            .Select(property => pack.Values.GetValueOrDefault(property)?.GeneratedAtUtc)
            .Max();
        var endUtc = WeekEnd(lastReading, nowUtc);
        var period = WeekDates(endUtc);
        var older = IsOlderWeek(endUtc, nowUtc);
        var sinceUtc = endUtc.AddHours(-Hours);
        var points = new Dictionary<string, List<TrendPoint>>(StringComparer.Ordinal);
        foreach (var change in await audit.ListEntityEventsAsync(SavePipeline.AuditEventType, "dpp-pack", pack.Id, sinceUtc, cancellationToken))
        {
            var savedAt = Moment(BsonHelpers.GetString(change, "createdAt")) ?? sinceUtc;
            var keys = change.GetValue("metadata", new BsonDocument()).AsBsonDocument.GetValue("keys", new BsonArray()).AsBsonArray;
            foreach (var key in keys.OfType<BsonDocument>())
            {
                var property = key.GetValue("key", string.Empty).ToString()!;
                if (key.GetValue("outcome", string.Empty).ToString() is not (nameof(KeyOutcome.Saved) or nameof(KeyOutcome.HistoryOnly)) || !wanted.Contains(property)
                    || key.GetValue("value", BsonNull.Value) is not BsonString text || Number(JsonNode.Parse(text.Value)) is not { } value)
                {
                    continue;
                }

                var measuredAt = Moment(key.GetValue("generatedAt", BsonNull.Value) is BsonString generated ? generated.Value : null) ?? savedAt;
                if (measuredAt >= sinceUtc && measuredAt <= endUtc)
                {
                    (points.TryGetValue(property, out var list) ? list : points[property] = []).Add(new TrendPoint(measuredAt, value));
                }
            }
        }

        return Tiles.Select(tile =>
        {
            var property = AttributeCatalog.ByNumber(tile.Number).Property;
            var stored = SourceValues.Of(property, sources);
            var note = tile.Number == 59
                ? "Re-stated at each status change"
                : stored is null ? "Not measured yet" : $"Measured {ValueWords.Time(stored.GeneratedAtUtc)}";
            var line = points.GetValueOrDefault(property)?.OrderBy(point => point.AtUtc).ToArray() ?? [];
            return new LiveTile(tile.Title, property, Number(stored?.Value), tile.Unit, note, line) { Period = period, Older = older };
        }).ToArray();
    }

    /// <summary>
    /// A value's number: a plain number (#83, cycles), or the number inside the schema's small object, such as
    /// { "percentUnit": "%", "percentageValue": 76 } (#63, #59).
    /// </summary>
    private static decimal? Number(JsonNode? node) => node switch
    {
        // Whatever .NET type holds it (int, double, decimal), a JSON number reads the same through its text.
        JsonValue value when value.GetValueKind() == System.Text.Json.JsonValueKind.Number => decimal.Parse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture),
        JsonValue text when text.TryGetValue<string>(out var words) && decimal.TryParse(words, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) => parsed,
        JsonObject inner => inner.Select(pair => Number(pair.Value)).FirstOrDefault(number => number is not null),
        _ => null,
    };

    private static DateTime? Moment(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var moment) ? moment.UtcDateTime : null;
}
