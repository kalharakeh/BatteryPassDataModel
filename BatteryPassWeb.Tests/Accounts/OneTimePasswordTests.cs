using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Accounts;

/// <summary>
/// Weak spot W5: a new temporary password (or invitation) closes every older one-time password of the account, so only the
/// newest works, before and after it is used. Made on its own, a temporary password leaves the account's own password
/// working until it is used; "Set a temporary password" on the users pages removes the own password first (decision 144).
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class OneTimePasswordTests(MongoFixture mongo)
{
    private const string Chosen = "the-newly-chosen-password-1";

    private static Task<string> ResetAsync(AccountRig rig, string email = AccountRig.NorthUser) => rig.TemporaryPasswordAsync(email);

    private static async Task<bool> AsksForANewPasswordAsync(AccountRig rig, string email, string password) =>
        (await rig.Auth.AuthenticateLoginAsync(email, password)).Status == LoginAuthenticationStatus.RequiresTemporaryPasswordChange;

    [Fact]
    public async Task TheOlderOneTimePassword_ShouldNotWork_AfterTheNewerOneIsUsed()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var first = await ResetAsync(rig);
        var second = await ResetAsync(rig);

        Assert.True(await rig.Auth.ConsumeTemporaryPasswordAsync(AccountRig.NorthUser, second, Chosen));

        Assert.False(await AsksForANewPasswordAsync(rig, AccountRig.NorthUser, first));
        Assert.False(await rig.Auth.ConsumeTemporaryPasswordAsync(AccountRig.NorthUser, first, "someone-elses-password-1"));
        Assert.True(await rig.SignsInAsync(AccountRig.NorthUser, Chosen));
    }

    /// <summary>
    /// Before the newer one is used: without W5's closing, only the newest working one-time password counts, so the older
    /// one would work again once the newer one expired unused. The older one is closed as soon as the newer one is made,
    /// and stays closed.
    /// </summary>
    [Fact]
    public async Task TheOlderOneTimePassword_ShouldStayClosed_WhenTheNewerOneExpiresUnused()
    {
        const string newPerson = "new.person@example.test";
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var rig = await AccountRig.StartAsync(mongo, clock: clock);
        var added = AccountRig.Form(rig.TeamMember(), ("name", "New Person"), ("email", newPerson), ("systemRole", "member"));
        await added.SaveUser(CancellationToken.None);
        var invitation = AccountRig.Shown(added)!;
        Assert.True(await AsksForANewPasswordAsync(rig, newPerson, invitation));

        clock.Now = clock.Now.AddMinutes(1);
        var reset = await ResetAsync(rig, newPerson);
        Assert.False(await AsksForANewPasswordAsync(rig, newPerson, invitation));

        // A temporary password lasts 7 days (decision 144).
        clock.Now = clock.Now.AddMinutes(61);
        Assert.True(await AsksForANewPasswordAsync(rig, newPerson, reset));
        Assert.False(await AsksForANewPasswordAsync(rig, newPerson, invitation));

        clock.Now = clock.Now.AddDays(7); // the temporary password expired unused, after the invitation
        Assert.False(await AsksForANewPasswordAsync(rig, newPerson, reset));
        Assert.False(await AsksForANewPasswordAsync(rig, newPerson, invitation));
        Assert.False(await rig.Auth.ConsumeTemporaryPasswordAsync(newPerson, invitation, Chosen));
    }

    [Fact]
    public async Task AUsedOneTimePassword_ShouldNotWorkASecondTime()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var only = await ResetAsync(rig);

        Assert.True(await rig.Auth.ConsumeTemporaryPasswordAsync(AccountRig.NorthUser, only, Chosen));

        Assert.False(await rig.Auth.ConsumeTemporaryPasswordAsync(AccountRig.NorthUser, only, "someone-elses-password-1"));
        Assert.True(await rig.SignsInAsync(AccountRig.NorthUser, Chosen));
    }

    [Fact]
    public async Task TheOldPassword_ShouldKeepWorking_UntilAOneTimePasswordIsUsed()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var temporary = await ResetAsync(rig);

        Assert.True(await rig.SignsInAsync(AccountRig.NorthUser, AccountRig.Password));

        Assert.True(await rig.Auth.ConsumeTemporaryPasswordAsync(AccountRig.NorthUser, temporary, Chosen));
        Assert.False(await rig.SignsInAsync(AccountRig.NorthUser, AccountRig.Password));
        Assert.True(await rig.SignsInAsync(AccountRig.NorthUser, Chosen));
    }

    [Fact]
    public async Task AnotherAccountsReset_ShouldNotCloseThisAccountsOneTimePassword()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var north = await ResetAsync(rig, AccountRig.NorthUser);
        await ResetAsync(rig, AccountRig.SouthUser);

        Assert.True(await AsksForANewPasswordAsync(rig, AccountRig.NorthUser, north));
    }
}
