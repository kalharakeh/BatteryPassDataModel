using System.Security.Claims;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package E2, U12 and U24: one accident entry. The detail page's #92 entry says how many reports there are ("1 accident
/// report") and opens them, under the Commission's name "Negative events (such as accidents)"; the stored link and its
/// title stay as signed. The cluster admin's page keeps its "Accident page" link only where its accident reports card
/// isn't shown (a read-only battery).
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class AccidentEntryTests(MongoFixture mongo)
{
    [Fact]
    public async Task TheDetailPage_ShouldCountTheAccidentReports_ForAReaderWhoMaySeeThem()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        await PageTesting.Documents(rig).AddAccidentReportAsync(PublicationTesting.Team, rig.PackId, new DocumentUpload("report.pdf", DocumentTesting.Pdf("collision")));
        var id = PassportPagesTests.Identifier(rig);

        var team = Assert.IsType<ViewResult>(await Controller(rig, "team@example.com", AccessControlService.RoleAdmin).Detail(id, CancellationToken.None, documents: PageTesting.Documents(rig)));
        var outsider = Assert.IsType<ViewResult>(await Controller(rig, "someone@example.com").Detail(id, CancellationToken.None, documents: PageTesting.Documents(rig)));

        Assert.Equal(1, team.ViewData[PassportController.AccidentReportsKey]);
        Assert.Null(outsider.ViewData[PassportController.AccidentReportsKey]);
    }

    [Fact]
    public void TheEntry_ShouldSayHowManyReportsAndOpenThem()
    {
        var tabs = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Passport", "_PassportTabs.cshtml"));

        Assert.Contains("Words.Count(reports, \"accident report\")", tabs, StringComparison.Ordinal);
        Assert.Contains("ReaderPages.AccidentsHref(Model.Version.PackId)", tabs, StringComparison.Ordinal);
    }

    [Fact]
    public void TheClusterAdminsPage_ShouldKeepTheAccidentPageLinkOnlyWhenTheCardIsHidden()
    {
        var page = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "ClusterAdmin", "Battery.cshtml"));
        var link = page.IndexOf(">Accident page</a>", StringComparison.Ordinal);

        Assert.True(link > 0);
        Assert.Contains("@if (Model.ReadOnly)", page[(link - 600)..link], StringComparison.Ordinal);
    }

    private static PassportController Controller(PublicationRig rig, string email, string role = "member") =>
        new(new DppReaders(new ClusterRepository(rig.Context)), PassportPagesTests.Pages(rig))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = TestAccounts.SignedIn(rig.Context, email, role) },
            },
        };
}
