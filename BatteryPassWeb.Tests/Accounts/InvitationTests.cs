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
/// G5a, finding U15 and decisions 51 and 77: "Add user" no longer asks for a password. The app makes the account, e-mails
/// a one-time password through the reset flow, and the person chooses their own password at the first sign-in. The
/// invitation lasts 7 days; "Send a new invitation" replaces it, before or after it expires. The lists show who is invited.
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

    [Fact]
    public async Task TheTeamsAddUser_ShouldMakeTheAccount_AndEmailAnInvitation()
    {
        using var rig = await StartAsync(mongo);

        var page = await TeamAddsAsync(rig);

        Assert.NotNull(await rig.Clusters.GetUserByEmailAsync(NewPerson));
        var mail = Assert.Single(rig.Mail.Mails);
        Assert.Equal(OneTimePasswordMail.Invite, mail.Kind);
        Assert.Equal(NewPerson, mail.Email);
        Assert.Equal("New Person", mail.Name);
        Assert.Equal("https://www.example.test/login", mail.SignInUrl);
        Assert.InRange(mail.ValidUntil, DateTimeOffset.UtcNow.AddDays(7).AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(7).AddMinutes(5));
        Assert.Equal(Invitations.Added, page.TempData["StatusMessage"]);
        Assert.Null(page.TempData["ErrorMessage"]);
        Assert.Equal(1, await EventsAsync(rig, Invitations.InvitedEvent));
    }

    [Fact]
    public async Task ATypedPassword_ShouldBeIgnored_WhenANewAccountIsMade()
    {
        using var rig = await StartAsync(mongo);

        await TeamAddsAsync(rig, NewPerson, ("password", AccountRig.Typed), ("passwordConfirmation", AccountRig.Typed));
        await NorthAddsAsync(rig, "second.person@example.test");

        Assert.False(await rig.SignsInAsync(NewPerson, AccountRig.Typed));
        Assert.Equal(2, rig.Mail.Mails.Count);
    }

    [Fact]
    public async Task TheInvitedPerson_ShouldChooseTheirOwnPassword_AtTheFirstSignIn()
    {
        using var rig = await StartAsync(mongo);
        await TeamAddsAsync(rig);
        var oneTime = rig.Mail.LastTemporaryPassword;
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
        await TeamAddsAsync(rig);
        var oneTime = rig.Mail.LastTemporaryPassword;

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
        await TeamAddsAsync(rig);
        var oneTime = rig.Mail.LastTemporaryPassword;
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
    public async Task SendANewInvitation_ShouldReplaceTheOldOneTimePassword_BeforeExpiry()
    {
        using var rig = await StartAsync(mongo);
        await TeamAddsAsync(rig);
        var first = rig.Mail.LastTemporaryPassword;

        var page = AccountRig.Form(rig.TeamMember(), ("email", NewPerson));
        await page.SendInvitation(CancellationToken.None);
        var second = rig.Mail.LastTemporaryPassword;

        Assert.Equal(Invitations.SentAgain, page.TempData["StatusMessage"]);
        Assert.Equal(2, rig.Mail.Mails.Count(mail => mail.Kind == OneTimePasswordMail.Invite));
        Assert.Equal(LoginAuthenticationStatus.Invalid, await SignInAsync(rig, NewPerson, first));
        Assert.Equal(LoginAuthenticationStatus.RequiresTemporaryPasswordChange, await SignInAsync(rig, NewPerson, second));
        Assert.Equal(1, await EventsAsync(rig, Invitations.ResentEvent));
    }

    [Fact]
    public async Task SendANewInvitation_ShouldWorkAfterExpiry()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var rig = await StartAsync(mongo, clock);
        await NorthAddsAsync(rig);
        clock.Now = clock.Now.AddDays(10);

        await AccountRig.Form(rig.ClusterAdmin(AccountRig.NorthAdmin), ("email", NewPerson)).SendInvitation(CancellationToken.None);

        Assert.Equal(LoginAuthenticationStatus.RequiresTemporaryPasswordChange, await SignInAsync(rig, NewPerson, rig.Mail.LastTemporaryPassword));
        Assert.StartsWith("Invited, not logged in yet", (await TeamRowAsync(rig, NewPerson)).Invitation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendANewInvitation_ShouldSendNothing_ForAnAccountWithAPassword()
    {
        using var rig = await StartAsync(mongo);

        var team = AccountRig.Form(rig.TeamMember(), ("email", AccountRig.NorthUser));
        await team.SendInvitation(CancellationToken.None);
        var north = AccountRig.Form(rig.ClusterAdmin(AccountRig.NorthAdmin), ("email", AccountRig.NorthUser));
        await north.SendInvitation(CancellationToken.None);

        Assert.Empty(rig.Mail.Mails);
        Assert.Equal(Invitations.NoOpenInvitation, team.TempData["ErrorMessage"]);
        Assert.Equal(Invitations.NoOpenInvitation, north.TempData["ErrorMessage"]);
        Assert.True(await rig.SignsInAsync(AccountRig.NorthUser, AccountRig.Password));
    }

    [Fact]
    public async Task AClusterAdmin_ShouldNotSendANewInvitation_ForAnotherCustomersPerson()
    {
        using var rig = await StartAsync(mongo);
        await AccountRig.Form(rig.ClusterAdmin(AccountRig.SouthAdmin), ("name", "South New"), ("email", "south.new@example.test"), ("clusterId", "south"), ("role", "member"))
            .SaveUser(CancellationToken.None);
        rig.Mail.Mails.Clear();

        var north = AccountRig.Form(rig.ClusterAdmin(AccountRig.NorthAdmin), ("email", "south.new@example.test"));
        await north.SendInvitation(CancellationToken.None);

        Assert.Empty(rig.Mail.Mails);
        Assert.Equal(AccessControlService.CantChangeThisAccount, north.TempData["ErrorMessage"]);
    }

    [Fact]
    public async Task AClusterAdmin_ShouldNotSendANewInvitation_ToTheirPersonWhoIsAlsoInAnotherCustomer()
    {
        using var rig = await StartAsync(mongo);
        await NorthAddsAsync(rig); // made in north: north's admin could send a new invitation until...
        await rig.Clusters.UpsertClusterMembershipAsync(NewPerson, "south", AccessControlService.RoleNormalUser); // ...the team adds them to south too (R19)
        var mails = rig.Mail.Mails.Count;

        var north = AccountRig.Form(rig.ClusterAdmin(AccountRig.NorthAdmin), ("email", NewPerson));
        await north.SendInvitation(CancellationToken.None);

        Assert.Equal(AccessControlService.CantChangeThisAccount, north.TempData["ErrorMessage"]);
        Assert.Null(north.TempData["StatusMessage"]);
        Assert.Equal(mails, rig.Mail.Mails.Count);
        var team = AccountRig.Form(rig.TeamMember(), ("email", NewPerson));
        await team.SendInvitation(CancellationToken.None);
        Assert.Equal(Invitations.SentAgain, team.TempData["StatusMessage"]); // the team still can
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
        Assert.Equal(OneTimePasswordMail.Invite, Assert.Single(rig.Mail.Mails).Kind);
        Assert.Contains("north", await rig.ClustersOfAsync(NewPerson));

        var existing = AccountRig.Form(rig.ClusterAdmin(AccountRig.NorthAdmin), ("email", AccountRig.SouthUser), ("clusterId", "north"), ("role", "member"));
        await existing.SaveUser(CancellationToken.None);
        Assert.Equal(ClusterAdminController.AlreadyHasAnAccount, existing.TempData["StatusMessage"]);
        Assert.Single(rig.Mail.Mails); // no mail, no new password for an account that exists
        Assert.True(await rig.SignsInAsync(AccountRig.SouthUser, AccountRig.Password));
    }

    [Fact]
    public async Task TheTeamsAddUser_ShouldStillRefuseAnExistingAddress()
    {
        using var rig = await StartAsync(mongo);

        var page = await TeamAddsAsync(rig, AccountRig.NorthUser);

        Assert.Equal(AdminController.AlreadyHasAnAccount, page.TempData["ErrorMessage"]);
        Assert.Contains("openUser=", Assert.IsType<RedirectResult>(await AccountRig.Form(rig.TeamMember(), ("email", AccountRig.NorthUser)).SaveUser(CancellationToken.None)).Url, StringComparison.Ordinal);
        Assert.Empty(rig.Mail.Mails);
        Assert.Equal("North User", await rig.NameOfAsync(AccountRig.NorthUser));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task WhenTheMailCantGo_TheAccountIsStillMade_AndTheAdminIsTold(bool configured, bool fails)
    {
        using var rig = await StartAsync(mongo);
        rig.Mail.IsConfigured = configured;
        rig.Mail.Fails = fails;

        var team = await TeamAddsAsync(rig);
        var north = await NorthAddsAsync(rig, "second.person@example.test");

        Assert.NotNull(await rig.Clusters.GetUserByEmailAsync(NewPerson));
        Assert.NotNull(await rig.Clusters.GetUserByEmailAsync("second.person@example.test"));
        Assert.Equal(Invitations.CouldNotSend, team.TempData["ErrorMessage"]);
        Assert.Equal(Invitations.CouldNotSend, north.TempData["ErrorMessage"]);
        Assert.Equal(Invitations.NotSentWords, (await TeamRowAsync(rig, NewPerson)).Invitation);

        // Nothing on screen carries a one-time password: the only things the admin sees are these two messages.
        foreach (var page in new Controller[] { team, north })
        {
            Assert.All(page.TempData.Values.OfType<string>(), text => Assert.DoesNotMatch("[A-Za-z0-9!@$?_-]{16}", text));
        }

        rig.Mail.IsConfigured = true;
        rig.Mail.Fails = false;
        await AccountRig.Form(rig.TeamMember(), ("email", NewPerson)).SendInvitation(CancellationToken.None);
        Assert.Equal(LoginAuthenticationStatus.RequiresTemporaryPasswordChange, await SignInAsync(rig, NewPerson, rig.Mail.LastTemporaryPassword));
    }

    [Fact]
    public async Task AForgottenPassword_ShouldAlsoEndAnInvitation_WhenItIsUsed()
    {
        using var rig = await StartAsync(mongo);
        await TeamAddsAsync(rig);
        await rig.Auth.CreatePasswordResetAsync(NewPerson, "127.0.0.1", "http://localhost");
        await rig.Auth.MailsHandledAsync();
        var reset = rig.Mail.LastTemporaryPassword;

        Assert.Equal(OneTimePasswordUse.FirstPasswordChosen, await rig.Auth.ConsumeOneTimePasswordAsync(NewPerson, reset, Chosen));

        Assert.True(await rig.SignsInAsync(NewPerson, Chosen));
        Assert.Null((await TeamRowAsync(rig, NewPerson)).Invitation);
    }

    [Fact]
    public async Task APasswordTheTeamSets_ShouldEndTheInvitation()
    {
        using var rig = await StartAsync(mongo);
        await TeamAddsAsync(rig);

        await AccountRig.Form(rig.TeamMember(), ("change", "password"), ("email", NewPerson), ("password", AccountRig.Typed), ("passwordConfirmation", AccountRig.Typed))
            .SaveUser(CancellationToken.None);

        Assert.True(await rig.SignsInAsync(NewPerson, AccountRig.Typed));
        Assert.Null((await TeamRowAsync(rig, NewPerson)).Invitation);
        Assert.False((await TeamRowAsync(rig, NewPerson)).InvitationOpen);
    }
}
