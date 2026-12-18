using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Pages;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package ET, item 4 (decision 122): the passport's detail page has no Modules tab for any reader. The module IDs are
/// app data, not an EU value; the team's and cluster admins' battery page keeps its Modules section, where they are kept.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class NoModulesTabTests(MongoFixture mongo)
{
    private static string Source(params string[] parts) => File.ReadAllText(DppTestFiles.RepoFile(parts)).Replace("\r\n", "\n", StringComparison.Ordinal);

    [Fact]
    public void ThePassportPage_ShouldCarryNoModuleIds()
    {
        Assert.Null(typeof(PassportPage).GetProperty("Modules"));
    }

    [Fact]
    public void TheTabs_ShouldHaveNoModulesTab()
    {
        var tabs = Source("web", "Views", "Passport", "_PassportTabs.cshtml");

        Assert.DoesNotContain("tab-modules", tabs, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Modules\"", tabs, StringComparison.Ordinal);
        Assert.DoesNotContain("\"modules\"", Source("web", "Controllers", "PassportController.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void TheBatteryPages_ShouldHaveNoModulesSection_AfterDecision146()
    {
        Assert.DoesNotContain("data-section=\"modules\"", DppTestFiles.BatteryPageSource(), StringComparison.Ordinal);
        Assert.DoesNotContain("data-section=\"modules\"", Source("web", "Views", "ClusterAdmin", "Battery.cshtml"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ReaderRole.Team)]
    [InlineData(ReaderRole.MarketSurveillance)]
    [InlineData(ReaderRole.ClusterUser)]
    public async Task TheDetailPage_ShouldStillCountTheModules_ForEveryone(ReaderRole role)
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var serial = rig.Seed.Sources.Pack.Values["batterySerialNumber"].Value!.GetValue<string>();
        await BatteryTesting.Pages(rig).ImportModulesAsync("team@example.com", rig.PackId, ModuleListTests.Export(serial));

        var page = (await PassportPagesTests.Pages(rig).DetailAsync(Reader.With("x", role, BatteryTesting.North), PassportPagesTests.Identifier(rig)))!;

        Assert.Equal(2, page.ModuleCount);
    }
}
