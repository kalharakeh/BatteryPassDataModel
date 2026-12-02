using System.Text;
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Uploads;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// The owner's decision of 2 Dec 2026 (package ME): the real battery-system exports carry no production date (the
/// all-zeros array), so a battery made from one couldn't publish until #17 was typed. When the export has no believable
/// production date, #17 takes the month of the export's own date (<c>metadata.exportedAt</c>, UTC), if that month is
/// believable itself. A believable production date still wins, a date typed on "Create battery" wins over both, and only
/// a draft without #17 is filled.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class ExportMonthManufacturingDateTests(MongoFixture mongo)
{
    private const string Serial = "VPC9-0300";
    private const string RealExportedAt = "2026-11-18T12:37:19.575Z";
    private static readonly BmsExportFormat Adapter = new();

    [Fact]
    public void TheRealExportsShape_ShouldTakeTheExportsMonth_WhenItsProductionDateIsAllZeros()
    {
        var entry = Assert.Single(Adapter.Read(ZeroDateExport(Serial)).Entries);

        Assert.Equal("2026-11", entry.Values["manufacturingDate"]!.GetValue<string>());
        Assert.Equal(["manufacturingDate"], entry.FillOnly);
        Assert.Equal(BmsExportFormat.ManufacturingDateFromExport("2026-11"), entry.Derived!["manufacturingDate"].Used);
        Assert.Null(entry.Derived["manufacturingDate"].Unused); // nothing to say when the battery keeps its own date
        Assert.DoesNotContain(entry.Notes!, note => note.Contains("production date", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("2026-09", "2026-09", false)] // believable: the export's production date wins
    [InlineData("2015-01", "2015-01", false)]
    [InlineData("2026-11", "2026-11", false)] // the export's own month is believable
    [InlineData("2000-01", "2026-11", true)] // the placeholder of 11 Nov
    [InlineData("2014-12", "2026-11", true)]
    [InlineData("2026-12", "2026-11", true)] // after the export
    [InlineData("26-09", "2026-11", true)] // not yyyy-MM
    public void TheExportsMonth_ShouldFillTheManufacturingDate_OnlyWhenTheProductionDateIsntBelievable(string produced, string expected, bool fromExport)
    {
        var export = ExportProductionDateTests.RealShape(Serial, produced);
        export["metadata"]!["exportedAt"] = RealExportedAt;

        var entry = Assert.Single(Adapter.Read(export).Entries);

        Assert.Equal(expected, entry.Values["manufacturingDate"]!.GetValue<string>());
        Assert.Equal(fromExport, entry.Derived?.ContainsKey("manufacturingDate") == true);
        Assert.DoesNotContain(entry.Notes!, note => note.Contains("can't be right", StringComparison.Ordinal));
        if (fromExport && produced != "26-09")
        {
            // Kept for a battery that can't take the export's month, as before.
            Assert.Equal(BmsExportFormat.ProductionDateCantBeRight(produced), entry.Derived!["manufacturingDate"].Unused);
        }
    }

    [Fact]
    public void AnExportWithoutADate_ShouldLeaveTheManufacturingDateEmpty()
    {
        var export = ZeroDateExport(Serial);
        export["metadata"]!.AsObject().Remove("exportedAt");

        var entry = Assert.Single(Adapter.Read(export).Entries);

        Assert.False(entry.Values.ContainsKey("manufacturingDate"));
        Assert.Null(entry.Derived);
    }

    [Theory]
    [InlineData("2099-01-01T00:00:00Z")] // in the future
    [InlineData("2014-12-31T23:59:59Z")] // before 2015-01
    public void AnExportDatedOutsideTheBelievableMonths_ShouldFillNothing(string exportedAt)
    {
        var export = ZeroDateExport(Serial);
        export["metadata"]!["exportedAt"] = exportedAt;

        var entry = Assert.Single(Adapter.Read(export).Entries);

        Assert.False(entry.Values.ContainsKey("manufacturingDate"));
        Assert.Null(entry.Derived);
    }

    [Fact]
    public void AnExportDatedWithAnOffset_ShouldGiveItsMonthInUtc()
    {
        var export = ZeroDateExport(Serial);
        export["metadata"]!["exportedAt"] = "2026-11-01T00:30:00+01:00"; // 31 Oct 23:30 UTC

        var entry = Assert.Single(Adapter.Read(export).Entries);

        Assert.Equal("2026-10", entry.Values["manufacturingDate"]!.GetValue<string>());
    }

    [Fact]
    public void ACantBeRightProductionDate_WithoutAnExportDate_ShouldStillSaySo()
    {
        var export = ExportProductionDateTests.RealShape(Serial, "2000-01");
        export["metadata"]!.AsObject().Remove("exportedAt");

        var entry = Assert.Single(Adapter.Read(export).Entries);

        Assert.False(entry.Values.ContainsKey("manufacturingDate"));
        Assert.Contains(BmsExportFormat.ProductionDateCantBeRight("2000-01"), entry.Notes!);
    }

    [Fact]
    public async Task ADraftWithoutADate_ShouldTakeTheExportsMonth_AndSaySo()
    {
        var rig = AfterTheRealExports(await PublicationTesting.RigAsync(mongo).WithClustersAsync());
        await rig.Store.SetValuesAsync<BatteryPack>(rig.PackId, new Dictionary<string, BatteryPassWeb.Dpp.Values.AttributeValue>(), ["manufacturingDate"]);

        var report = await Run(rig, PublicationTesting.Team, ZeroDateExport(UploadServiceTests.Serial(rig)));

        var battery = Assert.Single(report.Batteries);
        Assert.Equal(KeyOutcome.Saved, Assert.Single(battery.Values, value => value.Key == "manufacturingDate").Outcome);
        Assert.Contains(BmsExportFormat.ManufacturingDateFromExport("2026-11"), battery.Notes!);
        Assert.DoesNotContain(BmsExportUploadTests.DateNotUsed, battery.Notes!);
        Assert.Equal("2026-11", (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values["manufacturingDate"].Value!.GetValue<string>());
    }

    [Fact]
    public async Task ADraftWithADate_ShouldKeepIt_WithoutANewNote()
    {
        var rig = AfterTheRealExports(await PublicationTesting.RigAsync(mongo).WithClustersAsync());
        var before = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values["manufacturingDate"].Value!.GetValue<string>();

        var report = await Run(rig, PublicationTesting.Team, ZeroDateExport(UploadServiceTests.Serial(rig)));

        var battery = Assert.Single(report.Batteries);
        Assert.DoesNotContain(battery.Values, value => value.Key == "manufacturingDate");
        NoDateNotes(battery.Notes!); // as before: the export states no date, so nothing is "not used"
        Assert.Equal(before, (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values["manufacturingDate"].Value!.GetValue<string>());
    }

    [Fact]
    public async Task APublishedBattery_ShouldNeverTakeTheExportsMonth()
    {
        var rig = AfterTheRealExports(await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync());
        var feed = ChangeSender.Feed("north-feed", BatteryTesting.North);
        var before = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values["manufacturingDate"].Value!.GetValue<string>();

        var withDate = await Run(rig, feed, ZeroDateExport(UploadServiceTests.Serial(rig)));
        Assert.DoesNotContain(Assert.Single(withDate.Batteries).Values, value => value.Key == "manufacturingDate");
        NoDateNotes(Assert.Single(withDate.Batteries).Notes!);
        Assert.Equal(before, (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values["manufacturingDate"].Value!.GetValue<string>());

        await rig.Store.SetValuesAsync<BatteryPack>(rig.PackId, new Dictionary<string, BatteryPassWeb.Dpp.Values.AttributeValue>(), ["manufacturingDate"]);
        var placeholder = ExportProductionDateTests.RealShape(UploadServiceTests.Serial(rig), "2000-01");
        placeholder["metadata"]!["exportedAt"] = RealExportedAt;
        var withoutDate = await Run(rig, PublicationTesting.Team, placeholder, preview: true);

        var battery = Assert.Single(withoutDate.Batteries);
        Assert.DoesNotContain(battery.Values, value => value.Key == "manufacturingDate");
        Assert.Contains(BmsExportFormat.ProductionDateCantBeRight("2000-01"), battery.Notes!); // as before
        Assert.DoesNotContain(BmsExportUploadTests.DateNotUsed, battery.Notes!);
    }

    [Fact]
    public async Task TheNewBatteryPage_ShouldTakeTheExportsMonth_AndSayWhichMonth()
    {
        var rig = AfterTheRealExports(await PublicationTesting.RigAsync(mongo).WithClustersAsync());
        var (controller, packId) = await CreateAsync(rig, typedDate: null);

        var status = Assert.IsType<string>(controller.TempData[BatteryPassWeb.Controllers.ProductDataController.StatusKey]);
        Assert.StartsWith("Draft battery created with its export's readings.", status, StringComparison.Ordinal);
        Assert.Contains("The manufacturing date was taken from the export's date, 2026-11, as the export has no production date that can be used; correct it on the battery's page before publishing if it's wrong.", status, StringComparison.Ordinal);
        Assert.EndsWith("Type its temperature: the export has none yet.", status, StringComparison.Ordinal);
        Assert.Equal("2026-11", (await rig.Store.GetAsync<BatteryPack>(packId))!.Values["manufacturingDate"].Value!.GetValue<string>());
        Assert.DoesNotContain((await rig.Publication.CheckAsync(packId))!.Blocking, item => item.StartsWith("#17 ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ADateTypedOnTheNewBatteryPage_ShouldWinOverTheExport()
    {
        var rig = AfterTheRealExports(await PublicationTesting.RigAsync(mongo).WithClustersAsync());
        var (controller, packId) = await CreateAsync(rig, typedDate: "2026-10");

        var status = Assert.IsType<string>(controller.TempData[BatteryPassWeb.Controllers.ProductDataController.StatusKey]);
        Assert.True(status.StartsWith("Draft battery created with its export's readings.", StringComparison.Ordinal), status);
        Assert.DoesNotContain("manufacturing date", status, StringComparison.Ordinal);
        Assert.Equal("2026-10", (await rig.Store.GetAsync<BatteryPack>(packId))!.Values["manufacturingDate"].Value!.GetValue<string>());
    }

    [Fact]
    public async Task ADateTypedOnTheNewBatteryPage_ShouldWinOverABelievableProductionDateToo()
    {
        var rig = AfterTheRealExports(await PublicationTesting.RigAsync(mongo).WithClustersAsync());
        var export = ExportProductionDateTests.RealShape(Serial, "2026-09");
        export["metadata"]!["exportedAt"] = RealExportedAt;
        var (_, packId) = await CreateAsync(rig, typedDate: "2026-10", export);

        Assert.Equal("2026-10", (await rig.Store.GetAsync<BatteryPack>(packId))!.Values["manufacturingDate"].Value!.GetValue<string>());
    }

    /// <summary>The shape of the owner's real exports of 18 Nov 2026 (made-up identifiers): the all-zeros production date.</summary>
    internal static JsonObject ZeroDateExport(string serial)
    {
        var export = ExportProductionDateTests.RealShape(serial, "2000-01");
        export["metadata"]!["exportedAt"] = RealExportedAt;
        export["values"]!["productionDate"] = JsonNode.Parse("""{ "raw": [0, 0, 0, 0, 0, 0, null], "formatted": [0, 0, 0, 0, 0, 0, null] }""");
        return export;
    }

    private static async Task<(BatteryPassWeb.Controllers.BatteriesController Controller, string PackId)> CreateAsync(PublicationRig rig, string? typedDate, JsonObject? export = null)
    {
        var bytes = Encoding.UTF8.GetBytes((export ?? ZeroDateExport(Serial)).ToJsonString());
        var form = new Dictionary<string, string> { [BatteryTesting.Field("batterySerialNumber")] = Serial };
        if (typedDate is not null)
        {
            form[BatteryTesting.Field("manufacturingDate")] = typedDate;
        }

        var controller = BatteriesControllerTests.Controller(rig, form);
        var result = await controller.CreateBattery(rig.Seed.Sources.Batch.Id, rig.Seed.Sources.Operator.Id, null, CancellationToken.None, new FormFile(new MemoryStream(bytes), 0, bytes.Length, "export", "export.json"));
        var url = Assert.IsType<RedirectResult>(result).Url;
        return (controller, url["/admin/batteries/".Length..]);
    }

    /// <summary>The test rig's clock stands at 29 Oct 2026; the real exports are of 18 Nov, which mustn't lie in the future.</summary>
    private static PublicationRig AfterTheRealExports(PublicationRig rig)
    {
        rig.Clock.Now = new DateTimeOffset(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);
        return rig;
    }

    private static void NoDateNotes(IReadOnlyList<string> notes)
    {
        Assert.Contains(BmsExportFormat.NoTemperature, notes);
        Assert.DoesNotContain(notes, note => note.Contains("manufacturing date", StringComparison.Ordinal) || note.Contains("production date", StringComparison.Ordinal));
    }

    private static Task<UploadReport> Run(PublicationRig rig, ChangeSender sender, JsonObject export, bool preview = false) =>
        UploadServiceTests.Service(rig).RunAsync(sender, export, "page", "export.json", preview);
}
