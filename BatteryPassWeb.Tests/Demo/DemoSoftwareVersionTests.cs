using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Demo;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Demo;

/// <summary>
/// Package SV1a: each demo model runs one software version, 01.32.07, marked as demo data, which holds its Performance
/// and durability values; every demo battery runs it, and clearing the demo data removes it.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class DemoSoftwareVersionTests(MongoFixture mongo)
{
    [Fact]
    public async Task TheDemoSeed_ShouldGiveEachModelVersion013207_AndEachBatteryIt()
    {
        using var rig = await DemoRig.StartAsync(mongo);
        await rig.Demo.SeedAsync(DemoRig.Who);

        var models = await rig.Store.ListAsync<BatteryModel>();
        var versions = await rig.Store.ListAsync<SoftwareVersion>();
        var packs = await rig.Store.ListAsync<BatteryPack>();

        Assert.NotEmpty(models);
        Assert.Equal(models.Select(model => model.Id).Order(), versions.Select(version => version.ModelId).Order());
        Assert.All(versions, version => Assert.Equal((DemoDataService.DemoSoftwareVersion, true), (version.Number, version.IsDemo)));
        Assert.All(versions, version => Assert.True(version.Values.ContainsKey("ratedCapacity")));
        Assert.All(models, model => Assert.DoesNotContain(model.Values.Keys, key => SourceValues.VersionAttributes.Any(attribute => attribute.Property == key)));
        Assert.All(packs, pack => Assert.Contains(versions, version => version.Id == pack.SoftwareVersionId));
        foreach (var pack in packs)
        {
            var sources = (await rig.Store.LoadSourcesAsync(pack.Id))!;
            Assert.Equal(sources.Model.Id, sources.Version?.ModelId);
        }
    }

    [Fact]
    public async Task ClearingTheDemo_ShouldRemoveItsVersions()
    {
        using var rig = await DemoRig.StartAsync(mongo);
        await rig.Demo.SeedAsync(DemoRig.Who);

        var result = await rig.Demo.ClearAsync(DemoRig.Who);

        Assert.Empty(await rig.Store.ListAsync<SoftwareVersion>());
        Assert.Contains(result.Done, line => line.EndsWith("software versions removed", StringComparison.Ordinal));
    }
}
