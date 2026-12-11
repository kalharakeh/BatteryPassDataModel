using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Pages;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package ET, item 3 (decision 121): the detail page's repair history is also shown to the 'Repair, repurposing and
/// remanufacturing' accounts, at the end of their Shared tab, read only. Nobody else gains it; a reader who sees the
/// Purchaser tab reads it there, once.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class RepairHistoryForRepairersTests(MongoFixture mongo)
{
    [Theory]
    [InlineData(ReaderRole.Team, true)]
    [InlineData(ReaderRole.MarketSurveillance, true)]
    [InlineData(ReaderRole.LiRepair, true)]
    [InlineData(ReaderRole.LiRecycling, false)]
    [InlineData(ReaderRole.LiTreatment, false)]
    [InlineData(ReaderRole.NotifiedBody, false)]
    [InlineData(ReaderRole.Commission, false)]
    public void TheRule_ShouldAddRepairersOnly(ReaderRole role, bool expected)
    {
        Assert.Equal(expected, AudienceRules.MaySeeRepairHistory(Reader.With("x", role), ["north"]));
    }

    [Fact]
    public void TheRule_ShouldKeepTheBatterysCluster_AndNoOtherCustomer()
    {
        Assert.True(AudienceRules.MaySeeRepairHistory(Reader.With("x", ReaderRole.ClusterUser, "north"), ["north"]));
        Assert.True(AudienceRules.MaySeeRepairHistory(Reader.With("x", ReaderRole.ClusterAdmin, "north"), ["north"]));
        Assert.False(AudienceRules.MaySeeRepairHistory(Reader.With("x", ReaderRole.ClusterUser, "south"), ["north"]));
        Assert.False(AudienceRules.MaySeeRepairHistory(Reader.Anonymous, ["north"]));
        Assert.False(AudienceRules.MaySeeRepairHistory(Reader.With("x", ReaderRole.EuRegistry), ["north"])); // the pages', not the passport's
    }

    [Theory]
    [InlineData(ReaderRole.LiRepair, "shared")]
    [InlineData(ReaderRole.Team, "purchaser")]
    [InlineData(ReaderRole.ClusterUser, "purchaser")]
    public async Task TheDetailPage_ShouldShowItOnce_InTheReadersTab(ReaderRole role, string tab)
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();

        var page = (await PassportPagesTests.Pages(rig).DetailAsync(Reader.With("x", role, BatteryTesting.North), PassportPagesTests.Identifier(rig)))!;

        Assert.NotNull(page.Repairs);
        Assert.Equal(tab, page.RepairsTab);
        Assert.Contains(page.Audiences, section => section.Key == tab);
    }

    [Fact]
    public async Task AReaderWhoIsBothCustomerAndRepairer_ShouldReadItOnTheirPurchaserTab()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var both = new Reader(new HashSet<ReaderRole> { ReaderRole.ClusterUser, ReaderRole.LiRepair }, new HashSet<string>([BatteryTesting.North], StringComparer.OrdinalIgnoreCase), "both");

        var page = (await PassportPagesTests.Pages(rig).DetailAsync(both, PassportPagesTests.Identifier(rig)))!;

        Assert.Equal("purchaser", page.RepairsTab);
    }

    [Theory]
    [InlineData(ReaderRole.LiRecycling)]
    [InlineData(ReaderRole.NotifiedBody)]
    public async Task OtherReaders_ShouldNotGetIt(ReaderRole role)
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();

        var page = (await PassportPagesTests.Pages(rig).DetailAsync(Reader.With("x", role), PassportPagesTests.Identifier(rig)))!;

        Assert.Null(page.Repairs);
        Assert.Null((await PassportPagesTests.Pages(rig).SummaryAsync(Reader.With("x", ReaderRole.LiRepair), PassportPagesTests.Identifier(rig)))!.Repairs);
    }

    [Fact]
    public void TheTabs_ShouldDrawItInTheTabThePageNames()
    {
        var tabs = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Passport", "_PassportTabs.cshtml"));

        Assert.Contains("@if (tab.Key == Model.RepairsTab && Model.Repairs is { } repairs)", tabs, StringComparison.Ordinal);
    }
}
