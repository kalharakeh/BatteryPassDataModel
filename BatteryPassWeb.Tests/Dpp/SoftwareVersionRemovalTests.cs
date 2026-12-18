using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>Package SV1a: a software version that batteries run can't be removed; one that none runs can.</summary>
[Collection(MongoCollection.Name)]
public sealed class SoftwareVersionRemovalTests(MongoFixture mongo)
{
    private const string Who = "team@example.com";

    [Fact]
    public async Task AVersionABatteryRuns_ShouldNotBeRemoved_SayingHowManyRunIt()
    {
        var rig = await PublicationTesting.RigAsync(mongo);

        var (removed, problem, _) = await PageTesting.Pages(rig).RemoveAsync(Who, RecordKind.Version, DppTestSeed.VersionId);

        Assert.False(removed);
        Assert.Contains("1 battery runs it", problem, StringComparison.Ordinal);
        Assert.NotNull(await rig.Store.GetAsync<SoftwareVersion>(DppTestSeed.VersionId));
    }

    [Fact]
    public async Task AVersionNoBatteryRuns_ShouldBeRemoved()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await SoftwareVersionChangeTests.InsertVersionAsync(rig, "version-unused", "01.33.00", _ => { });

        var (removed, problem, name) = await PageTesting.Pages(rig).RemoveAsync(Who, RecordKind.Version, "version-unused");

        Assert.True(removed, problem);
        Assert.Equal("01.33.00", name);
        Assert.Null(await rig.Store.GetAsync<SoftwareVersion>("version-unused"));
        Assert.NotNull(await rig.Store.GetAsync<SoftwareVersion>(DppTestSeed.VersionId));
    }
}
