using System.Net;
using System.Text.RegularExpressions;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Demo;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Demo;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// Decision 124, through the whole app with the demo data: a customer admin's Admin → Batteries draws the "Waiting for
/// you" card, the customer ID and, for batteries that aren't theirs, the use notice; its Accept and Decline post from that
/// page and come back to it.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed partial class CustomerAdminOneListPageTests(MongoFixture mongo)
{
    private const string NorthAdmin = "demo.north.admin@example.test";
    private const string List = "/cluster-admin/batteries";

    [GeneratedRegex("class=\"bp-battery-link[^\"]*\"[^>]*>([^<]+)</a>")]
    private static partial Regex Serial();

    [GeneratedRegex("<form method=\"post\" action=\"(/registry/handovers/[^\"]+)\">\\s*<input name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex AnswerForm();

    private static string[] Serials(string body) => Serial().Matches(body).Select(match => match.Groups[1].Value).ToArray();

    private async Task<ShellSite> SiteAsync()
    {
        var site = await ShellSite.StartAsync(mongo.NewContext());
        await site.Services.GetRequiredService<DemoDataService>().ResetAsync(DemoRig.Who);
        return site;
    }

    private static async Task<string> PageAsync(ShellSite site, string email = NorthAdmin)
    {
        var (status, body, _) = await site.GetAsync(List, email);
        Assert.Equal(HttpStatusCode.OK, status);
        return body;
    }

    [Fact]
    public async Task AdminBatteries_ShouldDrawTheWaitingCardAndTheCustomerId_AndNoNoticeForTheirOwnBatteries()
    {
        await using var site = await SiteAsync();

        var page = await PageAsync(site);

        Assert.Contains("id=\"waiting\"", page, StringComparison.Ordinal);
        Assert.Contains("<strong>DEMO-CORE-0001</strong>", page, StringComparison.Ordinal);
        Assert.Matches(AnswerForm(), page);
        Assert.Contains("<code>demo-north</code>", page, StringComparison.Ordinal);
        Assert.DoesNotContain("data-restricted-notice", page, StringComparison.Ordinal);
        Assert.DoesNotContain("href=\"/registry\"", page, StringComparison.Ordinal); // no Registry link in the bar
        Assert.True(page.IndexOf("id=\"waiting\"", StringComparison.Ordinal) < page.IndexOf("bp-battery-link", StringComparison.Ordinal)); // the card above the list
    }

    [Fact]
    public async Task AdminBatteries_ShouldDrawTheNoticeAndTheOtherCustomersRows_ForACustomerAdminWhoIsAlsoAUserThere()
    {
        await using var site = await SiteAsync();
        await site.Services.GetRequiredService<ClusterRepository>().UpsertClusterMembershipAsync(NorthAdmin, "demo-south", AccessControlService.RoleNormalUser);

        var page = await PageAsync(site);

        Assert.Contains("DEMO-C13M-0001", Serials(page));
        Assert.Contains("DEMO-C7M-0001", Serials(page));
        Assert.Contains("data-restricted-notice", page, StringComparison.Ordinal);
        Assert.Contains("your role as Customer admin", page, StringComparison.Ordinal);
        Assert.Contains("The batteries you manage or can see", page, StringComparison.Ordinal);
        var entry = Assert.Single(await site.Services.GetRequiredService<MongoContext>().Database!.GetCollection<BsonDocument>("applicationAuditEvents")
            .Find(Builders<BsonDocument>.Filter.Eq("eventType", RestrictedReads.EventType)).ToListAsync());
        Assert.Equal(RestrictedReads.AdminBatteriesPage, entry["metadata"]["page"].AsString);
        Assert.Contains("opened the Admin → Batteries list", entry["message"].AsString, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheCardsAnswer_ShouldPostFromAdminBatteries_AndComeBackToIt(bool accept)
    {
        await using var site = await SiteAsync();
        var form = AnswerForm().Match(await PageAsync(site));
        Assert.True(form.Success);

        var (status, _, location) = await site.PostFormAsync(
            WebUtility.HtmlDecode(form.Groups[1].Value),
            NorthAdmin,
            ("__RequestVerificationToken", WebUtility.HtmlDecode(form.Groups[2].Value)),
            ("accept", accept ? "true" : "false"));

        Assert.Equal(HttpStatusCode.Redirect, status);
        Assert.Equal(List, location);
        var after = await PageAsync(site);
        Assert.DoesNotContain("id=\"waiting\"", after, StringComparison.Ordinal);
        Assert.Equal(accept, Serials(after).Contains("DEMO-CORE-0001"));
    }
}
