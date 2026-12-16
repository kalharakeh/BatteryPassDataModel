using System.Net;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Demo;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Tests.Demo;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.Extensions.DependencyInjection;

namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// Decision 145, item 2: a signed-in reader who may see more of a battery opens its full page straight away; the full
/// page's "See the public page" shows them the public page without sending them back. Everyone else keeps the public page.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class FullPageForReadersTests(MongoFixture mongo)
{
    private const string NorthUser = "demo.north.user@example.test";

    private static async Task<(ShellSite Site, string North, string South)> SiteAsync(MongoFixture mongo)
    {
        var site = await ShellSite.StartAsync(mongo.NewContext());
        await site.Services.GetRequiredService<DemoDataService>().ResetAsync(DemoRig.Who);
        var rows = (await site.Services.GetRequiredService<BatteryPages>().TeamListAsync(null)).Rows;
        var north = rows.First(row => row.ClusterId == "demo-north" && row.Active is not null).Identifier;
        var south = rows.First(row => row.ClusterId == "demo-south" && row.Active is not null).Identifier;
        return (site, north, south);
    }

    [Fact]
    public async Task AReaderWhoMaySeeMore_ShouldGoStraightToTheFullPage_AndSeeThePublicPageOnPurpose()
    {
        var (site, north, _) = await SiteAsync(mongo);
        await using var _ = site;

        var (status, _, location) = await site.GetAsync(PassportPages.SummaryHref(north), NorthUser, accept: "text/html");
        Assert.Equal(HttpStatusCode.Redirect, status);
        Assert.Equal(PassportPages.DetailHref(north), location);

        var (detailStatus, detail, _) = await site.GetAsync(PassportPages.DetailHref(north), NorthUser, accept: "text/html");
        Assert.Equal(HttpStatusCode.OK, detailStatus); // the full page never sends anyone back: no loop
        Assert.Contains($"href=\"{PassportPages.PublicPageHref(north)}\" data-public-page-link>", detail, StringComparison.Ordinal);
        Assert.Contains("See the public page", detail, StringComparison.Ordinal);

        var (publicStatus, publicPage, _) = await site.GetAsync(PassportPages.PublicPageHref(north), NorthUser, accept: "text/html");
        Assert.Equal(HttpStatusCode.OK, publicStatus);
        Assert.Contains("View more about this passport", publicPage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryoneElse_ShouldKeepThePublicPage()
    {
        var (site, north, south) = await SiteAsync(mongo);
        await using var _ = site;

        var (anonymous, _, _) = await site.GetAsync(PassportPages.SummaryHref(north), accept: "text/html");
        var (anotherCustomers, page, _) = await site.GetAsync(PassportPages.SummaryHref(south), NorthUser, accept: "text/html");

        Assert.Equal(HttpStatusCode.OK, anonymous);
        Assert.Equal(HttpStatusCode.OK, anotherCustomers);
        Assert.Contains("This battery belongs to another customer; you see its public data.", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheDataAddresses_ShouldNotBeSentAnywhere()
    {
        var (site, north, _) = await SiteAsync(mongo);
        await using var _ = site;

        var (json, _, _) = await site.GetAsync($"{PassportPages.SummaryHref(north)}.json", NorthUser);
        var (asked, _, _) = await site.GetAsync(PassportPages.SummaryHref(north), NorthUser, accept: "application/json");

        Assert.Equal(HttpStatusCode.OK, json);
        Assert.Equal(HttpStatusCode.OK, asked);
    }

    [Fact]
    public void TheRule_ShouldNeedASignedInReaderWhoSeesMore_AndHonourThePublicQuery()
    {
        var controller = File.ReadAllText(DppTestFiles.RepoFile("web", "Controllers", "PassportController.cs"));

        Assert.Contains("user.Identity?.IsAuthenticated == true && page.ReaderSeesMore && !query.ContainsKey(PublicPageQuery)", controller, StringComparison.Ordinal);
        Assert.Equal("public", PassportController.PublicPageQuery);
        Assert.EndsWith("?public=1", PassportPages.PublicPageHref("X-1"), StringComparison.Ordinal);
    }
}
