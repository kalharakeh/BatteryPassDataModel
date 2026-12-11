using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Accounts;

/// <summary>
/// R13 (E6a), the manager's review: a guest of another customer is never taken over through "Add user" and a password
/// (B1); new addresses and new invitations ask the same rights as "Add user" (S2); the grants are indexed and bounded
/// (S3); a change keeps an unchanged end date and never reopens an expired grant; one open grant per person and customer.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class GuestReviewFixesTests(MongoFixture mongo)
{
    private const string X = "x.guest@example.test";

    private static System.Security.Claims.ClaimsPrincipal Admin(string email) =>
        AccountRig.Person(email, AccessControlService.RoleNormalUser, AccessControlService.RoleClusterAdmin);

    private static string? Error(Controller page) => page.TempData["ErrorMessage"] as string;

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // an ended grant still ties the account to South
    public async Task B1_NorthsAdmin_ShouldNotTakeOverAGuestThatSouthSharesBatteriesWith(bool southEnded)
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync(email: X); // North makes the account (marked as North's)
        await rig.Store.SetPackClusterAsync(rig.Other, "south");
        await rig.GrantAsync(email: X, pack: rig.Other, by: AccountRig.SouthAdmin, cluster: "south"); // existing account: grant only
        if (southEnded)
        {
            var south = (await rig.Grants.ListAsync(null)).Single(grant => grant.ClusterId == "south");
            Assert.True(await rig.Grants.EndAsync(south, AccountRig.SouthAdmin));
        }

        // North's admin adds X as a user: X joins North only, and is still South's guest.
        await AccountRig.Form(rig.Accounts.ClusterAdmin(AccountRig.NorthAdmin), ("email", X), ("clusterId", "north")).SaveUser(CancellationToken.None);
        Assert.Equal(["north"], await rig.Accounts.ClustersOfAsync(X));

        // ...then sets X's password, to sign in as X and read South's battery: refused.
        var page = AccountRig.Form(rig.Accounts.ClusterAdmin(AccountRig.NorthAdmin), ("change", "password"), ("email", X), ("password", AccountRig.Typed), ("passwordConfirmation", AccountRig.Typed));
        await page.SaveUser(CancellationToken.None);
        Assert.Equal(AccessControlService.CantChangeThisAccount, Error(page));
        Assert.False(await rig.Accounts.SignsInAsync(X, AccountRig.Typed));
        var rename = AccountRig.Form(rig.Accounts.ClusterAdmin(AccountRig.NorthAdmin), ("change", "name"), ("email", X), ("name", "Taken over"));
        await rename.SaveUser(CancellationToken.None);
        Assert.NotEqual("Taken over", await rig.Accounts.NameOfAsync(X));

        Assert.False((await rig.Accounts.Access.RightsOverAccountAsync(Admin(AccountRig.NorthAdmin), X)).MayChangeNameAndPassword);
        Assert.False(await rig.Accounts.Clusters.ChangeIfAClusterAdminMayAsync(X, new HashSet<string>(["north"]), "Taken over", null)); // the write's own filter
        var users = Assert.IsType<ViewResult>(await rig.Accounts.ClusterAdmin(AccountRig.NorthAdmin).Users(null, CancellationToken.None));
        Assert.DoesNotContain(X, Assert.IsAssignableFrom<IReadOnlySet<string>>(users.ViewData[ClusterAdminController.MayChangeAccountKey]));
    }

    [Fact]
    public async Task B1_AGuestOfNorthOnly_ShouldStayNorthsToLookAfter()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync(email: X);

        Assert.True((await rig.Accounts.Access.RightsOverAccountAsync(Admin(AccountRig.NorthAdmin), X)).MayChangeNameAndPassword);
        Assert.False((await rig.Accounts.Access.RightsOverAccountAsync(Admin(AccountRig.SouthAdmin), X)).MayChangeNameAndPassword);
    }

    [Fact]
    public async Task B1_AnAccountTheTeamsGrantMade_ShouldCarryNoCustomersMark()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync(email: X, by: AccountRig.Team);

        var account = await rig.Accounts.Clusters.GetUserByEmailAsync(X);
        Assert.NotNull(account);
        Assert.True(string.IsNullOrEmpty(BsonHelpers.GetString(account, ClusterRepository.CreatedInClusterField)));
        Assert.False((await rig.Accounts.Access.RightsOverAccountAsync(Admin(AccountRig.NorthAdmin), X)).MayChangeNameAndPassword);
    }

    [Fact]
    public async Task S2_ANewAddressWithAnotherCustomersMembership_ShouldNotBeGivenAnAccount()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.Accounts.Clusters.UpsertClusterMembershipAsync(X, "south", AccessControlService.RoleNormalUser); // left over, no account

        var page = await rig.GrantAsync(email: X);

        Assert.Equal(AccessControlService.CantChangeThisAccount, Error(page));
        Assert.Null(await rig.Accounts.Clusters.GetUserByEmailAsync(X));
        Assert.DoesNotContain(await rig.Grants.ListAsync(null), grant => grant.Email == X);
    }

    [Fact]
    public async Task S2_ANewInvitation_ShouldAskTheSameRightsAsAddUser()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync(email: X);
        await rig.Store.SetPackClusterAsync(rig.Other, "south");
        await rig.GrantAsync(email: X, pack: rig.Other, by: AccountRig.SouthAdmin, cluster: "south");
        var north = (await rig.Grants.ListAsync(null)).Single(grant => grant.ClusterId == "north");
        var mails = rig.Accounts.Mail.Mails.Count;

        var page = GuestRig.Form(rig.As(AccountRig.NorthAdmin), ("id", north.Id));
        await page.SendInvitation(CancellationToken.None);

        Assert.Equal(AccessControlService.CantChangeThisAccount, Error(page));
        Assert.Equal(mails, rig.Accounts.Mail.Mails.Count);
        var view = await rig.Accounts.Services.GetRequiredService<BatteryPassWeb.Dpp.Pages.GuestPages>().ForAsync(new HashSet<string>(["north"]), false);
        Assert.False(view.Rows.Single().MayResend); // nor is it offered
    }

    [Fact]
    public async Task S3_AGrant_ShouldNameAtMostTheCappedNumberOfBatteries()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        var fields = new List<(string, string)> { ("name", "Guest"), ("email", X), ("clusterId", "north"), ("endDate", "2026-12-20") };
        fields.AddRange(Enumerable.Range(0, GuestAccess.MaxBatteries + 1).Select(index => ("packId", $"pack-{index}")));

        var page = GuestRig.Form(rig.As(AccountRig.NorthAdmin), fields.ToArray());
        await page.Grant(CancellationToken.None);

        Assert.Equal(GuestAccessController.TooManyBatteries, Error(page));
        Assert.Null(await rig.Accounts.Clusters.GetUserByEmailAsync(X));
    }

    [Fact]
    public async Task S3_TheGrants_ShouldBeIndexed_WithOneOpenGrantPerPersonAndCustomer()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.Store.EnsureIndexesAsync();
        var collection = rig.Accounts.Services.GetRequiredService<MongoContext>().Database!.GetCollection<BsonDocument>(GuestGrants.Collection);
        var indexes = await (await collection.Indexes.ListAsync()).ToListAsync();
        string Keys(BsonDocument index) => string.Join(",", index["key"].AsBsonDocument.Names);

        Assert.Contains(indexes, index => Keys(index) == "Email,EndedAt");
        Assert.Contains(indexes, index => Keys(index) == "ClusterId");
        Assert.Contains(indexes, index => Keys(index) == "PackIds");
        var open = Assert.Single(indexes, index => Keys(index) == "Email,ClusterId");
        Assert.True(open.GetValue("unique", false).ToBoolean());
        Assert.True(open.Contains("partialFilterExpression"));
    }

    [Fact]
    public async Task N3_ASecondOpenGrant_ShouldBeRefusedByTheDatabaseToo_ButNotAfterTheFirstEnds()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.Store.EnsureIndexesAsync();
        GuestGrant Grant() => new() { ClusterId = "north", Email = X, PackIds = [rig.Named], EndDate = "2026-12-20", GrantedBy = AccountRig.NorthAdmin };

        Assert.True(await rig.Grants.AddAsync(Grant(), AccountRig.NorthAdmin));
        Assert.False(await rig.Grants.AddAsync(Grant(), AccountRig.NorthAdmin)); // two saves at once: one wins

        var first = Assert.Single(await rig.Grants.ListAsync(null));
        Assert.True(await rig.Grants.EndAsync(first, AccountRig.NorthAdmin));
        Assert.True(await rig.Grants.AddAsync(Grant(), AccountRig.NorthAdmin));

        rig.Clock.Now = rig.Clock.Now.AddDays(20); // past 20 Dec: the open one has expired, not yet noticed
        var later = Grant();
        later.EndDate = "2027-01-10";
        Assert.True(await rig.Grants.AddAsync(later, AccountRig.NorthAdmin)); // the expired one no longer holds the place
        Assert.Equal(1, (await rig.Grants.ListAsync(null)).Count(grant => rig.Grants.IsOpen(grant)));
    }

    [Fact]
    public async Task N1_AChange_ShouldKeepAnUnchangedEndDate_EvenOnItsLastDay()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync(endDate: "2026-12-20");
        rig.Clock.Now = rig.Clock.Now.AddDays(13); // 20 Dec, 11:00 in Stockholm: the last day, still open
        var grant = Assert.Single(await rig.Grants.ListAsync(null));

        var page = GuestRig.Form(rig.As(AccountRig.NorthAdmin), ("id", grant.Id), ("endDate", "2026-12-20"), ("packId", rig.Named), ("packId", rig.Other));
        await page.Change(CancellationToken.None);

        Assert.Null(Error(page));
        Assert.Equal(2, Assert.Single(await rig.Grants.ListAsync(null)).PackIds.Count);
    }

    [Fact]
    public async Task N2_AChange_ShouldNeverReopenAGrantAlreadyLoggedAsExpired()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await rig.GrantAsync(endDate: "2026-12-20");
        var loaded = Assert.Single(await rig.Grants.ListAsync(null)); // open when the page was read
        var collection = rig.Accounts.Services.GetRequiredService<MongoContext>().Database!.GetCollection<GuestGrant>(GuestGrants.Collection);
        await collection.UpdateOneAsync(grant => grant.Id == loaded.Id, Builders<GuestGrant>.Update.Set(grant => grant.EndDate, "2026-12-06").Set(grant => grant.ExpiryNoticedAt, GuestRig.Start.UtcDateTime));

        Assert.False(await rig.Grants.ChangeAsync(loaded, new DateOnly(2027, 1, 31), [rig.Named], AccountRig.NorthAdmin));

        var stored = Assert.Single(await rig.Grants.ListAsync(null));
        Assert.Equal("2026-12-06", stored.EndDate);
        Assert.False(rig.Grants.IsOpen(stored));
    }
}
