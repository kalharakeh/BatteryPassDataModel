using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.Primitives;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Finding U19 after decision 144: the app sends no e-mail, so asking a hand-over mails nobody. The page says the receiving
/// customer's admins see it in their battery list when they log in, and never that an e-mail couldn't be sent.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class HandOverWithoutMailTests(MongoFixture mongo)
{
    private const string NorthAdmin = "north-admin@example.com";

    private const string SouthAdmin = "south-admin@example.com";

    [Fact]
    public async Task AskingAHandOver_ShouldSayWhereTheReceiversSeeIt()
    {
        var rig = await RigAsync();
        var sender = Controller(rig, NorthAdmin);

        await sender.HandOver(rig.PackId, BatteryTesting.South, BatteryTesting.South, HandOverTests.Service(rig), CancellationToken.None);

        Assert.NotNull(await rig.Store.FindWaitingHandOverAsync(rig.PackId));
        Assert.Null(sender.TempData[BatteriesController.CardErrorKey]);
        Assert.Equal(
            "Asked. The battery stays with you until Customer South accepts. Their admins see it in their battery list when they log in.",
            sender.TempData[BatteriesController.CardStatusKey]);
    }

    [Fact]
    public async Task NamingTheReceiver_ShouldAskNothingYet_WhenNotYetConfirmed()
    {
        var rig = await RigAsync();

        await Controller(rig, NorthAdmin).HandOver(rig.PackId, BatteryTesting.South, null, HandOverTests.Service(rig), CancellationToken.None);

        Assert.Null(await rig.Store.FindWaitingHandOverAsync(rig.PackId));
    }

    [Fact]
    public void NoWordAboutAnEmail_ShouldBeLeftOnTheHandOverPages()
    {
        foreach (var file in new[]
        {
            DppTestFiles.RepoFile("web", "Controllers", "ClusterBatteriesController.cs"),
            DppTestFiles.RepoFile("web", "Views", "Help", "Guide.cshtml"),
        })
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("couldn't be sent", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("could not be sent", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("HandOverMail", text, StringComparison.Ordinal);
        }

        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(DppTestFiles.RepoFile("web", "Program.cs"))!, "Dpp", "Editing", "HandOverMailer.cs")));
    }

    private async Task<PublicationRig> RigAsync()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var clusters = new ClusterRepository(rig.Context);
        await clusters.UpsertClusterMembershipAsync(NorthAdmin, BatteryTesting.North, AccessControlService.RoleClusterAdmin);
        await clusters.UpsertClusterMembershipAsync(SouthAdmin, BatteryTesting.South, AccessControlService.RoleClusterAdmin);
        return rig;
    }

    private static ClusterBatteriesController Controller(PublicationRig rig, string email)
    {
        var controller = new ClusterBatteriesController(ClusterBatteryPagesTests.Pages(rig), new DppReaders(new ClusterRepository(rig.Context)), UploadCheckTests.Pages(rig));
        var http = new DefaultHttpContext { User = TestAccounts.SignedIn(rig.Context, email, "member") };
        http.Request.Form = new FormCollection(new Dictionary<string, StringValues>());
        controller.ControllerContext = new ControllerContext { HttpContext = http };
        controller.TempData = new TempDataDictionary(http, new NoTempData());
        return controller;
    }

    private sealed class NoTempData : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values)
        {
        }
    }
}
