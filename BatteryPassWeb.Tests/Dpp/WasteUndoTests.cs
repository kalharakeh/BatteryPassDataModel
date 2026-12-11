using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using MongoDB.Bson;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// R10: a cluster admin's "Waste" asks a second question before it saves, and the team can undo a "waste" set by mistake:
/// in its status window, with a required reason, back to the status the battery had before. The history and the audit
/// log keep both steps. Nobody else undoes it.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class WasteUndoTests(MongoFixture mongo)
{
    private static readonly ChangeSender NorthAdmin = ChangeSender.ClusterAdmin("north-admin@example.com", BatteryTesting.North);

    private static string Read(params string[] parts) => File.ReadAllText(DppTestFiles.RepoFile(["web", .. parts])).Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>
    /// A "re-used" battery with a published version saying so, then waste. Since decision 135 no status change makes a
    /// battery re-used on the same passport, so the status is saved through the pipeline's status-change way in, as one
    /// re-used by an old repair is stored.
    /// </summary>
    private async Task<PublicationRig> WasteAfterReUseAsync()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var values = await StatusChangeTests.CurrentAsync(rig);
        values["batteryStatus"] = new System.Text.Json.Nodes.JsonObject { ["batteryStatusValues"] = "re-used" };
        Assert.True((await rig.Pipeline.SaveStatusChangeAsync(PublicationTesting.Team, rig.PackId, values)).Saved);
        Assert.Equal(2, (await rig.Store.GetActiveVersionAsync(rig.PackId))!.Number);
        Assert.Null((await StatusChangeTests.Service(rig).ChangeAsync(NorthAdmin, rig.PackId, new StatusChange(StatusEvent.Waste, await StatusChangeTests.CurrentAsync(rig)))).Problem);
        return rig;
    }

    [Fact]
    public async Task TheTeam_ShouldUndoAWasteBackToTheStatusItHadBefore_KeepingBothSteps()
    {
        var rig = await WasteAfterReUseAsync();
        var versionsBefore = await rig.Store.GetLatestVersionNumberAsync(rig.PackId);

        var result = await StatusChangeTests.Service(rig).ChangeAsync(PublicationTesting.Team, rig.PackId, new StatusChange(StatusEvent.WasteUndone, await StatusChangeTests.CurrentAsync(rig), Reason: "Set by mistake"));

        Assert.Null(result.Problem);
        Assert.Equal("re-used", result.NewStatus);
        Assert.Equal(versionsBefore + 1, result.Version!.Number); // a new version; the one with waste stays in the passport's history
        var pack = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!;
        Assert.Equal("re-used", StatusChangeService.CurrentStatus(pack));
        var events = (await new ApplicationAuditService(rig.Context).ListApplicationAuditEventsAsync(new ApplicationAuditFilter()))
            .Where(entry => entry["eventType"].AsString == StatusChangeService.ChangedEvent)
            .ToArray();
        Assert.Contains(events, entry => entry["metadata"]["to"].AsString == "waste" && entry["actor"].AsString == NorthAdmin.Who);
        var undone = Assert.Single(events, entry => entry["metadata"]["what"].AsString == nameof(StatusEvent.WasteUndone));
        Assert.Equal(("waste", "re-used", "Set by mistake"), (undone["metadata"]["from"].AsString, undone["metadata"]["to"].AsString, undone["metadata"]["reason"].AsString));
        Assert.Contains("waste undone, back to re-used. Set by mistake", undone["message"].AsString, StringComparison.Ordinal);
        Assert.Equal(PublicationTesting.Team.Who, undone["actor"].AsString);
    }

    [Fact]
    public async Task TheUndoneBattery_ShouldAcceptANewWaste_AndGoBackToTheSameStatusAgain()
    {
        var rig = await WasteAfterReUseAsync();
        var service = StatusChangeTests.Service(rig);
        await service.ChangeAsync(PublicationTesting.Team, rig.PackId, new StatusChange(StatusEvent.WasteUndone, await StatusChangeTests.CurrentAsync(rig), Reason: "Set by mistake"));

        var again = await service.ChangeAsync(PublicationTesting.Team, rig.PackId, new StatusChange(StatusEvent.Waste, await StatusChangeTests.CurrentAsync(rig)));
        var undoneAgain = await service.ChangeAsync(PublicationTesting.Team, rig.PackId, new StatusChange(StatusEvent.WasteUndone, await StatusChangeTests.CurrentAsync(rig), Reason: "Still not waste"));

        Assert.Null(again.Problem);
        Assert.Equal("re-used", undoneAgain.NewStatus);
    }

    [Theory]
    [InlineData("team", "", "say why")]
    [InlineData("team", "   ", "say why")]
    [InlineData("team", null, "say why")]
    [InlineData("cluster-admin", "Set by mistake", "only the team")]
    public async Task AnUndo_ShouldNeedTheTeamAndAReason(string who, string? reason, string expected)
    {
        var rig = await WasteAfterReUseAsync();

        var result = await StatusChangeTests.Service(rig).ChangeAsync(who == "team" ? PublicationTesting.Team : NorthAdmin, rig.PackId, new StatusChange(StatusEvent.WasteUndone, await StatusChangeTests.CurrentAsync(rig), Reason: reason));

        Assert.Contains(expected, result.Problem, StringComparison.Ordinal);
        Assert.Equal("waste", StatusChangeService.CurrentStatus((await rig.Store.GetAsync<BatteryPack>(rig.PackId))!));
    }

    [Fact]
    public async Task AnUndo_ShouldBeRefusedForABatteryThatIsNotWaste()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();

        var result = await StatusChangeTests.Service(rig).ChangeAsync(PublicationTesting.Team, rig.PackId, new StatusChange(StatusEvent.WasteUndone, await StatusChangeTests.CurrentAsync(rig), Reason: "Set by mistake"));

        Assert.Equal(StatusChangeService.NotWaste, result.Problem);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheStatusBeforeTheWaste_ShouldCometFromTheLastPublishedVersionBeforeIt(bool correctedWhileWaste)
    {
        // Any waste, also one set before this fix or corrected since: nothing but the passport's own versions is read.
        var rig = await WasteAfterReUseAsync();
        var service = StatusChangeTests.Service(rig);
        if (correctedWhileWaste)
        {
            Assert.Null((await service.ChangeAsync(PublicationTesting.Team, rig.PackId, new StatusChange(StatusEvent.Corrected, await StatusChangeTests.CurrentAsync(rig)))).Problem);
        }

        var result = await service.ChangeAsync(PublicationTesting.Team, rig.PackId, new StatusChange(StatusEvent.WasteUndone, await StatusChangeTests.CurrentAsync(rig), Reason: "Set by mistake"));

        Assert.Equal("re-used", result.NewStatus); // not "original"
    }

    [Fact]
    public async Task AWasteWithNoEarlierVersion_ShouldGoBackToOriginal()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var service = StatusChangeTests.Service(rig);
        Assert.Null((await service.ChangeAsync(PublicationTesting.Team, rig.PackId, new StatusChange(StatusEvent.Waste, await StatusChangeTests.CurrentAsync(rig)))).Problem);

        var result = await service.ChangeAsync(PublicationTesting.Team, rig.PackId, new StatusChange(StatusEvent.WasteUndone, await StatusChangeTests.CurrentAsync(rig), Reason: "Set by mistake"));

        Assert.Equal("original", result.NewStatus);
    }

    [Fact]
    public async Task TheTeamsWindow_ShouldOfferTheUndoOnAWasteBattery_AndTheClusterAdminsNothing()
    {
        var rig = await WasteAfterReUseAsync();

        var team = (await BatteryTesting.Pages(rig).BatteryAsync(rig.PackId))!.Status!;
        var cluster = (await ClusterBatteryPagesTests.Pages(rig).BatteryAsync(NorthAdmin, rig.PackId))!.Status!;

        Assert.Equal([StatusEvent.Corrected, StatusEvent.WasteUndone], team.Choices.Select(choice => choice.What));
        Assert.Empty(cluster.Choices);
    }

    [Fact]
    public async Task TheWindowsAnswer_ShouldReadTheReasonAndUndoTheWaste()
    {
        var rig = await WasteAfterReUseAsync();
        var card = (await BatteryTesting.Pages(rig).BatteryAsync(rig.PackId))!.Status!;
        var form = card.Restated.Sections.SelectMany(section => section.Fields)
            .SelectMany(field => field.Form.Inputs.Select(input => field.Form.FieldName(input)).Select(name => (name, text: field.Text(name))))
            .ToDictionary(entry => entry.name, entry => entry.text, StringComparer.Ordinal);

        var result = await StatusChangeTests.Pages(rig).ChangeAsync(PublicationTesting.Team, rig.PackId, nameof(StatusEvent.WasteUndone), name => name == "undoReason" ? "Set by mistake" : form.GetValueOrDefault(name));

        Assert.True(result is { Found: true, Problem: null }, result?.Problem);
        Assert.Equal("re-used", result!.NewStatus);
    }

    [Fact]
    public void TheClusterAdminsWindow_ShouldAskASecondQuestionBeforeWaste_NamingTheBattery()
    {
        var window = Read("Views", "Batteries", "_StatusDialog.cshtml");

        Assert.Contains("data-waste-confirm=\"@(!Model.ForTeam ? Model.BatteryName : null)\"", window, StringComparison.Ordinal);
        Assert.Contains("!Model.ForTeam", window, StringComparison.Ordinal);
        Assert.Contains("data-waste-step", window, StringComparison.Ordinal);
        Assert.Contains("ends the battery's life in the passport", window, StringComparison.Ordinal);
        Assert.Contains("Only the Scania team can undo it.", window, StringComparison.Ordinal);
        Assert.Contains("name=\"undoReason\"", window, StringComparison.Ordinal);
    }

    [Fact]
    public void TheStatusCards_ShouldNotCallAWasteFinalForTheTeam()
    {
        var card = Read("Views", "Batteries", "_StatusCard.cshtml");

        Assert.DoesNotContain("which is final", card, StringComparison.Ordinal);
        Assert.Contains("the team can undo the waste if it was set by mistake", card, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheClusterAdminsCard_ShouldSayOnlyTheTeamUndoesAWaste()
    {
        var rig = await WasteAfterReUseAsync();

        var card = (await ClusterBatteryPagesTests.Pages(rig).BatteryAsync(NorthAdmin, rig.PackId))!.Status!;

        Assert.Equal("The battery is waste, which is final for you: only the team can undo it.", card.WhyNot);
    }
}
