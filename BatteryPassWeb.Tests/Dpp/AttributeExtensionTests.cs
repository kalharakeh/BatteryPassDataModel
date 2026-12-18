using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Api;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Schemas;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Decision 120 (package ET): the four extreme-temperature times of decision 28 (E1–E4) are no longer kept. They aren't
/// in the regulation's passport list nor in the EU format. A form, feed, call or file that still sends them saves the
/// rest, with a note; values stored before stay in the database, unread; the export reader no longer fills them.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class AttributeExtensionTests(MongoFixture mongo)
{
    private static readonly OfficialSchemas Schemas = OfficialSchemas.Load();

    private static readonly string[] FourTimes =
    [
        "timeSpentInExtremeTemperaturesAboveBoundary", "timeSpentInExtremeTemperaturesBelowBoundary",
        "timeSpentChargingDuringExtremeTemperaturesAboveBoundary", "timeSpentChargingDuringExtremeTemperaturesBelowBoundary",
    ];

    [Fact]
    public void TheFourTimes_ShouldBeGoneFromTheCatalogue_AndTheExtensionsStartAtE5()
    {
        Assert.Equal(FourTimes.Order(), AttributeCatalog.RetiredTemperatureTimes.Order());
        Assert.All(FourTimes, property => Assert.Null(AttributeCatalog.FindByProperty(property)));
        Assert.DoesNotContain(AttributeCatalog.All, attribute => attribute.Label is "E1" or "E2" or "E3" or "E4");
        Assert.Equal("E5", AttributeCatalog.Extensions[0].Label);
        Assert.Equal(73, AttributeCatalog.FileAttributes.Count);
        Assert.Equal(AttributeCatalog.FileAttributes.Concat(AttributeCatalog.Extensions), AttributeCatalog.All);
        Assert.DoesNotContain(PassportStaticCore.NotSigned, attribute => FourTimes.Contains(attribute.Property));
        Assert.DoesNotContain(BatteryApi.LiveSet, attribute => FourTimes.Contains(attribute.Property));
    }

    [Fact]
    public void TheFourTimes_ShouldStillNotBeInTheOfficialSchema()
    {
        var section = AttributeCatalog.ByNumber(87).Section;

        Assert.All(FourTimes, property => Assert.Null(Schemas.FindProperty(section, property)));
    }

    [Fact]
    public async Task AFormSendingThem_ShouldSaveTheRest_AndSayTheTimesAreNoLongerKept()
    {
        var rig = await PublicationTesting.RigAsync(mongo);

        var result = await rig.Pipeline.SaveAsync(PublicationTesting.Team, new ChangeSet(
            TargetKind.Pack,
            rig.PackId,
            new Dictionary<string, JsonNode?>
            {
                ["stateOfChargeSoC"] = JsonValue.Create(66),
                [FourTimes[0]] = JsonValue.Create(120),
                [FourTimes[2]] = JsonValue.Create(0),
            },
            "form"));

        Assert.True(result.Saved, string.Join("; ", result.Keys.Select(key => key.Message)));
        Assert.Equal(
            [("stateOfChargeSoC", KeyOutcome.Saved), (FourTimes[0], KeyOutcome.Ignored), (FourTimes[2], KeyOutcome.Ignored)],
            result.Keys.Select(key => (key.Key, key.Outcome)));
        Assert.All(result.Keys.Skip(1), key => Assert.Equal(AttributeCatalog.RetiredTemperatureTimesNote, key.Message));
        var stored = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values;
        Assert.DoesNotContain(stored.Keys, key => FourTimes.Contains(key));
    }

    [Fact]
    public async Task TimesStoredBefore_ShouldStayInTheDatabase_ButNoPassportCarriesThem()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await rig.Store.SetValuesAsync<BatteryPack>(rig.PackId, new Dictionary<string, AttributeValue>
        {
            [FourTimes[0]] = new() { Value = JsonValue.Create(120), GeneratedAtUtc = new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc), Source = "feed", Who = "bms-feed" },
        }, []);

        var publication = await rig.Publication.PublishAsync(PublicationTesting.Team, rig.PackId);
        var passport = (await SigningTesting.Passports(rig.Store).CurrentAsync(rig.PackId))!.Passport;

        Assert.Null(publication.Problem);
        Assert.DoesNotContain(publication.Report!.Warnings, warning => warning.StartsWith('E'));
        Assert.DoesNotContain("timeSpent", passport.ToJsonString(), StringComparison.Ordinal);
        Assert.Empty(Schemas.CheckPassport(passport, feb2027Variant: false));
        Assert.Equal(120, (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values[FourTimes[0]].Value.GetValue<int>()); // nothing deleted
    }

    [Fact]
    public async Task ABatterySystemStillFeedingThem_ShouldHaveTheRestSaved_WithTheNote()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var pack = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!;

        var fed = await BatteryApiTests.Api(rig).WriteLiveValuesAsync(
            ChangeSender.Feed("api-token:north", BatteryTesting.North), pack, BatteryApiTests.Values(("stateOfChargeSoC", 58), (FourTimes[1], 30)), null, preview: false);

        Assert.True(fed.Saved);
        Assert.Equal([$"stateOfChargeSoC:{KeyOutcome.Saved}", $"{FourTimes[1]}:{KeyOutcome.Ignored}"], fed.Keys.Select(key => $"{key.Key}:{key.Outcome}"));
        Assert.Equal(AttributeCatalog.RetiredTemperatureTimesNote, fed.Keys[1].Message);
    }

    [Fact]
    public async Task TimesSavedBefore_ShouldLeaveEveryPageAndTheHistoryWorking_WithoutThem()
    {
        // A battery as the live database holds it: E1–E4 stored, and the change log naming them as saved (decision 28).
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var now = rig.Clock.Now.UtcDateTime;
        await rig.Store.SetValuesAsync<BatteryPack>(rig.PackId, FourTimes.ToDictionary(
            property => property,
            property => new AttributeValue { Value = JsonValue.Create(60), GeneratedAtUtc = now.AddHours(-2), Source = "feed", Who = "bms-feed" },
            StringComparer.Ordinal), []);
        await new BatteryPassWeb.Services.ApplicationAuditService(rig.Context).AppendApplicationAuditEventAsync(
            SavePipeline.AuditEventType,
            "bms-feed",
            nameof(SenderKind.BatterySystemFeed),
            "feed",
            "4 value(s) saved on Pack",
            new MongoDB.Bson.BsonDocument
            {
                ["keys"] = new MongoDB.Bson.BsonArray(FourTimes.Select(property => new MongoDB.Bson.BsonDocument
                {
                    ["key"] = property,
                    ["outcome"] = nameof(KeyOutcome.Saved),
                    ["message"] = string.Empty,
                    ["value"] = "60",
                    ["generatedAt"] = now.AddHours(-2).ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                })),
            },
            entityType: "dpp-pack",
            entityId: rig.PackId);
        await BatteryApiTests.Api(rig).WriteLiveValuesAsync(
            ChangeSender.Feed("api-token:north", BatteryTesting.North), (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!, BatteryApiTests.Values(("stateOfChargeSoC", 64)), now.AddHours(-1), preview: false);
        var team = BatteryPassWeb.Dpp.Access.Reader.With("team@example.com", BatteryPassWeb.Dpp.Access.ReaderRole.Team);

        var history = await BatteryApiTests.Api(rig).HistoryAsync(team, rig.PackId, 24);
        var (week, _) = await BatteryApiTests.Api(rig).LatestWeekAsync(team, rig.PackId, now.AddHours(-1));
        var detail = await PassportPagesTests.Pages(rig).DetailAsync(team, PassportPagesTests.Identifier(rig));
        var teamPage = await BatteryTesting.Pages(rig).BatteryAsync(rig.PackId);
        var clusterPage = await ClusterBatteryPagesTests.Pages(rig).BatteryAsync(ChangeSender.ClusterAdmin("north-admin@example.com", BatteryTesting.North), rig.PackId);

        Assert.Equal(["#63"], history.Select(entry => entry.Attribute.Label));
        Assert.Equal(["#63"], week.Select(entry => entry.Attribute.Label));
        Assert.NotNull(detail);
        Assert.DoesNotContain(detail.Audiences.SelectMany(section => section.Values), value => FourTimes.Contains(value.Attribute.Property));
        Assert.NotNull(teamPage);
        Assert.NotNull(clusterPage);
        Assert.DoesNotContain(clusterPage.Live.Sections.SelectMany(section => section.Fields), field => FourTimes.Contains(field.Attribute.Property));
    }

    [Fact]
    public void AStoredValue_ShouldBeLeftOutOfTheAssembledPassport()
    {
        var seed = DppTestSeed.Load();
        foreach (var property in FourTimes)
        {
            seed.Sources.Pack.Values[property] = DppStoreTesting.Value(JsonValue.Create(3600));
        }

        var passport = PassportAssembler.Assemble(seed.Sources, seed.Header);
        var composed = PassportStaticCore.Compose(PassportStaticCore.Extract(passport), "active", DateTime.UtcNow, seed.Sources.Pack.Values);

        Assert.DoesNotContain("timeSpent", passport.ToJsonString(), StringComparison.Ordinal);
        Assert.DoesNotContain("timeSpent", composed.ToJsonString(), StringComparison.Ordinal);
    }
}
