using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Accounts;

/// <summary>
/// Weak spot W5: a new "Forgot password" (or invitation) closes every older one-time password of the account, so only the
/// newest works, before and after it is used; the account's own password keeps working until a one-time password is used.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class OneTimePasswordTests(MongoFixture mongo)
{
    private const string Chosen = "the-newly-chosen-password-1";

    private static async Task<string> ResetAsync(AccountRig rig, string email = AccountRig.NorthUser)
    {
        await rig.Auth.CreatePasswordResetAsync(email, "127.0.0.1", "http://localhost");
        return rig.Mail.LastTemporaryPassword;
    }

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

    [Fact]
    public async Task TheOlderOneTimePassword_ShouldNotWork_BeforeTheNewerOneIsUsed()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var first = await ResetAsync(rig);
        var second = await ResetAsync(rig);

        Assert.False(await AsksForANewPasswordAsync(rig, AccountRig.NorthUser, first));
        Assert.False(await rig.Auth.ConsumeTemporaryPasswordAsync(AccountRig.NorthUser, first, Chosen));

        Assert.True(await AsksForANewPasswordAsync(rig, AccountRig.NorthUser, second));
        Assert.True(await rig.Auth.ConsumeTemporaryPasswordAsync(AccountRig.NorthUser, second, Chosen));
        Assert.False(await rig.Auth.ConsumeTemporaryPasswordAsync(AccountRig.NorthUser, first, "someone-elses-password-1"));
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

        Assert.True(await rig.SignsInAsync(AccountRig.NorthUser, AccountRig.Password)); // a stranger's request locks nobody out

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
