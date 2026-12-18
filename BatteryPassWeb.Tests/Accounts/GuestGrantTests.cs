using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Accounts;

/// <summary>
/// R13 (E6a), decision 77: a customer's admin gives an outside person access to named batteries of their customer until
/// an end date. The guest reads those batteries as the customer's users do, and nothing else; access stops at the end of
/// the end date, when it is ended early, and for a battery that leaves the customer.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class GuestGrantTests(MongoFixture mongo)
{
    private static async Task<long> EventsAsync(GuestRig rig, string eventType) =>
        await rig.Accounts.Database.GetCollection<BsonDocument>("applicationAuditEvents").CountDocumentsAsync(Builders<BsonDocument>.Filter.Eq("eventType", eventType));

    private static async Task<GuestGrant> OnlyGrantAsync(GuestRig rig) => Assert.Single(await rig.Grants.ListAsync(null));

    [Fact]
    public async Task AGuest_ShouldSeeTheNamedBatteryAsTheCustomersUserDoes()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync();

        var guest = await rig.GuestReaderAsync();

        Assert.Empty(guest.Roles); // no role and no customer of their own: a visitor anywhere else
        Assert.Empty(guest.ClusterIds);
        Assert.True(await rig.SeesPurchaserDataAsync(guest, rig.Named));
        Assert.True(await rig.SeesPurchaserDataAsync(await rig.Readers.ForAsync(AccountRig.Person(AccountRig.NorthUser, AccessControlService.RoleNormalUser)), rig.Named));
    }

    [Fact]
    public async Task AGuest_ShouldNotSeeABatteryThatIsNotNamed()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync();

        Assert.False(await rig.SeesPurchaserDataAsync(await rig.GuestReaderAsync(), rig.Other));
    }

    [Fact]
    public async Task TheRegistry_ShouldListOnlyTheNamedBatteries()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync();
        var guest = await rig.GuestReaderAsync();
        var batteries = rig.Accounts.Services.GetRequiredService<BatteryPages>();

        var list = await batteries.ListOnePerBatteryAsync(null, row => RegistryList.MayList(guest, row), RegistryList.ShowsClusters(guest));
        var page = RegistryList.Build(guest, list);

        Assert.Equal([rig.Named], page.Rows.Select(row => row.PackId));
        Assert.Equal([rig.Named], page.BatteryStatusShown);
        Assert.Equal(RegistryList.GuestScope, page.Scope);
        Assert.Empty(page.ManagedClusterIds);
    }

    [Fact]
    public async Task AfterTheEndDate_TheGuestShouldNotSeeTheNamedBattery_AndTheExpiryIsLoggedOnce()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync(endDate: "2026-12-20");

        rig.Clock.Now = DateTimeOffset.Parse("2026-12-20T22:59:00Z", System.Globalization.CultureInfo.InvariantCulture); // 23:59 in Stockholm
        Assert.True(await rig.SeesPurchaserDataAsync(await rig.GuestReaderAsync(), rig.Named));
        Assert.Equal(0, await EventsAsync(rig, GuestGrants.ExpiredEvent));

        rig.Clock.Now = DateTimeOffset.Parse("2026-12-20T23:00:00Z", System.Globalization.CultureInfo.InvariantCulture); // midnight
        Assert.False(await rig.SeesPurchaserDataAsync(await rig.GuestReaderAsync(), rig.Named));
        Assert.Null((await rig.GuestReaderAsync()).Guest);
        Assert.Equal(1, await EventsAsync(rig, GuestGrants.ExpiredEvent));
        Assert.Equal(1, await EventsAsync(rig, GuestGrants.ExpiredEvent));
        Assert.Equal("Ended on 20 Dec 2026", rig.Grants.StateWords(await OnlyGrantAsync(rig), await rig.Accounts.Clusters.GetUserByEmailAsync(GuestRig.Guest)));
    }

    [Fact]
    public async Task AfterAHandOver_TheBatteryShouldDropOutOfTheGrant()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync();

        await rig.Store.SetPackClusterAsync(rig.Named, "south");

        Assert.False(await rig.SeesPurchaserDataAsync(await rig.GuestReaderAsync(), rig.Named));
        Assert.Empty((await OnlyGrantAsync(rig)).PackIds);

        await rig.Store.SetPackClusterAsync(rig.Named, "north"); // handed back: the grant doesn't come back with it
        Assert.False(await rig.SeesPurchaserDataAsync(await rig.GuestReaderAsync(), rig.Named));
    }

    [Fact]
    public async Task AGrantEndedEarly_ShouldStopAtOnce()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync();
        var grant = await OnlyGrantAsync(rig);

        await GuestRig.Form(rig.As(AccountRig.NorthAdmin), ("id", grant.Id)).End(CancellationToken.None);

        Assert.False(await rig.SeesPurchaserDataAsync(await rig.GuestReaderAsync(), rig.Named));
        Assert.Equal(1, await EventsAsync(rig, GuestGrants.EndedEvent));
        Assert.Equal("Ended on 7 Dec 2026", rig.Grants.StateWords(await OnlyGrantAsync(rig), null));
    }

    [Fact]
    public async Task TheAdmin_ShouldChangeTheEndDateAndTheBatteries()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync();
        var grant = await OnlyGrantAsync(rig);

        var page = GuestRig.Form(rig.As(AccountRig.NorthAdmin), ("id", grant.Id), ("endDate", "2027-01-31"), ("packId", rig.Other));
        await page.Change(CancellationToken.None);

        Assert.Equal(GuestAccessController.Changed, page.TempData["StatusMessage"]);
        var changed = await OnlyGrantAsync(rig);
        Assert.Equal("2027-01-31", changed.EndDate);
        Assert.Equal([rig.Other], changed.PackIds);
        var guest = await rig.GuestReaderAsync();
        Assert.False(await rig.SeesPurchaserDataAsync(guest, rig.Named));
        Assert.True(await rig.SeesPurchaserDataAsync(guest, rig.Other));
        Assert.Equal(1, await EventsAsync(rig, GuestGrants.ChangedEvent));
    }

    [Theory]
    [InlineData("2027-12-08")] // beyond a year
    [InlineData("2026-12-07")] // today
    public async Task AChange_ShouldKeepTheEndDateRule(string endDate)
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync();
        var grant = await OnlyGrantAsync(rig);

        var page = GuestRig.Form(rig.As(AccountRig.NorthAdmin), ("id", grant.Id), ("endDate", endDate), ("packId", rig.Named));
        await page.Change(CancellationToken.None);

        Assert.NotNull(page.TempData["ErrorMessage"]);
        Assert.Equal("2026-12-20", (await OnlyGrantAsync(rig)).EndDate);
    }

    [Fact]
    public async Task AnotherCustomersAdmin_ShouldNeitherSeeNorChangeTheGrant()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync();
        var grant = await OnlyGrantAsync(rig);

        Assert.Empty(await rig.Grants.ListAsync(new HashSet<string>(["south"], StringComparer.OrdinalIgnoreCase)));
        Assert.IsType<NotFoundResult>(await GuestRig.Form(rig.As(AccountRig.SouthAdmin), ("id", grant.Id)).End(CancellationToken.None));
        Assert.IsType<NotFoundResult>(await GuestRig.Form(rig.As(AccountRig.SouthAdmin), ("id", grant.Id), ("endDate", "2027-01-31"), ("packId", rig.Named)).Change(CancellationToken.None));
        Assert.Null((await OnlyGrantAsync(rig)).EndedAt);
    }

    [Fact]
    public async Task TheTeam_ShouldEndAnyGrant()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync();
        var grant = await OnlyGrantAsync(rig);

        await GuestRig.Form(rig.As(AccountRig.Team, AccessControlService.RoleAdmin), ("id", grant.Id)).End(CancellationToken.None);

        Assert.NotNull((await OnlyGrantAsync(rig)).EndedAt);
    }

    [Fact]
    public async Task AnotherCustomersAdminAsAGuest_ShouldReadTheNamedBatteryAsNorthsUser_AndManageNothingOfNorth()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync(email: AccountRig.SouthAdmin);
        var principal = AccountRig.Person(AccountRig.SouthAdmin, AccessControlService.RoleNormalUser, AccessControlService.RoleClusterAdmin);
        var reader = await rig.Readers.ForAsync(principal);

        Assert.True(await rig.SeesPurchaserDataAsync(reader, rig.Named));
        Assert.False(await rig.SeesPurchaserDataAsync(reader, rig.Other));
        Assert.DoesNotContain("north", reader.ClusterIds); // the grant never makes them North's
        var editor = await rig.Readers.EditorForAsync(principal);
        Assert.NotNull(editor);
        Assert.DoesNotContain("north", editor.ClusterIds); // so no Manage link, hand-over, status change or value on North's battery
        Assert.DoesNotContain("north", await rig.Accounts.Access.GetAdministeredClusterIdsForUserAsync(principal));
    }

    [Fact]
    public async Task AGuest_ShouldChangeNothingAndManageNothing()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync();
        var principal = AccountRig.Person(GuestRig.Guest, AccessControlService.RoleNormalUser);

        Assert.Null(await rig.Readers.EditorForAsync(principal)); // no hand-overs, status changes or values
        Assert.False(AccessControlService.IsAdmin(principal));
        Assert.False(principal.IsInRole(AccessControlService.RoleClusterAdmin)); // the cluster admin pages' policy
        Assert.Empty(await rig.Accounts.Access.GetAdministeredClusterIdsForUserAsync(principal));
        Assert.Empty(await rig.Accounts.ClustersOfAsync(GuestRig.Guest));
        var signedIn = await rig.Accounts.Auth.CreatePrincipalForUserAsync(GuestRig.Guest);
        Assert.NotNull(signedIn);
        Assert.False(signedIn.IsInRole(AccessControlService.RoleClusterAdmin));
        Assert.False(signedIn.IsInRole(AccessControlService.RoleAdmin));
    }

    [Fact]
    public async Task ADemoAdmin_ShouldNotGiveAccessToARealBattery()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.Accounts.Database.GetCollection<BsonDocument>("users").UpdateOneAsync(
            Builders<BsonDocument>.Filter.Eq("email", AccountRig.NorthAdmin), Builders<BsonDocument>.Update.Set(ClusterRepository.DemoMark, true));

        var page = await rig.GrantAsync();

        Assert.NotNull(page.TempData["ErrorMessage"]);
        Assert.Empty(await rig.Grants.ListAsync(null));
        Assert.Null(await rig.Accounts.Clusters.GetUserByEmailAsync(GuestRig.Guest));
    }

    [Fact]
    public async Task DeletingTheAccountOrTheCustomer_ShouldDeleteItsGrants()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync();
        await rig.Accounts.Clusters.DeleteUserAsync(GuestRig.Guest);
        Assert.Empty(await rig.Grants.ListAsync(null));

        await rig.GrantAsync();
        await rig.Accounts.Clusters.DeleteClusterAsync("north");
        Assert.Empty(await rig.Grants.ListAsync(null));
    }
}
