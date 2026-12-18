using BatteryPassWeb.Controllers;
using BatteryPassWeb.Models.ViewModels;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Accounts;

/// <summary>
/// Decision 144: "Set a temporary password" on the team's Users page and on a customer admin's users rows. The admin types
/// one (at least 12 characters) or presses "Make one"; the page shows it once; the person's own password stops working at
/// once, and at the next log-in they must choose their own. It works for 7 days. The team may set one for anyone, a
/// customer admin only for their own customer's people (the same rules as a new one-time password), nobody for their own
/// account. The audit line says who set it for whom, never the password.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class TemporaryPasswordTests(MongoFixture mongo)
{
    private const string Chosen = "my-very-own-password-1";

    private static async Task<T> SetAsync<T>(T page, string email, string? typed = null) where T : Controller
    {
        var fields = new List<(string, string)> { ("change", "password"), ("email", email) };
        if (typed is null)
        {
            fields.Add(("make", "1"));
        }
        else
        {
            fields.Add(("password", typed));
        }

        AccountRig.Form(page, [.. fields]);
        switch (page)
        {
            case AdminController team:
                await team.SaveUser(CancellationToken.None);
                break;
            case ClusterAdminController customer:
                await customer.SaveUser(CancellationToken.None);
                break;
        }

        return page;
    }

    private static async Task<List<BsonDocument>> AuditAsync(AccountRig rig) =>
        await rig.Database.GetCollection<BsonDocument>("applicationAuditEvents")
            .Find(Builders<BsonDocument>.Filter.Eq("eventType", AdminController.TemporaryPasswordEvent)).ToListAsync();

    [Fact]
    public async Task TheTeam_ShouldMakeOne_ShownOnce_AndTheOldPasswordShouldStopWorking()
    {
        using var rig = await AccountRig.StartAsync(mongo);

        var page = await SetAsync(rig.TeamMember(), AccountRig.NorthUser);

        var shown = AccountRig.Shown(page);
        Assert.False(string.IsNullOrEmpty(shown));
        Assert.True(shown!.Length >= 12);
        Assert.Equal(AdminController.TemporaryPasswordSet, page.TempData["StatusMessage"]);
        var line = Assert.IsType<string>(page.TempData[PasswordShownOnce.LineKey]);
        Assert.StartsWith("Give this temporary password to North User. It works until ", line, StringComparison.Ordinal);
        Assert.EndsWith(" (UTC); at the next log-in they choose their own.", line, StringComparison.Ordinal);
        Assert.False(await rig.GetsInAsync(AccountRig.NorthUser, AccountRig.Password));
        Assert.True(await rig.AsksForANewPasswordAsync(AccountRig.NorthUser, shown));
        Assert.False(await rig.SignsInAsync(AccountRig.NorthUser, shown)); // never a plain sign-in: the change comes first
    }

    [Fact]
    public async Task ATypedOne_ShouldBeTheOneThatWorks_AndTheChangeShouldBeForced()
    {
        using var rig = await AccountRig.StartAsync(mongo);

        var page = await SetAsync(rig.TeamMember(), AccountRig.NorthUser, "  " + AccountRig.Typed + " ");

        Assert.Equal(AccountRig.Typed, AccountRig.Shown(page));
        Assert.Equal(LoginAuthenticationStatus.RequiresTemporaryPasswordChange, (await rig.Auth.AuthenticateLoginAsync(AccountRig.NorthUser, AccountRig.Typed)).Status);
        await rig.LoginPage().ChangeTemporaryPassword(new TemporaryPasswordChangeViewModel
        {
            Email = AccountRig.NorthUser,
            TemporaryPassword = AccountRig.Typed,
            Password = Chosen,
            PasswordConfirmation = Chosen,
        }, CancellationToken.None);
        Assert.True(await rig.SignsInAsync(AccountRig.NorthUser, Chosen));
        Assert.False(await rig.GetsInAsync(AccountRig.NorthUser, AccountRig.Typed));
    }

    [Theory]
    [InlineData("short-1")]
    [InlineData("   ")]
    public async Task AShortOrEmptyTypedOne_ShouldChangeNothing(string typed)
    {
        using var rig = await AccountRig.StartAsync(mongo);

        var page = await SetAsync(rig.TeamMember(), AccountRig.NorthUser, typed);

        Assert.Null(AccountRig.Shown(page));
        Assert.Equal(string.IsNullOrWhiteSpace(typed) ? AdminController.TemporaryPasswordNeeded : AuthService.PasswordTooShort, page.TempData["ErrorMessage"]);
        Assert.True(await rig.SignsInAsync(AccountRig.NorthUser, AccountRig.Password));
        Assert.Empty(await AuditAsync(rig));
    }

    [Fact]
    public async Task ItShouldWorkForSevenDays_AndNotAfter()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var rig = await AccountRig.StartAsync(mongo, clock: clock);
        var shown = AccountRig.Shown(await SetAsync(rig.TeamMember(), AccountRig.NorthUser))!;

        clock.Now = clock.Now.AddDays(AuthService.TemporaryPasswordDays).AddMinutes(-1);
        Assert.True(await rig.AsksForANewPasswordAsync(AccountRig.NorthUser, shown));

        clock.Now = clock.Now.AddMinutes(2);
        Assert.False(await rig.GetsInAsync(AccountRig.NorthUser, shown));
        Assert.False(await rig.Auth.ConsumeTemporaryPasswordAsync(AccountRig.NorthUser, shown, Chosen));
    }

    [Fact]
    public async Task ASecondOne_ShouldReplaceTheFirst()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var first = AccountRig.Shown(await SetAsync(rig.TeamMember(), AccountRig.NorthUser, AccountRig.Typed))!;
        var second = AccountRig.Shown(await SetAsync(rig.TeamMember(), AccountRig.NorthUser))!;

        Assert.False(await rig.GetsInAsync(AccountRig.NorthUser, first));
        Assert.True(await rig.AsksForANewPasswordAsync(AccountRig.NorthUser, second));
    }

    [Fact]
    public async Task TheAuditLine_ShouldSayWhoForWhom_AndNeverThePassword()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var team = AccountRig.Shown(await SetAsync(rig.TeamMember(), AccountRig.SouthUser, AccountRig.Typed))!;
        var north = AccountRig.Shown(await SetAsync(rig.ClusterAdmin(AccountRig.NorthAdmin), AccountRig.NorthUser))!;

        var lines = await AuditAsync(rig);
        Assert.Equal(2, lines.Count);
        Assert.All(lines, line => Assert.Equal("Temporary password set.", BsonHelpers.GetString(line, "message")));
        Assert.Contains(lines, line => line.ToJson().Contains(AccountRig.SouthUser, StringComparison.Ordinal) && line.ToJson().Contains(AccountRig.Team, StringComparison.Ordinal));
        Assert.Contains(lines, line => line.ToJson().Contains(AccountRig.NorthUser, StringComparison.Ordinal) && line.ToJson().Contains(AccountRig.NorthAdmin, StringComparison.Ordinal));
        var stored = await InvitationTests.EverythingStoredAsync(rig);
        Assert.DoesNotContain(team, stored, StringComparison.Ordinal);
        Assert.DoesNotContain(north, stored, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACustomerAdmin_ShouldSetOneForTheirOwnCustomersPerson()
    {
        using var rig = await AccountRig.StartAsync(mongo);

        var page = await SetAsync(rig.ClusterAdmin(AccountRig.NorthAdmin), AccountRig.NorthUser, AccountRig.Typed);

        Assert.Equal(AccountRig.Typed, AccountRig.Shown(page));
        Assert.Equal(AdminController.TemporaryPasswordSet, page.TempData["StatusMessage"]);
        Assert.False(await rig.GetsInAsync(AccountRig.NorthUser, AccountRig.Password));
        Assert.True(await rig.AsksForANewPasswordAsync(AccountRig.NorthUser, AccountRig.Typed));
    }

    [Theory]
    [InlineData(AccountRig.SouthUser)] // another customer's person
    [InlineData(AccountRig.Msa)] // an account with access across the app
    [InlineData(AccountRig.Team)]
    public async Task ACustomerAdmin_ShouldNotSetOne_ForSomeoneElsesPerson(string email)
    {
        using var rig = await AccountRig.StartAsync(mongo);

        var page = await SetAsync(rig.ClusterAdmin(AccountRig.NorthAdmin), email, AccountRig.Typed);

        Assert.Null(AccountRig.Shown(page));
        Assert.NotNull(page.TempData["ErrorMessage"]);
        Assert.True(await rig.SignsInAsync(email, AccountRig.Password));
        Assert.False(await rig.GetsInAsync(email, AccountRig.Typed));
        Assert.Empty(await AuditAsync(rig));
    }

    [Fact]
    public async Task ACustomerAdmin_ShouldNotSetOne_ForTheirPersonWhoIsAlsoInAnotherCustomer()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        await rig.Clusters.UpsertClusterMembershipAsync(AccountRig.NorthUser, "south", AccessControlService.RoleNormalUser);

        var page = await SetAsync(rig.ClusterAdmin(AccountRig.NorthAdmin), AccountRig.NorthUser, AccountRig.Typed);

        Assert.Null(AccountRig.Shown(page));
        Assert.True(await rig.SignsInAsync(AccountRig.NorthUser, AccountRig.Password));
        Assert.True(await rig.AsksForANewPasswordAsync(AccountRig.NorthUser, AccountRig.Shown(await SetAsync(rig.TeamMember(), AccountRig.NorthUser))!)); // the team still can
    }

    [Fact]
    public async Task NobodyShouldSetOne_ForTheirOwnAccount()
    {
        using var rig = await AccountRig.StartAsync(mongo);

        var team = await SetAsync(rig.TeamMember(), AccountRig.Team, AccountRig.Typed);
        var north = await SetAsync(rig.ClusterAdmin(AccountRig.NorthAdmin), AccountRig.NorthAdmin, AccountRig.Typed);

        Assert.Equal(AdminController.OwnPasswordOnAccountPage, team.TempData["ErrorMessage"]);
        Assert.NotNull(north.TempData["ErrorMessage"]); // a customer admin's own row is refused before it gets that far
        Assert.Null(AccountRig.Shown(team));
        Assert.Null(AccountRig.Shown(north));
        Assert.True(await rig.SignsInAsync(AccountRig.Team, AccountRig.Password));
        Assert.True(await rig.SignsInAsync(AccountRig.NorthAdmin, AccountRig.Password));
    }

    [Fact]
    public async Task ItShouldWork_WhileTheAccountIsLocked_AndClearTheLock()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        for (var attempt = 0; attempt < 10; attempt++)
        {
            await rig.Auth.AuthenticateLoginAsync(AccountRig.NorthUser, $"not-the-password-{attempt}");
        }

        var shown = AccountRig.Shown(await SetAsync(rig.TeamMember(), AccountRig.NorthUser))!;

        Assert.True(await rig.AsksForANewPasswordAsync(AccountRig.NorthUser, shown));
        Assert.True(await rig.Auth.ConsumeTemporaryPasswordAsync(AccountRig.NorthUser, shown, Chosen));
        Assert.True(await rig.SignsInAsync(AccountRig.NorthUser, Chosen));
    }

    [Fact]
    public async Task TheTeamGivingAccessAcrossTheApp_ShouldMakeATemporaryPassword_ShownOnce()
    {
        using var rig = await AccountRig.StartAsync(mongo);

        var page = AccountRig.Form(rig.TeamMember(), ("change", "access"), ("email", AccountRig.NorthUser), ("name", "Authority"),
            ("systemRole", AccessControlService.RoleMarketSurveillanceAuthority), ("password", AccountRig.Typed));
        await page.SaveUser(CancellationToken.None);

        Assert.Equal([AccessControlService.RoleMarketSurveillanceAuthority], await rig.RolesOfAsync(AccountRig.NorthUser));
        Assert.Equal($"Saved. {AccessControlService.NewPasswordForAppWideRole}", page.TempData["StatusMessage"]);
        var shown = AccountRig.Shown(page)!;
        Assert.NotEqual(AccountRig.Typed, shown); // a typed password is not taken: the app makes one
        Assert.False(await rig.GetsInAsync(AccountRig.NorthUser, AccountRig.Password)); // the customer admin may know the old one (R19)
        Assert.True(await rig.AsksForANewPasswordAsync(AccountRig.NorthUser, shown));
        Assert.Single(await AuditAsync(rig));
    }

    [Fact]
    public async Task AccessAcrossTheApp_ShouldNotBeSaved_WhenNoTemporaryPasswordCanBeMade()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var page = rig.TeamMember(withoutPasswords: true);
        AccountRig.Form(page, ("change", "access"), ("email", AccountRig.NorthUser), ("name", "North User"), ("systemRole", AccessControlService.RoleCommission));

        await page.SaveUser(CancellationToken.None);

        Assert.Equal(AdminController.TemporaryPasswordNotMade, page.TempData["ErrorMessage"]);
        Assert.Null(page.TempData["StatusMessage"]);
        Assert.Equal([AccessControlService.RoleNormalUser], await rig.RolesOfAsync(AccountRig.NorthUser));
        Assert.True(await rig.SignsInAsync(AccountRig.NorthUser, AccountRig.Password));
    }

    [Fact]
    public async Task TheRows_ShouldOfferResetPassword_ThatMakesOne()
    {
        foreach (var page in new[] { new[] { "Admin", "Clusters.cshtml" }, new[] { "ClusterAdmin", "Users.cshtml" } })
        {
            var view = await File.ReadAllTextAsync(DppTestFiles.RepoFile(["web", "Views", .. page]));
            Assert.Contains(">Reset password</button>", view, StringComparison.Ordinal); // decision 145
            Assert.Contains("<input type=\"hidden\" name=\"make\" value=\"1\" />", view, StringComparison.Ordinal);
            Assert.Contains("Make a new one-time password", view, StringComparison.Ordinal);
            Assert.DoesNotContain("Send a new invitation", view, StringComparison.Ordinal);
            Assert.DoesNotContain("passwordConfirmation", view, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AOneTimePassword_ShouldNeverPrintItself()
    {
        var given = new OneTimePassword("someone@example.test", "Someone", "the-secret-password-1", DateTimeOffset.UnixEpoch);

        Assert.DoesNotContain("the-secret-password-1", given.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("the-secret-password-1", $"{given}", StringComparison.Ordinal);
    }
}
