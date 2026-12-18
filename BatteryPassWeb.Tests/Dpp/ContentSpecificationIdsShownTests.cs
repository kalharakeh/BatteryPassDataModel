using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.EuView;
using BatteryPassWeb.Dpp.Pages;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package ET, item 7 (Jessica's test comments of 10 Dec 2026): the passport's header, public, shows the content
/// specification IDs the EU view sends in <c>contentSpecificationIds</c>. Decision 145: only the full page shows them,
/// folded under "Technical details" in plain muted text; the public page leaves them out.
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
    public void TheHeader_ShouldFoldThem_OnTheFullPageOnly()
    {
        var hero = View("_PassportHero.cshtml");
        var block = hero[hero.IndexOf("@if (detail && Model.ContentSpecificationIds.Count > 0)", StringComparison.Ordinal)..];
        block = block[..(block.IndexOf("</details>", StringComparison.Ordinal) + "</details>".Length)];

        Assert.Contains("<details class=\"bp-content-specifications bp-technical-details small mt-2\" data-technical-details>", block, StringComparison.Ordinal);
        Assert.Contains("<summary>Technical details</summary>", block, StringComparison.Ordinal);
        Assert.Contains("Content specification IDs", block, StringComparison.Ordinal);
        Assert.Contains("@foreach (var specification in Model.ContentSpecificationIds)", block, StringComparison.Ordinal);
        Assert.DoesNotContain("<code", block, StringComparison.Ordinal);
        Assert.Equal(1, hero.Split("Content specification IDs").Length - 1);
    }
}
