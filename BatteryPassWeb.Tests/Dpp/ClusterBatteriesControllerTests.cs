using System.Reflection;
using System.Security.Claims;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.Primitives;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>The cluster admin's battery page as a signed-in user reaches it (step 4a).</summary>
[Collection(MongoCollection.Name)]
public sealed class ClusterBatteriesControllerTests(MongoFixture mongo)
{
    private const string NorthAdmin = "north-admin@example.com";

    private const string SouthAdmin = "south-admin@example.com";

    [Fact]
    public void ThePage_ShouldBeTheClusterAdminsWithEveryPostChecked()
    {
        var type = typeof(ClusterBatteriesController);

        Assert.Equal("ClusterAdminOrAdmin", type.GetCustomAttribute<AuthorizeAttribute>()?.Policy);
        Assert.Equal("cluster-admin/batteries", type.GetCustomAttribute<RouteAttribute>()?.Template);
        Assert.All(
            type.GetMethods().Where(method => method.GetCustomAttribute<HttpPostAttribute>() is not null),
            method => Assert.NotNull(method.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>()));
    }

    [Fact]
    public void BothBatteryPages_ShouldDrawTheSameCardsAndOnlyTheTeamsTheTeamOnlyForms()
    {
        var clusterAdmin = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "ClusterAdmin", "Battery.cshtml"));
        var team = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Batteries", "Battery.cshtml"));

        Assert.All(DppTestFiles.BatteryCardViews, card =>
        {
            Assert.Contains($"~/Views/Batteries/{card}.cshtml\", Model.Cards", clusterAdmin, StringComparison.Ordinal);
            Assert.Contains($"~/Views/Batteries/{card}.cshtml\", Model.Cards", team, StringComparison.Ordinal);
        });
        foreach (var teamOnly in new[] { "_RecordEditor", "/publish", "@href/cluster\"", "/remove", "/audit" }) // the team's "Cluster: Change" form; the breadcrumb leads to /cluster-admin/batteries (U14)
        {
            Assert.DoesNotContain(teamOnly, clusterAdmin, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task TheBatterysClusterAdmin_ShouldSeeItsPage()
    {
        var rig = await RigAsync();

        var view = Assert.IsType<ViewResult>(await Controller(rig, NorthAdmin, "clusterAdmin").Battery(rig.PackId, CancellationToken.None));

        Assert.Equal(rig.PackId, Assert.IsType<ClusterBatteryPage>(view.Model).Pack.Id);
    }

    [Fact]
    public async Task AnotherClustersAdmin_ShouldBeSentToNotAllowed()
    {
        // Step 6c: the app's "Not allowed" page, as a cluster user gets, never the browser's bare 404; and whether the
        // battery exists stays unsaid.
        var rig = await RigAsync();

        Assert.IsType<ForbidResult>(await Controller(rig, SouthAdmin, "clusterAdmin").Battery(rig.PackId, CancellationToken.None));
        Assert.IsType<ForbidResult>(await Controller(rig, SouthAdmin, "clusterAdmin").Battery("pack-that-does-not-exist", CancellationToken.None));
    }

    [Fact]
    public async Task TheTeam_ShouldBeSentToItsOwnBatteryPage()
    {
        var rig = await RigAsync();

        var redirect = Assert.IsType<RedirectResult>(await Controller(rig, "team@example.com", "admin").Battery(rig.PackId, CancellationToken.None));

        Assert.Equal(BatteryPages.BatteryHref(rig.PackId), redirect.Url);
    }

    [Fact]
    public async Task LiveValues_ShouldBeSavedAndThePageOpenAtTheirCard()
    {
        var rig = await RigAsync();
        var form = await LiveFormAsync(rig, "numberOfChargingCycles", "1021");
        var controller = Controller(rig, NorthAdmin, "clusterAdmin", form);

        var redirect = Assert.IsType<RedirectResult>(await controller.SaveLiveValues(rig.PackId, CancellationToken.None));

        Assert.Equal($"{ClusterBatteryPages.BatteryHref(rig.PackId)}#live", redirect.Url);
        Assert.Equal("live", controller.TempData[BatteriesController.CardKey]);
        var cycles = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values["numberOfChargingCycles"];
        Assert.Equal(1021, cycles.Value!.GetValue<int>());
        Assert.Equal(NorthAdmin, cycles.Who);
    }

    [Fact]
    public async Task ARefusedLiveValue_ShouldShowThePageAgainAsTyped()
    {
        var rig = await RigAsync();
        var controller = Controller(rig, NorthAdmin, "clusterAdmin", await LiveFormAsync(rig, "stateOfChargeSoC", "140"));

        var view = Assert.IsType<ViewResult>(await controller.SaveLiveValues(rig.PackId, CancellationToken.None));

        Assert.Equal("live", view.ViewData[BatteriesController.CardKey]);
        var field = Assert.IsType<ClusterBatteryPage>(view.Model).Live.Sections.SelectMany(section => section.Fields).Single(item => item.Attribute.Number == 63);
        Assert.Equal("140", field.Text(BatteryTesting.Field("stateOfChargeSoC")));
        Assert.NotNull(field.Refusal);
    }

    [Fact]
    public async Task AnotherClustersAdmin_ShouldNotSaveLiveValues()
    {
        var rig = await RigAsync();
        var controller = Controller(rig, SouthAdmin, "clusterAdmin", await LiveFormAsync(rig, "stateOfChargeSoC", "12"));

        Assert.IsType<NotFoundResult>(await controller.SaveLiveValues(rig.PackId, CancellationToken.None));
    }

    [Fact]
    public async Task AnAccidentReport_ShouldBeAddedAndThePageOpenAtTheReports()
    {
        var rig = await RigAsync();
        var controller = Controller(rig, NorthAdmin, "clusterAdmin");

        var redirect = Assert.IsType<RedirectResult>(await controller.AddAccidentReport(rig.PackId, Upload("fall.pdf", DocumentTesting.Pdf("fall")), "Dropped", null, CancellationToken.None));

        Assert.Equal($"{ClusterBatteryPages.BatteryHref(rig.PackId)}#accidents", redirect.Url);
        Assert.Equal("fall.pdf added.", controller.TempData[BatteriesController.CardStatusKey]);
    }

    [Fact]
    public async Task NoFile_ShouldBeSaidOnTheReportsCard()
    {
        var rig = await RigAsync();
        var controller = Controller(rig, NorthAdmin, "clusterAdmin");

        Assert.IsType<RedirectResult>(await controller.AddAccidentReport(rig.PackId, null, null, null, CancellationToken.None));

        Assert.Equal("Choose a file first.", controller.TempData[BatteriesController.CardErrorKey]);
    }

    [Fact]
    public async Task AnotherClustersAdmin_ShouldNotAddAReport()
    {
        var rig = await RigAsync();

        Assert.IsType<NotFoundResult>(await Controller(rig, SouthAdmin, "clusterAdmin").AddAccidentReport(rig.PackId, Upload("fall.pdf", DocumentTesting.Pdf()), null, null, CancellationToken.None));
    }

    [Fact]
    public async Task TheDetailPage_ShouldOfferManageToTheBatterysClusterAdminOnly()
    {
        var rig = await RigAsync();
        await new ClusterRepository(rig.Context).UpsertClusterMembershipAsync("north-user@example.com", BatteryTesting.North, "member");

        Assert.Equal(ClusterBatteryPages.BatteryHref(rig.PackId), (await DetailAsync(rig, NorthAdmin, "clusterAdmin")).ViewData[ClusterBatteryPages.ManageHrefKey]);
        Assert.Null((await DetailAsync(rig, SouthAdmin, "clusterAdmin")).ViewData[ClusterBatteryPages.ManageHrefKey]);
        Assert.Null((await DetailAsync(rig, "north-user@example.com", "member")).ViewData[ClusterBatteryPages.ManageHrefKey]);
        Assert.Equal("ManageHref", ClusterBatteryPages.ManageHrefKey); // the hero names no cluster, so it reads the key as text
        Assert.Contains("ViewData[\"ManageHref\"] is string manageHref", File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Passport", "_PassportHero.cshtml")), StringComparison.Ordinal);
    }

    private static async Task<ViewResult> DetailAsync(PublicationRig rig, string email, string role)
    {
        var controller = new PassportController(new DppReaders(new ClusterRepository(rig.Context)), PassportPagesTests.Pages(rig))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = TestAccounts.SignedIn(rig.Context, email, role),
                },
            },
        };
        return Assert.IsType<ViewResult>(await controller.Detail(PassportPagesTests.Identifier(rig), CancellationToken.None, manage: ClusterBatteryPagesTests.Pages(rig)));
    }

    [Fact]
    public async Task AMarkedBattery_ShouldOpenReadOnly_AndRefuseEveryPost()
    {
        // Redesign R6b: the page opens read-only for a passport marked invalid; every change is still refused.
        var rig = await RigAsync();
        Assert.Null(await PassportMarkTests.Service(rig).MarkInvalidAsync(PublicationTesting.Team, rig.PackId, "Demo: wrong figures"));
        var live = await LiveFormAsync(rig, "temperatureInformation", "21");

        var page = Assert.IsType<ClusterBatteryPage>(Assert.IsType<ViewResult>(await Controller(rig, NorthAdmin, "clusterAdmin").Battery(rig.PackId, CancellationToken.None)).Model);
        Assert.True(page.ReadOnly);
        Assert.Equal(ClusterBatteryPages.BatteryHref(rig.PackId), (await DetailAsync(rig, NorthAdmin, "clusterAdmin")).ViewData[ClusterBatteryPages.ManageHrefKey]); // the detail page leads to it
        Assert.Null((await DetailAsync(rig, SouthAdmin, "clusterAdmin")).ViewData[ClusterBatteryPages.ManageHrefKey]);
        Assert.IsType<NotFoundResult>(await Controller(rig, NorthAdmin, "clusterAdmin", live).SaveLiveValues(rig.PackId, CancellationToken.None));
        Assert.IsType<NotFoundResult>(await Controller(rig, NorthAdmin, "clusterAdmin").AddAccidentReport(rig.PackId, Upload("report.pdf", "%PDF-1.4 report"u8.ToArray()), "Report", "en", CancellationToken.None));
        Assert.IsType<NotFoundResult>(await Controller(rig, NorthAdmin, "clusterAdmin").ChangeStatus(rig.PackId, "Waste", CancellationToken.None));
        Assert.IsType<NotFoundResult>(await Controller(rig, NorthAdmin, "clusterAdmin").OtherOperator(rig.PackId, "Other", "Somewhere", null, false, CancellationToken.None));
        await Controller(rig, NorthAdmin, "clusterAdmin").HandOver(rig.PackId, BatteryTesting.South, BatteryTesting.South, HandOverTests.Service(rig), CancellationToken.None);
        Assert.Null(await rig.Store.FindWaitingHandOverAsync(rig.PackId));
        Assert.NotEqual(21, (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values["temperatureInformation"].Value!["celsiusValue"]!.GetValue<int>());
    }

    private async Task<PublicationRig> RigAsync()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var clusters = new ClusterRepository(rig.Context);
        await clusters.UpsertClusterMembershipAsync(NorthAdmin, BatteryTesting.North, "clusterAdmin");
        await clusters.UpsertClusterMembershipAsync(SouthAdmin, BatteryTesting.South, "clusterAdmin");
        return rig;
    }

    /// <summary>The live form as the page shows it, with its stamp, and one field typed.</summary>
    private static async Task<Dictionary<string, string>> LiveFormAsync(PublicationRig rig, string property, string typed)
    {
        var stored = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values;
        var form = BatteryTesting.ShownForm(RecordEditor.LiveAttributes, stored);
        form[BatteryTesting.Field(property)] = typed;
        form[ProductDataController.StampField] = PageTesting.Editor(rig).Stamp(RecordEditor.LiveAttributes, stored, null);
        return form;
    }

    [Fact]
    public async Task TheClusterAdmin_ShouldUploadLiveValuesButNotTheTeamsValues()
    {
        var rig = await RigAsync();
        var bytes = System.Text.Encoding.UTF8.GetBytes(UploadServiceTests.File(UploadServiceTests.Entry(UploadServiceTests.Serial(rig), """{ "stateOfChargeSoC": 33, "warrantyPeriod": "P9Y" }""")));
        var checking = Controller(rig, NorthAdmin, "clusterAdmin");

        await checking.CheckUpload(rig.PackId, Upload("readings.json", bytes), CancellationToken.None);
        var checkId = Assert.IsType<string>(checking.TempData[UploadPages.CheckKey]);
        var showing = Controller(rig, NorthAdmin, "clusterAdmin");
        CardMessages.Put(showing.TempData, rig.PackId, UploadPages.CheckKey, checkId);
        var card = Assert.IsType<ClusterBatteryPage>(Assert.IsType<ViewResult>(await showing.Battery(rig.PackId, CancellationToken.None)).Model).Upload!;
        var saving = Controller(rig, NorthAdmin, "clusterAdmin");
        await saving.SaveUpload(rig.PackId, checkId, CancellationToken.None);

        Assert.False(card.ForTeam);
        Assert.Equal($"{ClusterBatteryPages.BatteryHref(rig.PackId)}/upload", card.Action);
        Assert.Equal(["Will be saved", "Not saved: #19 can't be changed by this sender"], card.Check!.Values.Select(row => row.Result));
        Assert.Equal("Saved: 1 value. The passport shows them now and keeps version 1.", saving.TempData[BatteriesController.CardStatusKey]); // round two, A3
        Assert.Equal(33, (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values["stateOfChargeSoC"].Value!["percentageValue"]!.GetValue<int>());
        Assert.IsType<NotFoundResult>(await Controller(rig, SouthAdmin, "clusterAdmin").CheckUpload(rig.PackId, Upload("readings.json", bytes), CancellationToken.None));
    }

    [Fact]
    public async Task AMarkedPassport_ShouldOfferAndTakeNoUploadForItsClusterAdmin()
    {
        var rig = await RigAsync();
        var bytes = UploadCheckTests.Native(UploadServiceTests.Serial(rig), 41);
        Assert.Null(await PassportMarkTests.Service(rig).MarkInvalidAsync(PublicationTesting.Team, rig.PackId, "Wrong figures"));

        var page = Assert.IsType<ClusterBatteryPage>(Assert.IsType<ViewResult>(await Controller(rig, NorthAdmin, "clusterAdmin").Battery(rig.PackId, CancellationToken.None)).Model);
        var check = await Controller(rig, NorthAdmin, "clusterAdmin").CheckUpload(rig.PackId, Upload("readings.json", bytes), CancellationToken.None);

        Assert.True(page.ReadOnly);
        Assert.Null(page.Upload);
        Assert.DoesNotContain(page.Sections, section => section.Id == "upload");
        Assert.IsType<NotFoundResult>(check);
    }

    [Fact]
    public void BothBatteryPages_ShouldDrawTheUploadCardAfterTheLiveValues()
    {
        foreach (var page in new[] { DppTestFiles.RepoFile("web", "Views", "ClusterAdmin", "Battery.cshtml"), DppTestFiles.RepoFile("web", "Views", "Batteries", "Battery.cshtml") })
        {
            var text = File.ReadAllText(page);
            Assert.True(text.IndexOf("_LiveValuesCard", StringComparison.Ordinal) < text.IndexOf("_UploadCard", StringComparison.Ordinal));
        }
    }

    private static ClusterBatteriesController Controller(PublicationRig rig, string email, string role, IReadOnlyDictionary<string, string>? form = null)
    {
        var http = new DefaultHttpContext
        {
            User = TestAccounts.SignedIn(rig.Context, email, role),
        };
        http.Request.Form = new FormCollection((form ?? new Dictionary<string, string>()).ToDictionary(entry => entry.Key, entry => new StringValues(entry.Value)));
        return new ClusterBatteriesController(ClusterBatteryPagesTests.Pages(rig), new DppReaders(new ClusterRepository(rig.Context)), UploadCheckTests.Pages(rig))
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new TempDataDictionary(http, new NoTempDataStorage()),
        };
    }

    private static IFormFile Upload(string name, byte[] content) =>
        new FormFile(new MemoryStream(content), 0, content.Length, "file", name);

    private sealed class NoTempDataStorage : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values)
        {
        }
    }
    /// <summary>The shared review: the guard on the cluster admin's live values form, with a measured time typed by hand.</summary>
    [Fact]
    public async Task AClusterAdminsOlderReading_ShouldBeKeptInTheHistoryOnly_AndSaySo()
    {
        var rig = await RigAsync();
        async Task<ClusterBatteriesController> TypeAsync(string cycles, string measured)
        {
            var form = await LiveFormAsync(rig, "numberOfChargingCycles", cycles);
            form[BatteriesController.MeasuredAtField] = measured;
            var controller = Controller(rig, NorthAdmin, "clusterAdmin", form);
            Assert.IsType<RedirectResult>(await controller.SaveLiveValues(rig.PackId, CancellationToken.None));
            return controller;
        }

        await TypeAsync("1021", "2026-10-28T09:15");
        var late = await TypeAsync("1015", "2026-10-27T09:15");

        Assert.Equal("1 value kept in the history only: older than the saved reading.", late.TempData[BatteriesController.CardStatusKey]);
        Assert.Equal(1021, (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values["numberOfChargingCycles"].Value!.GetValue<int>());
    }

}
