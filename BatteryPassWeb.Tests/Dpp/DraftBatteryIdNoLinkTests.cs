using System.Net;
using BatteryPassWeb.Dpp.Demo;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Tests.Demo;
using BatteryPassWeb.Tests.Look;
using Microsoft.Extensions.DependencyInjection;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// W2, P12 (the manager's walk-through of v3.22): on a draft battery's team page the battery ID was a link to its
/// passport address, which answers "Not published yet" with a 404. Until the battery is published the ID is plain text,
/// whole and with its copy button; once published it is the link, as decision 68 has it.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class DraftBatteryIdNoLinkTests(MongoFixture mongo)
{
    private static string IdBox(string body)
    {
        var start = body.IndexOf("<div class=\"bp-bh-fact-id\">", StringComparison.Ordinal);
        Assert.True(start >= 0, "the battery ID's box");
        return body[start..body.IndexOf("</dd>", start, StringComparison.Ordinal)];
    }

    [Fact]
    public async Task ADraftsBatteryId_ShouldBeTextWithItsCopyButton_AndAPublishedOnesALink()
    {
        await using var site = await ShellSite.StartAsync(mongo.NewContext(), dunsIds: true);
        await site.Services.GetRequiredService<DemoDataService>().ResetAsync(DemoRig.Who);
        await ToDoPageViewTests.AddTeamAsync(site);
        var rows = (await site.Services.GetRequiredService<BatteryPages>().TeamListAsync(null)).Rows;
        var draft = rows.First(row => row.IsDraft && row.Identifier.StartsWith("https://", StringComparison.Ordinal));
        var published = rows.First(row => row.Active is not null && row.Identifier.StartsWith("https://", StringComparison.Ordinal));

        var (status, body, _) = await site.GetAsync(BatteryPages.BatteryHref(draft.PackId), ToDoPageViewTests.Team);
        Assert.Equal(HttpStatusCode.OK, status);
        var box = IdBox(body);
        Assert.DoesNotContain("<a ", box, StringComparison.Ordinal);
        Assert.Contains("<span class=\"bp-id-value is-full\">", box, StringComparison.Ordinal);
        Assert.Contains("<span class=\"bp-id-part\">https://www.sib-scania-eubp.eu/</span>", box, StringComparison.Ordinal);
        Assert.Contains("bp-copy-id-button", box, StringComparison.Ordinal);

        (status, body, _) = await site.GetAsync(BatteryPages.BatteryHref(published.PackId), ToDoPageViewTests.Team);
        Assert.Equal(HttpStatusCode.OK, status);
        box = IdBox(body);
        Assert.Contains("<a class=\"bp-id-value is-full\" href=\"", box, StringComparison.Ordinal);
        Assert.Contains("bp-copy-id-button", box, StringComparison.Ordinal);
    }
}
