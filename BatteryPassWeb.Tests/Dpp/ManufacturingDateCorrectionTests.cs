using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Store;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package MD (7 Dec 2026): a battery was published with a wrong manufacturing date (#17), which is fixed once published.
/// The team corrects it through "Correct the values", which publishes a new signed version; as often as needed. Nobody
/// else, and no other choice, changes it. The month follows the same rule as anywhere else: from 2015-01 to this month.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class ManufacturingDateCorrectionTests(MongoFixture mongo)
{
    private const string Date = "manufacturingDate";
    private static readonly ChangeSender NorthAdmin = ChangeSender.ClusterAdmin("north-admin@example.com", BatteryTesting.North);

    [Fact]
    public async Task TheTeamsCorrection_ShouldPublishANewVersionWithTheNewMonth_WhenOnlyTheDateChanges()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        Assert.Equal("2026-09", StoredDate(await PackAsync(rig)));

        var result = await StatusChangeTests.Service(rig).ChangeAsync(PublicationTesting.Team, rig.PackId, await CorrectionAsync(rig, "2026-06"));

        Assert.Null(result.Problem);
        Assert.Equal("original", result.NewStatus);
        Assert.Equal(2, result.Version!.Number);
        Assert.Equal("2026-06", result.Version.StaticCore["batteryPassportData"]!["identifiersAndProductData"]![Date]!.GetValue<string>());
        var pack = await PackAsync(rig);
        Assert.Equal("2026-06", StoredDate(pack));
        Assert.Empty(pack.Repairs); // a correction adds nothing to the repair history
    }

    [Fact]
    public async Task TheDate_ShouldBeCorrectedAgain_WithANewVersionEachTime()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var service = StatusChangeTests.Service(rig);

        var first = await service.ChangeAsync(PublicationTesting.Team, rig.PackId, await CorrectionAsync(rig, "2026-06"));
        var second = await service.ChangeAsync(PublicationTesting.Team, rig.PackId, await CorrectionAsync(rig, "2026-05"));

        Assert.Null(first.Problem);
        Assert.Null(second.Problem);
        Assert.Equal(3, second.Version!.Number);
        Assert.Equal("2026-05", StoredDate(await PackAsync(rig)));
    }

    [Fact]
    public async Task TheCorrection_ShouldTellTheAuditLogTheOldAndTheNewMonth()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();

        await StatusChangeTests.Service(rig).ChangeAsync(PublicationTesting.Team, rig.PackId, await CorrectionAsync(rig, "2026-06"));

        var status = await LastAsync(rig, StatusChangeService.ChangedEvent);
        Assert.Contains("manufacturing date 2026-09 → 2026-06", status["message"].AsString, StringComparison.Ordinal);
        Assert.Equal("2026-09", status["metadata"]["manufacturingDateFrom"].AsString);
        Assert.Equal("2026-06", status["metadata"]["manufacturingDateTo"].AsString);
        var change = await LastAsync(rig, SavePipeline.AuditEventType);
        var key = change["metadata"]["keys"].AsBsonArray.Select(item => item.AsBsonDocument).Single(item => item["key"] == Date);
        Assert.Equal("\"2026-09\"", key["previous"].AsString);
        Assert.Equal("\"2026-06\"", key["value"].AsString);
    }

    [Theory]
    [InlineData(StatusEvent.Repaired)]
    [InlineData(StatusEvent.Waste)]
    [InlineData(StatusEvent.Remanufactured)]
    public async Task AnotherChoice_ShouldBeRefused_WhenItChangesTheDate(StatusEvent what)
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var values = await StatusChangeTests.CurrentAsync(rig);
        values[Date] = JsonValue.Create("2026-06");

        var result = await StatusChangeTests.Service(rig).ChangeAsync(PublicationTesting.Team, rig.PackId, new StatusChange(what, values, "2026-10-20", "Module 4 replaced."));

        Assert.Equal(StatusChangeService.DateOnlyByCorrection, result.Problem);
        await AssertUnchangedAsync(rig);
    }

    [Fact]
    public async Task AClusterAdmin_ShouldBeRefused_WhenTheirStatusChangeChangesTheDate()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var values = await StatusChangeTests.CurrentAsync(rig);
        values[Date] = JsonValue.Create("2026-06");

        var repair = await StatusChangeTests.Service(rig).ChangeAsync(NorthAdmin, rig.PackId, new StatusChange(StatusEvent.Repaired, values, "2026-10-20", "Module 4 replaced."));
        var correction = await StatusChangeTests.Service(rig).ChangeAsync(NorthAdmin, rig.PackId, new StatusChange(StatusEvent.Corrected, values));

        Assert.Equal(StatusChangeService.DateOnlyByCorrection, repair.Problem);
        Assert.Equal(StatusChangeService.OnlyTheTeamCorrects, correction.Problem);
        await AssertUnchangedAsync(rig);
    }

    [Fact]
    public async Task AClusterAdminsCraftedPost_ShouldBeRefused_EvenThoughTheirWindowHasNoDateField()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var form = await WindowAsync(rig, forTeam: false);
        Assert.DoesNotContain(BatteryTesting.Field(Date), form.Keys);
        form[BatteryTesting.Field(Date)] = "2026-06";

        var result = (await StatusChangeTests.Pages(rig).ChangeAsync(NorthAdmin, rig.PackId, nameof(StatusEvent.Repaired), PageTesting.Field(form), "2026-10-20", "Module 4 replaced."))!;

        Assert.Equal(StatusChangeService.DateOnlyByCorrection, result.Problem);
        await AssertUnchangedAsync(rig);
    }

    [Fact]
    public async Task TheSameMonth_ShouldChangeNothingAboutTheDate_WithAnyChoice()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var form = await WindowAsync(rig, forTeam: true);
        Assert.Equal("2026-09", form[BatteryTesting.Field(Date)]); // the team's window starts with the battery's month

        var repair = (await StatusChangeTests.Pages(rig).ChangeAsync(PublicationTesting.Team, rig.PackId, nameof(StatusEvent.Repaired), PageTesting.Field(form), "2026-10-20", "Module 4 replaced."))!;
        var admin = (await StatusChangeTests.Pages(rig).ChangeAsync(NorthAdmin, rig.PackId, nameof(StatusEvent.Repaired), PageTesting.Field(form), "2026-10-21", "Fan replaced."))!;

        Assert.Null(repair.Problem);
        Assert.Null(admin.Problem);
        Assert.Equal("2026-09", StoredDate(await PackAsync(rig)));
        var change = await LastAsync(rig, SavePipeline.AuditEventType);
        Assert.DoesNotContain(change["metadata"]["keys"].AsBsonArray, item => item["key"] == Date);
    }

    [Fact]
    public async Task ACorrectionWithNothingChanged_ShouldKeepTheVersion()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var pages = StatusChangeTests.Pages(rig);

        var result = (await pages.ChangeAsync(PublicationTesting.Team, rig.PackId, nameof(StatusEvent.Corrected), PageTesting.Field(await WindowAsync(rig, forTeam: true)), null, null))!;

        Assert.Null(result.Problem);
        Assert.Equal("Saved: the battery is original. The passport's values didn't change, so it keeps version 1.", pages.Message(result, 1).Done);
    }

    [Fact]
    public async Task TheTeamsWindow_ShouldCorrectTheDateAndSayTheNewVersion()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var pages = StatusChangeTests.Pages(rig);
        var form = await WindowAsync(rig, forTeam: true);
        form[BatteryTesting.Field(Date)] = "2026-06";

        var result = (await pages.ChangeAsync(PublicationTesting.Team, rig.PackId, nameof(StatusEvent.Corrected), PageTesting.Field(form), null, null))!;

        Assert.Null(result.Problem);
        Assert.Equal("Saved: the battery is original. Version 2 of the passport is published.", pages.Message(result, 1).Done);
        Assert.Equal("2026-06", StoredDate(await PackAsync(rig)));
    }

    [Theory]
    [InlineData("2026-11")] // after this month (the test clock is 29 Oct 2026)
    [InlineData("2027-01")]
    [InlineData("2014-12")] // before 2015-01
    public async Task AMonthThatCantBeRight_ShouldBeRefusedWithAClearSentence(string month)
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var pages = StatusChangeTests.Pages(rig);

        var result = await StatusChangeTests.Service(rig).ChangeAsync(PublicationTesting.Team, rig.PackId, await CorrectionAsync(rig, month));

        Assert.Equal(StatusChangeService.DateOutOfRange("2026-10"), result.Problem);
        Assert.Equal("Nothing was changed: the manufacturing date must be a month from 2015-01 to 2026-10.", pages.Message(result, 1).Problem);
        await AssertUnchangedAsync(rig);
    }

    [Fact]
    public async Task TheMonthsAtTheEdges_ShouldBeTaken()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var service = StatusChangeTests.Service(rig);

        Assert.Null((await service.ChangeAsync(PublicationTesting.Team, rig.PackId, await CorrectionAsync(rig, "2026-10"))).Problem);
        Assert.Null((await service.ChangeAsync(PublicationTesting.Team, rig.PackId, await CorrectionAsync(rig, "2015-01"))).Problem);
        Assert.Equal("2015-01", StoredDate(await PackAsync(rig)));
    }

    [Fact]
    public async Task NotAMonth_ShouldBeRefusedByTheUsualCheck()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();

        var result = await StatusChangeTests.Service(rig).ChangeAsync(PublicationTesting.Team, rig.PackId, await CorrectionAsync(rig, "2026-6"));

        Assert.Equal(StatusChangeService.ValuesRefused, result.Problem);
        Assert.Contains(result.Keys, key => key.Key == Date && key.Outcome == KeyOutcome.Rejected);
        await AssertUnchangedAsync(rig);
    }

    [Fact]
    public async Task ABatteryWithoutADate_ShouldNotGetOneThisWay()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        await rig.Context.Database!.GetCollection<BsonDocument>(DppStore.Packs)
            .UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", rig.PackId), Builders<BsonDocument>.Update.Unset($"Values.{Date}"));
        var sources = (await rig.Store.LoadSourcesAsync(rig.PackId))!;
        Assert.False(sources.Pack.Values.ContainsKey(Date));

        var card = await StatusChangeTests.Pages(rig).CardAsync(sources, active: true, "/admin/batteries/x", forTeam: true);
        var result = await StatusChangeTests.Service(rig).ChangeAsync(PublicationTesting.Team, rig.PackId, await CorrectionAsync(rig, "2026-06"));

        Assert.DoesNotContain(card.Restated.Sections.SelectMany(section => section.Fields), field => field.Attribute.Number == 17);
        Assert.Equal(StatusChangeService.NoDateToCorrect, result.Problem);
        Assert.False((await PackAsync(rig)).Values.ContainsKey(Date));
    }

    [Fact]
    public async Task TheSavePipeline_ShouldStillKeepThePublishedDateFixed_OutsideTheTeamsCorrection()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var values = new Dictionary<string, JsonNode?> { [Date] = JsonValue.Create("2026-06") };

        var page = await rig.Pipeline.SaveAsync(PublicationTesting.Team, new ChangeSet(TargetKind.Pack, rig.PackId, values, "form"));
        var statusWay = await rig.Pipeline.SaveStatusChangeAsync(PublicationTesting.Team, rig.PackId, values);
        var adminWay = await rig.Pipeline.SaveStatusChangeAsync(NorthAdmin, rig.PackId, values, correctsManufacturingDate: true);

        Assert.Equal(SavePipeline.FixedOncePublished, page.Keys.Single().Message);
        Assert.Equal(KeyOutcome.Rejected, statusWay.Keys.Single().Outcome);
        Assert.Equal(KeyOutcome.Rejected, adminWay.Keys.Single().Outcome);
        Assert.Equal("2026-09", StoredDate(await PackAsync(rig)));
    }

    [Fact]
    public async Task TheWindow_ShouldOfferTheDateToTheTeamOnly()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var sources = (await rig.Store.LoadSourcesAsync(rig.PackId))!;

        var team = await StatusChangeTests.Pages(rig).CardAsync(sources, active: true, "/admin/batteries/x", forTeam: true);
        var admin = await StatusChangeTests.Pages(rig).CardAsync(sources, active: true, "/x", forTeam: false);

        Assert.Equal(17, team.Restated.Sections.SelectMany(section => section.Fields).First().Attribute.Number);
        Assert.DoesNotContain(admin.Restated.Sections.SelectMany(section => section.Fields), field => field.Attribute.Number == 17);
    }

    [Fact]
    public void TheWindowsScript_ShouldSendTheDateOnlyWithCorrectTheValues()
    {
        var view = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Batteries", "_StatusDialog.cshtml"));
        var script = File.ReadAllText(DppTestFiles.RepoFile("web", "wwwroot", "js", "bp-status-change.js"));

        Assert.Contains("data-status-correction-only", view, StringComparison.Ordinal);
        Assert.Contains("[data-status-correction-only]", script, StringComparison.Ordinal);
        Assert.Contains("input.disabled = !corrected", script, StringComparison.Ordinal);
    }

    /// <summary>"Correct the values" with the window's values and this month typed over #17.</summary>
    private static async Task<StatusChange> CorrectionAsync(PublicationRig rig, string month)
    {
        var values = await StatusChangeTests.CurrentAsync(rig);
        values[Date] = JsonValue.Create(month);
        return new StatusChange(StatusEvent.Corrected, values);
    }

    /// <summary>The status window as it opens for the team or a cluster admin, as the form it posts.</summary>
    private static async Task<Dictionary<string, string>> WindowAsync(PublicationRig rig, bool forTeam)
    {
        var sources = (await rig.Store.LoadSourcesAsync(rig.PackId))!;
        var card = await StatusChangeTests.Pages(rig).CardAsync(sources, active: true, "/x", forTeam);
        return card.Restated.Sections.SelectMany(section => section.Fields)
            .SelectMany(field => field.Form.Inputs.Select(input => field.Form.FieldName(input)).Select(name => (name, text: field.Text(name))))
            .ToDictionary(entry => entry.name, entry => entry.text, StringComparer.Ordinal);
    }

    private static async Task<BatteryPack> PackAsync(PublicationRig rig) => (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!;

    private static string? StoredDate(BatteryPack pack) => pack.Values.GetValueOrDefault(Date)?.Value?.GetValue<string>();

    private static async Task AssertUnchangedAsync(PublicationRig rig)
    {
        var pack = await PackAsync(rig);
        Assert.Equal("2026-09", StoredDate(pack));
        Assert.Empty(pack.Repairs);
        Assert.Equal(1, await rig.Store.GetLatestVersionNumberAsync(rig.PackId));
    }

    private static async Task<BsonDocument> LastAsync(PublicationRig rig, string eventType) =>
        await rig.Context.Database!.GetCollection<BsonDocument>("applicationAuditEvents")
            .Find(Builders<BsonDocument>.Filter.Eq("eventType", eventType))
            .Sort(Builders<BsonDocument>.Sort.Descending("_id"))
            .FirstAsync();
}
