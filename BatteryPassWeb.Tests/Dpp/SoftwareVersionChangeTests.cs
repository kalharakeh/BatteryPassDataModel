using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;
using BatteryPassWeb.Services;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package SV1b: a battery runs one software version of its model. Publishing needs one; a version's edit reaches the
/// published batteries that run it, and only those; a battery's change of version reaches that battery, and between two
/// versions with identical values it makes no new passport version, only a line in its software history.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class SoftwareVersionChangeTests(MongoFixture mongo)
{
    private const string Other = "version-other";

    [Fact]
    public async Task ABatteryWithoutAVersion_ShouldNotPublish_NamingTheMissingVersion()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await rig.Store.SetSoftwareVersionAsync(rig.PackId, DppTestSeed.VersionId, "no-such-version", Line("test"));

        var result = await rig.Publication.PublishAsync(PublicationTesting.Team, rig.PackId);

        Assert.Null(result.Version);
        Assert.Contains(PublicationService.NoSoftwareVersion, result.Report!.Blocking);
        Assert.Empty(await rig.Store.ListVersionsAsync(rig.PackId));
    }

    [Fact]
    public async Task AVersionsEdit_ShouldReachItsOwnPublishedBatteries_AndNoOther()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        await InsertVersionAsync(rig, Other, "01.33.00", _ => { });
        var second = await PublishedSecondPackAsync(rig, "VPC8C05-9001", Other);

        var saved = await rig.Pipeline.SaveAsync(PublicationTesting.Team, new ChangeSet(TargetKind.Version, Other, new Dictionary<string, JsonNode?> { ["ratedCapacity"] = Capacity(321) }, "form"));

        Assert.True(saved.Saved);
        Assert.Equal(2, (await rig.Store.GetActiveVersionAsync(second))!.Number);
        Assert.Equal(1, (await rig.Store.GetActiveVersionAsync(rig.PackId))!.Number);
    }

    [Fact]
    public async Task ChangingToAVersionWithTheSameValues_ShouldMakeNoNewPassportVersion_OnlyAHistoryLine()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        await InsertVersionAsync(rig, Other, "01.33.00", _ => { });

        var result = await Service(rig).ChangeAsync(PublicationTesting.Team, rig.PackId, Other);

        Assert.Null(result.Problem);
        var pack = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!;
        Assert.Equal(Other, pack.SoftwareVersionId);
        Assert.Equal(1, (await rig.Store.GetActiveVersionAsync(rig.PackId))!.Number);
        Assert.Single(await rig.Store.ListVersionsAsync(rig.PackId));
        Assert.Null(await rig.Publication.WaitingAsync(rig.PackId));
        var line = pack.SoftwareHistory[^1];
        Assert.Equal(("01.32.07", "01.33.00", true, "team@example.com"), (line.From, line.To, line.Changed, line.Who));
    }

    [Fact]
    public async Task ChangingToAVersionWithOtherValues_ShouldPublishANewVersion_KeepingTheBatterysOwnRestatedValues()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        await InsertVersionAsync(rig, Other, "01.33.00", values =>
        {
            values["ratedCapacity"] = Stored(Capacity(321));
            values["capacityFade"] = Stored(JsonNode.Parse("""{"percentageValue":42,"percentUnit":"%"}""")!);
        });
        var ownFade = rig.Seed.Sources.Pack.Values["capacityFade"].Value.ToJsonString();

        var result = await Service(rig).ChangeAsync(PublicationTesting.Team, rig.PackId, Other);

        Assert.Null(result.Problem);
        var active = (await rig.Store.GetActiveVersionAsync(rig.PackId))!;
        Assert.Equal(2, active.Number);
        var sources = (await rig.Store.LoadSourcesAsync(rig.PackId))!;
        Assert.Equal("321", SourceValues.Of("ratedCapacity", sources)!.Value["amperehourMiliamperehourValue"]!.ToJsonString());
        Assert.Equal(ownFade, SourceValues.Of("capacityFade", sources)!.Value.ToJsonString()); // decision 9: the battery's own re-stated value stays
    }

    [Fact]
    public async Task AVersionOfAnotherModel_ShouldBeRefused()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        await rig.Store.InsertAsync(new SoftwareVersion { Id = Other, ModelId = "model-other", Number = "01.33.00", CreatedAtUtc = DppStoreTesting.Now.UtcDateTime });

        var result = await Service(rig).ChangeAsync(PublicationTesting.Team, rig.PackId, Other);

        Assert.Equal(PackCreationService.NotTheModelsVersion(rig.Seed.Sources.Model.Name), result.Problem);
        Assert.Equal(DppTestSeed.VersionId, (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.SoftwareVersionId);
    }

    [Fact]
    public async Task OnlyTheTeam_ShouldChangeABatterysVersion_InSV1()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        await InsertVersionAsync(rig, Other, "01.33.00", _ => { });

        var result = await Service(rig).ChangeAsync(ChangeSender.ClusterAdmin("admin@example.com", "cluster-test"), rig.PackId, Other);

        Assert.Equal(SoftwareVersionService.OnlyTheTeam, result.Problem);
        Assert.Equal(DppTestSeed.VersionId, (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.SoftwareVersionId);
    }

    internal static SoftwareVersionService Service(PublicationRig rig) =>
        new(rig.Store, TestDemo.For(rig), rig.Publication, new ApplicationAuditService(rig.Context), rig.Clock);

    /// <summary>A second version of the seed's model, holding a copy of the seed version's values, changed by <paramref name="change"/>.</summary>
    internal static async Task InsertVersionAsync(PublicationRig rig, string id, string number, Action<Dictionary<string, AttributeValue>> change)
    {
        var values = rig.Seed.Sources.Version!.Values.ToDictionary(pair => pair.Key, pair => Stored(pair.Value.Value.DeepClone()), StringComparer.Ordinal);
        change(values);
        await rig.Store.InsertAsync(new SoftwareVersion { Id = id, ModelId = rig.Seed.Sources.Model.Id, Number = number, Values = values, CreatedAtUtc = DppStoreTesting.Now.UtcDateTime });
    }

    /// <summary>A second battery like the seed's, running <paramref name="versionId"/>, published once; its ID.</summary>
    internal static async Task<string> PublishedSecondPackAsync(PublicationRig rig, string serialNumber, string versionId)
    {
        var seed = rig.Seed.Sources.Pack;
        var pack = new BatteryPack
        {
            Id = $"pack-{serialNumber}",
            BatchId = seed.BatchId,
            OperatorId = seed.OperatorId,
            ClusterId = seed.ClusterId,
            SoftwareVersionId = versionId,
            Values = seed.Values.ToDictionary(pair => pair.Key, pair => Stored(pair.Value.Value.DeepClone()), StringComparer.Ordinal),
        };
        pack.Values["batterySerialNumber"] = Stored(JsonValue.Create(serialNumber));
        pack.Values["uniqueProductIdentifier"] = Stored(JsonValue.Create($"urn:test:battery:{serialNumber}"));
        await rig.Store.InsertAsync(pack);
        var published = await rig.Publication.PublishAsync(PublicationTesting.Team, pack.Id);
        Assert.True(published.Version is not null, string.Join(" | ", published.Report?.Blocking ?? [published.Problem ?? string.Empty]));
        return pack.Id;
    }

    private static JsonNode Capacity(int ampereHours) => JsonNode.Parse($$"""{"amperehourMiliamperehourValue":{{ampereHours}},"ampereHourMiliamperehourUnit":"Ah"}""")!;

    private static AttributeValue Stored(JsonNode value) => new() { Value = value, GeneratedAtUtc = DppTestSeed.GeneratedAtUtc, Source = "seed" };

    private static SoftwareChange Line(string note) => new() { AtUtc = DppStoreTesting.Now.UtcDateTime, To = "x", Changed = true, Who = "test", WhoAs = "system", Note = note };
}
