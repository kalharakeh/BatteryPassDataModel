using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Dpp;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Accounts;

/// <summary>
/// The G5 review's fixes to the one-time passwords. "Forgot password" answers in the same time whether or not the address
/// has an account: its mail is posted after the answer, and every answer spends one hash. A one-time password is used once
/// even by two requests at the same moment. A password set for the account in any way closes its open one-time passwords,
/// and a new invitation that races a chosen password does nothing.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class OneTimePasswordSafetyTests(MongoFixture mongo)
{
    private const string Chosen = "the-newly-chosen-password-1";
    private const string NewPerson = "new.person@example.test";

    private static Task<PasswordResetOutcome> ForgotAsync(AccountRig rig, string email = AccountRig.NorthUser) =>
        rig.Auth.CreatePasswordResetAsync(email, "127.0.0.1", "http://localhost");

    private static async Task<string> ResetAsync(AccountRig rig, string email = AccountRig.NorthUser)
    {
        await ForgotAsync(rig, email);
        await rig.Auth.MailsHandledAsync();
        return rig.Mail.Mails.Last(mail => mail.Email == email).TemporaryPassword;
    }

    private static async Task<List<BsonDocument>> RequestsAsync(AccountRig rig, string email) =>
        await rig.Database.GetCollection<BsonDocument>("passwordResetRequests")
            .Find(Builders<BsonDocument>.Filter.Eq("email", email))
            .SortBy(request => request["requestedAt"])
            .ToListAsync();

    private static async Task<bool> AsksForANewPasswordAsync(AccountRig rig, string email, string password) =>
        (await rig.Auth.AuthenticateLoginAsync(email, password)).Status == LoginAuthenticationStatus.RequiresTemporaryPasswordChange;

    [Fact]
    public async Task ForgotPassword_ShouldAnswerBeforeTheMailIsPosted()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var flowAnswers = new TaskCompletionSource();
        rig.Mail.WhileSending = _ => flowAnswers.Task;

        var answer = ForgotAsync(rig);
        var first = await Task.WhenAny(answer, Task.Delay(TimeSpan.FromSeconds(20)));

        Assert.Same(answer, first); // answered while the flow still holds the mail
        Assert.Equal(PasswordResetOutcome.Issued, await answer);
        Assert.Empty(rig.Mail.Mails);
        flowAnswers.SetResult();
        await rig.Auth.MailsHandledAsync();
        Assert.Single(rig.Mail.Mails);
        Assert.Equal("temporary-password-sent", BsonHelpers.GetString(Assert.Single(await RequestsAsync(rig, AccountRig.NorthUser)), "status"));
    }

    [Fact]
    public async Task EveryForgotPasswordAnswer_ShouldSpendTheSameHashing()
    {
        using var rig = await AccountRig.StartAsync(mongo);

        var before = rig.Auth.DummyHashes;
        Assert.Equal(PasswordResetOutcome.NoAccount, await ForgotAsync(rig, "nobody@example.test"));
        Assert.Equal(before + 1, rig.Auth.DummyHashes);

        for (var request = 0; request < ResetLimits.PerHour; request++)
        {
            Assert.Equal(PasswordResetOutcome.Issued, await ForgotAsync(rig)); // its own hash: the one-time password's
        }

        Assert.Equal(before + 1, rig.Auth.DummyHashes);
        Assert.NotEqual(PasswordResetOutcome.Issued, await ForgotAsync(rig)); // over the limit
        Assert.Equal(before + 2, rig.Auth.DummyHashes);
    }

    [Fact]
    public async Task AFailedPostAfterTheAnswer_ShouldBeRecordedAsAFailedSend()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        rig.Mail.Fails = true;

        Assert.Equal(PasswordResetOutcome.Issued, await ForgotAsync(rig));
        await rig.Auth.MailsHandledAsync();

        var request = Assert.Single(await RequestsAsync(rig, AccountRig.NorthUser));
        Assert.Equal("email-failed", BsonHelpers.GetString(request, "status"));
        Assert.Equal("The flow answered 500.", BsonHelpers.GetString(request, "deliveryError"));
        Assert.True(await rig.SignsInAsync(AccountRig.NorthUser, AccountRig.Password));
    }

    [Fact]
    public async Task ChangeTemporaryPassword_WithoutAWorkingOneTimePassword_ShouldStillCheckOnce()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var before = rig.Auth.DummyHashes;

        Assert.False(await rig.Auth.ConsumeTemporaryPasswordAsync(AccountRig.NorthUser, "not-a-one-time-password", Chosen));
        Assert.False(await rig.Auth.ConsumeTemporaryPasswordAsync("nobody@example.test", "not-a-one-time-password", Chosen));

        Assert.Equal(before + 2, rig.Auth.DummyHashes);
        var temporary = await ResetAsync(rig);
        Assert.False(await rig.Auth.ConsumeTemporaryPasswordAsync(AccountRig.NorthUser, "a-wrong-one-time-password", Chosen));
        Assert.Equal(before + 2, rig.Auth.DummyHashes); // the real one-time password's hash was checked instead
        Assert.True(await rig.Auth.ConsumeTemporaryPasswordAsync(AccountRig.NorthUser, temporary, Chosen));
    }

    [Fact]
    public async Task TwoUsesOfOneOneTimePasswordAtOnce_ShouldLetOnlyOneThrough()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var temporary = await ResetAsync(rig);

        var uses = await Task.WhenAll(
            Task.Run(() => rig.Auth.ConsumeTemporaryPasswordAsync(AccountRig.NorthUser, temporary, "the-first-chosen-password-1")),
            Task.Run(() => rig.Auth.ConsumeTemporaryPasswordAsync(AccountRig.NorthUser, temporary, "the-second-chosen-password-1")));

        Assert.Equal(1, uses.Count(used => used));
        var winner = uses[0] ? "the-first-chosen-password-1" : "the-second-chosen-password-1";
        Assert.True(await rig.SignsInAsync(AccountRig.NorthUser, winner));
        Assert.False(await rig.Auth.ConsumeTemporaryPasswordAsync(AccountRig.NorthUser, temporary, "a-third-chosen-password-1"));
        Assert.True(await rig.SignsInAsync(AccountRig.NorthUser, winner));
    }

    [Theory]
    [InlineData("team-or-account-page")] // SetPasswordHashAsync: the team's row "New password", the Account page
    [InlineData("team-role-change")] // UpsertUserAsync with a password: the team's save with a new password
    [InlineData("cluster-admin")] // ChangeIfAClusterAdminMayAsync: a cluster admin's "New password"
    [InlineData("profile")] // UpdateUserProfileAsync with a password
    public async Task APasswordSetForTheAccount_ShouldCloseItsOpenOneTimePasswords(string how)
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var temporary = await ResetAsync(rig);
        var hash = BCrypt.Net.BCrypt.HashPassword(Chosen, 4);

        switch (how)
        {
            case "team-or-account-page":
                await rig.Clusters.SetPasswordHashAsync(AccountRig.NorthUser, hash);
                break;
            case "team-role-change":
                await rig.Clusters.UpsertUserAsync(AccountRig.NorthUser, "North User", [AccessControlService.RoleNormalUser], hash);
                break;
            case "cluster-admin":
                Assert.True(await rig.Clusters.ChangeIfAClusterAdminMayAsync(AccountRig.NorthUser, new HashSet<string> { "north" }, null, hash));
                break;
            default:
                await rig.Clusters.UpdateUserProfileAsync(AccountRig.NorthUser, "North User", hash);
                break;
        }

        Assert.Equal(AuthService.ReplacedStatus, BsonHelpers.GetString(Assert.Single(await RequestsAsync(rig, AccountRig.NorthUser)), "status"));
        Assert.False(await AsksForANewPasswordAsync(rig, AccountRig.NorthUser, temporary));
        Assert.False(await rig.Auth.ConsumeTemporaryPasswordAsync(AccountRig.NorthUser, temporary, "someone-elses-password-1"));
        Assert.True(await rig.SignsInAsync(AccountRig.NorthUser, Chosen));
    }

    [Fact]
    public async Task APasswordSetWhileTheMailWaits_ShouldStopThatMail()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var flowAnswers = new TaskCompletionSource();
        rig.Mail.WhileSending = _ => flowAnswers.Task;
        await ForgotAsync(rig, AccountRig.SouthUser); // the flow holds this one, so the next waits in the queue
        await ForgotAsync(rig, AccountRig.NorthUser);

        await rig.Clusters.SetPasswordHashAsync(AccountRig.NorthUser, BCrypt.Net.BCrypt.HashPassword(Chosen, 4));
        flowAnswers.SetResult();
        await rig.Auth.MailsHandledAsync();

        Assert.Equal([AccountRig.SouthUser], rig.Mail.Mails.Select(mail => mail.Email));
        Assert.Equal(AuthService.ReplacedStatus, BsonHelpers.GetString(Assert.Single(await RequestsAsync(rig, AccountRig.NorthUser)), "status"));
    }

    [Fact]
    public async Task ANewInvitationRacingAChosenPassword_ShouldDoNothing()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        await AccountRig.Form(rig.TeamMember(), ("name", "New Person"), ("email", NewPerson), ("systemRole", "member")).SaveUser(CancellationToken.None);
        var invitation = rig.Mail.Mails.Single().TemporaryPassword;

        // The team sets a password while the new invitation's mail is with the flow.
        rig.Mail.WhileSending = mail => rig.Clusters.SetPasswordHashAsync(mail.Email, BCrypt.Net.BCrypt.HashPassword(Chosen, 4));
        var outcome = await rig.Auth.InviteAsync(NewPerson);

        Assert.False(outcome.Invited);
        var resent = rig.Mail.Mails.Last().TemporaryPassword;
        Assert.NotEqual(invitation, resent);
        Assert.False(await AsksForANewPasswordAsync(rig, NewPerson, resent));
        Assert.False(await AsksForANewPasswordAsync(rig, NewPerson, invitation));
        Assert.True(await rig.SignsInAsync(NewPerson, Chosen));
        Assert.False(Invitations.IsOpen(await rig.Clusters.GetUserByEmailAsync(NewPerson)));
        Assert.DoesNotContain(await RequestsAsync(rig, NewPerson), request => BsonHelpers.GetString(request, "status") == "temporary-password-sent");
    }
}
