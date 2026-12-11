using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.EuView;
using BatteryPassWeb.Dpp.Pages;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package ET, item 7 (Jessica's test comments of 10 Dec 2026): the passport's header, public, shows the content
/// specification IDs the EU view sends in <c>contentSpecificationIds</c>.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class ContentSpecificationIdsShownTests(MongoFixture mongo)
{
    private static string View(string name) => File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Passport", name)).Replace("\r\n", "\n", StringComparison.Ordinal);

    [Fact]
    public async Task ThePublicPage_ShouldCarryTheIdsTheEuViewSends()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var page = (await PassportPagesTests.Pages(rig).SummaryAsync(Reader.Anonymous, PassportPagesTests.Identifier(rig)))!;

        var sent = page.EuPublicData![EuFields.ContentSpecificationIds]!.AsArray().Select(id => id!.GetValue<string>()).ToArray();
        Assert.Equal(EuFormat.ContentSpecificationIds, sent);
        Assert.Equal(sent, page.ContentSpecificationIds);
    }

    [Fact]
    public void TheHeader_ShouldListThem_ForEveryReader()
    {
        var hero = View("_PassportHero.cshtml");

        Assert.Contains("Content specification IDs", hero, StringComparison.Ordinal);
        Assert.Contains("@foreach (var specification in Model.ContentSpecificationIds)", hero, StringComparison.Ordinal);
    }
}
