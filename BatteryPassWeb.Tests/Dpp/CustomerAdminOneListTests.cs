using System.Security.Claims;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Accounts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Decision 124 (owner, 10 Dec 2026: "Yes, merge them"): a customer admin (a cluster admin with no role across the app) has
/// one battery list, Admin → Batteries. No Registry link, they land there after log-in, and the Registry's addresses lead
/// there. The list keeps every row their Registry gave them (the owner's approval of option A, 11 Dec), with the hand-overs
/// waiting for them and the use notice. Everyone else keeps the Registry as it is.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class CustomerAdminOneListTests(MongoFixture mongo)
{
    private const string NorthAdmin = "north-admin@example.com";
    private const string SouthAdmin = "south-admin@example.com";
    private const string List = "/cluster-admin/batteries";

    private static ClaimsPrincipal Person(params string[] roles) => new(new ClaimsIdentity(
        roles.Select(role => new Claim(ClaimTypes.Role, role)).Append(new Claim(ClaimTypes.Email, "someone@example.test")),
        "test"));

    private static readonly string[] CustomerAdmin = [AccessControlService.RoleNormalUser, AccessControlService.RoleClusterAdmin];

    public static TheoryData<string[], bool> Accounts => new()
    {
        { CustomerAdmin, true },
        { [AccessControlService.RoleClusterAdmin], true },
        { ["viewer", AccessControlService.RoleClusterAdmin], true },
        { [AccessControlService.RoleClusterAdmin, AccessControlService.RoleMarketSurveillanceAuthority], false },
        { [AccessControlService.RoleClusterAdmin, AccessControlService.RoleLiRepair], false },
        { [AccessControlService.RoleClusterAdmin, AccessControlService.RoleNotifiedBody], false },
        { [AccessControlService.RoleClusterAdmin, AccessControlService.RoleAdmin], false },
        { [AccessControlService.RoleNormalUser], false },
        { [AccessControlService.RoleMarketSurveillanceAuthority], false },
        { [AccessControlService.RoleAdmin], false },
    };

    [Theory]
    [MemberData(nameof(Accounts))]
    public void ACustomerAdmin_ShouldBeAClusterAdminWithNoRoleAcrossTheApp(string[] roles, bool customerAdmin) =>
        Assert.Equal(customerAdmin, AccessControlService.IsCustomerAdmin(Person(roles)));

    [Fact]
    public void ACustomerAdmin_ShouldNeedASignIn() =>
        Assert.False(AccessControlService.IsCustomerAdmin(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, AccessControlService.RoleClusterAdmin)]))));

    [Theory]
    [MemberData(nameof(Accounts))]
    public void TheBatteryList_ShouldBeAdminBatteriesForACustomerAdminOnly(string[] roles, bool customerAdmin) =>
        Assert.Equal(customerAdmin ? List : "/registry", AccessControlService.BatteryListFor(Person(roles)));

    [Theory]
    [MemberData(nameof(Accounts))]
    public void SigningIn_ShouldLeadACustomerAdminToAdminBatteries(string[] roles, bool customerAdmin) =>
        Assert.Equal(
            customerAdmin ? List : roles.Contains(AccessControlService.RoleAdmin) ? "/admin/start" : "/registry",
            LoginController.StartPage(Person(roles)));

    [Fact]
    public void TheMenu_ShouldHaveNoRegistryForACustomerAdmin_AndCountTheWaitingOnAdmin()
    {
        var links = TopBar.Links(Person(CustomerAdmin), "/cluster-admin/batteries");

        Assert.Equal(["Admin", "Help"], links.Select(link => link.Text));
        var admin = links[0];
        Assert.Equal("/cluster-admin", admin.Href);
        Assert.True(admin.Current);
        Assert.True(admin.CountsWaiting);
        Assert.DoesNotContain(links, link => link.Href == "/registry");
    }

    [Fact]
    public void TheMenu_ShouldStayAsItIs_ForEveryoneElse()
    {
        string Texts(params string[] roles) => string.Join(", ", TopBar.Links(Person(roles), "/").Select(link => link.Text));

        Assert.Equal("Registry, Admin, Help", Texts(AccessControlService.RoleClusterAdmin, AccessControlService.RoleMarketSurveillanceAuthority));
        Assert.Equal("Registry, Admin, Help", Texts(AccessControlService.RoleClusterAdmin, AccessControlService.RoleLiRecycling));
        Assert.Equal("To do, Admin, Registry, Help", Texts(AccessControlService.RoleAdmin, AccessControlService.RoleClusterAdmin));
        Assert.Equal("Registry, Help", Texts(AccessControlService.RoleNormalUser));
        Assert.Equal("Registry, Help", Texts(AccessControlService.RoleCommission));
        Assert.True(TopBar.Links(Person(AccessControlService.RoleClusterAdmin, AccessControlService.RoleCommission), "/").Single(link => link.Text == "Registry").CountsWaiting);
        Assert.False(TopBar.Links(Person(AccessControlService.RoleClusterAdmin, AccessControlService.RoleCommission), "/").Single(link => link.Text == "Admin").CountsWaiting);
    }

    [Fact]
    public async Task TheRegistry_ShouldSendACustomerAdminToAdminBatteries_WithTheirSearchAndFilters()
    {
        var rig = await RigAsync();
        var registry = Registry(rig, NorthAdmin, CustomerAdmin);

        var result = await registry.Index("VPC 01", HandOverTests.Service(rig), CancellationToken.None, status: "original", cluster: BatteryTesting.North, model: "Core 800", page: 2);

        var redirect = Assert.IsType<RedirectResult>(result);
        Assert.False(redirect.Permanent);
        Assert.Equal($"{List}?q=VPC%2001&status=original&cluster={BatteryTesting.North}&model=Core%20800&page=2", redirect.Url);
        Assert.Equal(List, Assert.IsType<RedirectResult>(await Registry(rig, NorthAdmin, CustomerAdmin).Index(null, HandOverTests.Service(rig), CancellationToken.None)).Url);
    }

    [Theory]
    [InlineData(AccessControlService.RoleNormalUser)]
    [InlineData(AccessControlService.RoleMarketSurveillanceAuthority)]
    [InlineData(AccessControlService.RoleNotifiedBody)]
    [InlineData(AccessControlService.RoleCommission)]
    [InlineData(AccessControlService.RoleLiRepair)]
    [InlineData(AccessControlService.RoleLiRecycling)]
    [InlineData(AccessControlService.RoleLiTreatment)]
    [InlineData(AccessControlService.RoleAdmin)]
    public async Task TheRegistry_ShouldStayForEveryoneElse(string role)
    {
        var rig = await RigAsync();

        Assert.IsType<ViewResult>(await Registry(rig, "reader@example.test", [role]).Index(null, HandOverTests.Service(rig), CancellationToken.None));
        if (AccessControlService.IsAppWideRole(role))
        {
            // A cluster admin with a role across the app is not a customer admin: they keep the Registry.
            Assert.IsType<ViewResult>(await Registry(rig, SouthAdmin, [AccessControlService.RoleClusterAdmin, role]).Index(null, HandOverTests.Service(rig), CancellationToken.None));
        }
    }

    [Fact]
    public async Task AdminBatteries_ShouldShowACustomerAdminTheHandOverWaiting_AndAcceptItThere()
    {
        var rig = await RigAsync();
        var asked = await HandOverTests.Service(rig).AskAsync(ChangeSender.ClusterAdmin(NorthAdmin, BatteryTesting.North), rig.PackId, BatteryTesting.South, confirm: true);

        var page = await BatteriesAsync(rig, SouthAdmin, CustomerAdmin);
        var waiting = Assert.Single(page.Waiting);
        Assert.Equal(("Customer North", NorthAdmin), (waiting.FromName, waiting.HandOver.AskedBy));
        Assert.Empty(page.Rows); // nothing of the battery until they accept
        Assert.Empty((await BatteriesAsync(rig, NorthAdmin, CustomerAdmin)).Waiting);

        var receiver = Registry(rig, SouthAdmin, CustomerAdmin);
        var accepted = Assert.IsType<RedirectResult>(await receiver.Answer(asked.HandOver!.Id, accept: true, HandOverTests.Service(rig), CancellationToken.None));

        Assert.Equal(List, accepted.Url);
        Assert.Equal("Accepted. The battery is now yours; open its battery page from its row below.", receiver.TempData[ProductDataController.StatusKey]);
        var after = await BatteriesAsync(rig, SouthAdmin, CustomerAdmin);
        Assert.Empty(after.Waiting);
        Assert.Equal(ClusterBatteryPages.BatteryHref(rig.PackId), after.OpenHref(Assert.Single(after.Rows)));
        Assert.Equal(BatteryTesting.South, (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.ClusterId);
    }

    [Fact]
    public async Task AdminBatteries_ShouldLetACustomerAdminDeclineAHandOverThere()
    {
        var rig = await RigAsync();
        var asked = await HandOverTests.Service(rig).AskAsync(ChangeSender.ClusterAdmin(NorthAdmin, BatteryTesting.North), rig.PackId, BatteryTesting.South, confirm: true);
        var receiver = Registry(rig, SouthAdmin, CustomerAdmin);

        var declined = Assert.IsType<RedirectResult>(await receiver.Answer(asked.HandOver!.Id, accept: false, HandOverTests.Service(rig), CancellationToken.None));

        Assert.Equal(List, declined.Url);
        Assert.Equal("Declined. The battery stays with the sending customer.", receiver.TempData[ProductDataController.StatusKey]);
        Assert.Empty((await BatteriesAsync(rig, SouthAdmin, CustomerAdmin)).Waiting);
        Assert.Equal(BatteryTesting.North, (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.ClusterId);
    }

    [Fact]
    public async Task AnAnswer_ShouldReturnAClusterAdminWithARoleAcrossTheApp_ToTheRegistry()
    {
        var rig = await RigAsync();
        var asked = await HandOverTests.Service(rig).AskAsync(ChangeSender.ClusterAdmin(NorthAdmin, BatteryTesting.North), rig.PackId, BatteryTesting.South, confirm: true);
        var receiver = Registry(rig, SouthAdmin, [AccessControlService.RoleClusterAdmin, AccessControlService.RoleLiRepair]);

        Assert.Equal("/registry", Assert.IsType<RedirectResult>(await receiver.Answer(asked.HandOver!.Id, accept: false, HandOverTests.Service(rig), CancellationToken.None)).Url);
        Assert.Empty((await BatteriesAsync(rig, SouthAdmin, [AccessControlService.RoleClusterAdmin, AccessControlService.RoleLiRepair])).Waiting); // their Admin → Batteries is as it was
    }

    [Fact]
    public async Task AdminBatteries_ShouldKeepTheBatteriesOfACustomerTheAdminIsOnlyAUserOf_WithTheNotice()
    {
        var rig = await RigAsync();
        await new ClusterRepository(rig.Context).UpsertClusterMembershipAsync(SouthAdmin, BatteryTesting.North, AccessControlService.RoleNormalUser);
        var reads = new RestrictedReads(rig.Context, new ApplicationAuditService(rig.Context), rig.Clock);

        var registry = (RegistryPage)Assert.IsType<ViewResult>(await Registry(rig, SouthAdmin, [AccessControlService.RoleNormalUser]).Index(null, HandOverTests.Service(rig), CancellationToken.None)).Model!;
        var (page, controller) = await BatteriesWithControllerAsync(rig, SouthAdmin, CustomerAdmin, reads);

        Assert.Equal(registry.Rows.Select(row => row.PackId), page.Rows.Select(row => row.PackId));
        var row = Assert.Single(page.Rows);
        Assert.Equal(rig.PackId, row.PackId);
        Assert.Equal(PassportPages.DetailHref(row.Identifier), page.OpenHref(row)); // not theirs to manage: its detail page, as on the Registry
        Assert.Null(page.ManageHref(row));
        Assert.Equal("Customer admin", controller.ViewData[RestrictedReads.RoleKey]);
        var entry = Assert.Single(await EntriesAsync(rig.Context.Database!));
        Assert.Equal(1, entry["metadata"]["batteries"].ToInt32());
        Assert.Equal(RestrictedReads.AdminBatteriesPage, entry["metadata"]["page"].AsString); // the page actually opened
        Assert.StartsWith("opened the Admin → Batteries list with the battery statuses of 1 battery", entry["message"].AsString, StringComparison.Ordinal);

        await BatteriesWithControllerAsync(rig, SouthAdmin, CustomerAdmin, reads);
        Assert.Single(await EntriesAsync(rig.Context.Database!)); // one entry per reader and day
    }

    [Fact]
    public async Task AdminBatteries_ShouldGiveNoNotice_ForACustomerAdminsOwnBatteries()
    {
        var rig = await RigAsync();
        var reads = new RestrictedReads(rig.Context, new ApplicationAuditService(rig.Context), rig.Clock);

        var (page, controller) = await BatteriesWithControllerAsync(rig, NorthAdmin, CustomerAdmin, reads);

        Assert.Equal(ClusterBatteryPages.BatteryHref(rig.PackId), page.OpenHref(Assert.Single(page.Rows)));
        Assert.Null(controller.ViewData[RestrictedReads.RoleKey]);
        Assert.Empty(await EntriesAsync(rig.Context.Database!));
    }

    [Fact]
    public async Task AdminBatteries_ShouldStayAsItWas_ForAClusterAdminWithARoleAcrossTheApp()
    {
        var rig = await RigAsync();
        await new ClusterRepository(rig.Context).UpsertClusterMembershipAsync(SouthAdmin, BatteryTesting.North, AccessControlService.RoleNormalUser);
        var reads = new RestrictedReads(rig.Context, new ApplicationAuditService(rig.Context), rig.Clock);

        var (page, controller) = await BatteriesWithControllerAsync(rig, SouthAdmin, [AccessControlService.RoleClusterAdmin, AccessControlService.RoleMarketSurveillanceAuthority], reads);

        Assert.Empty(page.Rows); // only the customers they run, as before
        Assert.Null(controller.ViewData[RestrictedReads.RoleKey]);
        Assert.Empty(await EntriesAsync(rig.Context.Database!));
    }

    [Fact]
    public async Task AdminBatteries_ShouldKeepABatterySharedWithACustomerAdminAsAGuest()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync(email: AccountRig.SouthAdmin);
        var controller = AccountRig.With(
            new ClusterAdminController(rig.Accounts.Access, rig.Accounts.Services.GetRequiredService<ApplicationAuditService>(), rig.Accounts.Clusters, rig.Accounts.Services.GetRequiredService<ExternalApiRepository>(), rig.Accounts.Auth),
            AccountRig.Person(AccountRig.SouthAdmin, CustomerAdmin));
        var reads = rig.Accounts.Services.GetRequiredService<RestrictedReads>();

        var result = await controller.Batteries(null, rig.Readers, rig.Accounts.Services.GetRequiredService<BatteryPages>(), CancellationToken.None,
            handOvers: rig.Accounts.Services.GetRequiredService<HandOverService>(), restricted: reads);

        var page = (RegistryPage)Assert.IsType<ViewResult>(result).Model!;
        var row = Assert.Single(page.Rows);
        Assert.Equal(rig.Named, row.PackId); // the named battery, not North's other one
        Assert.Equal(PassportPages.DetailHref(row.Identifier), page.OpenHref(row));
    }

    [Fact]
    public async Task AdminBatteries_ShouldLeaveOutABatteryWhoseGuestAccessHasEnded()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync(email: AccountRig.SouthAdmin, endDate: "2026-12-20");
        var batteries = rig.Accounts.Services.GetRequiredService<BatteryPages>();

        async Task<IReadOnlyList<string>> RowsAsync()
        {
            var controller = AccountRig.With(
                new ClusterAdminController(rig.Accounts.Access, rig.Accounts.Services.GetRequiredService<ApplicationAuditService>(), rig.Accounts.Clusters, rig.Accounts.Services.GetRequiredService<ExternalApiRepository>(), rig.Accounts.Auth),
                AccountRig.Person(AccountRig.SouthAdmin, CustomerAdmin));
            var result = await controller.Batteries(null, rig.Readers, batteries, CancellationToken.None, handOvers: rig.Accounts.Services.GetRequiredService<HandOverService>());
            return ((RegistryPage)Assert.IsType<ViewResult>(result).Model!).Rows.Select(row => row.PackId).ToList();
        }

        Assert.Equal([rig.Named], await RowsAsync());
        rig.Clock.Now = (DateTimeOffset.Parse("2026-12-22T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture)); // the access ended at midnight after 20 Dec
        Assert.Empty(await RowsAsync());
    }

    [Fact]
    public async Task TheOldManagedPassportsAddress_ShouldLeadACustomerAdminToAdminBatteries()
    {
        var rig = await RigAsync();

        Assert.Equal(List, Assert.IsType<RedirectResult>(ClusterAdmin(rig, NorthAdmin, CustomerAdmin).Passports()).Url);
        Assert.Equal("/registry", Assert.IsType<RedirectResult>(ClusterAdmin(rig, NorthAdmin, [AccessControlService.RoleClusterAdmin, AccessControlService.RoleCommission]).Passports()).Url);
    }

    [Fact]
    public async Task LinkingAnotherOperatorsPassport_ShouldLeadACustomerAdminToAdminBatteries()
    {
        var rig = await new SuccessionTests(mongo).RepurposedAsync();
        await new ClusterRepository(rig.Context).UpsertClusterMembershipAsync(NorthAdmin, BatteryTesting.North, AccessControlService.RoleClusterAdmin);
        var controller = With(
            new ClusterBatteriesController(ClusterBatteryPagesTests.Pages(rig), new DppReaders(new ClusterRepository(rig.Context)), UploadCheckTests.Pages(rig)),
            rig,
            NorthAdmin,
            CustomerAdmin);

        var result = await controller.OtherOperator(rig.PackId, null, "Example Remanufacturing AB", "https://example.com/passports/reman-1", link: true, CancellationToken.None);

        Assert.Equal(List, Assert.IsType<RedirectResult>(result).Url);
    }

    private async Task<PublicationRig> RigAsync()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var clusters = new ClusterRepository(rig.Context);
        await clusters.UpsertClusterMembershipAsync(NorthAdmin, BatteryTesting.North, AccessControlService.RoleClusterAdmin);
        await clusters.UpsertClusterMembershipAsync(SouthAdmin, BatteryTesting.South, AccessControlService.RoleClusterAdmin);
        return rig;
    }

    private static async Task<RegistryPage> BatteriesAsync(PublicationRig rig, string email, string[] roles) =>
        (await BatteriesWithControllerAsync(rig, email, roles, null)).Page;

    private static async Task<(RegistryPage Page, ClusterAdminController Controller)> BatteriesWithControllerAsync(PublicationRig rig, string email, string[] roles, RestrictedReads? reads)
    {
        var controller = ClusterAdmin(rig, email, roles);
        var result = await controller.Batteries(null, new DppReaders(new ClusterRepository(rig.Context)), BatteryTesting.Pages(rig), CancellationToken.None,
            handOvers: HandOverTests.Service(rig), restricted: reads);
        return ((RegistryPage)Assert.IsType<ViewResult>(result).Model!, controller);
    }

    private static ClusterAdminController ClusterAdmin(PublicationRig rig, string email, string[] roles) =>
        With(
            new ClusterAdminController(
                new AccessControlService(new ClusterRepository(rig.Context)),
                new ApplicationAuditService(rig.Context),
                new ClusterRepository(rig.Context),
                new ExternalApiRepository(rig.Context, new ExternalApiSecurityService("rm-test-key-for-the-token-hashes-00000"))),
            rig,
            email,
            roles);

    private static RegistryController Registry(PublicationRig rig, string email, string[] roles) =>
        With(new RegistryController(new DppReaders(new ClusterRepository(rig.Context)), BatteryTesting.Pages(rig)), rig, email, roles);

    private static async Task<List<BsonDocument>> EntriesAsync(IMongoDatabase database) =>
        await database.GetCollection<BsonDocument>("applicationAuditEvents").Find(Builders<BsonDocument>.Filter.Eq("eventType", RestrictedReads.EventType)).ToListAsync();

    private static T With<T>(T controller, PublicationRig rig, string email, string[] roles)
        where T : Controller
    {
        TestAccounts.SignedIn(rig.Context, email, AccessControlService.RoleNormalUser); // the account record every reader needs
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                roles.Select(role => new Claim(ClaimTypes.Role, role)).Append(new Claim(ClaimTypes.Email, email)),
                "test")),
        };
        http.Request.Form = new FormCollection(new Dictionary<string, StringValues>());
        controller.ControllerContext = new ControllerContext { HttpContext = http };
        controller.TempData = new TempDataDictionary(http, new NoTempDataStorage());
        return controller;
    }

    private sealed class NoTempDataStorage : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values)
        {
        }
    }
}
