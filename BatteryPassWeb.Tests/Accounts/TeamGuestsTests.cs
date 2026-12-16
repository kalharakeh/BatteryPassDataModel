using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Accounts;

/// <summary>
/// Decision 145, item 5: the team's Users tab lists every customer's guests, with the customer admin's actions, through the
/// same guest actions (no second set of rules). The team's forms come back to the team's tab; a customer admin can't use that.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class TeamGuestsTests(MongoFixture mongo)
{
    private static string Repo(params string[] parts) => File.ReadAllText(DppTestFiles.RepoFile(parts)).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static async Task<(GuestAccessController Page, IActionResult Result)> GrantAsync(GuestRig rig, string by, bool fromTeamPage)
    {
        var page = by == AccountRig.Team ? rig.As(by, AccessControlService.RoleAdmin) : rig.As(by);
        var fields = new List<(string, string)> { ("name", "Guest Person"), ("email", GuestRig.Guest), ("clusterId", "north"), ("packId", rig.Named), ("endDate", "2026-12-20") };
        if (fromTeamPage)
        {
            fields.Add((GuestAccessController.ReturnToField, GuestAccessController.ReturnToTeam));
        }

        GuestRig.Form(page, [.. fields]);
        return (page, await page.Grant(CancellationToken.None));
    }

    [Fact]
    public async Task TheTeam_ShouldGiveGuestAccessForAnyCustomer_FromItsOwnTab_ShownOnce_AndAudited()
    {
        using var rig = await GuestRig.StartAsync(mongo);

        var (page, result) = await GrantAsync(rig, AccountRig.Team, fromTeamPage: true);

        Assert.Equal(GuestAccessController.TeamBack, Assert.IsType<RedirectResult>(result).Url);
        Assert.Equal(GuestAccessController.GrantedNew, page.TempData["StatusMessage"]);
        Assert.False(string.IsNullOrEmpty(AccountRig.Shown(page)));
        var audit = await rig.Accounts.Database.GetCollection<BsonDocument>("applicationAuditEvents").Find(FilterDefinition<BsonDocument>.Empty).ToListAsync();
        var line = Assert.Single(audit, entry => entry.ToString().Contains("guest-access", StringComparison.Ordinal));
        Assert.Contains(AccountRig.Team, line.ToString(), StringComparison.Ordinal); // names the team member
        Assert.DoesNotContain(AccountRig.Shown(page)!, line.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACustomerAdmin_ShouldComeBackToTheirOwnPage_EvenWhenTheFormSaysTeam()
    {
        using var rig = await GuestRig.StartAsync(mongo);

        var (_, result) = await GrantAsync(rig, AccountRig.NorthAdmin, fromTeamPage: true);

        Assert.Equal("/cluster-admin/users#guests", Assert.IsType<RedirectResult>(result).Url);
    }

    [Fact]
    public async Task TheTeamsUsersTab_ShouldListEveryCustomersGuests()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        await GrantAsync(rig, AccountRig.NorthAdmin, fromTeamPage: false);
        var team = rig.Accounts.TeamMember();

        var view = Assert.IsType<ViewResult>(await team.Clusters("users", null, CancellationToken.None, rig.Accounts.Services.GetRequiredService<GuestPages>()));

        var guests = Assert.IsType<GuestsView>(view.ViewData[GuestPages.ViewKey]);
        Assert.Contains(guests.Rows, row => row.Email == GuestRig.Guest);
        Assert.Contains(guests.Choices, choice => choice.ClusterId == "north");
        Assert.Equal(GuestAccessController.ReturnToTeam, view.ViewData[GuestAccessController.ReturnToField]);
    }

    [Fact]
    public void TheTeamsUsersTab_ShouldShowTheGuestsPart_AndItsButtonStayOnThePage()
    {
        var team = Repo("web", "Views", "Admin", "Clusters.cshtml");
        var guests = Repo("web", "Views", "ClusterAdmin", "_Guests.cshtml");

        Assert.Contains("<a class=\"bp-secondary-button\" href=\"#guests\" data-guests-link>Guests</a>", team, StringComparison.Ordinal);
        Assert.DoesNotContain("href=\"/cluster-admin/users#guests\"", team, StringComparison.Ordinal);
        Assert.Contains("@await Html.PartialAsync(\"~/Views/ClusterAdmin/_Guests.cshtml\", guests)", team, StringComparison.Ordinal);
        Assert.Equal(4, guests.Split("@if (returnTo is not null) { <input type=\"hidden\" name=\"returnTo\" value=\"@returnTo\" /> }").Length - 1);
        Assert.Contains("<section class=\"bp-card bp-console-form-card bp-tab-intro mt-4\" id=\"guests\">", guests, StringComparison.Ordinal);
    }
}
