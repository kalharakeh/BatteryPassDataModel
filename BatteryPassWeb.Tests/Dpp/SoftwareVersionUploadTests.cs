using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Uploads;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package SV1b: the battery system's export names the software it runs (<c>metadata.mappingVersion</c>). An upload
/// compares it with the battery's version and changes nothing: the same number says nothing, another version of the
/// model or an unknown number gets a note in the upload result, and the automatic feed adds a line to the battery's
/// software history (once per number in a row).
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class SoftwareVersionUploadTests(MongoFixture mongo)
{
    private static readonly BmsExportFormat Adapter = new();

    [Theory]
    [InlineData("01.32.07", "01.32.07")]
    [InlineData(" 01.33.00 ", "01.33.00")]
    [InlineData("BMS2_ACO 01.33.00", "01.33.00")]
    public void TheExport_ShouldGiveTheSoftwareItShows(string mappingVersion, string shown)
    {
        var export = BmsExportUploadTests.Export("VPC9-0001");
        export["metadata"]!["mappingVersion"] = mappingVersion;

        Assert.Equal(shown, Assert.Single(Adapter.Read(export).Entries).SoftwareVersion);
    }

    [Fact]
    public async Task TheSameVersion_ShouldSayNothing()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();

        var report = await RunAsync(rig, PublicationTesting.Team, "01.32.07");

        Assert.DoesNotContain(Assert.Single(report.Batteries).Notes!, note => note.Contains("software", StringComparison.Ordinal));
        Assert.DoesNotContain((await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.SoftwareHistory, line => !line.Changed);
    }

    [Fact]
    public async Task AnotherKnownVersion_ShouldChangeNothing_AndSaySoInTheResult()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        await SoftwareVersionChangeTests.InsertVersionAsync(rig, "version-other", "01.33.00", _ => { });

        var report = await RunAsync(rig, PublicationTesting.Team, "01.33.00");

        Assert.Contains("The export shows software 01.33.00; this battery is on 01.32.07. Change it on the battery's page.", Assert.Single(report.Batteries).Notes!);
        var pack = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!;
        Assert.Equal(DppTestSeed.VersionId, pack.SoftwareVersionId);
        Assert.Equal(1, (await rig.Store.GetActiveVersionAsync(rig.PackId))!.Number);
    }

    [Fact]
    public async Task AnUnknownNumber_ShouldChangeNothing_AndSaySoInTheResult()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();

        var report = await RunAsync(rig, PublicationTesting.Team, "09.99.99");

        Assert.Contains($"The export shows software 09.99.99, which isn't a version of model {rig.Seed.Sources.Model.Name}; this battery stays on 01.32.07.", Assert.Single(report.Batteries).Notes!);
        Assert.Equal(DppTestSeed.VersionId, (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.SoftwareVersionId);
    }

    [Fact]
    public async Task TheFeed_ShouldNeverChangeTheVersion_ButAddAHistoryLineOncePerNumber()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        await SoftwareVersionChangeTests.InsertVersionAsync(rig, "version-other", "01.33.00", _ => { });
        var feed = ChangeSender.Feed("north-feed", BatteryTesting.North);

        await RunAsync(rig, feed, "01.33.00");
        await RunAsync(rig, feed, "01.33.00");
        await RunAsync(rig, feed, "01.32.07");

        var pack = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!;
        Assert.Equal(DppTestSeed.VersionId, pack.SoftwareVersionId);
        var line = Assert.Single(pack.SoftwareHistory, line => !line.Changed);
        Assert.Equal(("01.32.07", "01.33.00", "export showed 01.33.00", "north-feed"), (line.From, line.To, line.Note, line.Who));
        Assert.Equal(1, (await rig.Store.GetActiveVersionAsync(rig.PackId))!.Number);
    }

    [Fact]
    public async Task ACheck_ShouldWriteNoHistoryLine()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var feed = ChangeSender.Feed("north-feed", BatteryTesting.North);

        var report = await RunAsync(rig, feed, "01.33.00", preview: true);

        Assert.Contains(Assert.Single(report.Batteries).Notes!, note => note.StartsWith("The export shows software 01.33.00", StringComparison.Ordinal));
        Assert.DoesNotContain((await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.SoftwareHistory, line => !line.Changed);
    }

    private static Task<UploadReport> RunAsync(PublicationRig rig, ChangeSender sender, string mappingVersion, bool preview = false)
    {
        var export = BmsExportUploadTests.Export(UploadServiceTests.Serial(rig));
        export["metadata"]!["mappingVersion"] = mappingVersion;
        return UploadServiceTests.Service(rig).RunAsync(sender, export, "page", "export.json", preview);
    }
}
