using BatteryPassWeb.Dpp.Demo;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Services;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// W2, P7 (the manager's walk-through of v3.22): the customer admin's "Waiting for you" card said "asked … by demo-data",
/// the demo seeder's internal name. It now says who asked in words: "the demo data" for the seeder, and for a real
/// hand-over the name of the person's account. Without a name of its own (an account's name is its e-mail address until
/// it is given one) or without an account, the card names only the sending customer. The stored sender stays as it was.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class HandOverAskedByNameTests(MongoFixture mongo)
{
    private static readonly ChangeSender SouthAdmin = ChangeSender.ClusterAdmin("south-admin@example.com", BatteryTesting.South);

    private async Task<WaitingHandOver> AskAsync(string sender, string? accountName)
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        if (accountName is not null)
        {
            await new ClusterRepository(rig.Context).UpsertUserAsync(sender, accountName, [AccessControlService.RoleClusterAdmin]);
        }

        var service = HandOverTests.Service(rig);
        Assert.Null((await service.AskAsync(ChangeSender.ClusterAdmin(sender, BatteryTesting.North), rig.PackId, BatteryTesting.South, confirm: true)).Problem);
        var waiting = Assert.Single(await service.WaitingForAsync(SouthAdmin));
        Assert.Equal(sender, waiting.HandOver.AskedBy); // what is stored doesn't change
        return waiting;
    }

    [Fact]
    public async Task TheDemoSeeder_ShouldBeCalledTheDemoData()
    {
        Assert.Equal("the demo data", (await AskAsync(DemoDataService.SeedActor, null)).AskedByName);
    }

    [Fact]
    public async Task APerson_ShouldBeNamedByTheirAccountsName()
    {
        Assert.Equal("Nora North", (await AskAsync("north-admin@example.com", "Nora North")).AskedByName);
    }

    [Theory]
    [InlineData("north-admin@example.com")] // the name an account has until it is given one
    [InlineData(null)] // no account at that address any more
    public async Task APersonWithoutAName_ShouldNotBeNamed(string? accountName)
    {
        Assert.Null((await AskAsync("north-admin@example.com", accountName)).AskedByName);
    }

    [Fact]
    public void TheCard_ShouldSayWhoAskedOnlyWhenThereIsAName()
    {
        var card = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Shared", "_WaitingForYou.cshtml"));

        Assert.Contains("@(waiting.AskedByName is { } askedBy ? $\" by {askedBy}\" : null)", card, StringComparison.Ordinal);
        Assert.DoesNotContain("HandOver.AskedBy", card, StringComparison.Ordinal);
    }
}
