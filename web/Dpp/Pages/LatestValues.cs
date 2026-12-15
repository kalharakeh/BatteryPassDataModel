// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Globalization;
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Api;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Catalog;

namespace BatteryPassWeb.Dpp.Pages;

/// <summary>
/// One tile of the Live values tab (decision 134, package ET item 12): a value's latest reading whatever its age, when
/// and how it came; for the state of charge a small line over the 7 days up to it, for a cycle count how much it grew
/// in those 7 days.
/// </summary>
/// <param name="Change">"+27 in the last 7 days"; null without a reading 7 days back to compare with.</param>
/// <param name="Combined">A cycle tile whose newest reading had only the combined count (#83), as the list marks it.</param>
public sealed record LatestCard(string Title, string Shown, ValueOrigin? Origin, LiveTile? Trend, string? Change = null, bool Combined = false);

/// <summary>
/// One reading time of the history: one export, feed call or save, with what it brought, by column, and the reading
/// behind each cell (the tiles take their values from the same readings, so they never disagree with the list).
/// </summary>
public sealed record ReadingRow(DateTime MeasuredAtUtc, string Source, IReadOnlyDictionary<string, string> Cells, IReadOnlyDictionary<string, LiveHistoryEntry> From);

/// <summary>One column of a histogram's short chart: its band, its height (the tallest band's is 100), its hours, and whether it holds the most time.</summary>
/// <param name="Short">The label under the column: "25–30"; the band's full name is <paramref name="Label"/>.</param>
public sealed record HistogramColumn(string Label, string Short, decimal Height, string Hours, bool Most);

/// <summary>
/// A histogram on the Live values tab (decision 134): a short column chart of the bands from the first to the last with
/// time in them, the ones left out named in one line, and every band behind "Show all N bands".
/// </summary>
/// <param name="Summary">"4,962.0 h in all · most time at 25–30 °C (1,240.5 h)".</param>
/// <param name="Empty">"No time below 5 °C or at 50 °C and above."; null when no band was left out.</param>
/// <param name="LabelEvery">Every how many columns a label goes under the chart, so the labels don't crowd.</param>
public sealed record HistogramCard(string Title, ValueOrigin? Origin, string Summary, IReadOnlyList<HistogramColumn> Shown, IReadOnlyList<HistogramColumn> All, string? Empty, int LabelEvery, int AllLabelEvery);

/// <summary>
/// The Live values tab since decision 134: the latest values as tiles, the two histograms as short column charts, then
/// the history of readings as a list, one row per reading time and a column per value, newest first.
/// </summary>
public static class LatestValues
{
    // Part of Battery Pass, by Kassem Al-Harakeh.
    /// <summary>How many reading rows the tab shows at first.</summary>
    public const int First = 5;

    /// <summary>How many more each "Show 20 more" adds, after "Show all N readings".</summary>
    public const int Page = 20;

    /// <summary>The 7 days the state of charge's line and the cycles' growth look back over.</summary>
    public static readonly TimeSpan Week = TimeSpan.FromDays(7);

    /// <summary>The history's columns, in this order, as far as a reader's readings have them.</summary>
    public const string Charge = "State of charge", Charging = "Charging cycles", Discharging = "Discharging cycles",
        OldTemperature = TemperatureInformation.OldReadingLabel;

    private static readonly string[] Columns = [Charge, Charging, Discharging, OldTemperature];

    /// <summary>What a cycles cell says when it shows the combined count (#83) because the reading had no count of its own.</summary>
    public const string CombinedMark = " (combined)";

    /// <summary>
    /// The tiles: state of charge, the charging and discharging cycles, and an old temperature reading if there is one.
    /// Each shows the newest reading of its column in <paramref name="rows"/>, the list below, so the two always agree
    /// (the manager's point on the first pictures); a value with no reading in the list shows its stored value.
    /// </summary>
    public static IReadOnlyList<LatestCard> Cards(IReadOnlyList<ShownValue> latest, IReadOnlyList<ReadingRow> rows)
    {
        ArgumentNullException.ThrowIfNull(latest);
        ArgumentNullException.ThrowIfNull(rows);
        var cards = new List<LatestCard>();
        foreach (var value in latest.Where(value => value.Attribute.Change == ChangeRule.Live && value.Attribute.Number != 92)) // no accidents tile
        {
            if (LiveTrends.Chart(value) is not null)
            {
                continue; // a histogram: its own chart below the tiles
            }

            if (value.Attribute.Property == AttributeCatalog.FullCycles)
            {
                // Matched by name: a battery with only the discharging count has that line alone.
                foreach (var (column, count) in new[] { (Charging, AttributeCatalog.CycleValues[0]), (Discharging, AttributeCatalog.CycleValues[1]) })
                {
                    if (value.Lines.FirstOrDefault(line => line.Label == count.Name) is { } line)
                    {
                        cards.Add(Card(column, line.Text, value.Origin, rows));
                    }
                }

                continue;
            }

            var column2 = value.Attribute.Number switch { 87 => OldTemperature, 63 => Charge, _ => value.Attribute.Name };
            cards.Add(Card(column2, string.Join(", ", value.Lines.Select(line => line.Text)), value.Origin, rows));
        }

        return cards;
    }

    private static LatestCard Card(string column, string stored, ValueOrigin? storedOrigin, IReadOnlyList<ReadingRow> rows)
    {
        var readings = rows.Where(row => row.Cells.ContainsKey(column)).ToArray(); // newest first
        if (readings.Length == 0)
        {
            return new LatestCard(column, stored, storedOrigin, null);
        }

        var newest = readings[0];
        var reading = newest.From[column];
        return new LatestCard(
            column,
            newest.Cells[column].Replace(CombinedMark, string.Empty, StringComparison.Ordinal),
            new ValueOrigin(reading.MeasuredAtUtc, reading.Source, true),
            column == Charge ? Trend(column, readings.Select(row => row.From[column]).ToArray()) : null,
            column is Charging or Discharging ? Growth(readings.Select(row => row.From[column]).ToArray()) : null,
            column is Charging or Discharging && reading.Attribute.Property == AttributeCatalog.FullCycles);
    }

    /// <summary>
    /// The state of charge's small line: its readings in the 7 days up to its newest; null with fewer than two there.
    /// </summary>
    private static LiveTile? Trend(string name, IReadOnlyList<LiveHistoryEntry> readings)
    {
        var endUtc = readings[0].MeasuredAtUtc;
        var points = readings
            .Where(entry => entry.MeasuredAtUtc >= endUtc - Week)
            .Select(entry => (entry.MeasuredAtUtc, Value: Number(entry.Value)))
            .Where(point => point.Value is not null)
            .Select(point => new TrendPoint(point.MeasuredAtUtc, point.Value!.Value))
            .OrderBy(point => point.AtUtc)
            .ToArray();
        return points.Length < 2
            ? null
            : new LiveTile(name, name, points[^1].Value, string.Empty, string.Empty, points)
            {
                Period = $"{ValueWords.Date(points[0].AtUtc)} to {ValueWords.Date(points[^1].AtUtc)}",
            };
    }

    /// <summary>
    /// How much a cycle count grew in the 7 days up to its newest reading: against the newest reading at least 7 days
    /// older, if it is at most 8 days older (after a gap in the readings the words would not be true). Null without
    /// one, or when one of the two is the combined count and the other isn't.
    /// </summary>
    private static string? Growth(IReadOnlyList<LiveHistoryEntry> readings)
    {
        var newest = readings[0];
        var before = readings.FirstOrDefault(entry => entry.MeasuredAtUtc <= newest.MeasuredAtUtc - Week);
        return before is not null && before.MeasuredAtUtc >= newest.MeasuredAtUtc - Week - TimeSpan.FromDays(1) && Difference(newest, before) is { } difference
            ? $"{Signed(difference)} in the last 7 days"
            : null;
    }

    private static decimal? Difference(LiveHistoryEntry newer, LiveHistoryEntry older) =>
        (newer.Attribute.Property == AttributeCatalog.FullCycles) == (older.Attribute.Property == AttributeCatalog.FullCycles)
        && Number(newer.Value) is { } now && Number(older.Value) is { } then
            ? now - then
            : null;

    private static string Signed(decimal difference) =>
        difference < 0 ? $"−{ValueWords.Number(-difference)}" : $"+{ValueWords.Number(difference)}";

    /// <summary>
    /// The small step a cycle cell shows beside its number ("+1"): against the next older row with that column; null
    /// for the oldest, for no change, or when one of the two is the combined count and the other isn't.
    /// </summary>
    public static string? Step(IReadOnlyList<ReadingRow> rows, int index, string column)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (column is not (Charging or Discharging) || !rows[index].From.TryGetValue(column, out var newer))
        {
            return null;
        }

        var older = rows.Skip(index + 1).FirstOrDefault(row => row.From.ContainsKey(column))?.From[column];
        return older is not null && Difference(newer, older) is { } difference && difference != 0 ? Signed(difference) : null;
    }

    /// <summary>
    /// All readings, one row per reading time (one export, call or save), newest first. The histograms stay out of the
    /// list: their charts show them, and a reading time that brought only them has no row.
    /// </summary>
    public static IReadOnlyList<ReadingRow> Rows(IReadOnlyList<LiveHistoryEntry> history, Func<LiveHistoryEntry, string> words)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(words);
        return history
            .GroupBy(entry => (entry.MeasuredAtUtc, entry.SavedAtUtc, entry.Source))
            .OrderByDescending(group => group.Key.MeasuredAtUtc)
            .ThenByDescending(group => group.Key.SavedAtUtc)
            .Select(group =>
            {
                var cells = new Dictionary<string, string>(StringComparer.Ordinal);
                var from = new Dictionary<string, LiveHistoryEntry>(StringComparer.Ordinal);
                void Put(string column, LiveHistoryEntry entry, string text)
                {
                    cells[column] = text;
                    from[column] = entry;
                }

                var combined = group.FirstOrDefault(entry => entry.Attribute.Property == AttributeCatalog.FullCycles);
                foreach (var entry in group)
                {
                    switch (entry.Attribute.Property)
                    {
                        case "stateOfChargeSoC":
                            Put(Charge, entry, words(entry));
                            break;
                        case AttributeCatalog.ChargingCycles:
                            Put(Charging, entry, words(entry));
                            break;
                        case AttributeCatalog.DischargingCycles:
                            Put(Discharging, entry, words(entry));
                            break;
                        case AttributeCatalog.TemperatureInformation when TemperatureInformation.IsOldReading(entry.Value):
                            Put(OldTemperature, entry, words(entry));
                            break;
                    }
                }

                // A reading with only the combined count (an older export): that number in both, marked so.
                if (combined is not null)
                {
                    foreach (var column in new[] { Charging, Discharging }.Where(column => !cells.ContainsKey(column)))
                    {
                        Put(column, combined, $"{words(combined)}{CombinedMark}");
                    }
                }

                return new ReadingRow(group.Key.MeasuredAtUtc, group.Key.Source, cells, from);
            })
            .Where(row => row.Cells.Count > 0)
            .ToArray();
    }

    /// <summary>The columns these rows have, in the list's order.</summary>
    public static IReadOnlyList<string> ColumnsOf(IReadOnlyList<ReadingRow> rows) =>
        Columns.Where(column => rows.Any(row => row.Cells.ContainsKey(column))).ToArray();

    /// <summary>How many readings the 7 days up to the newest one had (the list's heading).</summary>
    public static int InLastWeek(IReadOnlyList<ReadingRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Count == 0 ? 0 : rows.Count(row => row.MeasuredAtUtc >= rows[0].MeasuredAtUtc - Week);
    }

    /// <summary>
    /// How many rows to show for a page's "readings" value: 5 at first, then 25, 45, … (enough for "Show all N
    /// readings", which asks for N, and for each "Show 20 more"), at most 10,000.
    /// </summary>
    public static int Shown(string? requested) =>
        int.TryParse(requested, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) && count > First
            ? Math.Min(First + (((Math.Min(count, 10_000) - First + Page - 1) / Page) * Page), 10_000) // clamped first: no overflow
            : First;

    /// <summary>Up to how many readings "Show all N readings" shows at once; with more, the list grows by 20.</summary>
    public const int AllAtOnce = 200;

    /// <summary>
    /// The link under the list: "Show all 29 readings" from the first 5 when there are up to 200 (and it shows them
    /// all); otherwise, and after that, "Show 20 more" (or fewer at the end).
    /// </summary>
    public static string MoreWords(int shown, int total) =>
        shown <= First && total <= AllAtOnce ? $"Show all {total} readings" : $"Show {Math.Min(Page, total - shown)} more";

    /// <summary>The "readings" value the link asks for: all of them (see <see cref="MoreWords"/>), else 20 more.</summary>
    public static int NextShown(int shown, int total) =>
        shown <= First && total <= AllAtOnce ? total : shown + Page;

    /// <summary>
    /// The two histograms (E21, E22, or #87 showing E21) as short column charts, temperature first; none for a value whose
    /// bands don't match the assumed ones.
    /// </summary>
    public static IReadOnlyList<HistogramCard> Histograms(IReadOnlyList<ShownValue> latest)
    {
        ArgumentNullException.ThrowIfNull(latest);
        return latest
            .Where(value => value.Attribute.Change == ChangeRule.Live && LiveTrends.Chart(value) is not null)
            .Select(Histogram)
            .OfType<HistogramCard>()
            .ToArray();
    }

    /// <summary>One histogram as a short column chart; null for a value that isn't one.</summary>
    public static HistogramCard? Histogram(ShownValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var shape = value.Attribute.Property == AttributeCatalog.TemperatureInformation ? Catalog.Histograms.Temperature : Catalog.Histograms.Of(value.Attribute.Property);
        if (shape is null || value.Histogram is not { } seconds || seconds.Count != shape.Bands.Count)
        {
            return null;
        }

        var temperature = shape == Catalog.Histograms.Temperature;
        var unit = temperature ? "°C" : "%";
        var most = seconds.Max();
        var all = shape.Bands
            .Select((band, index) => new HistogramColumn(
                band.Label,
                Short(shape, band),
                most == 0 ? 0 : seconds[index] == 0 ? 0 : Math.Max(2, Math.Round(seconds[index] / most * 100, 1)),
                Catalog.Histograms.HoursWords(seconds[index]),
                most > 0 && seconds[index] == most))
            .ToArray();
        var first = seconds.ToList().FindIndex(band => band > 0);
        var last = seconds.ToList().FindLastIndex(band => band > 0);
        var shown = first < 0 ? all : all[first..(last + 1)];

        string? empty = null;
        if (first > 0 || (last >= 0 && last < seconds.Count - 1))
        {
            var below = first > 0
                ? temperature ? $"below {Degrees(shape.Bands[first].Lower)} °C" : $"at 0–{Degrees(shape.Bands[first].Lower)} %"
                : null;
            var above = last < seconds.Count - 1
                ? temperature ? $"at {Degrees(shape.Bands[last].Upper)} °C and above" : $"at {Degrees(shape.Bands[last].Upper)}–100 %"
                : null;
            empty = $"No time {string.Join(" or ", new[] { below, above }.OfType<string>())}.";
        }

        var summary = $"{Catalog.Histograms.HoursWords(seconds.Sum())} in all";
        if (most > 0)
        {
            // The band with the most time; a run of bands with the same time is named as one range.
            var top = seconds.ToList().IndexOf(most);
            var end = top;
            while (end + 1 < seconds.Count && seconds[end + 1] == most)
            {
                end++;
            }

            var where = top == end ? shape.Bands[top].Label : $"{Degrees(shape.Bands[top].Lower)}–{Degrees(shape.Bands[end].Upper)} {unit}";
            summary += $" · most time at {where} ({Catalog.Histograms.HoursWords(most)}{(top == end ? string.Empty : " each")})";
        }

        var title = temperature ? "Time at each temperature" : "Time at each state of charge";
        return new HistogramCard(title, value.Origin, summary, shown, all, empty, Every(shown.Length), Every(all.Length));
    }

    /// <summary>A label under every column up to 10 columns, under every second up to 20, and so on.</summary>
    private static int Every(int columns) => Math.Max(1, (columns + 9) / 10);

    private static string Short(HistogramShape shape, HistogramBand band) =>
        shape == Catalog.Histograms.Temperature && band.Number == 1 ? $"< {Degrees(band.Upper)}"
        : shape == Catalog.Histograms.Temperature && band.Number == shape.Bands.Count ? $"≥ {Degrees(band.Lower)}"
        : $"{Degrees(band.Lower)}–{Degrees(band.Upper)}";

    private static string Degrees(decimal number) =>
        number < 0 ? $"−{(-number).ToString("0.#", CultureInfo.InvariantCulture)}" : number.ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>A reading's number: a plain number, or a state of charge's percentage; null for anything else.</summary>
    private static decimal? Number(JsonNode? value) => value switch
    {
        JsonObject soc => Number(soc["percentageValue"]),
        JsonValue plain when plain.GetValueKind() == System.Text.Json.JsonValueKind.Number
            && decimal.TryParse(plain.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) => number,
        _ => null,
    };
}
