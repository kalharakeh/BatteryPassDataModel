// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BatteryPassWeb.Dpp.Catalog;

/// <summary>One band of a histogram: its number (from 1), its edges and how the pages name it.</summary>
/// <param name="Lower">The lower edge, inclusive. For the first temperature band, which holds everything colder, the nominal edge the EU view sends.</param>
/// <param name="Upper">The upper edge, exclusive except for the last state-of-charge band. For the last temperature band, which holds everything warmer, the nominal edge.</param>
public sealed record HistogramBand(int Number, decimal Lower, decimal Upper, string Label);

/// <summary>One of the two histograms the battery system's export carries: its catalogue property, its export name and its bands.</summary>
/// <param name="What">The histogram in words, for messages: "temperature histogram".</param>
/// <param name="BandUnit">The unit of the band edges as the EU's list names it: degreeCelsius or percent.</param>
public sealed record HistogramShape(string Property, string ExportName, string What, string BandUnit, IReadOnlyList<HistogramBand> Bands);

/// <summary>
/// The two histograms (package HI): the time a battery spent at each temperature and at each state of charge, which the
/// EU's passport shows from February 2027. The battery system's export carries both as plain lists of numbers; what the
/// numbers mean was ASSUMED here (the owner's decision of 7 Dec 2026) until Scania's specification confirmed the bands
/// (14 Dec 2026). Every assumption is in this one class, so a later answer changes this file and its tests only. The app stores the lists as received, so a
/// new band table needs no change to stored data.
/// <list type="number">
/// <item>Temperature, 24 bands: band 1 = everything below −40 °C, bands 2–23 = [−40, −35) … [65, 70), band 24 = 70 °C and above. Lower edge inclusive. Confirmed by the owner from Scania's specification (14 Dec).</item>
/// <item>State of charge, 20 bands of 5 %: [0, 5) … [90, 95), and band 20 = [95, 100] (100 % falls in the last band). Confirmed by the owner from Scania's specification (14 Dec).</item>
/// <item>Unit: seconds of operating time spent in each band, updated every second. Confirmed by the owner from Scania's specification (14 Dec). Still assumed, as the specification doesn't say: the numbers are counted from the battery's first use and never reset. A newer export replaces the older histogram (it's cumulative); an export whose totals are smaller than the stored ones is kept as received but noted in the audit line ("smaller than before: reset?").</item>
/// <item>Every Core (Core800, Core800s, Core700) sends them from mapping BMS2_ACO 01.32.07 on; a battery without them simply has no histograms (never a publish blocker).</item>
/// </list>
/// </summary>
public static class Histograms
{
    // Original work of Kassem Al-Harakeh.
    /// <summary>The temperature histogram's property, in the catalogue and in the export (E21).</summary>
    public const string TemperatureProperty = "temperatureHistogram";

    /// <summary>The state-of-charge histogram's property, in the catalogue and in the export (E22).</summary>
    public const string StateOfChargeProperty = "stateOfChargeHistogram";

    /// <summary>Assumption 3, confirmed by the owner from Scania's specification (14 Dec): the unit of the numbers, seconds of operating time spent in each band.</summary>
    public const string Unit = "s";

    /// <summary>Assumption 3: what the change log says beside a histogram whose total is smaller than the stored one's.</summary>
    public const string SmallerThanBefore = "smaller than before: reset?";

    /// <summary>
    /// The most seconds one band may hold: 100 years of 365.25 days. Nothing real comes near it; it keeps every sum of a
    /// histogram far from a decimal's limit (review fix 1).
    /// </summary>
    public const decimal MaxSecondsPerBand = 3_155_760_000m;

    private const decimal SecondsPerHour = 3600m;

    /// <summary>Assumption 1, confirmed by the owner from Scania's specification (14 Dec): 24 bands of 5 °C, the first open below −40 °C and the last open from 70 °C.</summary>
    public static HistogramShape Temperature { get; } = new(
        TemperatureProperty,
        "temperatureHistogram",
        "temperature histogram",
        "degreeCelsius",
        Enumerable.Range(0, 24).Select(index =>
        {
            var lower = -45m + (5 * index);
            var label = index switch
            {
                0 => "Below −40 °C",
                23 => "70 °C and above",
                _ => $"{Degrees(lower)} to {Degrees(lower + 5)} °C",
            };
            return new HistogramBand(index + 1, lower, lower + 5, label);
        }).ToArray());

    /// <summary>Assumption 2, confirmed by the owner from Scania's specification (14 Dec): 20 bands of 5 %, the last one holding 100 %.</summary>
    public static HistogramShape StateOfCharge { get; } = new(
        StateOfChargeProperty,
        "stateOfChargeHistogram",
        "state-of-charge histogram",
        "percent",
        Enumerable.Range(0, 20).Select(index => new HistogramBand(index + 1, 5m * index, (5m * index) + 5, $"{5 * index}–{(5 * index) + 5} %")).ToArray());

    /// <summary>Both histograms, temperature first.</summary>
    public static IReadOnlyList<HistogramShape> All { get; } = [Temperature, StateOfCharge];

    /// <summary>The histogram of this catalogue property; null for any other property.</summary>
    public static HistogramShape? Of(string? property) => All.FirstOrDefault(shape => shape.Property == property);

    /// <summary>Whether the property is one of the two histograms.</summary>
    public static bool IsHistogram(string? property) => Of(property) is not null;

    /// <summary>
    /// Why a stored or sent value isn't a histogram of this shape: not a list of numbers, the wrong count, a number below
    /// zero, or a band of more than 100 years (<see cref="MaxSecondsPerBand"/>); null when it is one. Every sum of a
    /// histogram goes through this check first, so a stored value over the limit is a gap, never an overflow.
    /// </summary>
    public static string? Problem(HistogramShape shape, JsonNode? value)
    {
        ArgumentNullException.ThrowIfNull(shape);
        if (value is not JsonArray numbers || numbers.Any(number => Seconds(number) is null))
        {
            return $"must be a list of {shape.Bands.Count} numbers";
        }

        if (numbers.Count != shape.Bands.Count)
        {
            return $"has {numbers.Count} numbers, not {shape.Bands.Count}";
        }

        if (numbers.Any(number => Seconds(number) < 0))
        {
            return "has a number below zero";
        }

        return numbers.Any(number => Seconds(number) > MaxSecondsPerBand) ? MoreThanAHundredYears : null;
    }

    /// <summary>Why an export's entry for a histogram isn't read: not an object with a <c>raw</c> list.</summary>
    public const string NotAList = "isn't a list of numbers";

    /// <summary>
    /// Review fix 2: why a histogram measured before the stored one isn't saved; the stored one is newer and, the
    /// histograms being cumulative, the better one.
    /// </summary>
    public static string OlderThanStored(DateTime storedUtc) =>
        $"older than the stored histogram (from {storedUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC), kept the newer one";

    private const string MoreThanAHundredYears = "has a band holding more than 100 years";

    /// <summary>The seconds in each band, in band order; null when the value isn't a histogram of this shape.</summary>
    public static IReadOnlyList<decimal>? SecondsPerBand(HistogramShape shape, JsonNode? value) =>
        Problem(shape, value) is null ? ((JsonArray)value!).Select(number => Seconds(number)!.Value).ToArray() : null;

    /// <summary>Assumption 3: seconds as hours, unrounded.</summary>
    public static decimal Hours(decimal seconds) => seconds / SecondsPerHour;

    /// <summary>
    /// Hours as the EU view sends them: three decimals (3.6 s), rounded half away from zero, without trailing zeros
    /// (review fix 4).
    /// </summary>
    public static decimal EuHours(decimal seconds) =>
        Math.Round(Hours(seconds), 3, MidpointRounding.AwayFromZero) / 1.000000000000000000000000000000m;

    /// <summary>Hours with one decimal, as the pages show them: "1,234.5 h".</summary>
    public static string HoursWords(decimal seconds) =>
        $"{Math.Round(Hours(seconds), 1, MidpointRounding.AwayFromZero).ToString("#,0.0", CultureInfo.InvariantCulture)} h";

    /// <summary>
    /// Assumption 3: the histograms only grow, so a new one whose total is smaller than the stored one's may mean the
    /// battery system was reset. False when either isn't a histogram of this shape.
    /// </summary>
    public static bool IsSmallerThanBefore(HistogramShape shape, JsonNode? before, JsonNode? after) =>
        SecondsPerBand(shape, before) is { } old && SecondsPerBand(shape, after) is { } now && now.Sum() < old.Sum();

    private static decimal? Seconds(JsonNode? number) =>
        number is JsonValue value && value.GetValueKind() == JsonValueKind.Number
            && decimal.TryParse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            ? seconds
            : null;

    private static string Degrees(decimal celsius) =>
        celsius < 0 ? $"−{(-celsius).ToString(CultureInfo.InvariantCulture)}" : celsius.ToString(CultureInfo.InvariantCulture);
}
