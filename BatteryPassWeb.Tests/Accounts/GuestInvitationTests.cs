using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Accounts;

/// <summary>
/// R13 (E6a): giving guest access. A new address gets an account and G5's invitation: a one-time password the admin's
/// page shows once, for the admin to give (decision 144: no e-mail). An existing account gets the grant only, its name
/// and password as they are (P1, R19). The users page lists the guests apart.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class GuestInvitationTests(MongoFixture mongo)
{
    [Fact]
    public async Task ANewAddress_ShouldGetAnAccountAndTheGuestInvitation()
    {
        using var rig = await GuestRig.StartAsync(mongo);

        var page = await rig.GrantAsync(endDate: "2027-03-31");

        Assert.Equal(GuestAccessController.GrantedNew, page.TempData["StatusMessage"]);
        var account = await rig.Accounts.Clusters.GetUserByEmailAsync(GuestRig.Guest);
        Assert.NotNull(account);
        Assert.Equal("Guest Person", BsonHelpers.GetString(account, "name"));
        Assert.True(Invitations.IsOpen(account));
        Assert.Empty(await rig.Accounts.ClustersOfAsync(GuestRig.Guest)); // a guest joins no customer
        var shown = AccountRig.Shown(page);
        Assert.False(string.IsNullOrEmpty(shown));
        var line = Assert.IsType<string>(page.TempData[PasswordShownOnce.LineKey]);
        Assert.StartsWith("Give this one-time password to Guest Person. It works until ", line, StringComparison.Ordinal); // the one-time password's 7 days, as G5's
        Assert.Contains(GuestRig.Start.AddDays(Invitations.Days).UtcDateTime.ToString("d MMMM yyyy, HH:mm", System.Globalization.CultureInfo.InvariantCulture), line, StringComparison.Ordinal);
        var grant = Assert.Single(await rig.Grants.ListAsync(null));
        Assert.True(grant.MadeAccount);
        Assert.Equal("Invited, not logged in yet", rig.Grants.StateWords(grant, account));

        // The one-time password works, and the stored request is G5's invitation, as a hash only.
        Assert.Equal(1, await rig.Accounts.Database.GetCollection<BsonDocument>("passwordResetRequests").CountDocumentsAsync(Builders<BsonDocument>.Filter.Eq("kind", OneTimePasswordKinds.Invite)));
        Assert.DoesNotContain(shown!, await InvitationTests.EverythingStoredAsync(rig.Accounts), StringComparison.Ordinal);
        Assert.Equal(LoginAuthenticationStatus.RequiresTemporaryPasswordChange, (await rig.Accounts.Auth.AuthenticateLoginAsync(GuestRig.Guest, shown!)).Status);
    }

    [Fact]
    public async Task AnExistingAccount_ShouldGetTheGrantOnly()
    {
        using var rig = await GuestRig.StartAsync(mongo);

        var page = await rig.GrantAsync(email: AccountRig.SouthUser);

        Assert.Equal(GuestAccessController.GrantedExisting, page.TempData["StatusMessage"]);
        Assert.Null(AccountRig.Shown(page)); // no new password for an account that has one
        Assert.Equal("South User", await rig.Accounts.NameOfAsync(AccountRig.SouthUser));
        Assert.True(await rig.Accounts.SignsInAsync(AccountRig.SouthUser, AccountRig.Password));
        Assert.Equal(["south"], await rig.Accounts.ClustersOfAsync(AccountRig.SouthUser));
        var grant = Assert.Single(await rig.Grants.ListAsync(null));
        Assert.False(grant.MadeAccount);
        Assert.Equal("Active until 20 Dec 2026", rig.Grants.StateWords(grant, await rig.Accounts.Clusters.GetUserByEmailAsync(AccountRig.SouthUser)));

        // The south user keeps their own customer's batteries and reads North's named battery as a guest.
        var reader = await rig.Readers.ForAsync(AccountRig.Person(AccountRig.SouthUser, AccessControlService.RoleNormalUser));
        Assert.Equal(["south"], reader.ClusterIds);
        Assert.True(await rig.SeesPurchaserDataAsync(reader, rig.Named));
        Assert.False(await rig.SeesPurchaserDataAsync(reader, rig.Other));
    }

    [Theory]
    [InlineData("2026-12-07", GuestAccess.EndDateTooSoon)]
    [InlineData("2027-12-08", GuestAccess.EndDateTooFar)]
    [InlineData("", GuestAccessController.NoEndDate)]
    [InlineData("31/12/2026", GuestAccessController.NoEndDate)]
    public async Task TheEndDate_ShouldBeRequiredFromTomorrowToAYearAhead(string endDate, string problem)
    {
        using var rig = await GuestRig.StartAsync(mongo);

        var page = await rig.GrantAsync(endDate: endDate);

        Assert.Equal(problem, page.TempData["ErrorMessage"]);
        Assert.Empty(await rig.Grants.ListAsync(null));
        Assert.Null(await rig.Accounts.Clusters.GetUserByEmailAsync(GuestRig.Guest));
    }

    [Fact]
    public async Task OnlyTheCustomersOwnBatteries_ShouldBeNamed()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.Store.SetPackClusterAsync(rig.Other, "south");

        var page = await rig.GrantAsync(pack: rig.Other);
        Assert.Equal(GuestAccessController.NotTheCustomersBattery, page.TempData["ErrorMessage"]);

        var none = GuestRig.Form(rig.As(AccountRig.NorthAdmin), ("name", "Guest"), ("email", GuestRig.Guest), ("clusterId", "north"), ("endDate", "2026-12-20"));
        await none.Grant(CancellationToken.None);
        Assert.Equal(GuestAccessController.NoBatteries, none.TempData["ErrorMessage"]);
        Assert.Empty(await rig.Grants.ListAsync(null));
    }

    [Fact]
    public async Task AnotherCustomersAdmin_ShouldNotGrantOnNorth()
    {
        using var rig = await GuestRig.StartAsync(mongo);

        var page = await rig.GrantAsync(by: AccountRig.SouthAdmin);

        Assert.IsType<NotFoundResult>(await page.Grant(CancellationToken.None));
        Assert.Empty(await rig.Grants.ListAsync(null));
    }

    [Fact]
    public async Task TheTeam_ShouldGrantOnAnyCustomer()
    {
        using var rig = await GuestRig.StartAsync(mongo);

        var page = await rig.GrantAsync(by: AccountRig.Team);

        Assert.Null(page.TempData["ErrorMessage"]);
        Assert.Single(await rig.Grants.ListAsync(null));
    }

    [Fact]
    public async Task ASecondOpenGrantForTheSamePerson_ShouldBeRefused_AndACustomersUserIsNoGuest()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync();

        Assert.Equal(GuestAccessController.AlreadyAGuest, (await rig.GrantAsync()).TempData["ErrorMessage"]);
        Assert.Equal(GuestAccessController.AlreadyAUser, (await rig.GrantAsync(email: AccountRig.NorthUser)).TempData["ErrorMessage"]);
        Assert.Single(await rig.Grants.ListAsync(null));
    }

    [Fact]
    public async Task ACustomerAdmin_ShouldMakeTheGuestANewOneTimePassword()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        var first = AccountRig.Shown(await rig.GrantAsync())!;
        var grant = Assert.Single(await rig.Grants.ListAsync(null));

        var page = GuestRig.Form(rig.As(AccountRig.NorthAdmin), ("id", grant.Id));
        await page.SendInvitation(CancellationToken.None);
        var second = AccountRig.Shown(page)!;

        Assert.Equal(Invitations.MadeAgain, page.TempData["StatusMessage"]);
        Assert.NotEqual(first, second);
        Assert.Equal(LoginAuthenticationStatus.Invalid, (await rig.Accounts.Auth.AuthenticateLoginAsync(GuestRig.Guest, first)).Status);
        Assert.Equal(LoginAuthenticationStatus.RequiresTemporaryPasswordChange, (await rig.Accounts.Auth.AuthenticateLoginAsync(GuestRig.Guest, second)).Status);
    }

    [Fact]
    public async Task TheUsersPage_ShouldListTheGuestsApart()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync();
        await rig.GrantAsync(email: AccountRig.SouthUser);

        var users = rig.Accounts.ClusterAdmin(AccountRig.NorthAdmin);
        var result = Assert.IsType<ViewResult>(await users.Users(null, CancellationToken.None, rig.Accounts.Services.GetService(typeof(BatteryPassWeb.Dpp.Pages.GuestPages)) as BatteryPassWeb.Dpp.Pages.GuestPages));
        var guests = Assert.IsType<BatteryPassWeb.Dpp.Pages.GuestsView>(result.ViewData[BatteryPassWeb.Dpp.Pages.GuestPages.ViewKey]);

        Assert.Equal(new[] { GuestRig.Guest, AccountRig.SouthUser }.Order(StringComparer.Ordinal), guests.Rows.Select(row => row.Email).Order(StringComparer.Ordinal));
        Assert.All(guests.Rows, row => Assert.Equal(["VPC8C05-6788"], row.Batteries.Select(battery => battery.Serial)));
        Assert.Contains(guests.Rows, row => row.State == "Invited, not logged in yet");
        Assert.Contains(guests.Rows, row => row.State == "Active until 20 Dec 2026");
        Assert.Equal(["VPC8C05-6788", "VPC8C05-6790"], guests.Choices.Single(choice => choice.ClusterId == "north").Batteries.Select(battery => battery.Serial).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(guests.Choices, choice => choice.ClusterId == "south");
        var model = Assert.IsType<BatteryPassWeb.Models.ViewModels.AdminClusterViewModel>(result.Model);
        Assert.DoesNotContain(model.Users, user => user.Email == GuestRig.Guest); // not one of the customer's users
    }

    [Fact]
    public async Task ANamedBatteryWhosePassportIsMarked_ShouldStayOnOffer_AndInTheChangeForm()
    {
        // North's users still list a battery whose passport is marked invalid (decision 34), so the guest still reads it.
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync();
        var active = (await rig.Store.GetActiveVersionAsync(rig.Named))!;
        await rig.Store.SetVersionStatusAsync(active.Id, BatteryPassWeb.Dpp.Store.DppStatuses.Invalid, GuestRig.Start.UtcDateTime);

        var guests = await rig.Accounts.Services.GetRequiredService<BatteryPassWeb.Dpp.Pages.GuestPages>().ForAsync(new HashSet<string>(["north"]));

        var row = Assert.Single(guests.Rows);
        Assert.Equal(["VPC8C05-6788"], row.Batteries.Select(battery => battery.Serial));
        Assert.Contains("VPC8C05-6788", guests.Choices.Single(choice => choice.ClusterId == "north").Batteries.Select(battery => battery.Serial));
        Assert.Contains(rig.Named, guests.ChangeChoices(row).Select(battery => battery.PackId)); // Save keeps it ticked
    }

    [Fact]
    public void TheUsersPage_ShouldShowTheGuestsAndTheGrantDialog()
    {
        var users = File.ReadAllText(BatteryPassWeb.Tests.Dpp.DppTestFiles.RepoFile("web", "Views", "ClusterAdmin", "Users.cshtml"));
        var guests = File.ReadAllText(BatteryPassWeb.Tests.Dpp.DppTestFiles.RepoFile("web", "Views", "ClusterAdmin", "_Guests.cshtml"));

        Assert.Contains("@await Html.PartialAsync(\"_Guests\"", users, StringComparison.Ordinal);
        Assert.Contains("action=\"/cluster-admin/guests/grant\"", guests, StringComparison.Ordinal);
        Assert.Contains("action=\"/cluster-admin/guests/change\"", guests, StringComparison.Ordinal);
        Assert.Contains("action=\"/cluster-admin/guests/end\"", guests, StringComparison.Ordinal);
        Assert.Contains("action=\"/cluster-admin/guests/send-invitation\"", guests, StringComparison.Ordinal);
        Assert.Contains("<h2>Guests</h2>", guests, StringComparison.Ordinal);
        Assert.Contains("type=\"date\" name=\"endDate\"", guests, StringComparison.Ordinal);
        Assert.Equal(4, System.Text.RegularExpressions.Regex.Matches(guests, "@Html.AntiForgeryToken\\(\\)").Count);
        Assert.Contains("Model.ChangeChoices(row)", guests, StringComparison.Ordinal);
        var team = File.ReadAllText(BatteryPassWeb.Tests.Dpp.DppTestFiles.RepoFile("web", "Views", "Admin", "Clusters.cshtml"));
        Assert.Contains("href=\"#guests\" data-guests-link", team, StringComparison.Ordinal); // the team's own Guests section (decision 145, item 5)
    }

    [Fact]
    public void EveryGuestAction_ShouldCheckTheAntiForgeryToken()
    {
        foreach (var name in new[] { "Grant", "Change", "End", "SendInvitation" })
        {
            var method = typeof(GuestAccessController).GetMethod(name)!;
            Assert.NotNull(method.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false).SingleOrDefault());
            Assert.NotNull(method.GetCustomAttributes(typeof(HttpPostAttribute), false).SingleOrDefault());
        }

        var policy = (Microsoft.AspNetCore.Authorization.AuthorizeAttribute)typeof(GuestAccessController).GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), false).Single();
        Assert.Equal("ClusterAdminOrAdmin", policy.Policy);
    }
}
