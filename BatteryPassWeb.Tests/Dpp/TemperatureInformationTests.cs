using System.Text.Json.Nodes;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// #87 "Temperature information" since decision 120 (package ET): the pages show the battery system's temperature
/// histogram (E21) as #87, and E21 isn't listed again on its own. The four extreme-temperature times of package T87
/// (E1–E4) are no longer kept. Nobody types #87, it doesn't block publishing, and a typed °C kept from before stays shown
/// as an old reading until the histogram comes.
/// </summary>
public sealed class TemperatureInformationTests
{
    private static readonly DateTime Measured = new(2026, 10, 28, 12, 0, 0, DateTimeKind.Utc);

    private static readonly AttributeDefinition TemperatureAttribute = AttributeCatalog.ByNumber(87);

    [Fact]
    public void TheCatalogue_ShouldLetNobodyType87_WhichHasNoUnitOfItsOwn()
    {
        Assert.Equal(AttributeEditors.System, TemperatureAttribute.Editors);
        Assert.Null(TemperatureAttribute.Unit); // no longer minutes: the histogram's hours are E21's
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
    public void Assemble_ShouldKeepTheOldTypedTemperature_BesideATemperatureHistogram()
    {
        // The v2.0.1 file requires #87: the old reading stays in the data, and the pages show E21 in its place.
        var seed = DppTestSeed.Load(); // the seed pack holds a typed °C
        HistogramsTests.WithStoredHistograms(seed.Sources);

        var passport = PassportAssembler.Assemble(seed.Sources, seed.Header);

        Assert.True(TemperatureInformation.IsOldReading(Temperature(passport)));
        Assert.NotNull(passport["batteryPassportData"]!["performanceAndDurability"]![Histograms.TemperatureProperty]); // E21 in its own place
        Assert.Empty(DppStoreTesting.Schemas.CheckPassport(passport, feb2027Variant: false));
    }

    [Fact]
    public void Assemble_ShouldNoLongerMakeTemperatureInformationFromStoredTimes()
    {
        var seed = DppTestSeed.Load();
        seed.Sources.Pack.Values.Remove(AttributeCatalog.TemperatureInformation);
        StoreTimes(seed.Sources.Pack.Values, 120, 45, 0, 0);

        var passport = PassportAssembler.Assemble(seed.Sources, seed.Header);

        Assert.Null(Temperature(passport));
        Assert.Null(TemperatureInformation.Of(seed.Sources.Pack.Values));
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
    public void Compose_ShouldKeepTheOldTypedTemperature_AndLeaveStoredTimesOut()
    {
        var seed = DppTestSeed.Load();
        var core = PassportStaticCore.Extract(PassportAssembler.Assemble(seed.Sources, seed.Header));
        StoreTimes(seed.Sources.Pack.Values, 7, 8, 0, 0);

        var before = PassportStaticCore.Compose(core, "active", Measured, seed.Sources.Pack.Values);
        HistogramsTests.WithStoredHistograms(seed.Sources);
        var after = PassportStaticCore.Compose(core, "active", Measured, seed.Sources.Pack.Values);

        Assert.True(TemperatureInformation.IsOldReading(Temperature(before)));
        Assert.True(TemperatureInformation.IsOldReading(Temperature(after)));
        Assert.DoesNotContain("timeSpent", after.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public void APassportWithHalfTheTimesInTemperatureInformation_ShouldFailTheSchemaChecks()
    {
        var seed = DppTestSeed.Load();
        var passport = PassportAssembler.Assemble(seed.Sources, seed.Header);
        passport["batteryPassportData"]!["performanceAndDurability"]!["temperatureInformation"] = JsonNode.Parse("""{"timeExtremeHighTemp":1,"timeExtremeLowTemp":2}""");

        Assert.NotEmpty(DppStoreTesting.Schemas.CheckPassport(passport, feb2027Variant: false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APassportWithAnOldTypedTemperature_ShouldBeCheckedAgainstThePublishedSchemaAsItIs(bool feb2027Variant)
    {
        var seed = DppTestSeed.Load(); // the seed pack holds a typed °C, as passports did before T87
        var passport = PassportAssembler.Assemble(seed.Sources, seed.Header);
        var published = feb2027Variant ? DppStoreTesting.Schemas.Feb2027 : DppStoreTesting.Schemas.Full;
        var wrong = (JsonObject)passport.DeepClone();
        wrong["batteryPassportData"]!["performanceAndDurability"]!["temperatureInformation"]!["celsiusValue"] = 21.5;

        Assert.True(TemperatureInformation.IsOldReading(Temperature(passport)));
        Assert.Empty(DppStoreTesting.Schemas.CheckPassport(passport, feb2027Variant));
        Assert.True(published.Evaluate(System.Text.Json.JsonSerializer.SerializeToElement(passport)).IsValid);
        // The published file's celsiusInteger still rules an old reading: a decimal °C fails it, as it did before T87.
        Assert.False(published.Evaluate(System.Text.Json.JsonSerializer.SerializeToElement(wrong)).IsValid);
        Assert.Contains(DppStoreTesting.Schemas.CheckPassport(wrong, feb2027Variant), issue => issue.Location.Contains("temperatureInformation", StringComparison.Ordinal));
    }

    [Fact]
    public void FourTimesHeldIn87_ShouldReadAsNothing()
    {
        // No passport of the app holds them any more: #87 made from E1–E4 was never stored nor signed (a live value).
        var value = JsonNode.Parse("""
            {"timeExtremeHighTemp":3600,"timeExtremeLowTemp":45,"timeExtremeHighTempCharging":0,"timeExtremeLowTempCharging":0,"lastUpdate":"2026-10-28T12:00:00Z"}
            """);

        Assert.Empty(ValueWords.Lines(AttributeFormsTests.Forms.For(TemperatureAttribute), value));
    }

    [Fact]
    public void AnOldTypedTemperature_ShouldReadAsTheOldReading()
    {
        var line = Assert.Single(ValueWords.Lines(AttributeFormsTests.Forms.For(TemperatureAttribute), JsonNode.Parse("""{"degreeCelsiusUnit":"°C","celsiusValue":23}""")));

        Assert.Equal((TemperatureInformation.OldReadingLabel, "23 °C"), (line.Label, line.Text));
    }

    internal static void StoreTimes(Dictionary<string, AttributeValue> values, int above, int below, int chargingAbove, int chargingBelow)
    {
        // E1–E4 as a battery stored them before decision 120: left in the database, no longer read.
        foreach (var (property, minutes) in AttributeCatalog.RetiredTemperatureTimes.Order().Zip([above, below, chargingAbove, chargingBelow]))
        {
            values[property] = Stored(minutes, Measured);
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
    public async Task ABatteryWithoutAHistogram_ShouldPublish_WhenItHasNoTemperatureInformation()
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
    public async Task ABatteryWithAHistogram_ShouldPublish_AndItsPageShowTheHistogramAs87()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await rig.Store.SetValuesAsync<BatteryPack>(rig.PackId, new Dictionary<string, AttributeValue>(), [AttributeCatalog.TemperatureInformation]);
        await SaveHistogramAsync(rig, PublicationTesting.Team);

        var report = (await rig.Publication.CheckAsync(rig.PackId))!;
        var result = await rig.Publication.PublishAsync(PublicationTesting.Team, rig.PackId);
        var page = (await PassportPagesTests.Pages(rig).DetailAsync(Reader.With("team@example.com", ReaderRole.Team), PassportPagesTests.Identifier(rig)))!;

        Assert.Empty(report.Blocking);
        Assert.Null(result.Problem);
        var passport = (await SigningTesting.Passports(rig.Store).CurrentAsync(rig.PackId))!.Passport;
        Assert.Null(passport["batteryPassportData"]!["performanceAndDurability"]!["temperatureInformation"]);
        var temperature = Shown(page, 87);
        Assert.Equal(24, temperature.Histogram!.Count);
        Assert.Equal(new DateTime(2026, 10, 29, 7, 0, 0, DateTimeKind.Utc), temperature.Origin!.GeneratedAtUtc); // E21's own date
        Assert.DoesNotContain(page.Audiences.SelectMany(section => section.Values), value => value.Attribute.Property == Histograms.TemperatureProperty);
        Assert.Contains(page.Audiences.SelectMany(section => section.Values), value => value.Attribute.Property == Histograms.StateOfChargeProperty); // E22 keeps its row
        Assert.Equal("Temperature information: time at each temperature", LiveTrends.Chart(temperature)!.Title);
    }

    [Fact]
    public async Task ATypedTemperature_ShouldBeRefusedWithTheReason_WhoeverSendsItAndTheOtherValuesSaved()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var pack = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!;

        var fed = await BatteryApiTests.Api(rig).WriteLiveValuesAsync(NorthFeed, pack, BatteryApiTests.Values(("stateOfChargeSoC", 64), ("temperatureInformation", 23)), null, preview: false);
        var typed = await rig.Pipeline.SaveAsync(PublicationTesting.Team, new ChangeSet(TargetKind.Pack, rig.PackId, BatteryApiTests.Values(("temperatureInformation", 19)), "form"));

        Assert.Equal(["stateOfChargeSoC:Saved", "temperatureInformation:Rejected"], fed.Keys.Select(key => $"{key.Key}:{key.Outcome}"));
        Assert.Equal("#87 shows the battery system's temperature histogram (E21)", fed.Keys[1].Message);
        Assert.Equal(AttributeCatalog.TemperatureInformationRefusal, Assert.Single(typed.Keys).Message);
        Assert.Equal(KeyOutcome.Rejected, typed.Keys[0].Outcome);
        var stored = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values;
        Assert.Equal(64, stored["stateOfChargeSoC"].Value["percentageValue"]!.GetValue<int>());
        Assert.Equal(23, stored["temperatureInformation"].Value["celsiusValue"]!.GetValue<int>()); // the seed's old reading, untouched
    }

    [Fact]
    public async Task AnOldPassportWithATypedTemperature_ShouldStillReadAndVerify_AndShowTheHistogramOnceItComes()
    {
        // The seed pack holds a typed °C (#87 before the owner's decision): published as it was then.
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var reader = SigningTesting.Passports(rig.Store);
        var team = Reader.With("team@example.com", ReaderRole.Team);

        var before = (await reader.CurrentAsync(rig.PackId))!;
        var oldPage = (await PassportPagesTests.Pages(rig).DetailAsync(team, PassportPagesTests.Identifier(rig)))!;
        await SaveHistogramAsync(rig, NorthFeed);
        var after = (await reader.CurrentAsync(rig.PackId))!;
        var newPage = (await PassportPagesTests.Pages(rig).DetailAsync(team, PassportPagesTests.Identifier(rig)))!;

        Assert.Equal(23, before.Passport["batteryPassportData"]!["performanceAndDurability"]!["temperatureInformation"]!["celsiusValue"]!.GetValue<int>());
        Assert.True(SignedPartHolds(before));
        var old = Shown(oldPage, 87);
        Assert.Equal((TemperatureInformation.OldReadingLabel, "23 °C"), (old.Lines.Single().Label, old.Lines.Single().Text));
        Assert.NotNull(old.Origin);

        Assert.Equal(23, after.Passport["batteryPassportData"]!["performanceAndDurability"]!["temperatureInformation"]!["celsiusValue"]!.GetValue<int>()); // kept in the data
        Assert.True(SignedPartHolds(after));
        // The histogram changed nothing that was signed: the signed part cut from the passport readers get now is the one
        // cut before, byte for byte. This fails if #87 or E21 ever entered the signed part.
        Assert.Equal(PassportStaticCore.Extract(before.Passport).ToJsonString(), PassportStaticCore.Extract(after.Passport).ToJsonString());
        Assert.Equal(before.Version.DigitalProductPassportId, after.Version.DigitalProductPassportId); // a live value: no new version
        var histogram = Shown(newPage, 87);
        Assert.Equal(24, histogram.Histogram!.Count);
        Assert.Equal(new DateTime(2026, 10, 29, 7, 0, 0, DateTimeKind.Utc), histogram.Origin!.GeneratedAtUtc);
        Assert.True(histogram.Origin.Measured);

        // #87 is E21's bars on the Live values tab, once: no E21 row beside it, and no chart line for either.
        var values = newPage.Audiences.SelectMany(section => section.Values).ToArray();
        Assert.DoesNotContain(values, value => value.Attribute.Property == Histograms.TemperatureProperty);
        var live = values.Where(value => value.Attribute.Change == ChangeRule.Live).ToArray();
        Assert.Equal([AttributeCatalog.TemperatureInformation, Histograms.StateOfChargeProperty], LiveTrends.Histograms(live).Select(chart => chart.Property));
        Assert.DoesNotContain(LiveTrends.ForTab(live, [], rig.Clock.Now.UtcDateTime, _ => string.Empty), tile => tile.Property == AttributeCatalog.TemperatureInformation);
    }

    [Fact]
    public async Task TheLiveValueHistory_ShouldKeepAnOldTypedTemperatureReading_LabelledAsTheOldReading()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var now = rig.Clock.Now.UtcDateTime;
        // A temperature typed before T87, as the change log kept it then.
        await new BatteryPassWeb.Services.ApplicationAuditService(rig.Context).AppendApplicationAuditEventAsync(
            SavePipeline.AuditEventType,
            "team@example.com",
            nameof(SenderKind.Team),
            "form",
            "1 value(s) saved on Pack",
            new MongoDB.Bson.BsonDocument
            {
                ["keys"] = new MongoDB.Bson.BsonArray
                {
                    new MongoDB.Bson.BsonDocument
                    {
                        ["key"] = AttributeCatalog.TemperatureInformation,
                        ["outcome"] = nameof(KeyOutcome.Saved),
                        ["message"] = string.Empty,
                        ["value"] = """{"degreeCelsiusUnit":"°C","celsiusValue":21}""",
                        ["generatedAt"] = now.AddHours(-3).ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                    },
                },
            },
            entityType: "dpp-pack",
            entityId: rig.PackId);
        await BatteryApiTests.Api(rig).WriteLiveValuesAsync(NorthFeed, (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!, BatteryApiTests.Values(("stateOfChargeSoC", 64)), now.AddHours(-1), preview: false);

        var history = await BatteryApiTests.Api(rig).HistoryAsync(Reader.With("team", ReaderRole.Team), rig.PackId, 24);
        var (week, _) = await BatteryApiTests.Api(rig).LatestWeekAsync(Reader.With("team", ReaderRole.Team), rig.PackId, now.AddHours(-1));

        Assert.Equal(["#63", "#87"], history.Select(entry => entry.Attribute.Label));
        var old = history[1];
        Assert.True(old.IsOldTemperatureReading);
        Assert.Equal((TemperatureInformation.OldReadingLabel, "°C"), (old.Name, old.Unit));
        Assert.Equal(now.AddHours(-3), old.MeasuredAtUtc);
        Assert.Contains(week, entry => entry.IsOldTemperatureReading);
        Assert.Equal(("State of Charge (SoC)", "%"), (history[0].Name, history[0].Unit));
        // The week's charts leave the old reading out: it has no line to draw.
        Assert.DoesNotContain(LiveTrends.Charts(week, now, _ => string.Empty), chart => chart.Property == AttributeCatalog.TemperatureInformation);
    }

    [Fact]
    public async Task TheTeam_ShouldRemoveAnOldTypedTemperature_AndNobodyElse()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var removal = new ChangeSet(TargetKind.Pack, rig.PackId, new Dictionary<string, JsonNode?>(), "form", null, [AttributeCatalog.TemperatureInformation]);

        var byFeed = await rig.Pipeline.SaveAsync(NorthFeed, removal with { Source = "feed" });
        var stillThere = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values.ContainsKey(AttributeCatalog.TemperatureInformation);
        var byTeam = await rig.Pipeline.SaveAsync(PublicationTesting.Team, removal);

        Assert.Equal(KeyOutcome.Rejected, Assert.Single(byFeed.Keys).Outcome);
        Assert.True(stillThere);
        Assert.Equal(KeyOutcome.Removed, Assert.Single(byTeam.Keys).Outcome);
        Assert.False((await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values.ContainsKey(AttributeCatalog.TemperatureInformation));
        var passport = (await SigningTesting.Passports(rig.Store).CurrentAsync(rig.PackId))!.Passport;
        Assert.Null(passport["batteryPassportData"]!["performanceAndDurability"]!["temperatureInformation"]); // no times yet: nothing
        var change = await rig.Context.Database!.GetCollection<MongoDB.Bson.BsonDocument>("applicationAuditEvents")
            .Find(MongoDB.Driver.Builders<MongoDB.Bson.BsonDocument>.Filter.Eq("eventType", SavePipeline.AuditEventType))
            .SortByDescending(document => document["createdAt"]).FirstAsync();
        var key = change["metadata"]["keys"][0].AsBsonDocument;
        Assert.Equal((AttributeCatalog.TemperatureInformation, nameof(KeyOutcome.Removed)), (key["key"].AsString, key["outcome"].AsString));
        Assert.Contains("celsiusValue", key["previous"].AsString, StringComparison.Ordinal);

        // Writing stays refused, for the team too.
        var typed = await rig.Pipeline.SaveAsync(PublicationTesting.Team, new ChangeSet(TargetKind.Pack, rig.PackId, BatteryApiTests.Values(("temperatureInformation", 19)), "form"));
        Assert.Equal(KeyOutcome.Rejected, Assert.Single(typed.Keys).Outcome);
    }

    [Fact]
    public async Task TheBatterysPage_ShouldLetTheTeamRemoveAnOldTypedTemperature()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var controller = BatteriesControllerTests.Controller(rig, new Dictionary<string, string>());

        var result = await controller.RemoveOldTemperature(rig.PackId, rig.Pipeline, CancellationToken.None);

        Assert.Equal($"{BatteryPages.BatteryHref(rig.PackId)}#live", Assert.IsType<Microsoft.AspNetCore.Mvc.RedirectResult>(result).Url);
        Assert.Equal(BatteriesController.OldTemperatureRemoved, controller.TempData[BatteriesController.CardStatusKey]);
        Assert.False((await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values.ContainsKey(AttributeCatalog.TemperatureInformation));
    }

    private static bool SignedPartHolds(PublishedPassport passport) =>
        new BatteryPassWeb.Dpp.Signing.PassportSigner(SigningTesting.Keys).Check(PassportStaticCore.Extract(passport.Passport), passport.Version.Proof).Holds;

    private static async Task SaveHistogramAsync(PublicationRig rig, ChangeSender sender)
    {
        var values = new Dictionary<string, JsonNode?>(StringComparer.Ordinal)
        {
            [Histograms.TemperatureProperty] = HistogramsTests.TemperatureSeconds(),
            [Histograms.StateOfChargeProperty] = HistogramsTests.ChargeSeconds(),
        };
        var result = await rig.Pipeline.SaveAsync(sender, new ChangeSet(TargetKind.Pack, rig.PackId, values, "feed", new DateTime(2026, 10, 29, 7, 0, 0, DateTimeKind.Utc)));
        Assert.All(result.Keys, key => Assert.Equal(KeyOutcome.Saved, key.Outcome));
    }

    private static ShownValue Shown(PassportPage page, int number) =>
        page.Audiences.SelectMany(section => section.Values).Single(value => value.Attribute.Number == number);
}
