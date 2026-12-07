using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// #87 "Temperature information" as the BatteryPass data model has it (the owner's decision of 7 Dec 2026, package T87):
/// the four extreme-temperature times E1–E4 and when they were measured, made by the app from the battery system's
/// export. Nobody types it, it doesn't block publishing, and a typed °C kept from before stays shown as an old reading.
/// </summary>
public sealed class TemperatureInformationTests
{
    private static readonly DateTime Measured = new(2026, 10, 28, 12, 0, 0, DateTimeKind.Utc);

    private static readonly AttributeDefinition TemperatureAttribute = AttributeCatalog.ByNumber(87);

    [Fact]
    public void TheCatalogue_ShouldHaveTheAppMakeTemperatureInformation_WhenNobodyTypesIt()
    {
        Assert.Equal(AttributeEditors.System, TemperatureAttribute.Editors);
        Assert.Equal("min", TemperatureAttribute.Unit);
        Assert.Equal(ChangeRule.Live, TemperatureAttribute.Change); // still outside the signed part: old signatures hold
        Assert.Contains(TemperatureAttribute, PassportStaticCore.NotSigned);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public void TemperatureInformation_ShouldNeverBlockPublishing_WhateverTheModelAnswers(bool? answer)
    {
        var answers = new ModelAnswers(answer, answer, answer);

        Assert.Equal(Need.Optional, PassportNeeds.NeedOf(TemperatureAttribute, answers));
        Assert.False(PassportNeeds.IsMissing(TemperatureAttribute, null, answers));
    }

    [Fact]
    public void Assemble_ShouldFillTemperatureInformationFromTheFourTimes_WhenAllFourAreStored()
    {
        var seed = DppTestSeed.Load();
        StoreTimes(seed.Sources.Pack.Values, 120, 45, 0, 0);
        seed.Sources.Pack.Values[AttributeCatalog.TemperatureTimes[1].Property] = Stored(45, Measured.AddMinutes(30));

        var passport = PassportAssembler.Assemble(seed.Sources, seed.Header);

        var expected = JsonNode.Parse("""
            {"timeExtremeHighTemp":120,"timeExtremeLowTemp":45,"timeExtremeHighTempCharging":0,"timeExtremeLowTempCharging":0,"lastUpdate":"2026-10-28T12:30:00Z"}
            """);
        Assert.True(JsonNode.DeepEquals(expected, Temperature(passport)), Temperature(passport)?.ToJsonString());
    }

    [Fact]
    public void Assemble_ShouldLeaveTemperatureInformationOut_WhenOneOfTheTimesIsMissing()
    {
        var seed = DppTestSeed.Load();
        seed.Sources.Pack.Values.Remove(AttributeCatalog.TemperatureInformation);
        StoreTimes(seed.Sources.Pack.Values, 120, 45, 0, 0);
        seed.Sources.Pack.Values.Remove(AttributeCatalog.TemperatureTimes[3].Property);

        var passport = PassportAssembler.Assemble(seed.Sources, seed.Header);

        Assert.Null(Temperature(passport));
    }

    [Fact]
    public void Assemble_ShouldKeepAnOldTypedTemperatureAsItWas_WhenNoTimesAreStored()
    {
        var seed = DppTestSeed.Load();

        var passport = PassportAssembler.Assemble(seed.Sources, seed.Header);

        Assert.True(JsonNode.DeepEquals(seed.Sources.Pack.Values[AttributeCatalog.TemperatureInformation].Value, Temperature(passport)));
        Assert.True(TemperatureInformation.IsOldReading(Temperature(passport)));
    }

    [Fact]
    public void Compose_ShouldFillTemperatureInformationFromTheFourTimes_WhenAllFourAreStored()
    {
        var seed = DppTestSeed.Load();
        var core = PassportStaticCore.Extract(PassportAssembler.Assemble(seed.Sources, seed.Header));
        StoreTimes(seed.Sources.Pack.Values, 7, 8, 0, 0);

        var passport = PassportStaticCore.Compose(core, "active", Measured, seed.Sources.Pack.Values);

        Assert.Equal(7, Temperature(passport)!["timeExtremeHighTemp"]!.GetValue<int>());
        Assert.Equal("2026-10-28T12:00:00Z", Temperature(passport)!["lastUpdate"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APassportWithTheTimes_ShouldPassTheSchemaChecks(bool feb2027Variant)
    {
        var seed = DppTestSeed.Load();
        StoreTimes(seed.Sources.Pack.Values, 120, 45, 0, 0);

        var passport = PassportAssembler.Assemble(seed.Sources, seed.Header);

        Assert.True(TemperatureInformation.IsTimes(Temperature(passport)));
        Assert.Empty(DppStoreTesting.Schemas.CheckPassport(passport, feb2027Variant));
    }

    [Fact]
    public void APassportWithHalfTheTimesInTemperatureInformation_ShouldFailTheSchemaChecks()
    {
        var seed = DppTestSeed.Load();
        var passport = PassportAssembler.Assemble(seed.Sources, seed.Header);
        passport["batteryPassportData"]!["performanceAndDurability"]!["temperatureInformation"] = JsonNode.Parse("""{"timeExtremeHighTemp":1,"timeExtremeLowTemp":2}""");

        Assert.NotEmpty(DppStoreTesting.Schemas.CheckPassport(passport, feb2027Variant: false));
    }

    [Fact]
    public void TheTimes_ShouldReadAsTheFourTimesWithTheirLabels()
    {
        var value = JsonNode.Parse("""
            {"timeExtremeHighTemp":3600,"timeExtremeLowTemp":45,"timeExtremeHighTempCharging":0,"timeExtremeLowTempCharging":0,"lastUpdate":"2026-10-28T12:00:00Z"}
            """);

        var lines = ValueWords.Lines(AttributeFormsTests.Forms.For(TemperatureAttribute), value);

        Assert.Equal(
            [
                ("E1 Time spent in extreme temperatures above boundary", "3,600 minutes"),
                ("E2 Time spent in extreme temperatures below boundary", "45 minutes"),
                ("E3 Time spent charging during extreme temperatures above boundary", "0 minutes"),
                ("E4 Time spent charging during extreme temperatures below boundary", "0 minutes"),
            ],
            lines.Select(line => (line.Label, line.Text)));
    }

    [Fact]
    public void AnOldTypedTemperature_ShouldReadAsTheOldReading()
    {
        var line = Assert.Single(ValueWords.Lines(AttributeFormsTests.Forms.For(TemperatureAttribute), JsonNode.Parse("""{"degreeCelsiusUnit":"°C","celsiusValue":23}""")));

        Assert.Equal((TemperatureInformation.OldReadingLabel, "23 °C"), (line.Label, line.Text));
    }

    internal static void StoreTimes(Dictionary<string, AttributeValue> values, int above, int below, int chargingAbove, int chargingBelow)
    {
        foreach (var (attribute, minutes) in AttributeCatalog.TemperatureTimes.Zip([above, below, chargingAbove, chargingBelow]))
        {
            values[attribute.Property] = Stored(minutes, Measured);
        }
    }

    private static AttributeValue Stored(int minutes, DateTime measured) =>
        new() { Value = JsonValue.Create(minutes), GeneratedAtUtc = measured, Source = "feed", Who = "bms-feed" };

    private static JsonNode? Temperature(JsonObject passport) =>
        passport["batteryPassportData"]?["performanceAndDurability"]?["temperatureInformation"];
}

/// <summary>#87 in the app with a database: publishing, the refusal, and a passport published with a typed °C.</summary>
[Collection(MongoCollection.Name)]
public sealed class TemperatureInformationStoreTests(MongoFixture mongo)
{
    private static readonly ChangeSender NorthFeed = ChangeSender.Feed("api-token:north", BatteryTesting.North);

    [Fact]
    public async Task ABatteryWithoutTheTimes_ShouldPublish_WhenItHasNoTemperatureInformation()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await rig.Store.SetValuesAsync<BatteryPack>(rig.PackId, new Dictionary<string, AttributeValue>(), [AttributeCatalog.TemperatureInformation]);

        var report = (await rig.Publication.CheckAsync(rig.PackId))!;
        var result = await rig.Publication.PublishAsync(PublicationTesting.Team, rig.PackId);

        Assert.DoesNotContain(report.Blocking.Concat(report.Warnings), line => line.Contains("#87", StringComparison.Ordinal) || line.Contains("temperatureInformation", StringComparison.Ordinal));
        Assert.Null(result.Problem);
        var passport = (await SigningTesting.Passports(rig.Store).CurrentAsync(rig.PackId))!.Passport;
        Assert.Null(passport["batteryPassportData"]!["performanceAndDurability"]!["temperatureInformation"]);
    }

    [Fact]
    public async Task ABatteryWithTheTimes_ShouldPublishWithTemperatureInformationMadeFromThem()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await rig.Store.SetValuesAsync<BatteryPack>(rig.PackId, new Dictionary<string, AttributeValue>(), [AttributeCatalog.TemperatureInformation]);
        await SaveTimesAsync(rig, PublicationTesting.Team);

        var report = (await rig.Publication.CheckAsync(rig.PackId))!;
        var result = await rig.Publication.PublishAsync(PublicationTesting.Team, rig.PackId);

        Assert.Empty(report.Blocking);
        Assert.Null(result.Problem);
        var passport = (await SigningTesting.Passports(rig.Store).CurrentAsync(rig.PackId))!.Passport;
        Assert.Equal(90, passport["batteryPassportData"]!["performanceAndDurability"]!["temperatureInformation"]!["timeExtremeHighTemp"]!.GetValue<int>());
    }

    [Fact]
    public async Task ATypedTemperature_ShouldBeRefusedWithTheReason_WhoeverSendsItAndTheOtherValuesSaved()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var pack = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!;

        var fed = await BatteryApiTests.Api(rig).WriteLiveValuesAsync(NorthFeed, pack, BatteryApiTests.Values(("stateOfChargeSoC", 64), ("temperatureInformation", 23)), null, preview: false);
        var typed = await rig.Pipeline.SaveAsync(PublicationTesting.Team, new ChangeSet(TargetKind.Pack, rig.PackId, BatteryApiTests.Values(("temperatureInformation", 19)), "form"));

        Assert.Equal(["stateOfChargeSoC:Saved", "temperatureInformation:Rejected"], fed.Keys.Select(key => $"{key.Key}:{key.Outcome}"));
        Assert.Equal("#87 is filled from the battery system's extreme-temperature times", fed.Keys[1].Message);
        Assert.Equal(AttributeCatalog.TemperatureInformationRefusal, Assert.Single(typed.Keys).Message);
        Assert.Equal(KeyOutcome.Rejected, typed.Keys[0].Outcome);
        var stored = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values;
        Assert.Equal(64, stored["stateOfChargeSoC"].Value["percentageValue"]!.GetValue<int>());
        Assert.Equal(23, stored["temperatureInformation"].Value["celsiusValue"]!.GetValue<int>()); // the seed's old reading, untouched
    }

    [Fact]
    public async Task AnOldPassportWithATypedTemperature_ShouldStillReadAndVerify_AndTakeTheTimesOnceTheyCome()
    {
        // The seed pack holds a typed °C (#87 before the owner's decision): published as it was then.
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var reader = SigningTesting.Passports(rig.Store);
        var team = Reader.With("team@example.com", ReaderRole.Team);

        var before = (await reader.CurrentAsync(rig.PackId))!;
        var oldPage = (await PassportPagesTests.Pages(rig).DetailAsync(team, PassportPagesTests.Identifier(rig)))!;
        await SaveTimesAsync(rig, NorthFeed);
        var after = (await reader.CurrentAsync(rig.PackId))!;
        var newPage = (await PassportPagesTests.Pages(rig).DetailAsync(team, PassportPagesTests.Identifier(rig)))!;

        Assert.Equal(23, before.Passport["batteryPassportData"]!["performanceAndDurability"]!["temperatureInformation"]!["celsiusValue"]!.GetValue<int>());
        Assert.True(reader.Check(before.Version).Holds);
        var old = Shown(oldPage, 87);
        Assert.Equal((TemperatureInformation.OldReadingLabel, "23 °C"), (old.Lines.Single().Label, old.Lines.Single().Text));
        Assert.NotNull(old.Origin);

        Assert.True(TemperatureInformation.IsTimes(after.Passport["batteryPassportData"]!["performanceAndDurability"]!["temperatureInformation"]));
        Assert.True(reader.Check(after.Version).Holds);
        Assert.Equal(before.Version.DigitalProductPassportId, after.Version.DigitalProductPassportId); // a live value: no new version
        var times = Shown(newPage, 87);
        Assert.Equal(["90 minutes", "30 minutes", "0 minutes", "0 minutes"], times.Lines.Select(line => line.Text));
        Assert.Equal(new DateTime(2026, 10, 29, 7, 0, 0, DateTimeKind.Utc), times.Origin!.GeneratedAtUtc);
        Assert.True(times.Origin.Measured);

        // The four times are #87's lines: the page doesn't list them again as E1–E4, and the Live values tab shows them once.
        var values = newPage.Audiences.SelectMany(section => section.Values).ToArray();
        Assert.DoesNotContain(values, value => AttributeCatalog.TemperatureTimes.Contains(value.Attribute));
        var tiles = LiveTrends.ForTab(values.Where(value => value.Attribute.Change == ChangeRule.Live).ToArray(), [], rig.Clock.Now.UtcDateTime, _ => string.Empty);
        Assert.Equal(4, tiles.Count(tile => tile.Title.Contains("extreme temperatures", StringComparison.Ordinal)));
        Assert.DoesNotContain(tiles, tile => tile.Property == AttributeCatalog.TemperatureInformation);
    }

    private static async Task SaveTimesAsync(PublicationRig rig, ChangeSender sender)
    {
        var values = AttributeCatalog.TemperatureTimes.Zip([90, 30, 0, 0])
            .ToDictionary(pair => pair.First.Property, pair => (JsonNode?)JsonValue.Create(pair.Second), StringComparer.Ordinal);
        var result = await rig.Pipeline.SaveAsync(sender, new ChangeSet(TargetKind.Pack, rig.PackId, values, "feed", new DateTime(2026, 10, 29, 7, 0, 0, DateTimeKind.Utc)));
        Assert.All(result.Keys, key => Assert.Equal(KeyOutcome.Saved, key.Outcome));
    }

    private static ShownValue Shown(PassportPage page, int number) =>
        page.Audiences.SelectMany(section => section.Values).Single(value => value.Attribute.Number == number);
}
