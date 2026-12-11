using System.Net;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Dpp;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Accounts;

/// <summary>
/// Weak spot W19: "Forgot password" sends at most 3 mails per account per hour and 10 per day, whatever address the
/// requests come from. Above that the page answers as always, sends nothing, and the audit log gets one line per hour at
/// most. An address with no account leaves no reset row and no audit line. The per-network limit stays as it is.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class ResetLimitTests(MongoFixture mongo)
{
    private const string Answer = "If an account exists, a temporary password has been sent.";
    private static int _sender;

    private static async Task<string?> ForgotAsync(AccountRig rig, string email = AccountRig.NorthUser)
    {
        var page = rig.LoginPage();
        page.HttpContext.Connection.RemoteIpAddress = IPAddress.Parse($"198.51.100.{Interlocked.Increment(ref _sender) % 250 + 1}"); // a new caller each time
        await page.ForgotPassword(email, CancellationToken.None);
        await rig.Auth.MailsHandledAsync(); // the mail goes out after the page has answered
        return page.TempData["ForgotPasswordMessage"] as string;
    }

    private static int ResetMails(AccountRig rig) => rig.Mail.Mails.Count(mail => mail.Kind == OneTimePasswordMail.Reset);

    private static async Task<long> CountAsync(AccountRig rig, string collection, FilterDefinition<BsonDocument> filter) =>
        await rig.Database.GetCollection<BsonDocument>(collection).CountDocumentsAsync(filter);

    private static Task<long> EventsAsync(AccountRig rig, string eventType) =>
        CountAsync(rig, "applicationAuditEvents", Builders<BsonDocument>.Filter.Eq("eventType", eventType));

    [Fact]
    public async Task TheFourthResetWithinTheHour_ShouldSendNothing_AndAnswerAsAlways()
    {
        using var rig = await AccountRig.StartAsync(mongo);

        for (var request = 0; request < 3; request++)
        {
            Assert.Equal(Answer, await ForgotAsync(rig));
        }

        var third = rig.Mail.LastTemporaryPassword;
        Assert.Equal(Answer, await ForgotAsync(rig));

        Assert.Equal(3, ResetMails(rig));
        Assert.Equal(3, await CountAsync(rig, "passwordResetRequests", Builders<BsonDocument>.Filter.Empty));
        // A request above the limit closes nothing: the third mail's password still works.
        Assert.Equal(LoginAuthenticationStatus.RequiresTemporaryPasswordChange, (await rig.Auth.AuthenticateLoginAsync(AccountRig.NorthUser, third)).Status);
    }

    [Fact]
    public async Task ARequestOverTheLimit_ShouldChangeNothingStoredButTheAuditLog()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        for (var request = 0; request < 3; request++)
        {
            await ForgotAsync(rig);
        }

        async Task<string> StoredAsync() =>
            string.Join("|", (await rig.Database.GetCollection<BsonDocument>("users").Find(FilterDefinition<BsonDocument>.Empty).ToListAsync()).Select(user => user.ToJson()))
            + string.Join("|", (await rig.Database.GetCollection<BsonDocument>("passwordResetRequests").Find(FilterDefinition<BsonDocument>.Empty).ToListAsync()).Select(row => row.ToJson()));
        var before = await StoredAsync();

        await ForgotAsync(rig); // noted in the audit log
        await ForgotAsync(rig); // not noted again

        Assert.Equal(before, await StoredAsync());
        Assert.Equal(1, await EventsAsync(rig, ResetLimits.LimitedEvent));
    }

    [Fact]
    public async Task TheLimit_ShouldBeNotedOncePerHour()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var rig = await AccountRig.StartAsync(mongo, clock: clock);

        for (var request = 0; request < 8; request++)
        {
            await ForgotAsync(rig);
        }

        Assert.Equal(3, await EventsAsync(rig, "security.passwordReset.requested"));
        Assert.Equal(1, await EventsAsync(rig, ResetLimits.LimitedEvent));

        clock.Now = clock.Now.AddMinutes(61);
        for (var request = 0; request < 5; request++)
        {
            await ForgotAsync(rig);
        }

        Assert.Equal(6, ResetMails(rig));
        Assert.Equal(2, await EventsAsync(rig, ResetLimits.LimitedEvent));
    }

    [Fact]
    public async Task TenResetMails_ShouldBeTheMostInADay()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var rig = await AccountRig.StartAsync(mongo, clock: clock);

        for (var hour = 0; hour < 5; hour++)
        {
            for (var request = 0; request < 3; request++)
            {
                await ForgotAsync(rig);
            }

            clock.Now = clock.Now.AddMinutes(61);
        }

        Assert.Equal(10, ResetMails(rig));

        clock.Now = clock.Now.AddHours(20); // a day after the first mail
        await ForgotAsync(rig);
        Assert.Equal(11, ResetMails(rig));
    }

    [Fact]
    public async Task TheLimit_ShouldCountPerAccount()
    {
        using var rig = await AccountRig.StartAsync(mongo);

        for (var request = 0; request < 4; request++)
        {
            await ForgotAsync(rig, AccountRig.NorthUser);
        }

        await ForgotAsync(rig, AccountRig.SouthUser);

        Assert.Equal(4, ResetMails(rig));
        Assert.Equal(AccountRig.SouthUser, rig.Mail.Mails[^1].Email);
    }

    [Fact]
    public async Task AnInvitation_ShouldNotCountTowardsTheLimit()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        await AccountRig.Form(rig.TeamMember(), ("name", "Invited"), ("email", "invited@example.test"), ("systemRole", "member")).SaveUser(CancellationToken.None);
        await AccountRig.Form(rig.TeamMember(), ("email", "invited@example.test")).SendInvitation(CancellationToken.None);

        for (var request = 0; request < 3; request++)
        {
            await ForgotAsync(rig, "invited@example.test");
        }

        Assert.Equal(3, ResetMails(rig));
    }

    [Fact]
    public async Task CapitalsAndSpaces_ShouldNotGetRoundTheLimit()
    {
        using var rig = await AccountRig.StartAsync(mongo);

        await ForgotAsync(rig, "North.User@Example.test");
        await ForgotAsync(rig, " north.user@example.test");
        await ForgotAsync(rig, "NORTH.USER@EXAMPLE.TEST");
        await ForgotAsync(rig, AccountRig.NorthUser);

        Assert.Equal(3, ResetMails(rig));
    }

    [Fact]
    public async Task AnAddressWithNoAccount_ShouldLeaveNoResetRowAndNoAuditLine()
    {
        using var rig = await AccountRig.StartAsync(mongo);

        Assert.Equal(Answer, await ForgotAsync(rig, "nobody.here@example.test"));

        Assert.Equal(0, await CountAsync(rig, "passwordResetRequests", Builders<BsonDocument>.Filter.Empty));
        Assert.Equal(0, await CountAsync(rig, "applicationAuditEvents", Builders<BsonDocument>.Filter.Regex("eventType", "^security\\.passwordReset")));
        Assert.Equal(0, await CountAsync(rig, "applicationAuditEvents", Builders<BsonDocument>.Filter.Regex("actor", "nobody")));
        Assert.Empty(rig.Mail.Mails);
    }

    [Fact]
    public void ThePerNetworkLimit_ShouldStayOnForgotPassword()
    {
        var controller = File.ReadAllText(DppTestFiles.RepoFile("web", "Controllers", "LoginController.cs"));
        var action = controller[..controller.IndexOf("public async Task<IActionResult> ForgotPassword(", StringComparison.Ordinal)];

        Assert.EndsWith("[EnableRateLimiting(SecurityRateLimitPolicyNames.Login)]\n    [ValidateAntiForgeryToken]\n    ", action.Replace("\r\n", "\n"), StringComparison.Ordinal);
    }
}
