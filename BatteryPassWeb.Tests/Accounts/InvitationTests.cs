using BatteryPassWeb.Controllers;
using BatteryPassWeb.Models.ViewModels;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Accounts;

/// <summary>
/// G5a, finding U15 and decisions 51, 77 and 144: "Add user" doesn't ask for a password. The app makes the account and a
/// one-time password that the admin's page shows once (the app sends no e-mail); the admin gives it to the person, who
/// chooses their own password at the first sign-in. The invitation lasts 7 days; "Make a new one-time password" replaces
/// it, before or after it expires. The lists show who is invited.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class InvitationTests(MongoFixture mongo)
{
    private const string NewPerson = "new.person@example.test";
    private const string Chosen = "my-very-own-password-1";

    private static async Task<AccountRig> StartAsync(MongoFixture mongo, MutableTimeProvider? clock = null) =>
        await AccountRig.StartAsync(mongo, options => options.AppBaseUrl = "https://www.example.test/", clock);

    private static async Task<AdminController> TeamAddsAsync(AccountRig rig, string email = NewPerson, params (string, string)[] more)
    {
        var page = AccountRig.Form(rig.TeamMember(), [("name", "New Person"), ("email", email), ("systemRole", "member"), .. more]);
        await page.SaveUser(CancellationToken.None);
        return page;
    }

    private static async Task<ClusterAdminController> NorthAddsAsync(AccountRig rig, string email = NewPerson)
    {
        var page = AccountRig.Form(rig.ClusterAdmin(AccountRig.NorthAdmin), ("name", "New Person"), ("email", email), ("clusterId", "north"), ("role", "member"));
        await page.SaveUser(CancellationToken.None);
        return page;
    }

    private static async Task<LoginAuthenticationStatus> SignInAsync(AccountRig rig, string email, string password) =>
        (await rig.Auth.AuthenticateLoginAsync(email, password)).Status;

    private static async Task<long> EventsAsync(AccountRig rig, string eventType) =>
        await rig.Database.GetCollection<BsonDocument>("applicationAuditEvents").CountDocumentsAsync(Builders<BsonDocument>.Filter.Eq("eventType", eventType));

    private static async Task<UserViewModel> TeamRowAsync(AccountRig rig, string email)
    {
        var page = Assert.IsType<ViewResult>(await rig.TeamMember().Clusters("users", null, CancellationToken.None));
        return Assert.IsType<AdminClusterViewModel>(page.Model).Users.Single(user => user.Email == email);
    }

    private static async Task<UserViewModel> NorthRowAsync(AccountRig rig, string email)
    {
        var page = Assert.IsType<ViewResult>(await rig.ClusterAdmin(AccountRig.NorthAdmin).Users(null, CancellationToken.None));
        return Assert.IsType<AdminClusterViewModel>(page.Model).Users.Single(user => user.Email == email);
    }

    /// <summary>Every document of every collection, as text: a password must be in none of them (only its hash).</summary>
    internal static async Task<string> EverythingStoredAsync(AccountRig rig)
    {
        var all = new System.Text.StringBuilder();
        foreach (var name in await (await rig.Database.ListCollectionNamesAsync()).ToListAsync())
        {
            foreach (var document in await rig.Database.GetCollection<BsonDocument>(name).Find(FilterDefinition<BsonDocument>.Empty).ToListAsync())
            {
                all.AppendLine(document.ToJson());
            }
        }

        return all.ToString();
    }

    [Fact]
    public async Task TheTeamsAddUser_ShouldMakeTheAccount_AndShowAOneTimePasswordOnce()
    {
        using var rig = await StartAsync(mongo);

        var page = await TeamAddsAsync(rig);

        Assert.NotNull(await rig.Clusters.GetUserByEmailAsync(NewPerson));
        var shown = AccountRig.Shown(page);
        Assert.False(string.IsNullOrEmpty(shown));
        var line = Assert.IsType<string>(page.TempData[PasswordShownOnce.LineKey]);
        Assert.StartsWith("Give this one-time password to New Person. It works until ", line, StringComparison.Ordinal);
        Assert.EndsWith(" (UTC); at the first log-in they choose their own.", line, StringComparison.Ordinal);
        Assert.DoesNotContain(shown!, line, StringComparison.Ordinal);
        Assert.Equal(Invitations.Added, page.TempData["StatusMessage"]);
        Assert.Null(page.TempData["ErrorMessage"]);
        Assert.Equal(1, await EventsAsync(rig, Invitations.InvitedEvent));
        Assert.Equal(LoginAuthenticationStatus.RequiresTemporaryPasswordChange, await SignInAsync(rig, NewPerson, shown!));
    }

    [Fact]
    public async Task TheOneTimePassword_ShouldBeStoredNowhere_AndBeInNoAuditLine()
    {
        using var rig = await StartAsync(mongo);

        var team = AccountRig.Shown(await TeamAddsAsync(rig))!;
        var north = AccountRig.Shown(await NorthAddsAsync(rig, "second.person@example.test"))!;
        var again = AccountRig.Form(rig.TeamMember(), ("email", NewPerson));
        await again.SendInvitation(CancellationToken.None);

        var stored = await EverythingStoredAsync(rig);
        foreach (var password in new[] { team, north, AccountRig.Shown(again)! })
        {
            Assert.DoesNotContain(password, stored, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task TheShownOncePart_ShouldReadThePasswordOnce_AndNeverBeCached()
    {
        var view = await File.ReadAllTextAsync(DppTestFiles.RepoFile("web", "Views", "Shared", "_PasswordShownOnce.cshtml"));

        Assert.Contains("TempData[BatteryPassWeb.Services.PasswordShownOnce.PasswordKey]", view, StringComparison.Ordinal); // a read, not a Peek: gone after this page
        Assert.DoesNotContain("Peek", view, StringComparison.Ordinal);
        Assert.Contains("no-store", view, StringComparison.Ordinal);
        Assert.Contains("data-copy-id-button", view, StringComparison.Ordinal);
        foreach (var page in new[] { new[] { "Admin", "Clusters.cshtml" }, new[] { "ClusterAdmin", "Users.cshtml" } })
        {
            Assert.Contains("_PasswordShownOnce", await File.ReadAllTextAsync(DppTestFiles.RepoFile(["web", "Views", .. page])), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ATypedPassword_ShouldBeIgnored_WhenANewAccountIsMade()
    {
        using var rig = await StartAsync(mongo);

        var team = await TeamAddsAsync(rig, NewPerson, ("password", AccountRig.Typed), ("passwordConfirmation", AccountRig.Typed));
        var north = await NorthAddsAsync(rig, "second.person@example.test");

        Assert.False(await rig.GetsInAsync(NewPerson, AccountRig.Typed));
        Assert.NotEqual(AccountRig.Typed, AccountRig.Shown(team));
        Assert.NotNull(AccountRig.Shown(north));
    }

    [Fact]
    public async Task TheInvitedPerson_ShouldChooseTheirOwnPassword_AtTheFirstSignIn()
    {
        using var rig = await StartAsync(mongo);
        var oneTime = AccountRig.Shown(await TeamAddsAsync(rig))!;
        Assert.Equal(LoginAuthenticationStatus.RequiresTemporaryPasswordChange, await SignInAsync(rig, NewPerson, oneTime));

        var login = rig.LoginPage();
        await login.ChangeTemporaryPassword(new TemporaryPasswordChangeViewModel
        {
            Email = NewPerson,
            TemporaryPassword = oneTime,
            Password = Chosen,
            PasswordConfirmation = Chosen,
        }, CancellationToken.None);

        Assert.True(await rig.SignsInAsync(NewPerson, Chosen));
        Assert.False(await rig.SignsInAsync(NewPerson, oneTime));
        Assert.Equal(1, await EventsAsync(rig, Invitations.AcceptedEvent));
        Assert.Null((await TeamRowAsync(rig, NewPerson)).Invitation);
    }

    [Fact]
    public async Task TheInvitation_ShouldWorkForSevenDays_AndNotAfter()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var rig = await StartAsync(mongo, clock);
        var oneTime = AccountRig.Shown(await TeamAddsAsync(rig))!;

        clock.Now = clock.Now.AddDays(7).AddMinutes(-1);
        Assert.Equal(LoginAuthenticationStatus.RequiresTemporaryPasswordChange, await SignInAsync(rig, NewPerson, oneTime));

        clock.Now = clock.Now.AddMinutes(2);
        Assert.Equal(LoginAuthenticationStatus.Invalid, await SignInAsync(rig, NewPerson, oneTime));
        Assert.False(await rig.Auth.ConsumeTemporaryPasswordAsync(NewPerson, oneTime, Chosen));
    }

    [Fact]
    public async Task UsingAnExpiredInvitation_ShouldBeNotedOncePerAccountAndDay()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var rig = await StartAsync(mongo, clock);
        var oneTime = AccountRig.Shown(await TeamAddsAsync(rig))!;
        clock.Now = clock.Now.AddDays(8);

        await SignInAsync(rig, NewPerson, oneTime);
        await SignInAsync(rig, NewPerson, oneTime);
        await SignInAsync(rig, NewPerson, "a-wrong-guess-1"); // not the invitation's password: nothing to note
        Assert.Equal(1, await EventsAsync(rig, Invitations.ExpiredTriedEvent));

        clock.Now = clock.Now.AddDays(1);
        await SignInAsync(rig, NewPerson, oneTime);
        Assert.Equal(2, await EventsAsync(rig, Invitations.ExpiredTriedEvent));
    }

    [Fact]
    public async Task TheUsersLists_ShouldShowInvited_ThenExpired()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var rig = await StartAsync(mongo, clock);
        await NorthAddsAsync(rig);

        var team = await TeamRowAsync(rig, NewPerson);
        Assert.StartsWith("Invited, not logged in yet (until ", team.Invitation, StringComparison.Ordinal);
        Assert.True(team.InvitationOpen);
        Assert.StartsWith("Invited, not logged in yet (until ", (await NorthRowAsync(rig, NewPerson)).Invitation, StringComparison.Ordinal);
        Assert.Null((await TeamRowAsync(rig, AccountRig.NorthUser)).Invitation); // an account that has a password shows nothing
        Assert.False((await TeamRowAsync(rig, AccountRig.NorthUser)).InvitationOpen);

        clock.Now = clock.Now.AddDays(8);
        Assert.Equal(Invitations.ExpiredWords, (await TeamRowAsync(rig, NewPerson)).Invitation);
        Assert.Equal(Invitations.ExpiredWords, (await NorthRowAsync(rig, NewPerson)).Invitation);
    }

    [Fact]
    public async Task ANewOneTimePassword_ShouldReplaceTheOldOne_BeforeExpiry()
    {
        using var rig = await StartAsync(mongo);
        var first = AccountRig.Shown(await TeamAddsAsync(rig))!;

        var page = AccountRig.Form(rig.TeamMember(), ("email", NewPerson));
        await page.SendInvitation(CancellationToken.None);
        var second = AccountRig.Shown(page)!;

        Assert.Equal(Invitations.MadeAgain, page.TempData["StatusMessage"]);
        Assert.NotEqual(first, second);
        Assert.StartsWith("Give this one-time password to New Person.", Assert.IsType<string>(page.TempData[PasswordShownOnce.LineKey]), StringComparison.Ordinal);
        Assert.Equal(LoginAuthenticationStatus.Invalid, await SignInAsync(rig, NewPerson, first));
        Assert.Equal(LoginAuthenticationStatus.RequiresTemporaryPasswordChange, await SignInAsync(rig, NewPerson, second));
        Assert.Equal(1, await EventsAsync(rig, Invitations.ResentEvent));
    }

    [Fact]
    public async Task ANewOneTimePassword_ShouldWorkAfterExpiry()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var rig = await StartAsync(mongo, clock);
        await NorthAddsAsync(rig);
        clock.Now = clock.Now.AddDays(10);

        var page = AccountRig.Form(rig.ClusterAdmin(AccountRig.NorthAdmin), ("email", NewPerson));
        await page.SendInvitation(CancellationToken.None);

        Assert.Equal(LoginAuthenticationStatus.RequiresTemporaryPasswordChange, await SignInAsync(rig, NewPerson, AccountRig.Shown(page)!));
        Assert.StartsWith("Invited, not logged in yet", (await TeamRowAsync(rig, NewPerson)).Invitation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ANewOneTimePassword_ShouldNotBeMade_ForAnAccountWithAPassword()
    {
        using var rig = await StartAsync(mongo);

        var team = AccountRig.Form(rig.TeamMember(), ("email", AccountRig.NorthUser));
        await team.SendInvitation(CancellationToken.None);
        var north = AccountRig.Form(rig.ClusterAdmin(AccountRig.NorthAdmin), ("email", AccountRig.NorthUser));
        await north.SendInvitation(CancellationToken.None);

        Assert.Null(AccountRig.Shown(team));
        Assert.Null(AccountRig.Shown(north));
        Assert.Equal(Invitations.NoOpenInvitation, team.TempData["ErrorMessage"]);
        Assert.Equal(Invitations.NoOpenInvitation, north.TempData["ErrorMessage"]);
        Assert.True(await rig.SignsInAsync(AccountRig.NorthUser, AccountRig.Password));
    }

    [Fact]
    public async Task AClusterAdmin_ShouldNotMakeANewOneTimePassword_ForAnotherCustomersPerson()
    {
        using var rig = await StartAsync(mongo);
        await AccountRig.Form(rig.ClusterAdmin(AccountRig.SouthAdmin), ("name", "South New"), ("email", "south.new@example.test"), ("clusterId", "south"), ("role", "member"))
            .SaveUser(CancellationToken.None);

        var north = AccountRig.Form(rig.ClusterAdmin(AccountRig.NorthAdmin), ("email", "south.new@example.test"));
        await north.SendInvitation(CancellationToken.None);

        Assert.Null(AccountRig.Shown(north));
        Assert.Equal(AccessControlService.CantChangeThisAccount, north.TempData["ErrorMessage"]);
    }

    [Fact]
    public async Task AClusterAdmin_ShouldNotMakeANewOneTimePassword_ForTheirPersonWhoIsAlsoInAnotherCustomer()
    {
        using var rig = await StartAsync(mongo);
        var first = AccountRig.Shown(await NorthAddsAsync(rig))!; // made in north: north's admin could make a new one until...
        await rig.Clusters.UpsertClusterMembershipAsync(NewPerson, "south", AccessControlService.RoleNormalUser); // ...the team adds them to south too (R19)

        var north = AccountRig.Form(rig.ClusterAdmin(AccountRig.NorthAdmin), ("email", NewPerson));
        await north.SendInvitation(CancellationToken.None);

        Assert.Equal(AccessControlService.CantChangeThisAccount, north.TempData["ErrorMessage"]);
        Assert.Null(north.TempData["StatusMessage"]);
        Assert.Null(AccountRig.Shown(north));
        Assert.Equal(LoginAuthenticationStatus.RequiresTemporaryPasswordChange, await SignInAsync(rig, NewPerson, first)); // nothing changed
        var team = AccountRig.Form(rig.TeamMember(), ("email", NewPerson));
        await team.SendInvitation(CancellationToken.None);
        Assert.Equal(Invitations.MadeAgain, team.TempData["StatusMessage"]); // the team still can
    }

    [Fact]
    public async Task OnlyTheTeamAndClusterAdmins_ShouldReachTheInvitationButtons()
    {
        static T? Attribute<T>(Type type, string? method = null) where T : Attribute =>
            (method is null ? type : (System.Reflection.MemberInfo)type.GetMethod(method)!).GetCustomAttributes(typeof(T), true).OfType<T>().FirstOrDefault();

        Assert.Equal("AdminOnly", Attribute<AuthorizeAttribute>(typeof(AdminController))!.Policy);
        Assert.Equal("ClusterAdminOrAdmin", Attribute<AuthorizeAttribute>(typeof(ClusterAdminController))!.Policy);
        Assert.Equal("clusters/send-invitation", Attribute<HttpPostAttribute>(typeof(AdminController), nameof(AdminController.SendInvitation))!.Template);
        Assert.Equal("users/send-invitation", Attribute<HttpPostAttribute>(typeof(ClusterAdminController), nameof(ClusterAdminController.SendInvitation))!.Template);
        Assert.NotNull(Attribute<ValidateAntiForgeryTokenAttribute>(typeof(AdminController), nameof(AdminController.SendInvitation)));
        Assert.NotNull(Attribute<ValidateAntiForgeryTokenAttribute>(typeof(ClusterAdminController), nameof(ClusterAdminController.SendInvitation)));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task AClusterAdminsAddUser_ShouldInviteANewPerson_AndOnlyAddAnExistingOne()
    {
        using var rig = await StartAsync(mongo);

        var added = await NorthAddsAsync(rig);
        Assert.Equal(Invitations.Added, added.TempData["StatusMessage"]);
        Assert.NotNull(AccountRig.Shown(added));
        Assert.Contains("north", await rig.ClustersOfAsync(NewPerson));

        var existing = AccountRig.Form(rig.ClusterAdmin(AccountRig.NorthAdmin), ("email", AccountRig.SouthUser), ("clusterId", "north"), ("role", "member"));
        await existing.SaveUser(CancellationToken.None);
        Assert.Equal(ClusterAdminController.AlreadyHasAnAccount, existing.TempData["StatusMessage"]);
        Assert.Null(AccountRig.Shown(existing)); // no new password for an account that exists
        Assert.True(await rig.SignsInAsync(AccountRig.SouthUser, AccountRig.Password));
    }

    [Fact]
    public async Task TheTeamsAddUser_ShouldStillRefuseAnExistingAddress()
    {
        using var rig = await StartAsync(mongo);

        var page = await TeamAddsAsync(rig, AccountRig.NorthUser);

        Assert.Equal(AdminController.AlreadyHasAnAccount, page.TempData["ErrorMessage"]);
        Assert.Null(AccountRig.Shown(page));
        Assert.Contains("openUser=", Assert.IsType<RedirectResult>(await AccountRig.Form(rig.TeamMember(), ("email", AccountRig.NorthUser)).SaveUser(CancellationToken.None)).Url, StringComparison.Ordinal);
        Assert.Equal("North User", await rig.NameOfAsync(AccountRig.NorthUser));
        Assert.True(await rig.SignsInAsync(AccountRig.NorthUser, AccountRig.Password));
    }

    [Fact]
    public async Task ATemporaryPassword_ShouldAlsoEndAnInvitation_WhenItIsUsed()
    {
        using var rig = await StartAsync(mongo);
        await TeamAddsAsync(rig);
        var temporary = await rig.TemporaryPasswordAsync(NewPerson);

        Assert.Equal(OneTimePasswordUse.FirstPasswordChosen, await rig.Auth.ConsumeOneTimePasswordAsync(NewPerson, temporary, Chosen));

        Assert.True(await rig.SignsInAsync(NewPerson, Chosen));
        Assert.Null((await TeamRowAsync(rig, NewPerson)).Invitation);
    }

    [Fact]
    public async Task ATemporaryPasswordTheTeamSets_ShouldReplaceTheInvitationsOneTimePassword()
    {
        using var rig = await StartAsync(mongo);
        var invitation = AccountRig.Shown(await TeamAddsAsync(rig))!;

        var page = AccountRig.Form(rig.TeamMember(), ("change", "password"), ("email", NewPerson), ("password", AccountRig.Typed));
        await page.SaveUser(CancellationToken.None);

        Assert.Equal(AccountRig.Typed, AccountRig.Shown(page));
        Assert.Equal(LoginAuthenticationStatus.Invalid, await SignInAsync(rig, NewPerson, invitation));
        Assert.Equal(LoginAuthenticationStatus.RequiresTemporaryPasswordChange, await SignInAsync(rig, NewPerson, AccountRig.Typed));
        Assert.Equal(OneTimePasswordUse.FirstPasswordChosen, await rig.Auth.ConsumeOneTimePasswordAsync(NewPerson, AccountRig.Typed, Chosen));
        Assert.Null((await TeamRowAsync(rig, NewPerson)).Invitation);
        Assert.False((await TeamRowAsync(rig, NewPerson)).InvitationOpen);
    }
}
