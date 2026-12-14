using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Api;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.EuView;
using BatteryPassWeb.Dpp.Forms;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Uploads;
using BatteryPassWeb.Dpp.Values;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Decision 123 (package ET item 5): #83 shows two lines, "Charging cycles" and "Discharging cycles", each from its own
/// count (E23, E24: the export's <c>equivalentChargeCycles</c> and <c>equivalentDischargeCycles</c>, whole cycles). A
/// battery that only has the combined count (#83, <c>equivalentChargeAndDischargeCycles</c>) shows that number in both.
/// The EU view sends each count to its own field, with the same fallback.
/// </summary>
public sealed class CyclesSplitTests
{
    internal const string Charging = "numberOfChargingCycles";
    internal const string Discharging = "numberOfDischargingCycles";
    internal const string Combined = "numberOfFullChargingAndDischargingCycles";

    [Fact]
    public void TheTwoCounts_ShouldBeLiveValuesOfThePack_LikeNumber83()
    {
        var full = AttributeCatalog.ByNumber(83);
        var charging = AttributeCatalog.FindByProperty(Charging)!;
        var discharging = AttributeCatalog.FindByProperty(Discharging)!;

        Assert.Equal(("E23", "Charging cycles", 1023), (charging.Label, charging.Name, charging.Number));
        Assert.Equal(("E24", "Discharging cycles", 1024), (discharging.Label, discharging.Name, discharging.Number));
        Assert.All([charging, discharging], attribute =>
        {
            Assert.True(attribute.IsExtension);
            Assert.Equal((full.Section, full.Storage, full.Change, full.Audience, full.SharedWith, full.Editors, full.Unit),
                (attribute.Section, attribute.Storage, attribute.Change, attribute.Audience, attribute.SharedWith, attribute.Editors, attribute.Unit));
            Assert.Contains(attribute, PassportStaticCore.NotSigned); // live: outside the signed part, as #83
            Assert.Contains(attribute, BatteryApi.LiveSet);
            Assert.Equal(Need.Optional, PassportNeeds.NeedOf(attribute, new ModelAnswers(true, true, false)));
        });
        Assert.Equal("#63, #83, E21, E22, E23 and E24", BatteryApi.LiveSetWords);
    }

    [Fact]
    public void TheLiveValuesForm_ShouldTakeBothCounts_InPlaceOfTheCombinedOne()
    {
        Assert.Equal(["#63", "E23", "E24"], RecordEditor.LiveAttributes.Select(attribute => attribute.Label));
        var input = Assert.Single(AttributeFormsTests.Forms.For(AttributeCatalog.FindByProperty(Charging)!).Inputs);
        Assert.Equal((InputKind.Integer, (string?)null, false), (input.Kind, input.Unit, input.Required));
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("418", true)]
    [InlineData("-1", false)]
    [InlineData("1.5", false)]
    [InlineData("\"418\"", false)]
    public void ACount_ShouldBeAWholeNumberNotBelowZero(string json, bool valid)
    {
        var issues = new AttributeValueValidator(BatteryPassWeb.Dpp.Schemas.OfficialSchemas.Load()).Validate(AttributeCatalog.FindByProperty(Discharging)!, JsonNode.Parse(json));

        Assert.Equal(valid, issues.Count == 0);
    }

    [Fact]
    public void AnExportWithBothCounts_ShouldGiveEachItsWholeCycles_AndTheCombinedCountToo()
    {
        var export = BmsExportUploadTests.Export("VPC9-0501");
        export["values"]!["equivalentChargeCycles"] = new JsonObject { ["raw"] = 418.6, ["formatted"] = "418.6" };
        export["values"]!["equivalentDischargeCycles"] = new JsonObject { ["raw"] = 417.2, ["formatted"] = "417.2" };

        var entry = Assert.Single(new BmsExportFormat().Read(export).Entries);

        Assert.Equal(418, entry.Values[Charging]!.GetValue<int>());
        Assert.Equal(417, entry.Values[Discharging]!.GetValue<int>());
        Assert.Equal(12, entry.Values[Combined]!.GetValue<int>());
    }

    [Fact]
    public void AnExportWithOnlyTheCombinedCount_ShouldGiveOnlyNumber83()
    {
        var entry = Assert.Single(new BmsExportFormat().Read(BmsExportUploadTests.Export("VPC9-0502")).Entries);

        Assert.Equal(12, entry.Values[Combined]!.GetValue<int>());
        Assert.False(entry.Values.ContainsKey(Charging));
        Assert.False(entry.Values.ContainsKey(Discharging));
    }

    [Theory]
    [InlineData(418, 417, 412, 418, 417)]
    [InlineData(null, null, 412, 412, 412)] // only the combined count: that number in both
    [InlineData(418, null, 412, 418, 412)] // each line falls back on its own
    [InlineData(418, 417, null, 418, 417)]
    public void TheEuView_ShouldSendEachCountToItsOwnField(int? charging, int? discharging, int? combined, int expectedCharging, int expectedDischarging)
    {
        var passport = EuViewMapperTests.SeedPassport();
        var performance = passport["batteryPassportData"]!["performanceAndDurability"]!.AsObject();
        Put(performance, Charging, charging);
        Put(performance, Discharging, discharging);
        Put(performance, Combined, combined);

        var view = EuViewMapper.Map(passport, DppTestSeed.Answers).Combined();

        Assert.True(JsonNode.DeepEquals(new JsonArray(expectedCharging), view["numberOfChargingCycles"]), view["numberOfChargingCycles"]?.ToJsonString());
        Assert.True(JsonNode.DeepEquals(new JsonArray(expectedDischarging), view["numberOfDischargingCycles"]), view["numberOfDischargingCycles"]?.ToJsonString());
    }

    [Fact]
    public void TheEuView_ShouldSendNoCycles_WhenTheBatteryHasNone()
    {
        var passport = EuViewMapperTests.SeedPassport();
        passport["batteryPassportData"]!["performanceAndDurability"]!.AsObject().Remove(Combined);

        var view = EuViewMapper.Map(passport, DppTestSeed.Answers).Combined();

        Assert.Null(view["numberOfChargingCycles"]);
        Assert.Null(view["numberOfDischargingCycles"]);
    }

    [Fact]
    public void ABatteryWithOnlyTheTwoCounts_ShouldNotMissNumber83_WhenItsModelIsMadeForCycling()
    {
        var seed = DppTestSeed.Load();
        var cycling = new ModelAnswers(true, true, false);
        var checks = new PublicationChecks(DppStoreTesting.Schemas);
        seed.Sources.Pack.Values.Remove(Combined);
        var none = checks.Check(PassportAssembler.Assemble(seed.Sources, seed.Header), cycling);
        seed.Sources.Pack.Values[Charging] = DppStoreTesting.Value(JsonValue.Create(418));
        seed.Sources.Pack.Values[Discharging] = DppStoreTesting.Value(JsonValue.Create(417));

        var split = checks.Check(PassportAssembler.Assemble(seed.Sources, seed.Header), cycling);

        Assert.Contains(none.Blocking, line => line.StartsWith("#83 ", StringComparison.Ordinal));
        Assert.DoesNotContain(split.Blocking, line => line.StartsWith("#83 ", StringComparison.Ordinal));
        Assert.DoesNotContain(split.Blocking.Concat(split.Warnings), line => line.StartsWith("E23 ", StringComparison.Ordinal) || line.StartsWith("E24 ", StringComparison.Ordinal));
    }

    private static void Put(JsonObject performance, string property, int? count)
    {
        if (count is { } value)
        {
            performance[property] = value;
        }
        else
        {
            performance.Remove(property);
        }
    }

}

/// <summary>#83's two lines on the passport pages, with a database: the counts as saved, and the fallback.</summary>
[Collection(MongoCollection.Name)]
public sealed class CyclesSplitStoreTests(MongoFixture mongo)
{
    private static readonly ChangeSender NorthFeed = ChangeSender.Feed("api-token:north", BatteryTesting.North);

    [Fact]
    public async Task ABatterySystemSendingBothCounts_ShouldHaveNumber83ShowThemOnTwoLines_WithoutANewVersion()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var reader = SigningTesting.Passports(rig.Store);
        var before = (await reader.CurrentAsync(rig.PackId))!;
        var measured = rig.Clock.Now.UtcDateTime.AddHours(-1);

        var fed = await BatteryApiTests.Api(rig).WriteLiveValuesAsync(
            NorthFeed, (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!, BatteryApiTests.Values((CyclesSplitTests.Charging, 430), (CyclesSplitTests.Discharging, 428)), measured, preview: false);
        var after = (await reader.CurrentAsync(rig.PackId))!;
        var page = (await PassportPagesTests.Pages(rig).DetailAsync(Reader.With("team@example.com", ReaderRole.Team), PassportPagesTests.Identifier(rig)))!;

        Assert.All(fed.Keys, key => Assert.Equal(KeyOutcome.Saved, key.Outcome));
        var values = page.Audiences.SelectMany(section => section.Values).ToArray();
        var cycles = Assert.Single(values, value => value.Attribute.Number == 83);
        Assert.Equal([("Charging cycles", "430"), ("Discharging cycles", "428")], cycles.Lines.Select(line => (line.Label, line.Text)));
        Assert.Equal(measured, cycles.Origin!.GeneratedAtUtc);
        Assert.DoesNotContain(values, value => value.Attribute.Property is CyclesSplitTests.Charging or CyclesSplitTests.Discharging);
        Assert.Equal(before.Version.DigitalProductPassportId, after.Version.DigitalProductPassportId); // live: no new version
        Assert.Equal(PassportStaticCore.Extract(before.Passport).ToJsonString(), PassportStaticCore.Extract(after.Passport).ToJsonString());
        Assert.Equal(430, after.Passport["batteryPassportData"]!["performanceAndDurability"]![CyclesSplitTests.Charging]!.GetValue<int>());
    }

    [Fact]
    public async Task ABatteryWithOnlyTheCombinedCount_ShouldShowThatNumberOnBothLines()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync(); // the seed holds #83 only
        var combined = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values["numberOfFullChargingAndDischargingCycles"];

        var page = (await PassportPagesTests.Pages(rig).DetailAsync(Reader.With("team@example.com", ReaderRole.Team), PassportPagesTests.Identifier(rig)))!;

        var cycles = Assert.Single(page.Audiences.SelectMany(section => section.Values), value => value.Attribute.Number == 83);
        var number = ValueWords.Number(combined.Value!.GetValue<int>());
        Assert.Equal([("Charging cycles", number), ("Discharging cycles", number)], cycles.Lines.Select(line => (line.Label, line.Text)));
        Assert.Equal(combined.GeneratedAtUtc, cycles.Origin!.GeneratedAtUtc);
    }

    [Fact]
    public async Task AnUploadWithBothCounts_ShouldSaveThem()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var file = UploadServiceTests.File(UploadServiceTests.Entry(UploadServiceTests.Serial(rig), """{ "numberOfChargingCycles": 431, "numberOfDischargingCycles": 429 }""", "2026-10-29T07:00:00Z"));

        var report = await UploadServiceTests.Run(rig, PublicationTesting.Team, file);

        Assert.All(Assert.Single(report.Batteries).Values, value => Assert.Equal(KeyOutcome.Saved, value.Outcome));
        var stored = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values;
        Assert.Equal((431, 429), (stored[CyclesSplitTests.Charging].Value!.GetValue<int>(), stored[CyclesSplitTests.Discharging].Value!.GetValue<int>()));
    }
    /// <summary>The shared review's point 1: an older E23/E24 doesn't hide a newer #83, on the page or in the EU view.</summary>
    [Fact]
    public async Task OlderOwnCounts_ShouldGiveWayToANewerCombinedCount_OnThePageAndInTheEuView()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var now = rig.Clock.Now.UtcDateTime;
        var api = BatteryApiTests.Api(rig);
        async Task<SaveResult> SendAsync(DateTime measured, params (string Property, int Value)[] values) =>
            await api.WriteLiveValuesAsync(NorthFeed, (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!, BatteryApiTests.Values([.. values.Select(value => (value.Property, (object?)value.Value))]), measured, preview: false);
        async Task<(string?, string)[]> LinesAsync() =>
            Assert.Single((await PassportPagesTests.Pages(rig).DetailAsync(Reader.With("team@example.com", ReaderRole.Team), PassportPagesTests.Identifier(rig)))!
                .Audiences.SelectMany(section => section.Values), value => value.Attribute.Number == 83).Lines.Select(line => (line.Label, line.Text)).ToArray();
        async Task<(JsonNode?, JsonNode?)> EuAsync()
        {
            var view = EuViewMapper.Map((await SigningTesting.Passports(rig.Store).CurrentAsync(rig.PackId))!.Passport, DppTestSeed.Answers).Combined();
            return (view["numberOfChargingCycles"], view["numberOfDischargingCycles"]);
        }

        // Scenario A: the battery's #83 is from T2; a late export measured at T1 brings all three counts.
        Assert.All((await SendAsync(now.AddHours(-1), (CyclesSplitTests.Combined, 500))).Keys, key => Assert.Equal(KeyOutcome.Saved, key.Outcome));
        var late = await SendAsync(now.AddHours(-3), (CyclesSplitTests.Charging, 440), (CyclesSplitTests.Discharging, 438), (CyclesSplitTests.Combined, 439));
        Assert.Equal(KeyOutcome.HistoryOnly, Assert.Single(late.Keys, key => key.Key == CyclesSplitTests.Combined).Outcome);
        Assert.Equal([("Charging cycles", "500"), ("Discharging cycles", "500")], await LinesAsync()); // not the T1 counts
        var (charging, discharging) = await EuAsync();
        Assert.True(JsonNode.DeepEquals(new JsonArray(500), charging), charging?.ToJsonString());
        Assert.True(JsonNode.DeepEquals(new JsonArray(500), discharging), discharging?.ToJsonString());

        // Scenario B: a sender that sends only #83 is shown each time.
        await SendAsync(now.AddMinutes(-30), (CyclesSplitTests.Combined, 503));
        Assert.Equal([("Charging cycles", "503"), ("Discharging cycles", "503")], await LinesAsync());

        // Own counts of the same time as #83 or newer win, as before.
        await SendAsync(now.AddMinutes(-30), (CyclesSplitTests.Charging, 504), (CyclesSplitTests.Discharging, 502));
        Assert.Equal([("Charging cycles", "504"), ("Discharging cycles", "502")], await LinesAsync());
        (charging, discharging) = await EuAsync();
        Assert.True(JsonNode.DeepEquals(new JsonArray(504), charging), charging?.ToJsonString());
        Assert.True(JsonNode.DeepEquals(new JsonArray(502), discharging), discharging?.ToJsonString());
    }

    [Fact]
    public void TheRule_ShouldLeaveOutOnlyACountOlderThanTheCombinedOne()
    {
        var t = new DateTime(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);
        AttributeValue At(DateTime time) => new() { Value = JsonValue.Create(1), GeneratedAtUtc = time, Source = "feed" };
        var pack = new Dictionary<string, AttributeValue>(StringComparer.Ordinal) { [CyclesSplitTests.Combined] = At(t) };

        Assert.True(PassportAssembler.OlderThanTheCombinedCount(AttributeCatalog.FindByProperty(CyclesSplitTests.Charging)!, At(t.AddMinutes(-1)), pack));
        Assert.True(PassportAssembler.OlderThanTheCombinedCount(AttributeCatalog.FindByProperty(CyclesSplitTests.Discharging)!, At(t.AddMinutes(-1)), pack));
        Assert.False(PassportAssembler.OlderThanTheCombinedCount(AttributeCatalog.FindByProperty(CyclesSplitTests.Charging)!, At(t), pack)); // equal: its own
        Assert.False(PassportAssembler.OlderThanTheCombinedCount(AttributeCatalog.FindByProperty(CyclesSplitTests.Charging)!, At(t.AddMinutes(1)), pack));
        Assert.False(PassportAssembler.OlderThanTheCombinedCount(AttributeCatalog.FindByProperty(CyclesSplitTests.Charging)!, At(t.AddMinutes(-1)), new Dictionary<string, AttributeValue>()));
        Assert.False(PassportAssembler.OlderThanTheCombinedCount(AttributeCatalog.FindByProperty("stateOfChargeSoC")!, At(t.AddMinutes(-1)), pack)); // only E23, E24
    }

}
