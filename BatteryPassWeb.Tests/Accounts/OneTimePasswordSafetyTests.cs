using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Dpp;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Accounts;

/// <summary>
/// The G5 review's fixes to the one-time passwords, kept after decision 144 (no e-mail: an admin gives them by hand). A
/// one-time password is used once even by two requests at the same moment. A password set for the account in any way
/// closes its open one-time passwords, and an account with a password is never invited. Rows written by the old mail
/// flow are read harmlessly: only a working one works, until it expires.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class OneTimePasswordSafetyTests(MongoFixture mongo)
{
    private const string Chosen = "the-newly-chosen-password-1";
    private const string NewPerson = "new.person@example.test";

    private static async Task<List<BsonDocument>> RequestsAsync(AccountRig rig, string email) =>
        await rig.Database.GetCollection<BsonDocument>("passwordResetRequests")
            .Find(Builders<BsonDocument>.Filter.Eq("email", email))
            .SortBy(request => request["requestedAt"])
            .ToListAsync();

    private static async Task<bool> AsksForANewPasswordAsync(AccountRig rig, string email, string password) =>
        (await rig.Auth.AuthenticateLoginAsync(email, password)).Status == LoginAuthenticationStatus.RequiresTemporaryPasswordChange;

    [Fact]
    public async Task ChangeTemporaryPassword_WithoutAWorkingOneTimePassword_ShouldStillCheckOnce()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var before = rig.Auth.DummyHashes;

        Assert.False(await rig.Auth.ConsumeTemporaryPasswordAsync(AccountRig.NorthUser, "not-a-one-time-password", Chosen));
        Assert.False(await rig.Auth.ConsumeTemporaryPasswordAsync("nobody@example.test", "not-a-one-time-password", Chosen));

        Assert.Equal(before + 2, rig.Auth.DummyHashes);
        var temporary = await rig.TemporaryPasswordAsync(AccountRig.NorthUser);
        Assert.False(await rig.Auth.ConsumeTemporaryPasswordAsync(AccountRig.NorthUser, "a-wrong-one-time-password", Chosen));
        Assert.Equal(before + 2, rig.Auth.DummyHashes); // the real one-time password's hash was checked instead
        Assert.True(await rig.Auth.ConsumeTemporaryPasswordAsync(AccountRig.NorthUser, temporary, Chosen));
    }

    [Fact]
    public async Task TwoUsesOfOneOneTimePasswordAtOnce_ShouldLetOnlyOneThrough()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var temporary = await rig.TemporaryPasswordAsync(AccountRig.NorthUser);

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
    [InlineData("account-page")] // SetPasswordHashAsync: the Account page
    [InlineData("team-role-change")] // UpsertUserAsync with a password
    [InlineData("cluster-admin")] // ChangeIfAClusterAdminMayAsync with a password hash
    [InlineData("profile")] // UpdateUserProfileAsync with a password
    public async Task APasswordSetForTheAccount_ShouldCloseItsOpenOneTimePasswords(string how)
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var temporary = await rig.TemporaryPasswordAsync(AccountRig.NorthUser);
        var hash = BCrypt.Net.BCrypt.HashPassword(Chosen, 4);

        switch (how)
        {
            case "account-page":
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
    public async Task AnInvitation_ShouldNeverBeMade_ForAnAccountWithAPassword()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        await AccountRig.Form(rig.TeamMember(), ("name", "New Person"), ("email", NewPerson), ("systemRole", "member")).SaveUser(CancellationToken.None);
        await rig.Clusters.SetPasswordHashAsync(NewPerson, BCrypt.Net.BCrypt.HashPassword(Chosen, 4));

        var outcome = await rig.Auth.InviteAsync(NewPerson);

        Assert.False(outcome.Invited);
        Assert.Null(outcome.Password);
        Assert.True(await rig.SignsInAsync(NewPerson, Chosen));
        Assert.False(Invitations.IsOpen(await rig.Clusters.GetUserByEmailAsync(NewPerson)));
        Assert.DoesNotContain(await RequestsAsync(rig, NewPerson), request => BsonHelpers.GetString(request, "status") == AuthService.WorkingStatus);
    }

    [Theory]
    [InlineData(AuthService.WorkingStatus, true)] // a password the old flow mailed, still within its time
    [InlineData("email-failed", false)] // its mail failed: the person never had it
    [InlineData("created", false)] // never mailed
    public async Task ARowFromTheOldMailFlow_ShouldBeReadHarmlessly(string status, bool works)
    {
        using var rig = await AccountRig.StartAsync(mongo);
        const string mailed = "a-password-the-old-flow-mailed-1";
        await rig.Database.GetCollection<BsonDocument>("passwordResetRequests").InsertOneAsync(new BsonDocument
        {
            ["email"] = AccountRig.NorthUser,
            ["kind"] = OneTimePasswordKinds.Reset,
            ["requestedAt"] = DateTimeOffset.UtcNow.AddMinutes(-5).ToString("O"),
            ["expiresAt"] = DateTimeOffset.UtcNow.AddMinutes(55).ToString("O"),
            ["usedAt"] = BsonNull.Value,
            ["status"] = status,
            ["temporaryPasswordHash"] = BCrypt.Net.BCrypt.HashPassword(mailed, 4),
            ["requestIp"] = "127.0.0.1",
        });

        Assert.Equal(works, await AsksForANewPasswordAsync(rig, AccountRig.NorthUser, mailed));
        Assert.True(await rig.SignsInAsync(AccountRig.NorthUser, AccountRig.Password)); // the own password is untouched
        Assert.Equal(works, await rig.Auth.ConsumeTemporaryPasswordAsync(AccountRig.NorthUser, mailed, Chosen));
    }
}
