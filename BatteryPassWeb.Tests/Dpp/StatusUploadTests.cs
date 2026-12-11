using System.Text;
using System.Text.Json.Nodes;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Uploads;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Status changes by upload (design 8.2, decision 35 Q20–Q25; step 5d): read from the app's format, made through the
/// status change on the battery's page only, shown in the check with the kept values, refused by the API, and the help
/// page's sample files. A repair is no status change (decision 135): an entry's "reason" is refused.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class StatusUploadTests(MongoFixture mongo)
{
    private static readonly NativeUploadFormat Format = new();

    [Theory]
    [InlineData("""{ "batterySerialNumber": "B", "values": { "batteryStatus": "waste" } }""", StatusEvent.Waste, null)]
    [InlineData("""{ "batterySerialNumber": "B", "values": { "batteryStatus": { "batteryStatusValues": "re-used" } } }""", StatusEvent.PlacedOnMarketAgain, null)]
    [InlineData("""{ "batterySerialNumber": "B", "values": { "batteryStatus": "original" } }""", null, "batteryStatus \"original\" can't be set by upload; it takes waste, re-used, remanufactured or repurposed")]
    [InlineData("""{ "batterySerialNumber": "B", "values": { "batteryStatus": "repaired" } }""", null, "batteryStatus \"repaired\" can't be set by upload; it takes waste, re-used, remanufactured or repurposed")]
    [InlineData("""{ "batterySerialNumber": "B", "reason": "repair", "repairDescription": "Fan replaced", "repairDate": "2026-10-30", "values": {} }""", null, NativeUploadFormat.RepairIsNoStatus)]
    [InlineData("""{ "batterySerialNumber": "B", "reason": "repair", "values": { "batteryStatus": "waste" } }""", null, NativeUploadFormat.RepairIsNoStatus)]
    [InlineData("""{ "batterySerialNumber": "B", "reason": "upgrade", "values": { "stateOfChargeSoC": 5 } }""", null, NativeUploadFormat.NoReason)]
    public void TheFormat_ShouldReadAStatusChange_AndRefuseAReason(string entry, StatusEvent? what, string? problem)
    {
        var read = Assert.Single(Format.Read(JsonNode.Parse($$"""{ "format": "dpp-v3-upload/1", "batteries": [ {{entry}} ] }""")!.AsObject()).Entries);

        Assert.Equal(problem, read.Problem);
        Assert.Equal(what, read.Status?.What);
        Assert.DoesNotContain("batteryStatus", read.Values.Keys);
    }

    [Theory]
    [InlineData(StatusEvent.Waste, "waste", "The status becomes waste, with a new version.")]
    [InlineData(StatusEvent.PlacedOnMarketAgain, "re-used", "The status becomes re-used, with a new version. Then name who places the battery on the market again, on this page.")]
    public void TheStatusLine_ShouldSayTheNewStatus(StatusEvent what, string to, string line) =>
        Assert.Equal(line, UploadService.StatusWords(new UploadStatus(what), to, done: false));

    [Fact]
    public async Task AStatusChangeOnTheBatterysPage_ShouldBeCheckedThenSavedThroughTheStatusChange()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var service = UploadServiceTests.Service(rig);
        var file = ReUse(UploadServiceTests.Serial(rig), """ "stateOfChargeSoC": 41, "capacityFade": 7 """);

        var check = await service.CheckBatteryFileAsync(PublicationTesting.Team, rig.PackId, "re-used.json", file);
        var battery = Assert.Single(check.Batteries);

        Assert.Null(check.Problem);
        Assert.Null(battery.Problem);
        Assert.Equal("The status becomes re-used, with a new version. Then name who places the battery on the market again, on this page.", battery.Status);
        Assert.Contains("capacityFade", battery.Sent!.Keys);
        Assert.DoesNotContain("capacityFade", battery.Kept!);
        Assert.Contains("powerFade", battery.Kept!); // left out of the file: the battery's current value (Q8)
        Assert.Single(await rig.Store.ListVersionsAsync(rig.PackId)); // a check changes nothing

        var saved = (await service.SaveCheckedAsync(PublicationTesting.Team, rig.PackId, check.CheckId))!;
        var pack = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!;

        Assert.Equal("The status became re-used, with a new version. Then name who places the battery on the market again, on this page.", Assert.Single(saved.Batteries).Status);
        Assert.Equal("re-used", StatusChangeService.CurrentStatus(pack));
        Assert.Empty(pack.Repairs); // decision 135
        Assert.Equal(7, pack.Values["capacityFade"].Value!["percentageValue"]!.GetValue<int>());
        Assert.Equal(41, pack.Values["stateOfChargeSoC"].Value!["percentageValue"]!.GetValue<int>()); // then the live values (Q22)
        Assert.Equal(2, (await rig.Store.ListVersionsAsync(rig.PackId)).Count);
        Assert.Equal("upload", (await LastAsync(rig, StatusChangeService.ChangedEvent))["source"].AsString);
        var logged = Assert.Single(Assert.Single(await rig.Store.ListUploadsAsync(10)).Batteries);
        Assert.Equal(saved.Batteries[0].Status, logged.Status);
        Assert.True(Assert.Single(logged.Values, value => value.Key == "powerFade").Kept);
    }

    [Fact]
    public async Task ARefusedStatusChange_ShouldSaveNothingOfTheBattery()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var service = UploadServiceTests.Service(rig);

        var check = await service.CheckBatteryFileAsync(PublicationTesting.Team, rig.PackId, "re-used.json", ReUseWithARefusedFade(UploadServiceTests.Serial(rig)));
        var battery = Assert.Single(check.Batteries);

        Assert.Equal((UploadService.Refused, StatusChangeService.ValuesRefused), (battery.Outcome, battery.Problem));
        Assert.Null(battery.Status);
        Assert.Equal(76, (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values["stateOfChargeSoC"].Value!["percentageValue"]!.GetValue<int>());
    }

    [Fact]
    public async Task TheApi_ShouldRefuseABatteryWithAStatusChange()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();

        var report = await UploadServiceTests.Service(rig).RunAsync(PublicationTesting.Team, JsonNode.Parse(Encoding.UTF8.GetString(ReUse(UploadServiceTests.Serial(rig), """ "stateOfChargeSoC": 41 """))), "api", null, preview: false);

        Assert.Equal((UploadService.Refused, UploadService.StatusOnThePage), (Assert.Single(report.Batteries).Outcome, report.Batteries[0].Problem));
        Assert.Equal("original", StatusChangeService.CurrentStatus((await rig.Store.GetAsync<BatteryPack>(rig.PackId))!));
    }

    [Fact]
    public async Task TheCheck_ShouldShowTheStatusLineAndTheKeptValuesInWords()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var check = await UploadServiceTests.Service(rig).CheckBatteryFileAsync(PublicationTesting.Team, rig.PackId, "re-used.json", ReUse(UploadServiceTests.Serial(rig), """ "capacityFade": 7 """));
        var pack = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!;

        var view = (await UploadCheckTests.Pages(rig).CardAsync(pack, "/admin/batteries/x", forTeam: true, check.CheckId, null)).Check!;

        Assert.True(view.WillChange);
        Assert.StartsWith("The status becomes re-used", view.Status, StringComparison.Ordinal);
        Assert.Equal("Will be saved", Assert.Single(view.Values, row => row.Label.StartsWith("#59", StringComparison.Ordinal)).Result);
        var kept = Assert.Single(view.Values, row => row.Label.StartsWith("#69", StringComparison.Ordinal));
        Assert.Equal(("Kept: the battery's current value", string.Empty, true), (kept.Result, kept.InFile, kept.Quiet));
        var card = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Batteries", "_UploadCard.cshtml"));
        Assert.Contains("check.Status is { } status", card, StringComparison.Ordinal);
        Assert.Contains("upload.Status is { } uploadStatus", card, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheCheck_ShouldSayWhyAStatusChangeIsRefused_AndOfferNoSave()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var check = await UploadServiceTests.Service(rig).CheckBatteryFileAsync(PublicationTesting.Team, rig.PackId, "re-used.json", ReUseWithARefusedFade(UploadServiceTests.Serial(rig)));
        var pack = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!;

        var view = (await UploadCheckTests.Pages(rig).CardAsync(pack, "/admin/batteries/x", forTeam: true, check.CheckId, null)).Check!;

        Assert.Equal((false, (string?)null), (view.WillChange, view.Status));
        Assert.Equal(UploadPages.RefusalWords(StatusChangeService.ValuesRefused, new UploadStatus(StatusEvent.PlacedOnMarketAgain)), view.Refusal);
    }

    [Fact]
    public async Task TheCheck_ShouldRefuseAnOldRepairFile_InPlainWords()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();

        var check = await UploadServiceTests.Service(rig).CheckBatteryFileAsync(PublicationTesting.Team, rig.PackId, "repair.json", Repair(UploadServiceTests.Serial(rig)));

        Assert.Equal((NativeUploadFormat.RepairIsNoStatus, (string?)null), (check.Problem, check.CheckId)); // decision 135
    }

    [Fact]
    public async Task TheEarlierUploads_ShouldSayStatusChanged_AndNameABatterySystemSo()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var service = UploadServiceTests.Service(rig);
        var check = await service.CheckBatteryFileAsync(PublicationTesting.Team, rig.PackId, "re-used.json", ReUse(UploadServiceTests.Serial(rig), """ "capacityFade": 7 """));
        await service.SaveCheckedAsync(PublicationTesting.Team, rig.PackId, check.CheckId);
        rig.Clock.Now = rig.Clock.Now.AddMinutes(5);
        var feed = ChangeSender.Feed("api-token:feed-1", BatteryTesting.North);
        await service.RunAsync(feed, JsonNode.Parse(UploadServiceTests.File($$"""{ "batterySerialNumber": "{{UploadServiceTests.Serial(rig)}}", "values": { "stateOfChargeSoC": 40 } }""")), "api", null, preview: false);
        var pack = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!;

        var history = (await UploadCheckTests.Pages(rig).CardAsync(pack, "/admin/batteries/x", forTeam: true, null, null)).History;

        Assert.Equal(("Battery system · upload file", "1 value saved", (string?)null), (history[0].WhoAndWhat, history[0].Result, history[0].Status));
        Assert.Equal("Status changed", history[1].Result);
        Assert.Equal("The status became re-used, with a new version. Then name who places the battery on the market again, on this page.", history[1].Status);
    }

    [Fact]
    public void TheHelpsSamples_ShouldBeForSignedInTeamsAndClusterAdmins_AndReadable()
    {
        var action = typeof(HelpController).GetMethod(nameof(HelpController.Sample))!;
        var controller = new HelpController(null!);
        var clock = new MutableTimeProvider(DppStoreTesting.Now);

        var upload = Assert.IsType<FileContentResult>(controller.Sample(UploadSamples.UploadFileName, clock));
        var export = Assert.IsType<FileContentResult>(controller.Sample(UploadSamples.ExportFileName, clock));

        Assert.Equal("ClusterAdminOrAdmin", Assert.Single(action.GetCustomAttributes(typeof(AuthorizeAttribute), false).Cast<AuthorizeAttribute>()).Policy);
        Assert.Empty(action.GetCustomAttributes(typeof(AllowAnonymousAttribute), false));
        Assert.IsType<NotFoundResult>(controller.Sample("other.json", clock));
        var entry = Assert.Single(Format.Read(JsonNode.Parse(upload.FileContents)!.AsObject()).Entries);
        Assert.Equal((UploadSamples.Serial, (string?)null, (UploadStatus?)null), (entry.NamedAs, entry.Problem, entry.Status)); // live values only (decision 135)
        Assert.Contains("stateOfChargeSoC", entry.Values.Keys);
        var exported = Assert.Single(new BmsExportFormat().Read(JsonNode.Parse(export.FileContents)!.AsObject()).Entries);
        Assert.Equal((UploadSamples.Serial, 7, "74"), (exported.NamedAs, exported.Modules!.Count, exported.Values["stateOfChargeSoC"]!.ToJsonString()));
        var guide = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Help", "Guide.cshtml"));
        Assert.Contains("/help/samples/@BatteryPassWeb.Dpp.Uploads.UploadSamples.UploadFileName", guide, StringComparison.Ordinal);
        Assert.Contains("/help/samples/@BatteryPassWeb.Dpp.Uploads.UploadSamples.ExportFileName", guide, StringComparison.Ordinal);
        var api = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Help", "Index.cshtml"));
        Assert.Contains("@BatteryPassWeb.Dpp.Uploads.UploadService.StatusOnThePage", api, StringComparison.Ordinal); // decision (d)
    }

    /// <summary>An entry that asks for "re-used" (prepared for re-use and placed on the market again), with the given values.</summary>
    private static byte[] ReUse(string serial, string values) => Encoding.UTF8.GetBytes(UploadServiceTests.File(
        $$"""{ "batterySerialNumber": "{{serial}}", "values": { "batteryStatus": "re-used", {{values}} } }"""));

    private static byte[] ReUseWithARefusedFade(string serial) => ReUse(serial, """ "stateOfChargeSoC": 41, "capacityFade": 140 """);

    /// <summary>An entry as a repair was sent before decision 135.</summary>
    private static byte[] Repair(string serial) => Encoding.UTF8.GetBytes(UploadServiceTests.File(
        $$"""{ "batterySerialNumber": "{{serial}}", "reason": "repair", "repairDescription": "Cell module 2 replaced.", "values": { "stateOfChargeSoC": 41 } }"""));

    private static async Task<BsonDocument> LastAsync(PublicationRig rig, string eventType) =>
        await rig.Context.Database!.GetCollection<BsonDocument>("applicationAuditEvents")
            .Find(Builders<BsonDocument>.Filter.Eq("eventType", eventType))
            .Sort(Builders<BsonDocument>.Sort.Descending("_id"))
            .FirstAsync();
}
