using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Api;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Pages;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package ET, item 12 (decision 134, the mock-up): the Live values tab shows each value's latest reading, whatever its
/// age, as a tile (the charging and discharging cycles as two, no accidents), the state of charge with a small 7-day
/// line and the cycles with their growth in 7 days; the histograms as short column charts with the empty bands at either
/// end left out; then the history of readings as a list, one row per reading time, newest first, 5 at first.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class LatestValuesTests(MongoFixture mongo)
{
    private static readonly DateTime Monday = new(2026, 12, 7, 10, 6, 0, DateTimeKind.Utc);

    private static AttributeDefinition Number(int number) => AttributeCatalog.ByNumber(number);

    private static AttributeDefinition Property(string property) => AttributeCatalog.FindByProperty(property)!;

    private static ShownValue Shown(AttributeDefinition attribute, DateTime at, params ValueLine[] lines) =>
        new(attribute, lines, new ValueOrigin(at, "feed", true));

    private static LiveHistoryEntry Entry(AttributeDefinition attribute, JsonNode value, DateTime at, string source = "feed") =>
        new(attribute, value, at, at, source);

    private static string Words(LiveHistoryEntry entry) => entry.Value switch
    {
        JsonObject soc when soc["percentageValue"] is { } percent => $"{percent} %",
        JsonObject temperature when temperature["celsiusValue"] is { } celsius => $"{celsius} °C",
        var value => value.ToString(),
    };

    private static JsonObject Soc(int percent) => new() { ["percentageValue"] = percent };

    [Fact]
    public void TheCards_ShouldBeTheLatestValues_CyclesAsTwo_AndNoAccidents()
    {
        var latest = new[]
        {
            Shown(Number(63), Monday, new ValueLine(null, "76 %")),
            Shown(Number(83), Monday.AddDays(-40), new ValueLine("Charging cycles", "1,210"), new ValueLine("Discharging cycles", "1,209")),
            Shown(Number(92), Monday, new ValueLine(null, "No accident reported")),
        };

        var cards = LatestValues.Cards(latest, []);

        Assert.Equal(["State of charge", "Charging cycles", "Discharging cycles"], cards.Select(card => card.Title));
        Assert.Equal(["76 %", "1,210", "1,209"], cards.Select(card => card.Shown));
        Assert.Equal(Monday.AddDays(-40), cards[1].Origin!.GeneratedAtUtc); // whatever its age
        Assert.All(cards, card => Assert.Null(card.Trend)); // no readings, no line
    }

    [Fact]
    public void TheChargeTile_ShouldDrawItsLastSevenDays_FromTwoReadingsThereOn()
    {
        var soc = Number(63);
        var latest = new[] { Shown(soc, Monday, new ValueLine(null, "76 %")) };
        var history = new[]
        {
            Entry(soc, Soc(76), Monday), Entry(soc, Soc(55), Monday.AddDays(-3)), Entry(soc, Soc(60), Monday.AddDays(-7)),
            Entry(soc, Soc(20), Monday.AddDays(-7).AddMinutes(-1)), Entry(soc, Soc(90), Monday.AddDays(-60)),
        };

        var trend = LatestValues.Cards(latest, LatestValues.Rows(history, Words)).Single().Trend!;

        Assert.Equal([60m, 55m, 76m], trend.Points.Select(point => point.Value)); // oldest first, only the 7 days up to the newest
        Assert.NotNull(trend.Line(120, 40));
        Assert.Null(LatestValues.Cards(latest, LatestValues.Rows([history[0], history[3], history[4]], Words)).Single().Trend); // one in the 7 days: no line
    }

    [Fact]
    public void TheCycleTiles_ShouldSayHowMuchTheyGrewInSevenDays_AndHaveNoLine()
    {
        var latest = new[] { Shown(Number(83), Monday, new ValueLine("Charging cycles", "1,210"), new ValueLine("Discharging cycles", "1,209")) };
        var charging = Property(AttributeCatalog.ChargingCycles);
        var discharging = Property(AttributeCatalog.DischargingCycles);
        var history = new[]
        {
            Entry(charging, JsonValue.Create(1210), Monday), Entry(discharging, JsonValue.Create(1209), Monday),
            Entry(charging, JsonValue.Create(1200), Monday.AddDays(-2)),
            Entry(charging, JsonValue.Create(1183), Monday.AddDays(-7)), Entry(discharging, JsonValue.Create(1190), Monday.AddDays(-6)),
            Entry(charging, JsonValue.Create(1100), Monday.AddDays(-9)),
        };

        var cards = LatestValues.Cards(latest, LatestValues.Rows(history, Words));

        Assert.Equal("+27 in the last 7 days", cards[0].Change); // against the newest reading at least 7 days older
        Assert.Null(cards[1].Change); // no discharging reading 7 days back to compare with
        Assert.All(cards, card => Assert.Null(card.Trend));
    }

    [Fact]
    public void ACycleTile_ShouldSayNothingOfSevenDays_AfterAGapInTheReadings()
    {
        var latest = new[] { Shown(Number(83), Monday, new ValueLine("Charging cycles", "1,210")) };
        var charging = Property(AttributeCatalog.ChargingCycles);
        var history = new[] { Entry(charging, JsonValue.Create(1210), Monday), Entry(charging, JsonValue.Create(1100), Monday.AddDays(-30)) };

        Assert.Null(LatestValues.Cards(latest, LatestValues.Rows(history, Words)).Single().Change); // 30 days back: not "in the last 7 days"
        Assert.Equal("+110 in the last 7 days", LatestValues.Cards(latest, LatestValues.Rows([history[0], Entry(charging, JsonValue.Create(1100), Monday.AddDays(-8))], Words)).Single().Change);
    }

    [Fact]
    public void ACycleTile_ShouldNotCompareItsOwnCountWithTheCombinedOne()
    {
        var latest = new[] { Shown(Number(83), Monday, new ValueLine("Charging cycles", "13"), new ValueLine("Discharging cycles", "12")) };
        var history = new[]
        {
            Entry(Property(AttributeCatalog.ChargingCycles), JsonValue.Create(13), Monday),
            Entry(Number(83), JsonValue.Create(12), Monday),
            Entry(Number(83), JsonValue.Create(4), Monday.AddDays(-8)),
        };

        var cards = LatestValues.Cards(latest, LatestValues.Rows(history, Words));

        Assert.Null(cards[0].Change); // 13 of its own against 4 combined: not the same count
        Assert.Equal([false, true], cards.Select(card => card.Combined));
        Assert.Equal("+8 in the last 7 days", cards[1].Change); // combined against combined
    }

    [Fact]
    public void ACycleCell_ShouldShowItsStepFromTheReadingBefore()
    {
        var charging = Property(AttributeCatalog.ChargingCycles);
        var soc = Number(63);
        var rows = LatestValues.Rows(
            [
                Entry(charging, JsonValue.Create(1210), Monday), Entry(soc, Soc(76), Monday),
                Entry(soc, Soc(70), Monday.AddHours(-3)),
                Entry(charging, JsonValue.Create(1209), Monday.AddHours(-6)),
                Entry(charging, JsonValue.Create(1209), Monday.AddHours(-12)),
                Entry(Number(83), JsonValue.Create(1100), Monday.AddHours(-18)),
            ],
            Words);

        Assert.Equal("+1", LatestValues.Step(rows, 0, LatestValues.Charging)); // over the row without a count
        Assert.Null(LatestValues.Step(rows, 0, LatestValues.Charge)); // only the cycles
        Assert.Null(LatestValues.Step(rows, 2, LatestValues.Charging)); // no change
        Assert.Null(LatestValues.Step(rows, 3, LatestValues.Charging)); // against the combined count
        Assert.Null(LatestValues.Step(rows, 4, LatestValues.Charging)); // the oldest
    }

    [Fact]
    public void ACard_ShouldShowTheNewestReadingOfTheTable_EvenWhenALateUploadOverwroteTheStoredValue()
    {
        // The stored value is an upload measured before the newest feed reading but saved after it (DEMO-C7M-0001).
        var soc = Number(63);
        var latest = new[] { new ShownValue(soc, [new ValueLine(null, "71 %")], new ValueOrigin(Monday.AddMinutes(-30), "upload", true)) };
        var history = new[] { Entry(soc, Soc(76), Monday), Entry(soc, Soc(71), Monday.AddMinutes(-30), "upload") };

        var rows = LatestValues.Rows(history, Words);
        var card = LatestValues.Cards(latest, rows).Single();

        Assert.Equal((rows[0].Cells[LatestValues.Charge], "76 %"), (card.Shown, "76 %"));
        Assert.Equal((Monday, "feed"), (card.Origin!.GeneratedAtUtc, card.Origin.Source));
    }

    [Fact]
    public void ACycleCard_ShouldShowTheCombinedCountWithoutItsMark_WhenTheNewestReadingHadOnlyThat()
    {
        var latest = new[] { Shown(Number(83), Monday, new ValueLine("Charging cycles", "418"), new ValueLine("Discharging cycles", "418")) };

        var cards = LatestValues.Cards(latest, LatestValues.Rows([Entry(Number(83), JsonValue.Create(411), Monday)], Words));

        Assert.Equal(["411", "411"], cards.Select(card => card.Shown)); // the table says "411 (combined)"
        Assert.All(cards, card => Assert.True(card.Combined)); // "combined count" under the number
    }

    [Fact]
    public void ABatteryWithOnlyTheDischargingCount_ShouldHaveThatCardAlone()
    {
        var latest = new[] { Shown(Number(83), Monday, new ValueLine("Discharging cycles", "9")) };

        var card = Assert.Single(LatestValues.Cards(latest, []));

        Assert.Equal(("Discharging cycles", "9"), (card.Title, card.Shown));
    }

    [Fact]
    public void EachCycleCard_ShouldSayWhenItsOwnLatestReadingCame()
    {
        var latest = new[] { Shown(Number(83), Monday, new ValueLine("Charging cycles", "13"), new ValueLine("Discharging cycles", "12")) };
        var history = new[]
        {
            Entry(Property(AttributeCatalog.ChargingCycles), JsonValue.Create(13), Monday, "upload"),
            Entry(Number(83), JsonValue.Create(12), Monday.AddDays(-3)),
        };

        var cards = LatestValues.Cards(latest, LatestValues.Rows(history, Words));

        Assert.Equal((Monday, "upload"), (cards[0].Origin!.GeneratedAtUtc, cards[0].Origin!.Source));
        Assert.Equal((Monday.AddDays(-3), "feed"), (cards[1].Origin!.GeneratedAtUtc, cards[1].Origin!.Source)); // the combined count's own reading
    }

    [Fact]
    public void AnOldTypedTemperature_ShouldBeACardOfItsOwn()
    {
        var latest = new[] { Shown(Number(87), Monday, new ValueLine(TemperatureInformation.OldReadingLabel, "21 °C")) };

        Assert.Equal(TemperatureInformation.OldReadingLabel, LatestValues.Cards(latest, []).Single().Title);
    }

    [Fact]
    public void TheRows_ShouldBeOnePerReadingTime_NewestFirst_WithAColumnPerValue()
    {
        var soc = Number(63);
        var charging = Property(AttributeCatalog.ChargingCycles);
        var discharging = Property(AttributeCatalog.DischargingCycles);
        var history = new[]
        {
            Entry(soc, Soc(55), Monday.AddHours(-6)),
            Entry(soc, Soc(76), Monday),
            Entry(charging, JsonValue.Create(1210), Monday),
            Entry(discharging, JsonValue.Create(1209), Monday),
            Entry(Property(Histograms.TemperatureProperty), new JsonArray(), Monday), // the histograms stay out of the table
            Entry(soc, Soc(71), Monday.AddHours(-1), "upload"),
        };

        var rows = LatestValues.Rows(history, Words);

        Assert.Equal([Monday, Monday.AddHours(-1), Monday.AddHours(-6)], rows.Select(row => row.MeasuredAtUtc));
        Assert.Equal(["feed", "upload", "feed"], rows.Select(row => row.Source));
        Assert.Equal("76 %", rows[0].Cells[LatestValues.Charge]);
        Assert.Equal("1210", rows[0].Cells[LatestValues.Charging]);
        Assert.Equal("1209", rows[0].Cells[LatestValues.Discharging]);
        Assert.False(rows[1].Cells.ContainsKey(LatestValues.Charging));
        Assert.Equal([LatestValues.Charge, LatestValues.Charging, LatestValues.Discharging], LatestValues.ColumnsOf(rows));
    }

    [Fact]
    public void AReadingWithOnlyTheCombinedCount_ShouldShowItUnderBothCycles()
    {
        var rows = LatestValues.Rows([Entry(Number(83), JsonValue.Create(418), Monday)], Words);

        Assert.Equal("418 (combined)", rows.Single().Cells[LatestValues.Charging]);
        Assert.Equal("418 (combined)", rows.Single().Cells[LatestValues.Discharging]);
    }

    [Fact]
    public void AReadingWithItsOwnCounts_ShouldNotShowTheCombinedOne()
    {
        var rows = LatestValues.Rows(
            [Entry(Number(83), JsonValue.Create(12), Monday), Entry(Property(AttributeCatalog.ChargingCycles), JsonValue.Create(7), Monday)], Words);

        Assert.Equal("7", rows.Single().Cells[LatestValues.Charging]);
        Assert.Equal("12 (combined)", rows.Single().Cells[LatestValues.Discharging]); // the one the battery didn't send
    }

    [Fact]
    public void AnOldTypedTemperature_ShouldHaveItsColumn_AndAHistogramOnlyReadingNoRow()
    {
        var rows = LatestValues.Rows(
            [Entry(Number(87), new JsonObject { ["celsiusValue"] = 21 }, Monday), Entry(Property(Histograms.TemperatureProperty), new JsonArray(), Monday.AddHours(-1))], Words);

        Assert.Equal("21 °C", rows.Single().Cells[LatestValues.OldTemperature]);
    }

    [Theory]
    [InlineData(null, 5)]
    [InlineData("", 5)]
    [InlineData("abc", 5)]
    [InlineData("-5", 5)]
    [InlineData("5", 5)]
    [InlineData("6", 25)]
    [InlineData("25", 25)]
    [InlineData("26", 45)]
    [InlineData("99999999", 10_000)]
    public void TheRowsShown_ShouldBeFiveThenPagesOf20(string? requested, int shown)
    {
        Assert.Equal(shown, LatestValues.Shown(requested));
    }

    [Fact]
    public void TheLinkUnderTheList_ShouldShowAllFirst_ThenTwentyMore()
    {
        Assert.Equal(("Show all 29 readings", 29), (LatestValues.MoreWords(5, 29), LatestValues.NextShown(5, 29))); // really all
        Assert.True(LatestValues.Shown("29") >= 29);
        Assert.Equal(10_000, LatestValues.Shown(int.MaxValue.ToString(System.Globalization.CultureInfo.InvariantCulture))); // no overflow (shared review)
        Assert.Equal(10_000, LatestValues.Shown("10001"));
        Assert.Equal(("Show all 200 readings", 200), (LatestValues.MoreWords(5, 200), LatestValues.NextShown(5, 200)));
        Assert.Equal(("Show 20 more", 25), (LatestValues.MoreWords(5, 201), LatestValues.NextShown(5, 201))); // too many at once
        Assert.Equal(("Show 3 more", 45), (LatestValues.MoreWords(25, 28), LatestValues.NextShown(25, 28)));
    }

    [Fact]
    public void TheListHeading_ShouldCountTheReadingsOfTheSevenDaysUpToTheNewest()
    {
        var soc = Number(63);
        var rows = LatestValues.Rows([Entry(soc, Soc(1), Monday), Entry(soc, Soc(2), Monday.AddDays(-7)), Entry(soc, Soc(3), Monday.AddDays(-8))], Words);

        Assert.Equal(2, LatestValues.InLastWeek(rows));
        Assert.Equal(0, LatestValues.InLastWeek([]));
    }

    private static ShownValue Histogram(string property, params decimal[] hoursPerBand) =>
        new(Property(property), [], new ValueOrigin(Monday, "feed", true)) { Histogram = hoursPerBand.Select(hours => hours * 3600).ToArray() };

    [Fact]
    public void ATemperatureHistogram_ShouldLeaveOutItsEmptyEnds_AndNameThem()
    {
        // 24 bands of 5 °C from below −35: time only from 5 to 50 °C (bands 10 to 18), one empty band inside.
        var hours = new decimal[24];
        hours[9] = 99.2m; hours[13] = 1240.5m; hours[15] = 600; hours[17] = 99.2m;

        var card = LatestValues.Histogram(Histogram(Histograms.TemperatureProperty, hours))!;

        Assert.Equal("Time at each temperature", card.Title);
        Assert.Equal(9, card.Shown.Count); // the empty band inside stays
        Assert.Equal(24, card.All.Count);
        Assert.Equal(("5 to 10 °C", "5–10"), (card.Shown[0].Label, card.Shown[0].Short));
        Assert.Equal("No time below 5 °C or at 50 °C and above.", card.Empty);
        Assert.Equal("2,038.9 h in all · most time at 25 to 30 °C (1,240.5 h)", card.Summary);
        Assert.Equal([100m], card.Shown.Where(column => column.Most).Select(column => column.Height));
        Assert.Equal(0, card.Shown[5].Height); // 30 to 35 °C: no time
        Assert.Equal(1, card.LabelEvery);
        Assert.Equal(3, card.AllLabelEvery);
        Assert.Equal(("< −35", "≥ 75"), (card.All[0].Short, card.All[^1].Short));
    }

    [Fact]
    public void AStateOfChargeHistogram_ShouldNameARunOfEqualBandsAsOneRange()
    {
        var hours = new decimal[20];
        for (var band = 1; band < 20; band++)
        {
            hours[band] = band is >= 8 and <= 13 ? 397 : 50;
        }

        var card = LatestValues.Histogram(Histogram(Histograms.StateOfChargeProperty, hours))!;

        Assert.Equal("Time at each state of charge", card.Title);
        Assert.Equal("No time at 0–5 %.", card.Empty);
        Assert.EndsWith("most time at 40–70 % (397.0 h each)", card.Summary, StringComparison.Ordinal);
        Assert.Equal(6, card.Shown.Count(column => column.Most));
        Assert.Equal(19, card.Shown.Count);
        Assert.Equal(2, card.LabelEvery);
    }

    [Fact]
    public void AHistogramWithNoTimeYet_ShouldShowAllItsBands_AndNoMost()
    {
        var card = LatestValues.Histogram(Histogram(Histograms.StateOfChargeProperty, new decimal[20]))!;

        Assert.Equal(20, card.Shown.Count);
        Assert.Null(card.Empty);
        Assert.Equal("0.0 h in all", card.Summary);
        Assert.DoesNotContain(card.Shown, column => column.Most || column.Height != 0);
    }

    [Fact]
    public void TheHistograms_ShouldBeChartsOfTheirOwn_NotTiles()
    {
        var latest = new[]
        {
            Shown(Number(63), Monday, new ValueLine(null, "76 %")),
            Histogram(Histograms.TemperatureProperty, new decimal[24]),
            Histogram(Histograms.StateOfChargeProperty, new decimal[20]),
        };

        Assert.Equal(["State of charge"], LatestValues.Cards(latest, []).Select(card => card.Title));
        Assert.Equal(["Time at each temperature", "Time at each state of charge"], LatestValues.Histograms(latest).Select(card => card.Title));
    }

    private static string View => File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Passport", "_LiveHistory.cshtml")).Replace("\r\n", "\n", StringComparison.Ordinal);

    [Fact]
    public void TheTab_ShouldFollowTheMockUp()
    {
        Assert.Contains("</span>Latest values</h2>", View, StringComparison.Ordinal);
        Assert.Contains("$\"Latest reading {ValueWords.Time(latest)}\"", View, StringComparison.Ordinal); // on the right, with the ⓘ
        Assert.Contains("<small>last 7 days</small>", View, StringComparison.Ordinal);
        Assert.Contains("<h3 class=\"bp-live-card-title\">History of readings</h3>", View, StringComparison.Ordinal);
        Assert.Contains("<a href=\"@(more)#tab-live\">@LatestValues.MoreWords(shown, rows.Count)</a>", View, StringComparison.Ordinal);
        Assert.Contains(".Where(pair => pair.Key != \"readings\")", View, StringComparison.Ordinal); // the page's other query values stay
        Assert.Contains("<td data-label=\"Came from\" class=\"text-secondary\">@Capital(PassportPages.SourceWord(row.Source))</td>", View, StringComparison.Ordinal); // the source last
        Assert.Contains("Show all @histogram.All.Count bands", View, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"@band.Label: @band.Hours\"", View, StringComparison.Ordinal); // exact values on focus
        Assert.Contains("<span class=\"bp-col-tip\" aria-hidden=\"true\">@band.Label: @band.Hours</span>", View, StringComparison.Ordinal); // and on hover
        Assert.Contains("<tr><td>@band.Label</td><td>@band.Hours</td></tr>", View, StringComparison.Ordinal); // and on paper
        Assert.DoesNotContain("_HistogramBars", View, StringComparison.Ordinal); // no list of 24 rows
    }

    [Fact]
    public void ATile_ShouldShowAShortDate_AndTheFullLineBehindTheInfoMark()
    {
        Assert.Contains("Origin(origin, ValueWords.Date(origin.GeneratedAtUtc));", View, StringComparison.Ordinal);
        Assert.Contains("<span class=\"bp-origin-info\" aria-hidden=\"true\">ⓘ</span>", View, StringComparison.Ordinal);
        Assert.Contains("<span class=\"bp-origin-detail\">@(origin.Measured ? \"Measured\" : \"Entered\") @ValueWords.Time(origin.GeneratedAtUtc)@(origin.Source.Length == 0 ? string.Empty : $\" · {PassportPages.SourceWord(origin.Source)}\")</span>", View, StringComparison.Ordinal);
        Assert.Contains("tabindex=\"0\" data-origin-value", View, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AllReadings_ShouldGoBackToTheFirstReading_ForThoseWhoMaySeeThem()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var api = BatteryApiTests.Api(rig);
        var now = rig.Clock.GetUtcNow().UtcDateTime;
        foreach (var daysAgo in new[] { 200, 40, 1 })
        {
            var pack = (await rig.Store.GetAsync<BatteryPassWeb.Dpp.Store.BatteryPack>(rig.PackId))!;
            Assert.True((await api.WriteLiveValuesAsync(PublicationTesting.Team, pack, new Dictionary<string, JsonNode?>(StringComparer.Ordinal) { ["stateOfChargeSoC"] = 50 + daysAgo % 7 }, now.AddDays(-daysAgo), preview: false)).Keys.All(key => key.Outcome is BatteryPassWeb.Dpp.Editing.KeyOutcome.Saved or BatteryPassWeb.Dpp.Editing.KeyOutcome.HistoryOnly)); // older than the seed's value: history only (471cce7)
        }

        var all = await api.AllReadingsAsync(Reader.With("team", ReaderRole.Team), rig.PackId);
        var other = await api.AllReadingsAsync(Reader.With("south", ReaderRole.ClusterUser, BatteryTesting.South), rig.PackId);

        Assert.Equal([now.AddDays(-1), now.AddDays(-40), now.AddDays(-200)], all.Where(entry => entry.Attribute.Number == 63).Select(entry => entry.MeasuredAtUtc)); // newest first, months back
        Assert.Empty(other); // another cluster's user sees no purchaser values, as before
    }
}
