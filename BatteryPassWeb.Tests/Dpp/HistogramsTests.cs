using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Api;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.EuView;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Uploads;
using BatteryPassWeb.Dpp.Values;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package HI: the time a battery spent at each temperature (E21) and at each state of charge (E22), read from the battery
/// system's export, kept as live values, sent in the EU view and drawn as bars on the Live values tab. What the export's
/// numbers mean is assumed until the export team confirms (the owner's decision of 7 Dec 2026): <see cref="Histograms"/>.
/// </summary>
public sealed class HistogramsTests
{
    private const string Units = "https://repository.product-passport.ec.europa.eu/core/vocabs/measurement-unit#";
    private static readonly DateTime Measured = new(2026, 10, 28, 12, 0, 0, DateTimeKind.Utc);
    private static readonly EuSchemas Schemas = EuSchemas.Load();

    internal static readonly AttributeDefinition TemperatureAttribute = AttributeCatalog.FindByProperty(Histograms.TemperatureProperty)!;
    internal static readonly AttributeDefinition ChargeAttribute = AttributeCatalog.FindByProperty(Histograms.StateOfChargeProperty)!;

    /// <summary>24 numbers of seconds: 3600 s (1 h) in band 1, 7200 s in band 2, … , 86,400 s in band 24.</summary>
    internal static JsonArray TemperatureSeconds() => new(Enumerable.Range(1, 24).Select(band => (JsonNode)JsonValue.Create(band * 3600)!).ToArray());

    /// <summary>20 numbers of seconds, all 1800 s (half an hour) but band 20, which holds 9000 s.</summary>
    internal static JsonArray ChargeSeconds() => new(Enumerable.Range(1, 20).Select(band => (JsonNode)JsonValue.Create(band == 20 ? 9000 : 1800)!).ToArray());

    // ---- The assumptions, in one place ----

    [Fact]
    public void TheTemperatureBands_ShouldBeTheAssumedTwentyFourBandsOfFiveDegrees()
    {
        var bands = Histograms.Temperature.Bands;

        Assert.Equal(24, bands.Count);
        Assert.Equal((1, -40m, -35m, "Below −35 °C"), (bands[0].Number, bands[0].Lower, bands[0].Upper, bands[0].Label));
        Assert.Equal((2, -35m, -30m, "−35 to −30 °C"), (bands[1].Number, bands[1].Lower, bands[1].Upper, bands[1].Label));
        Assert.Equal((-5m, 0m, "−5 to 0 °C"), (bands[7].Lower, bands[7].Upper, bands[7].Label));
        Assert.Equal((70m, 75m, "70 to 75 °C"), (bands[22].Lower, bands[22].Upper, bands[22].Label));
        Assert.Equal((24, 75m, 80m, "75 °C and above"), (bands[23].Number, bands[23].Lower, bands[23].Upper, bands[23].Label));
        Assert.All(bands, band => Assert.Equal(5m, band.Upper - band.Lower));
    }

    [Fact]
    public void TheStateOfChargeBands_ShouldBeTheAssumedTwentyBandsOfFivePercent_WithOneHundredInTheLast()
    {
        var bands = Histograms.StateOfCharge.Bands;

        Assert.Equal(20, bands.Count);
        Assert.Equal((0m, 5m, "0–5 %"), (bands[0].Lower, bands[0].Upper, bands[0].Label));
        Assert.Equal((95m, 100m, "95–100 %"), (bands[19].Lower, bands[19].Upper, bands[19].Label));
    }

    [Theory]
    [InlineData("[1, 2, 3]", "has 3 numbers, not 24")]
    [InlineData("[-1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24]", "has a number below zero")]
    [InlineData("[\"1\", 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24]", "must be a list of 24 numbers")]
    [InlineData("12", "must be a list of 24 numbers")]
    public void AValueThatIsNotATemperatureHistogram_ShouldSayWhy(string json, string why)
    {
        Assert.Equal(why, Histograms.Problem(Histograms.Temperature, JsonNode.Parse(json)));
    }

    [Fact]
    public void TheSeconds_ShouldReadAsHours()
    {
        Assert.Equal(1.5m, Histograms.Hours(5400));
        Assert.Equal("1,234.5 h", Histograms.HoursWords(4_444_200));
        Assert.Equal("0.0 h", Histograms.HoursWords(0));
    }

    [Fact]
    public void ASmallerTotal_ShouldBeSeenAsPossiblyAReset()
    {
        var before = TemperatureSeconds();
        var smaller = TemperatureSeconds();
        smaller[23] = 0;

        Assert.True(Histograms.IsSmallerThanBefore(Histograms.Temperature, before, smaller));
        Assert.False(Histograms.IsSmallerThanBefore(Histograms.Temperature, smaller, before));
        Assert.False(Histograms.IsSmallerThanBefore(Histograms.Temperature, null, smaller));
    }

    // ---- The catalogue ----

    [Fact]
    public void TheHistograms_ShouldBeLiveValuesOfThePack_ForPurchasers_ThatNeverBlockPublishing()
    {
        foreach (var (attribute, label) in new[] { (TemperatureAttribute, "E21"), (ChargeAttribute, "E22") })
        {
            Assert.Equal(label, attribute.Label);
            Assert.Equal((AttributeLevel.Pack, Audience.Purchaser, ChangeRule.Live, "s"), (attribute.Level, attribute.Audience, attribute.Change, attribute.Unit));
            Assert.Equal(AttributeEditors.BatterySystemFeed | AttributeEditors.Team | AttributeEditors.BatteryClusterAdmins, attribute.Editors);
            Assert.Equal(Need.Optional, PassportNeeds.NeedOf(attribute, new ModelAnswers(true, true, true)));
            Assert.Contains(attribute, PassportStaticCore.NotSigned);
            Assert.Contains(attribute, BatteryApi.LiveSet); // the battery system may send them
            Assert.DoesNotContain(attribute, RecordEditor.LiveAttributes); // nobody types 24 numbers
            Assert.Equal(ExtensionKind.Histogram, ExtensionKinds.Of(attribute));
        }
    }

    [Fact]
    public void TheValidator_ShouldRefuseAWrongCountOrANegativeNumber()
    {
        var validator = new AttributeValueValidator(DppStoreTesting.Schemas);
        var negative = ChargeSeconds();
        negative[3] = -5;

        Assert.Empty(validator.Validate(TemperatureAttribute, TemperatureSeconds()));
        Assert.Empty(validator.Validate(ChargeAttribute, ChargeSeconds()));
        Assert.Equal("has 24 numbers, not 20", Assert.Single(validator.Validate(ChargeAttribute, TemperatureSeconds())).Message);
        Assert.Equal("has a number below zero", Assert.Single(validator.Validate(ChargeAttribute, negative)).Message);
    }

    // ---- Reading the export ----

    [Fact]
    public void AnExportWithBothHistograms_ShouldGiveThemAsReceived()
    {
        var export = BmsExportUploadTests.Export("VPC9-0001");
        WithHistograms(export, TemperatureSeconds(), ChargeSeconds());

        var entry = Assert.Single(new BmsExportFormat().Read(export).Entries);

        Assert.True(JsonNode.DeepEquals(TemperatureSeconds(), entry.Values[Histograms.TemperatureProperty]));
        Assert.True(JsonNode.DeepEquals(ChargeSeconds(), entry.Values[Histograms.StateOfChargeProperty]));
        Assert.Empty(entry.Notes!);
    }

    [Fact]
    public void AnExportWithAWrongCountOrANegativeNumber_ShouldLeaveThatHistogramOutWithANote()
    {
        var export = BmsExportUploadTests.Export("VPC9-0001");
        var negative = ChargeSeconds();
        negative[0] = -1;
        WithHistograms(export, new JsonArray(0, 3, 55, 34, 0, 0), negative);

        var entry = Assert.Single(new BmsExportFormat().Read(export).Entries);

        Assert.False(entry.Values.ContainsKey(Histograms.TemperatureProperty));
        Assert.False(entry.Values.ContainsKey(Histograms.StateOfChargeProperty));
        Assert.Equal(
            [
                "the export's temperature histogram has 6 numbers, not 24, so E21 is left as it is",
                "the export's state-of-charge histogram has a number below zero, so E22 is left as it is",
            ],
            entry.Notes!);
        Assert.Equal("27", entry.Values["stateOfChargeSoC"]!.ToJsonString()); // the other values are read as before
    }

    [Fact]
    public void AnExportWithoutHistograms_ShouldGiveNoneAndSayNothing()
    {
        var entry = Assert.Single(new BmsExportFormat().Read(BmsExportUploadTests.Export("VPC9-0001")).Entries);

        Assert.False(entry.Values.ContainsKey(Histograms.TemperatureProperty));
        Assert.False(entry.Values.ContainsKey(Histograms.StateOfChargeProperty));
        Assert.Empty(entry.Notes!);
    }

    // ---- The EU view ----

    [Fact]
    public void TheEuView_ShouldSendBothHistogramsInTheEusShape_InTheRestrictedViewForTheBatterysOwnData()
    {
        var document = EuViewMapper.Map(EuViewMapperTests.SeedPassport(WithStoredHistograms), DppTestSeed.Answers);

        var set = document.Res3["environmentalConditionHistogramSet"]!.AsObject();
        var temperature = Assert.Single(set["environmentalConditionHistogram"]!.AsArray())!.AsObject();
        Assert.Equal(["observedCharacteristic", "binRangeUnit", "binValueUnit", "bin"], temperature.Select(pair => pair.Key));
        Assert.Equal("https://repository.product-passport.ec.europa.eu/core/vocabs/observed-characteristic#temperature", temperature["observedCharacteristic"]!.GetValue<string>());
        Assert.Equal((Units + "degreeCelsius", Units + "hour"), (temperature["binRangeUnit"]!.GetValue<string>(), temperature["binValueUnit"]!.GetValue<string>()));
        var bins = temperature["bin"]!.AsArray();
        Assert.Equal(24, bins.Count);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"lowerBound":-40,"upperBound":-35,"binValue":1}"""), bins[0]), bins[0]!.ToJsonString());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"lowerBound":75,"upperBound":80,"binValue":24}"""), bins[23]), bins[23]!.ToJsonString());

        var charge = Assert.Single(document.Res3["stateOfChargeHistogram"]!.AsArray())!.AsObject();
        Assert.Equal(["binRangeUnit", "binValueUnit", "bin"], charge.Select(pair => pair.Key)); // the EU's state of charge takes no characteristic
        Assert.Equal((Units + "percent", Units + "hour"), (charge["binRangeUnit"]!.GetValue<string>(), charge["binValueUnit"]!.GetValue<string>()));
        var chargeBins = charge["bin"]!.AsArray();
        Assert.Equal(20, chargeBins.Count);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"lowerBound":0,"upperBound":5,"binValue":0.5}"""), chargeBins[0]), chargeBins[0]!.ToJsonString());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"lowerBound":95,"upperBound":100,"binValue":2.5}"""), chargeBins[19]), chargeBins[19]!.ToJsonString());

        Assert.Empty(Schemas.Check(EuViewName.Res3, document.Res3));
        Assert.Empty(Schemas.CheckAll(document.Combined()));
        Assert.Empty(document.Gaps);
        foreach (var view in new[] { document.Pub, document.Res1, document.Res2 })
        {
            Assert.False(view.ContainsKey("environmentalConditionHistogramSet"));
            Assert.False(view.ContainsKey("stateOfChargeHistogram"));
        }
    }

    [Fact]
    public void TheEuView_ShouldSendNoHistogram_WhenTheBatteryHasNone()
    {
        var document = EuViewMapper.Map(EuViewMapperTests.SeedPassport(), DppTestSeed.Answers);

        Assert.False(document.Res3.ContainsKey("environmentalConditionHistogramSet"));
        Assert.False(document.Res3.ContainsKey("stateOfChargeHistogram"));
        Assert.Empty(document.Gaps); // never required
        Assert.Equal([1021], EuFields.Named("environmentalConditionHistogramSet").Sources);
        Assert.Equal([1022], EuFields.Named("stateOfChargeHistogram").Sources);
        Assert.False(EuFields.Named("stateOfChargeHistogram").Required);
    }

    [Fact]
    public void TheEuView_ShouldSayWhy_WhenAStoredHistogramIsNotOfTheAssumedShape()
    {
        var document = EuViewMapper.Map(EuViewMapperTests.SeedPassport(sources => sources.Pack.Values[Histograms.StateOfChargeProperty] = Stored(new JsonArray(1, 2, 3))), DppTestSeed.Answers);

        Assert.False(document.Res3.ContainsKey("stateOfChargeHistogram"));
        Assert.Equal("E22 Time at each state of charge has 3 numbers, not 20", Assert.Single(document.Gaps).Why);
    }

    // ---- The pages ----

    [Fact]
    public void AHistogram_ShouldReadAsOneShortLine_OutsideTheLiveValuesTab()
    {
        var line = Assert.Single(ValueWords.Lines(AttributeFormsTests.Forms.For(TemperatureAttribute), TemperatureSeconds()));

        Assert.Equal((null, "300.0 h in 24 bands"), (line.Label, line.Text));
    }

    [Fact]
    public void TheLiveValuesTab_ShouldDrawEachHistogramAsBars_AndKeepTheChartsAsTheyWere()
    {
        var origin = new ValueOrigin(Measured, "upload", true);
        var latest = new[]
        {
            new ShownValue(AttributeCatalog.ByNumber(63), [new ValueLine(null, "64 %")], origin),
            Shown(TemperatureAttribute, TemperatureSeconds(), origin),
            Shown(ChargeAttribute, ChargeSeconds(), origin),
        };

        var tiles = LiveTrends.ForTab(latest, [], Measured, _ => string.Empty);
        var bars = LiveTrends.Histograms(latest);

        Assert.Equal(["stateOfChargeSoC"], tiles.Select(tile => tile.Property)); // no chart for a histogram
        Assert.Equal(["E21 Time at each temperature", "E22 Time at each state of charge"], bars.Select(chart => chart.Title));
        var temperature = bars[0];
        Assert.Equal(24, temperature.Bars.Count);
        Assert.Equal(("Below −35 °C", "1.0 h"), (temperature.Bars[0].Label, temperature.Bars[0].Hours));
        Assert.Equal(("75 °C and above", "24.0 h", 100m), (temperature.Bars[23].Label, temperature.Bars[23].Hours, temperature.Bars[23].Width));
        Assert.Equal(50m, temperature.Bars[11].Width); // 12 h of the longest band's 24 h
        Assert.Equal("300.0 h in all", temperature.Total);
        Assert.Equal($"Measured {ValueWords.Time(Measured)} · {PassportPages.SourceWord("upload")}", temperature.Note);
        Assert.Equal(("95–100 %", "2.5 h", 100m), (bars[1].Bars[19].Label, bars[1].Bars[19].Hours, bars[1].Bars[19].Width));
        Assert.Equal(20m, bars[1].Bars[0].Width);
    }

    [Fact]
    public void TheLiveValuesTab_ShouldDrawNumber87AsTheTemperatureBars_WithNoExtremeTemperatureRows()
    {
        // Decision 120: #87 shows E21's histogram, and E1–E4 are no longer kept, so no row draws the four times.
        var origin = new ValueOrigin(Measured, "feed", true);
        var temperature = AttributeCatalog.ByNumber(87);
        var seconds = Histograms.SecondsPerBand(Histograms.Temperature, TemperatureSeconds());
        var latest = new[]
        {
            new ShownValue(temperature, ValueWords.Lines(AttributeFormsTests.Forms.For(TemperatureAttribute), TemperatureSeconds()), origin) { Histogram = seconds },
        };

        var tiles = LiveTrends.ForTab(latest, [], Measured, _ => string.Empty);
        var bars = Assert.Single(LiveTrends.Histograms(latest));

        Assert.Empty(tiles);
        Assert.Equal((AttributeCatalog.TemperatureInformation, "Temperature information: time at each temperature"), (bars.Property, bars.Title));
        Assert.Equal(24, bars.Bars.Count);
    }

    [Fact]
    public void TheLiveValuesTabsMarkup_ShouldDrawPlainBars_WithTheBandTheBarAndTheHours()
    {
        var live = File.ReadAllText(DppTestFiles.RepoFile(["web", "Views", "Passport", "_LiveHistory.cshtml"])).Replace("\r\n", "\n", StringComparison.Ordinal);

        Assert.Contains("var histograms = LiveTrends.Histograms(Model.Latest);", live, StringComparison.Ordinal); // the reader's own live values
        Assert.Contains("@foreach (var histogram in histograms)", live, StringComparison.Ordinal);
        Assert.Contains("<h3 class=\"bp-section-subtitle\">@histogram.Title</h3>", live, StringComparison.Ordinal); // the grid's grey capitals
        Assert.Contains("<partial name=\"_HistogramBars\" model=\"histogram\" />", live, StringComparison.Ordinal); // the bars, shared with #87's tab
        live = File.ReadAllText(DppTestFiles.RepoFile(["web", "Views", "Passport", "_HistogramBars.cshtml"])).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Contains("<th scope=\"row\" class=\"bp-fact-label fw-normal text-secondary text-nowrap\">@bar.Label</th>", live, StringComparison.Ordinal);
        Assert.Contains("style=\"width:@bar.Width.ToString(\"0.##\", System.Globalization.CultureInfo.InvariantCulture)%\"", live, StringComparison.Ordinal);
        Assert.Contains("<td class=\"text-end text-nowrap\">@bar.Hours</td>", live, StringComparison.Ordinal);
        Assert.DoesNotContain("bp-card", live, StringComparison.Ordinal); // no boxes
    }

    // ---- Review fixes: huge numbers, odd export entries, EU rounding, zeros and decimals ----

    /// <summary>24 numbers of 5e28 s: each fits a decimal, but their sum doesn't.</summary>
    private static JsonArray Huge() => new(Enumerable.Range(1, 24).Select(_ => (JsonNode)JsonValue.Create(5e28m)!).ToArray());

    /// <summary>A temperature histogram with one band one second over 100 years.</summary>
    private static JsonArray JustOver()
    {
        var seconds = TemperatureSeconds();
        seconds[5] = Histograms.MaxSecondsPerBand + 1;
        return seconds;
    }

    [Fact]
    public void ABandOfMoreThanAHundredYears_ShouldBeRefused_AndAHundredYearsTaken()
    {
        var atTheCap = TemperatureSeconds();
        atTheCap[5] = Histograms.MaxSecondsPerBand;
        var validator = new AttributeValueValidator(DppStoreTesting.Schemas);

        Assert.Equal(3_155_760_000m, Histograms.MaxSecondsPerBand); // 100 × 365.25 days
        Assert.Equal("has a band holding more than 100 years", Histograms.Problem(Histograms.Temperature, Huge()));
        Assert.Equal("has a band holding more than 100 years", Histograms.Problem(Histograms.Temperature, JustOver()));
        Assert.Null(Histograms.Problem(Histograms.Temperature, atTheCap));
        Assert.Equal("has a band holding more than 100 years", Assert.Single(validator.Validate(TemperatureAttribute, Huge())).Message);
        Assert.Equal("has a band holding more than 100 years", Assert.Single(validator.Validate(TemperatureAttribute, JustOver())).Message);
    }

    [Fact]
    public void AnExportWithABandOfMoreThanAHundredYears_ShouldLeaveThatHistogramOutWithANote()
    {
        var export = BmsExportUploadTests.Export("VPC9-0001");
        WithHistograms(export, Huge(), ChargeSeconds());

        var entry = Assert.Single(new BmsExportFormat().Read(export).Entries);

        Assert.False(entry.Values.ContainsKey(Histograms.TemperatureProperty));
        Assert.True(entry.Values.ContainsKey(Histograms.StateOfChargeProperty));
        Assert.Equal(["the export's temperature histogram has a band holding more than 100 years, so E21 is left as it is"], entry.Notes!);
    }

    [Fact]
    public void AStoredHistogramWithHugeNumbers_ShouldBeAGapEverywhere_AndNeverThrow()
    {
        foreach (var huge in new[] { Huge(), JustOver() })
        {
            var origin = new ValueOrigin(Measured, "upload", true);
            var shown = new ShownValue(TemperatureAttribute, ValueWords.Lines(AttributeFormsTests.Forms.For(TemperatureAttribute), huge), origin)
            {
                Histogram = Histograms.SecondsPerBand(Histograms.Temperature, huge),
            };

            Assert.Empty(shown.Lines);
            Assert.Null(shown.Histogram);
            Assert.Empty(LiveTrends.Histograms([shown]));
            Assert.False(Histograms.IsSmallerThanBefore(Histograms.Temperature, huge, TemperatureSeconds()));
            Assert.False(Histograms.IsSmallerThanBefore(Histograms.Temperature, TemperatureSeconds(), huge));
            var document = EuViewMapper.Map(EuViewMapperTests.SeedPassport(sources => sources.Pack.Values[Histograms.TemperatureProperty] = Stored(huge)), DppTestSeed.Answers);
            Assert.False(document.Res3.ContainsKey("environmentalConditionHistogramSet"));
            Assert.Equal("E21 Time at each temperature has a band holding more than 100 years", Assert.Single(document.Gaps).Why);
        }
    }

    [Theory]
    [InlineData("[1, 2, 3]")]
    [InlineData("\"24 bins\"")]
    [InlineData("12")]
    [InlineData("{\"formatted\": \"24 bins\"}")]
    [InlineData("{\"raw\": \"1, 2, 3\"}")]
    [InlineData("{\"raw\": {\"a\": 1}}")]
    public void AnExportEntryThatIsNotAnObjectWithARawList_ShouldGiveANote_NotThrow(string entryJson)
    {
        var export = BmsExportUploadTests.Export("VPC9-0001");
        export["values"]!["temperatureHistogram"] = JsonNode.Parse(entryJson);
        export["values"]!["stateOfChargeHistogram"] = JsonNode.Parse(entryJson);

        var entry = Assert.Single(new BmsExportFormat().Read(export).Entries);

        Assert.False(entry.Values.ContainsKey(Histograms.TemperatureProperty));
        Assert.False(entry.Values.ContainsKey(Histograms.StateOfChargeProperty));
        Assert.Equal(
            [
                "the export's temperature histogram isn't a list of numbers, so E21 is left as it is",
                "the export's state-of-charge histogram isn't a list of numbers, so E22 is left as it is",
            ],
            entry.Notes!);
        Assert.Equal("27", entry.Values["stateOfChargeSoC"]!.ToJsonString()); // the rest is read as before
    }

    [Fact]
    public void TheEuView_ShouldSendHoursToThreeDecimals_RoundedHalfAwayFromZero()
    {
        var seconds = TemperatureSeconds();
        seconds[0] = 1000; // 0.2777… h
        seconds[1] = 1; // 0.000277… h
        seconds[2] = 1.8m; // 0.0005 h exactly: away from zero
        var document = EuViewMapper.Map(EuViewMapperTests.SeedPassport(sources => sources.Pack.Values[Histograms.TemperatureProperty] = Stored(seconds)), DppTestSeed.Answers);

        var bins = document.Res3["environmentalConditionHistogramSet"]!["environmentalConditionHistogram"]![0]!["bin"]!.AsArray();

        Assert.Equal("0.278", bins[0]!["binValue"]!.ToJsonString());
        Assert.Equal("0", bins[1]!["binValue"]!.ToJsonString());
        Assert.Equal("0.001", bins[2]!["binValue"]!.ToJsonString());
        Assert.Equal("24", bins[23]!["binValue"]!.ToJsonString());
        Assert.Empty(Schemas.Check(EuViewName.Res3, document.Res3));
    }

    [Fact]
    public void AnAllZeroHistogram_ShouldDrawEmptyBars_WithoutError()
    {
        var zeros = new JsonArray(Enumerable.Range(1, 24).Select(_ => (JsonNode)JsonValue.Create(0)!).ToArray());
        var origin = new ValueOrigin(Measured, "upload", true);

        var chart = Assert.Single(LiveTrends.Histograms([Shown(TemperatureAttribute, zeros, origin)]));
        var line = Assert.Single(ValueWords.Lines(AttributeFormsTests.Forms.For(TemperatureAttribute), zeros));
        var document = EuViewMapper.Map(EuViewMapperTests.SeedPassport(sources => sources.Pack.Values[Histograms.TemperatureProperty] = Stored(zeros)), DppTestSeed.Answers);

        Assert.All(chart.Bars, bar => Assert.Equal((0m, "0.0 h"), (bar.Width, bar.Hours)));
        Assert.Equal("0.0 h in all", chart.Total);
        Assert.Equal("0.0 h in 24 bands", line.Text);
        Assert.Empty(document.Gaps);
        Assert.Empty(Schemas.Check(EuViewName.Res3, document.Res3));
    }

    [Fact]
    public void DecimalSeconds_ShouldBeAccepted_AndShown()
    {
        var seconds = TemperatureSeconds();
        seconds[0] = 5400.5m; // 1.500139 h
        var export = BmsExportUploadTests.Export("VPC9-0001");
        WithHistograms(export, seconds.DeepClone().AsArray(), ChargeSeconds());
        var origin = new ValueOrigin(Measured, "upload", true);

        var entry = Assert.Single(new BmsExportFormat().Read(export).Entries);
        var chart = LiveTrends.Histograms([Shown(TemperatureAttribute, seconds, origin)])[0];

        Assert.Empty(new AttributeValueValidator(DppStoreTesting.Schemas).Validate(TemperatureAttribute, seconds));
        Assert.Equal("5400.5", entry.Values[Histograms.TemperatureProperty]![0]!.ToJsonString());
        Assert.Equal("1.5 h", chart.Bars[0].Hours);
        Assert.Equal("300.5 h in all", chart.Total); // 300 h less band 1's 1 h, plus 1.500139 h
    }

    internal static void WithStoredHistograms(PassportSources sources)
    {
        sources.Pack.Values[Histograms.TemperatureProperty] = Stored(TemperatureSeconds());
        sources.Pack.Values[Histograms.StateOfChargeProperty] = Stored(ChargeSeconds());
    }

    internal static void WithHistograms(JsonObject export, JsonArray temperature, JsonArray charge)
    {
        export["values"]!["temperatureHistogram"] = new JsonObject { ["raw"] = temperature, ["formatted"] = "24 bins" };
        export["values"]!["stateOfChargeHistogram"] = new JsonObject { ["raw"] = charge, ["formatted"] = "20 bins" };
    }

    private static ShownValue Shown(AttributeDefinition attribute, JsonArray seconds, ValueOrigin origin) =>
        new(attribute, ValueWords.Lines(AttributeFormsTests.Forms.For(attribute), seconds), origin)
        {
            Histogram = seconds.Select(number => decimal.Parse(number!.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture)).ToArray(),
        };

    private static AttributeValue Stored(JsonNode value) =>
        new() { Value = value, GeneratedAtUtc = Measured, Source = "upload", Who = "team@example.com" };
}

/// <summary>Package HI with a database: an upload stores both histograms with the export's time, the change log notes a smaller total, and only readers of live values see them.</summary>
[Collection(MongoCollection.Name)]
public sealed class HistogramsStoreTests(MongoFixture mongo)
{
    private static readonly DateTime Exported = new(2026, 10, 28, 7, 40, 26, 319, DateTimeKind.Utc);

    [Fact]
    public async Task AnUploadedExport_ShouldStoreBothHistogramsAsLiveValues_WithTheExportsTime()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var export = BmsExportUploadTests.Export(UploadServiceTests.Serial(rig));
        HistogramsTests.WithHistograms(export, HistogramsTests.TemperatureSeconds(), HistogramsTests.ChargeSeconds());
        var before = (await SigningTesting.Passports(rig.Store).CurrentAsync(rig.PackId))!;

        var report = await UploadServiceTests.Service(rig).RunAsync(PublicationTesting.Team, export, "page", "export.json", preview: false);

        var battery = Assert.Single(report.Batteries);
        Assert.Equal(KeyOutcome.Saved, Assert.Single(battery.Values, value => value.Key == Histograms.TemperatureProperty).Outcome);
        Assert.Equal(KeyOutcome.Saved, Assert.Single(battery.Values, value => value.Key == Histograms.StateOfChargeProperty).Outcome);
        var stored = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values;
        Assert.True(JsonNode.DeepEquals(HistogramsTests.TemperatureSeconds(), stored[Histograms.TemperatureProperty].Value));
        Assert.Equal((Exported, "upload"), (stored[Histograms.TemperatureProperty].GeneratedAtUtc, stored[Histograms.TemperatureProperty].Source));
        Assert.True(JsonNode.DeepEquals(HistogramsTests.ChargeSeconds(), stored[Histograms.StateOfChargeProperty].Value));

        // A live value: no new version, the signed part unchanged, the readers' passport carrying both.
        var after = (await SigningTesting.Passports(rig.Store).CurrentAsync(rig.PackId))!;
        Assert.Equal(before.Version.DigitalProductPassportId, after.Version.DigitalProductPassportId);
        Assert.Equal(PassportStaticCore.Extract(before.Passport).ToJsonString(), PassportStaticCore.Extract(after.Passport).ToJsonString());
        Assert.True(new BatteryPassWeb.Dpp.Signing.PassportSigner(SigningTesting.Keys).Check(PassportStaticCore.Extract(after.Passport), after.Version.Proof).Holds);
        Assert.True(JsonNode.DeepEquals(HistogramsTests.ChargeSeconds(), after.Passport["batteryPassportData"]!["performanceAndDurability"]![Histograms.StateOfChargeProperty]));
        Assert.Empty(DppStoreTesting.Schemas.CheckPassport(after.Passport, feb2027Variant: false));
    }

    [Fact]
    public async Task AnExportWithSmallerTotals_ShouldBeKeptAsReceived_AndNotedInTheChangeLog()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var feed = ChangeSender.Feed("north-feed", BatteryTesting.North);
        var first = BmsExportUploadTests.Export(UploadServiceTests.Serial(rig));
        first["metadata"]!["exportedAt"] = "2026-10-27T07:00:00Z";
        HistogramsTests.WithHistograms(first, HistogramsTests.TemperatureSeconds(), HistogramsTests.ChargeSeconds());
        var smaller = HistogramsTests.TemperatureSeconds();
        smaller[23] = 0;
        var second = BmsExportUploadTests.Export(UploadServiceTests.Serial(rig));
        HistogramsTests.WithHistograms(second, smaller, HistogramsTests.ChargeSeconds());
        var service = UploadServiceTests.Service(rig);

        await service.RunAsync(feed, first, "api", "first.json", preview: false);
        var firstKeys = await LastKeysAsync(rig);
        var check = await service.RunAsync(feed, second, "api", "second.json", preview: true);
        await service.RunAsync(feed, second, "api", "second.json", preview: false);
        var secondKeys = await LastKeysAsync(rig);

        Assert.Equal(string.Empty, firstKeys[Histograms.TemperatureProperty]["message"].AsString);
        Assert.Equal(Histograms.SmallerThanBefore, secondKeys[Histograms.TemperatureProperty]["message"].AsString);
        Assert.Equal(nameof(KeyOutcome.Saved), secondKeys[Histograms.TemperatureProperty]["outcome"].AsString);
        Assert.Equal(string.Empty, secondKeys[Histograms.StateOfChargeProperty]["message"].AsString); // the same totals: nothing to say
        Assert.Equal(Histograms.SmallerThanBefore, Assert.Single(Assert.Single(check.Batteries).Values, value => value.Key == Histograms.TemperatureProperty).Message);
        Assert.True(JsonNode.DeepEquals(smaller, (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values[Histograms.TemperatureProperty].Value));
    }

    /// <summary>The EU views are stored at publication; a live value is filled in at each read, so the uploaded histograms are served without a new version.</summary>
    [Fact]
    public async Task TheServedEuView_ShouldCarryTheUploadedHistograms_WithoutANewVersion()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var export = BmsExportUploadTests.Export(UploadServiceTests.Serial(rig));
        HistogramsTests.WithHistograms(export, HistogramsTests.TemperatureSeconds(), HistogramsTests.ChargeSeconds());
        await UploadServiceTests.Service(rig).RunAsync(PublicationTesting.Team, export, "page", "export.json", preview: false);
        var published = (await SigningTesting.Passports(rig.Store).CurrentAsync(rig.PackId))!;
        var passport = PassportFilter.Cut(published.Passport, DppReaders.EuRegistry("ORG-TEST"), []);
        var answers = BatteryPassWeb.Dpp.Editing.ModelAnswersOf.Answers((await rig.Store.GetAsync<BatteryModel>("model-test"))!);

        var served = EuServedViews.Served(published.Version, passport, answers);

        Assert.False(served.BuiltOnRead);
        Assert.Contains(EuServedViews.FilledOnRead, field => field.Name == "environmentalConditionHistogramSet");
        Assert.Contains(EuServedViews.FilledOnRead, field => field.Name == "stateOfChargeHistogram");
        var temperature = served.Document.Res3["environmentalConditionHistogramSet"]!["environmentalConditionHistogram"]![0]!["bin"]!.AsArray();
        var charge = served.Document.Res3["stateOfChargeHistogram"]![0]!["bin"]!.AsArray();
        Assert.Equal(24, temperature.Count);
        Assert.Equal(24m, temperature[23]!["binValue"]!.GetValue<decimal>()); // band 24: 24 × 3600 s = 24 h
        Assert.Equal(20, charge.Count);
        Assert.Equal(2.5m, charge[19]!["binValue"]!.GetValue<decimal>()); // 9000 s
        Assert.Null(served.Document.Pub["stateOfChargeHistogram"]);
    }

    [Fact]
    public async Task TheUploadCheck_ShouldSayASmallerHistogramWillBeSaved_WithTheNote()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var first = BmsExportUploadTests.Export(UploadServiceTests.Serial(rig));
        first["metadata"]!["exportedAt"] = "2026-10-27T07:00:00Z";
        HistogramsTests.WithHistograms(first, HistogramsTests.TemperatureSeconds(), HistogramsTests.ChargeSeconds());
        await UploadServiceTests.Service(rig).RunAsync(PublicationTesting.Team, first, "page", "first.json", preview: false);
        var smaller = HistogramsTests.TemperatureSeconds();
        smaller[0] = 0;
        var second = BmsExportUploadTests.Export(UploadServiceTests.Serial(rig));
        HistogramsTests.WithHistograms(second, smaller, HistogramsTests.ChargeSeconds());
        var bytes = System.Text.Encoding.UTF8.GetBytes(second.ToJsonString());
        var pages = UploadCheckTests.Pages(rig);

        var (checkId, problem) = await pages.CheckAsync(PublicationTesting.Team, rig.PackId, "second.json", new MemoryStream(bytes), bytes.Length);
        var card = await pages.CardAsync((await rig.Store.GetAsync<BatteryPack>(rig.PackId))!, $"/admin/batteries/{rig.PackId}/upload", forTeam: true, checkId, null);

        Assert.Null(problem);
        var rows = card.Check!.Values.ToDictionary(row => row.Label, row => row.Result, StringComparer.Ordinal);
        Assert.Equal("Will be saved (smaller than before: reset?)", rows["E21 Time at each temperature"]);
        Assert.Equal("Will be saved", rows["E22 Time at each state of charge"]);
    }

    [Fact]
    public async Task TheHistograms_ShouldBeShownToReadersOfLiveValuesOnly()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var export = BmsExportUploadTests.Export(UploadServiceTests.Serial(rig));
        HistogramsTests.WithHistograms(export, HistogramsTests.TemperatureSeconds(), HistogramsTests.ChargeSeconds());
        await UploadServiceTests.Service(rig).RunAsync(PublicationTesting.Team, export, "page", "export.json", preview: false);
        var pages = PassportPagesTests.Pages(rig);

        var team = (await pages.DetailAsync(Reader.With("team@example.com", ReaderRole.Team), PassportPagesTests.Identifier(rig)))!;
        var anyone = (await pages.DetailAsync(Reader.Anonymous, PassportPagesTests.Identifier(rig)))!;

        // #87 shows the temperature histogram (decision 120): E21 has no row of its own.
        var shown = team.Audiences.SelectMany(section => section.Values).Where(value => value.Histogram is not null).ToArray();
        Assert.Equal([AttributeCatalog.ByNumber(87), HistogramsTests.ChargeAttribute], shown.Select(value => value.Attribute));
        Assert.Equal(Enumerable.Range(1, 24).Select(band => band * 3600m), shown[0].Histogram!);
        Assert.Equal(Exported, shown[0].Origin!.GeneratedAtUtc);
        Assert.Equal(2, LiveTrends.Histograms(shown).Count);
        Assert.DoesNotContain(anyone.Audiences.SelectMany(section => section.Values), value => Histograms.IsHistogram(value.Attribute.Property));
    }

    /// <summary>Review fix 2: an export measured before the stored histogram doesn't replace it; the other live values save as before.</summary>
    [Fact]
    public async Task AnOlderExportUploadedLate_ShouldKeepTheNewerHistogram_AndSaySo()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var service = UploadServiceTests.Service(rig);
        var newer = BmsExportUploadTests.Export(UploadServiceTests.Serial(rig)); // measured at Exported
        HistogramsTests.WithHistograms(newer, HistogramsTests.TemperatureSeconds(), HistogramsTests.ChargeSeconds());
        await service.RunAsync(PublicationTesting.Team, newer, "page", "newer.json", preview: false);
        var smaller = HistogramsTests.TemperatureSeconds();
        smaller[23] = 0;
        var older = BmsExportUploadTests.Export(UploadServiceTests.Serial(rig));
        older["metadata"]!["exportedAt"] = "2026-10-27T07:00:00Z";
        HistogramsTests.WithHistograms(older, smaller, new JsonArray(Enumerable.Range(1, 20).Select(_ => (JsonNode)JsonValue.Create(60)!).ToArray()));
        const string Kept = "older than the stored histogram (from 2026-10-28 07:40 UTC), kept the newer one";

        var check = await service.RunAsync(PublicationTesting.Team, older, "page", "older.json", preview: true);
        var saved = await service.RunAsync(PublicationTesting.Team, older, "page", "older.json", preview: false);

        foreach (var report in new[] { check, saved })
        {
            var values = Assert.Single(report.Batteries).Values;
            var temperature = Assert.Single(values, value => value.Key == Histograms.TemperatureProperty);
            var charge = Assert.Single(values, value => value.Key == Histograms.StateOfChargeProperty);
            Assert.Equal((KeyOutcome.Rejected, Kept), (temperature.Outcome, temperature.Message));
            Assert.Equal((KeyOutcome.Rejected, Kept), (charge.Outcome, charge.Message));
            Assert.Equal(KeyOutcome.HistoryOnly, Assert.Single(values, value => value.Key == "stateOfChargeSoC").Outcome); // older too: the history only (the manager's fix, 11 Dec 2026)
        }

        var stored = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values;
        Assert.True(JsonNode.DeepEquals(HistogramsTests.TemperatureSeconds(), stored[Histograms.TemperatureProperty].Value));
        Assert.True(JsonNode.DeepEquals(HistogramsTests.ChargeSeconds(), stored[Histograms.StateOfChargeProperty].Value));
        Assert.Equal(Exported, stored[Histograms.TemperatureProperty].GeneratedAtUtc);
        Assert.NotEqual(new DateTime(2026, 10, 27, 7, 0, 0, DateTimeKind.Utc), stored["stateOfChargeSoC"].GeneratedAtUtc); // the older reading went into the history only
        var keys = await LastKeysAsync(rig);
        Assert.Equal((nameof(KeyOutcome.Rejected), Kept), (keys[Histograms.TemperatureProperty]["outcome"].AsString, keys[Histograms.TemperatureProperty]["message"].AsString));
    }

    [Fact]
    public async Task AnExportOfTheSameTime_ShouldReplaceTheHistogram()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var service = UploadServiceTests.Service(rig);
        var first = BmsExportUploadTests.Export(UploadServiceTests.Serial(rig));
        HistogramsTests.WithHistograms(first, HistogramsTests.TemperatureSeconds(), HistogramsTests.ChargeSeconds());
        await service.RunAsync(PublicationTesting.Team, first, "page", "first.json", preview: false);
        var larger = HistogramsTests.TemperatureSeconds();
        larger[0] = 100_000;
        var again = BmsExportUploadTests.Export(UploadServiceTests.Serial(rig));
        HistogramsTests.WithHistograms(again, larger, HistogramsTests.ChargeSeconds());

        var report = await service.RunAsync(PublicationTesting.Team, again, "page", "again.json", preview: false);

        var temperature = Assert.Single(Assert.Single(report.Batteries).Values, value => value.Key == Histograms.TemperatureProperty);
        Assert.Equal((KeyOutcome.Saved, string.Empty), (temperature.Outcome, temperature.Message));
        Assert.True(JsonNode.DeepEquals(larger, (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values[Histograms.TemperatureProperty].Value));
    }

    /// <summary>Review fix 5: another cluster's user and a notified body read no live values, on the page or in the data.</summary>
    [Fact]
    public async Task AnotherClustersUserAndANotifiedBody_ShouldNotSeeTheHistograms_OnThePageOrInTheData()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var export = BmsExportUploadTests.Export(UploadServiceTests.Serial(rig));
        HistogramsTests.WithHistograms(export, HistogramsTests.TemperatureSeconds(), HistogramsTests.ChargeSeconds());
        await UploadServiceTests.Service(rig).RunAsync(PublicationTesting.Team, export, "page", "export.json", preview: false);
        var pages = PassportPagesTests.Pages(rig);
        var published = (await SigningTesting.Passports(rig.Store).CurrentAsync(rig.PackId))!;
        var own = Reader.With("north@example.com", ReaderRole.ClusterUser, BatteryTesting.North);

        static bool HasHistograms(JsonObject passport) =>
            passport["batteryPassportData"]?["performanceAndDurability"] is JsonObject performance
            && (performance.ContainsKey(Histograms.TemperatureProperty) || performance.ContainsKey(Histograms.StateOfChargeProperty));

        Assert.True(HasHistograms(PassportFilter.Cut(published.Passport, own, [BatteryTesting.North]))); // the battery's own cluster does
        Assert.Contains((await pages.DetailAsync(own, PassportPagesTests.Identifier(rig)))!.Audiences.SelectMany(section => section.Values), value => Histograms.IsHistogram(value.Attribute.Property));
        foreach (var reader in new[] { Reader.With("south@example.com", ReaderRole.ClusterUser, BatteryTesting.South), Reader.With("south.admin@example.com", ReaderRole.ClusterAdmin, BatteryTesting.South), Reader.With("nb@example.com", ReaderRole.NotifiedBody) })
        {
            var detail = await pages.DetailAsync(reader, PassportPagesTests.Identifier(rig));
            Assert.DoesNotContain(detail?.Audiences.SelectMany(section => section.Values) ?? [], value => Histograms.IsHistogram(value.Attribute.Property));
            Assert.False(HasHistograms(PassportFilter.Cut(published.Passport, reader, [BatteryTesting.North])), reader.Who);
        }
    }

    private static async Task<Dictionary<string, BsonDocument>> LastKeysAsync(PublicationRig rig)
    {
        var change = await rig.Context.Database!.GetCollection<BsonDocument>("applicationAuditEvents")
            .Find(Builders<BsonDocument>.Filter.Eq("eventType", SavePipeline.AuditEventType))
            .Sort(Builders<BsonDocument>.Sort.Descending("_id"))
            .FirstAsync();
        return change["metadata"]["keys"].AsBsonArray.Select(key => key.AsBsonDocument).ToDictionary(key => key["key"].AsString, StringComparer.Ordinal);
    }
}
