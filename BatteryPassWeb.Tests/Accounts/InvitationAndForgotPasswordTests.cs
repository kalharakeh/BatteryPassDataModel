using BatteryPassWeb.Controllers;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Accounts;

/// <summary>
/// Decision 138, point 5 (package CL): a stranger who types an invited person's address into "Forgot password" must not cut
/// the invitation short. Cause: the reset made a one-time password for 60 minutes, and sending its mail closed every older
/// one (weak spot W5: only the newest works), the 7-day invitation's included. Now a reset for an account with an open
/// invitation lasts until the invitation ends; only the newest mail still works, and an account with a password is reset
/// for 60 minutes as before.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class InvitationAndForgotPasswordTests(MongoFixture mongo)
{
    private const string NewPerson = "new.person@example.test";
    private const string Chosen = "my-very-own-password-1";

    private static async Task<AccountRig> StartAsync(MongoFixture mongo, MutableTimeProvider clock) =>
        await AccountRig.StartAsync(mongo, options => options.AppBaseUrl = "https://www.example.test/", clock);

    private static async Task InviteAsync(AccountRig rig)
    {
        var page = AccountRig.Form(rig.TeamMember(), ("name", "New Person"), ("email", NewPerson), ("systemRole", "member"));
        await page.SaveUser(CancellationToken.None);
    }

    private static Task ForgotAsync(AccountRig rig, string email) =>
        rig.Auth.CreatePasswordResetAsync(email, "203.0.113.9", "https://www.example.test");

    private static async Task<LoginAuthenticationStatus> SignInAsync(AccountRig rig, string email, string password) =>
        (await rig.Auth.AuthenticateLoginAsync(email, password)).Status;

    [Fact]
    public async Task AStrangersForgotPassword_ShouldNotCutTheInvitationShort()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var rig = await StartAsync(mongo, clock);
        await InviteAsync(rig);
        var invitedUntil = Invitations.Until(await rig.Clusters.GetUserByEmailAsync(NewPerson));

        clock.Now = clock.Now.AddDays(1);
        await ForgotAsync(rig, NewPerson);
        await rig.Auth.MailsHandledAsync();
        Assert.Equal(2, rig.Mail.Mails.Count);
        var newest = rig.Mail.Mails[^1];

        // The invitation's end is as it was, and the newest mail says so.
        Assert.Equal(invitedUntil, Invitations.Until(await rig.Clusters.GetUserByEmailAsync(NewPerson)));
        Assert.Equal(invitedUntil, newest.ValidUntil);

        // Two days later, past the reset's 60 minutes, the person still chooses their own password with the newest mail.
        clock.Now = clock.Now.AddDays(2);
        Assert.Equal(LoginAuthenticationStatus.RequiresTemporaryPasswordChange, await SignInAsync(rig, NewPerson, newest.TemporaryPassword));
        Assert.Equal(OneTimePasswordUse.FirstPasswordChosen, await rig.Auth.ConsumeOneTimePasswordAsync(NewPerson, newest.TemporaryPassword, Chosen));
        Assert.True(await rig.SignsInAsync(NewPerson, Chosen));
    }

    [Fact]
    public async Task AResetForAnInvitedPerson_ShouldStillEndWithTheInvitation()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var rig = await StartAsync(mongo, clock);
        await InviteAsync(rig);

        clock.Now = clock.Now.AddDays(1);
        await ForgotAsync(rig, NewPerson);
        await rig.Auth.MailsHandledAsync();
        Assert.Equal(2, rig.Mail.Mails.Count);
        var newest = rig.Mail.Mails[^1].TemporaryPassword;

        clock.Now = clock.Now.AddDays(6).AddMinutes(1);
        Assert.Equal(LoginAuthenticationStatus.Invalid, await SignInAsync(rig, NewPerson, newest));
        Assert.False(await rig.Auth.ConsumeTemporaryPasswordAsync(NewPerson, newest, Chosen));
    }

    [Fact]
    public async Task OnlyTheNewestMail_ShouldStillWork_AfterAStrangersForgotPassword()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var rig = await StartAsync(mongo, clock);
        await InviteAsync(rig);
        var first = rig.Mail.LastTemporaryPassword;

        await ForgotAsync(rig, NewPerson);
        await rig.Auth.MailsHandledAsync();
        Assert.Equal(2, rig.Mail.Mails.Count);

        Assert.Equal(LoginAuthenticationStatus.Invalid, await SignInAsync(rig, NewPerson, first));
    }

    [Fact]
    public async Task AForgottenPassword_ShouldStillLastSixtyMinutes_ForAnAccountWithAPassword()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var rig = await StartAsync(mongo, clock);

        await ForgotAsync(rig, AccountRig.NorthUser);
        await rig.Auth.MailsHandledAsync();
        var mail = Assert.Single(rig.Mail.Mails);

        Assert.Equal(clock.Now.AddMinutes(60), mail.ValidUntil);
        clock.Now = clock.Now.AddMinutes(61);
        Assert.Equal(LoginAuthenticationStatus.Invalid, await SignInAsync(rig, AccountRig.NorthUser, mail.TemporaryPassword));
    }

    [Fact]
    public async Task AForgottenPassword_ShouldLastSixtyMinutes_OnceTheInvitationHasExpired()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var rig = await StartAsync(mongo, clock);
        await InviteAsync(rig);

        clock.Now = clock.Now.AddDays(8);
        await ForgotAsync(rig, NewPerson);
        await rig.Auth.MailsHandledAsync();
        Assert.Equal(2, rig.Mail.Mails.Count);

        Assert.Equal(clock.Now.AddMinutes(60), rig.Mail.Mails[^1].ValidUntil);
    }
}
