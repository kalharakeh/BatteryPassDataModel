using System.Net;
using System.Text.RegularExpressions;
using BatteryPassWeb.Dpp.Demo;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Demo;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.Extensions.DependencyInjection;

namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// Findings U10 and U23, the users and API token lists: a search sent to the server, 50 a page, and a row's forms drawn
/// only for the one row that is open. A customer admin finds and opens only their own people and tokens.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class ListRowsTests(MongoFixture mongo)
{
    private const string Team = ToDoPageViewTests.Team;
    private const string NorthAdmin = "demo.north.admin@example.test";
    private const string Extra = "extra.person";

    private async Task<ShellSite> SiteAsync(int extraUsers = 0)
    {
        var site = await ShellSite.StartAsync(mongo.NewContext());
        await site.Services.GetRequiredService<DemoDataService>().ResetAsync(DemoRig.Who);
        await ToDoPageViewTests.AddTeamAsync(site);
        var accounts = site.Services.GetRequiredService<ClusterRepository>();
        for (var number = 1; number <= extraUsers; number++)
        {
            await accounts.UpsertUserAsync($"{Extra}.{number:00}@example.test", $"Extra Person {number:00}", ["member"], "unused-hash");
        }

        return site;
    }

    private static async Task<string> PageAsync(ShellSite site, string path, string email)
    {
        var (status, body, _) = await site.GetAsync(path, email);
        Assert.Equal(HttpStatusCode.OK, status);
        return WebUtility.HtmlDecode(body);
    }

    private static string[] Rows(string body) => Regex.Matches(body, "data-open-user=\"([^\"]+)\"").Select(match => match.Groups[1].Value).ToArray();

    private static int Panels(string body) => Regex.Matches(body, "class=\"bp-row-panel[ \"]").Count;

    [Theory]
    [InlineData("/admin/clusters?tab=api-tokens", Team)]
    [InlineData("/cluster-admin/api-tokens", NorthAdmin)]
    public async Task TheTokensPage_ShouldLinkTheListStylesOnce(string path, string email)
    {
        await using var site = await SiteAsync();

        var body = await PageAsync(site, path, email);

        Assert.Single(Regex.Matches(body, "/css/bp-lists\\.css"));
    }

    [Fact]
    public async Task TheTeamsUsers_ShouldComeFiftyAPage_WithNoRowsFormsDrawn()
    {
        await using var site = await SiteAsync(extraUsers: 60);

        var first = await PageAsync(site, "/admin/clusters?tab=users", Team);
        var second = await PageAsync(site, "/admin/clusters?tab=users&page=2", Team);

        var everyone = Rows(first).Concat(Rows(second)).ToArray();
        Assert.Equal(50, Rows(first).Length);
        Assert.Equal(everyone.Length, everyone.Distinct().Count());
        Assert.Contains($"1–50 of {everyone.Length} users", first, StringComparison.Ordinal);
        Assert.Contains($"51–{everyone.Length} of {everyone.Length} users", second, StringComparison.Ordinal);
        Assert.Contains("href=\"/admin/clusters?tab=users&page=2\"", first, StringComparison.Ordinal);
        Assert.Equal(0, Panels(first));
        Assert.DoesNotContain("/admin/clusters/assign-user", first, StringComparison.Ordinal);
        Assert.Contains($"href=\"/admin/clusters?tab=users&openUser={Extra}.01%40example.test\"", first, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnOpenedUser_ShouldBeTheOnlyRowWithForms_OnThePageThatHoldsThem()
    {
        await using var site = await SiteAsync(extraUsers: 60);
        var last = Rows(await PageAsync(site, "/admin/clusters?tab=users&page=2", Team))[^1];

        // After a save the address names the user only: their page comes back.
        var body = await PageAsync(site, $"/admin/clusters?tab=users&openUser={Uri.EscapeDataString(last)}", Team);

        Assert.Contains($"<details class=\"bp-row\" data-open-user=\"{last}\" open>", body, StringComparison.Ordinal);
        Assert.Equal(1, Panels(body));
        Assert.Single(Regex.Matches(body, "/admin/clusters/assign-user"));
        Assert.Contains($"<input type=\"hidden\" name=\"email\" value=\"{last}\" />", body, StringComparison.Ordinal);
        Assert.Contains("51–", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("extra.person.07", 1, "1–1 of 1 user that matches")]
    [InlineData("EXTRA PERSON 1", 10, "1–10 of 10 users that match")]
    [InlineData("extra", 19, "1–19 of 19 users that match")]
    public async Task TheUsersSearch_ShouldLookThroughEveryName_AndSayHowManyItFound(string query, int found, string line)
    {
        await using var site = await SiteAsync(extraUsers: 19);

        var body = await PageAsync(site, $"/admin/clusters?tab=users&q={Uri.EscapeDataString(query)}", Team);

        Assert.Equal(found, Rows(body).Length);
        Assert.Contains(line, body, StringComparison.Ordinal);
        Assert.Contains("<a href=\"/admin/clusters?tab=users\">Clear search</a>", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheUsersSearch_ShouldFindByClusterAndAccess_AndKeepItselfOnTheOpenLink()
    {
        await using var site = await SiteAsync(extraUsers: 3);

        var north = await PageAsync(site, "/admin/clusters?tab=users&q=Demo%20North", Team);
        var admins = await PageAsync(site, "/admin/clusters?tab=users&q=Global%20admin", Team);
        var none = await PageAsync(site, "/admin/clusters?tab=users&q=nobody-here", Team);

        Assert.Contains(NorthAdmin, Rows(north));
        Assert.DoesNotContain($"{Extra}.01@example.test", Rows(north));
        Assert.Contains(Team, Rows(admins));
        Assert.Contains("href=\"/admin/clusters?tab=users&q=Demo%20North&openUser=", north, StringComparison.Ordinal);
        Assert.Empty(Rows(none));
        Assert.Contains("No users match the search.", none, StringComparison.Ordinal);
        Assert.Contains("value=\"nobody-here\"", none, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACustomerAdmin_ShouldFindAndOpenOnlyTheirOwnPeople()
    {
        await using var site = await SiteAsync(extraUsers: 3);
        var outsider = $"{Extra}.01@example.test";

        var plain = await PageAsync(site, "/cluster-admin/users", NorthAdmin);
        var searched = await PageAsync(site, $"/cluster-admin/users?q={Extra}", NorthAdmin);
        var asked = await PageAsync(site, $"/cluster-admin/users?openUser={Uri.EscapeDataString(outsider)}", NorthAdmin);

        Assert.NotEmpty(Rows(plain));
        Assert.Equal(0, Panels(plain));
        Assert.Contains($"1–{Rows(plain).Length} of {Rows(plain).Length} user", plain, StringComparison.Ordinal);
        Assert.Empty(Rows(searched));
        Assert.Equal(Rows(plain), Rows(asked));
        Assert.DoesNotContain(outsider, asked, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACustomerAdminsOpenedUser_ShouldHaveTheirForms()
    {
        await using var site = await SiteAsync();

        var body = await PageAsync(site, "/cluster-admin/users?openUser=demo.north.user%40example.test", NorthAdmin);

        Assert.Contains("<details class=\"bp-row\" data-open-user=\"demo.north.user@example.test\" open>", body, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(body, "name=\"change\" value=\"cluster\""));
    }

    private static async Task<(string North, string Other)> TokensAsync(ShellSite site, int extra = 0)
    {
        var tokens = site.Services.GetRequiredService<ExternalApiRepository>();
        var north = await tokens.CreateTokenAsync("North telematics", ExternalTokenAccessMode.Read, ["demo-north"], false, false, Team);
        var other = await tokens.CreateTokenAsync("Fleet telematics", ExternalTokenAccessMode.Read, ["demo-fleet"], false, false, Team);
        for (var number = 1; number <= extra; number++)
        {
            await tokens.CreateTokenAsync($"Bulk {number:00}", ExternalTokenAccessMode.Read, ["demo-north"], false, false, Team);
        }

        return (north.Document["tokenId"].AsString, other.Document["tokenId"].AsString);
    }

    private static string[] TokenRows(string body) => Regex.Matches(body, "data-token-row=\"([^\"]+)\"").Select(match => match.Groups[1].Value).ToArray();

    [Theory]
    [InlineData("/admin/clusters?tab=api-token-management", Team)]
    [InlineData("/cluster-admin/api-tokens", NorthAdmin)]
    public async Task ATokensRow_ShouldNotShowItsId_UntilItIsOpened(string path, string email)
    {
        await using var site = await SiteAsync();
        var (north, _) = await TokensAsync(site);
        var join = path.Contains('?', StringComparison.Ordinal) ? "&" : "?";

        var closed = await PageAsync(site, path, email);
        var open = await PageAsync(site, $"{path}{join}openToken={north}", email);

        Assert.Contains("North telematics", closed, StringComparison.Ordinal);
        Assert.Equal(0, Panels(closed));
        Assert.DoesNotContain($"<code>{north}</code>", closed, StringComparison.Ordinal);
        Assert.DoesNotContain($"value=\"{north}\"", closed, StringComparison.Ordinal);
        Assert.Contains($"openToken={north}", closed, StringComparison.Ordinal);
        Assert.Equal(1, Panels(open));
        Assert.Contains($"<details class=\"bp-row\" data-token-row=\"{north}\" open>", open, StringComparison.Ordinal);
        Assert.Contains($"<code class=\"bp-id-value\">{north}</code>", open, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheTokensList_ShouldPageAndFindByIdAsBefore()
    {
        await using var site = await SiteAsync();
        var (north, _) = await TokensAsync(site, extra: 55);

        var first = await PageAsync(site, "/admin/clusters?tab=api-token-management", Team);
        var found = await PageAsync(site, $"/admin/clusters?tab=api-token-management&q={north}", Team);

        Assert.Equal(50, TokenRows(first).Length);
        Assert.Contains("href=\"/admin/clusters?tab=api-token-management&page=2\"", first, StringComparison.Ordinal);
        Assert.Equal([north], TokenRows(found));
        Assert.Contains("1–1 of 1 token that matches", found, StringComparison.Ordinal);
        Assert.Contains("<a href=\"/admin/clusters?tab=api-token-management\">Clear search</a>", found, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACustomerAdmin_ShouldFindAndOpenOnlyTheirOwnTokens()
    {
        await using var site = await SiteAsync();
        var (_, other) = await TokensAsync(site);

        var searched = await PageAsync(site, $"/cluster-admin/api-tokens?q={other}", NorthAdmin);
        var asked = await PageAsync(site, $"/cluster-admin/api-tokens?openToken={other}", NorthAdmin);

        Assert.Empty(TokenRows(searched));
        Assert.Contains("No tokens match the search.", searched, StringComparison.Ordinal);
        Assert.DoesNotContain(other, TokenRows(asked));
        Assert.Equal(0, Panels(asked));
    }
}
