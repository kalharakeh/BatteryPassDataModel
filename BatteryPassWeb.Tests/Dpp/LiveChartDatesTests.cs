using System.Globalization;
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Api;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Pages;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package ET, item 9 (Jessica's test comments of 10 Dec 2026): the live-value charts no longer say "the last 7 days";
/// they name the real 7 days, ending at the battery's latest reading, "1–7 Dec 2026 (latest reading 7 Dec, 10:06)", and
/// the trend words for screen readers name the same dates. Times are in the server's time zone, as every time on the pages.
/// </summary>
public sealed class LiveChartDatesTests
{
    private static string Local(DateTime utc, string format) =>
        TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZoneInfo.Local).ToString(format, CultureInfo.GetCultureInfo("en-GB"));

    [Fact]
    public void TheDates_ShouldNameTheMonthAndYear_AcrossMonthsAndYears()
    {
        Assert.Equal("1–8 Dec 2026", LiveTrends.WeekDates(new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc)));
        Assert.Equal("30 Nov – 7 Dec 2026", LiveTrends.WeekDates(new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc)));
        Assert.Equal("29 Dec 2026 – 5 Jan 2027", LiveTrends.WeekDates(new DateTime(2027, 1, 5, 12, 0, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void TheTitle_ShouldEndAtTheLatestReading_WithItsTime()
    {
        var latest = new DateTime(2026, 12, 7, 10, 6, 0, DateTimeKind.Utc);

        Assert.Equal($"{LiveTrends.WeekDates(latest)} (latest reading {Local(latest, "d MMM, HH:mm")})", LiveTrends.WeekTitle(latest, latest));
        Assert.StartsWith("30 Nov – 7 Dec 2026 (latest reading 7 Dec, ", LiveTrends.WeekTitle(latest, latest), StringComparison.Ordinal);
        Assert.EndsWith("(no reading yet)", LiveTrends.WeekTitle(latest, null), StringComparison.Ordinal);
        Assert.DoesNotContain("last 7 days", LiveTrends.WeekTitle(latest, latest), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheTrendWords_ShouldNameTheSameDates()
    {
        var latest = new DateTime(2026, 12, 7, 10, 6, 0, DateTimeKind.Utc);
        var now = latest.AddHours(3);
        var soc = AttributeCatalog.ByNumber(63);
        LiveHistoryEntry Reading(int hoursBefore, decimal percent) =>
            new(soc, new JsonObject { ["percentUnit"] = "%", ["percentageValue"] = percent }, latest.AddHours(-hoursBefore), latest.AddHours(-hoursBefore), "feed");
        var shown = new ShownValue(soc, [new ValueLine(null, "61 %")], new ValueOrigin(latest, "feed", Measured: true));

        var tile = Assert.Single(LiveTrends.ForTab([shown], [Reading(0, 61), Reading(30, 80)], now, _ => string.Empty, LiveTrends.WeekEnd(latest, now)));

        Assert.Equal("30 Nov – 7 Dec 2026", tile.Period);
        Assert.Equal("From 80 to 61 over 30 Nov – 7 Dec 2026", tile.TrendWords);
        Assert.Equal((latest.AddHours(-LiveTrends.Hours), latest), (tile.FromUtc!.Value, tile.ToUtc!.Value));
        Assert.False(tile.Older);
    }

    [Fact]
    public void ThePages_ShouldNoLongerSayTheLast7Days_ForABatteryThatReports()
    {
        var tab = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Passport", "_LiveHistory.cshtml"));
        var tiles = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Batteries", "_LiveTiles.cshtml"));

        Assert.DoesNotContain("\"No reading in the last 7 days\"", tab, StringComparison.Ordinal);
        Assert.DoesNotContain("No reading in the last 7 days", tab, StringComparison.Ordinal); // the tab shows the latest values, not a week (decision 131)
        Assert.Contains("<small>last 7 days</small>", tab, StringComparison.Ordinal); // only the 7 days up to the tile's own dated reading (decision 134)
        Assert.Contains("The lines show @Model[0].Period.", tiles, StringComparison.Ordinal);
    }
}
