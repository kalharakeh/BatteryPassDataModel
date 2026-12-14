using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Finding U19, second half (decision 138, point 4): a waiting hand-over is cancelled when its passport stops being
/// active (marked invalid, marked for deletion, or made inactive by its new passport), with an audit line, and the
/// receiving cluster no longer sees it. A hand-over left waiting by an earlier version is cancelled the same way.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class HandOverEndingTests(MongoFixture mongo)
{
    private static readonly ChangeSender NorthAdmin = ChangeSender.ClusterAdmin("north-admin@example.com", BatteryTesting.North);

    private static readonly ChangeSender SouthAdmin = ChangeSender.ClusterAdmin("south-admin@example.com", BatteryTesting.South);

    [Fact]
    public async Task MarkingThePassportInvalid_ShouldCancelTheWaitingHandOver_WhenOneWaits()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var asked = await HandOverTests.Service(rig).AskAsync(NorthAdmin, rig.PackId, BatteryTesting.South, confirm: true);

        await new PassportMarks(rig.Store, TestDemo.For(rig), new ApplicationAuditService(rig.Context), rig.Clock).MarkInvalidAsync(PublicationTesting.Team, rig.PackId, "Wrong figures");

        var ended = (await rig.Store.GetAsync<HandOver>(asked.HandOver!.Id))!;
        Assert.Equal((HandOverStates.Cancelled, PublicationTesting.Team.Who), (ended.State, ended.AnsweredBy));
        Assert.Null(await rig.Store.FindWaitingHandOverAsync(rig.PackId));
        Assert.Empty(await HandOverTests.Service(rig).WaitingForAsync(SouthAdmin));
        Assert.Equal(0, await HandOverTests.Service(rig).WaitingCountAsync(SouthAdmin));
        var line = await LastCancelAsync(rig);
        Assert.Equal(asked.HandOver.Id, line["metadata"]["handOver"].AsString);
        Assert.Equal(HandOverEnding.PassportNotActive, line["metadata"]["reason"].AsString);
        Assert.Contains("hand-over to", line["message"].AsString, StringComparison.Ordinal);
        Assert.Contains("cancelled: the passport was marked invalid", line["message"].AsString, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MakingThePassportInactive_ShouldCancelTheWaitingHandOver_WhenOneWaits()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var asked = await HandOverTests.Service(rig).AskAsync(NorthAdmin, rig.PackId, BatteryTesting.South, confirm: true);

        await rig.Publication.InactivateAsync(PublicationTesting.Team, rig.PackId, "its new passport is published");

        Assert.Equal(HandOverStates.Cancelled, (await rig.Store.GetAsync<HandOver>(asked.HandOver!.Id))!.State);
        Assert.Empty(await HandOverTests.Service(rig).WaitingForAsync(SouthAdmin));
        Assert.Contains("the passport is inactive", (await LastCancelAsync(rig))["message"].AsString, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MarkingThePassportForDeletion_ShouldCancelTheWaitingHandOver_ButTheWasteStatusAloneShouldNot()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var asked = await HandOverTests.Service(rig).AskAsync(NorthAdmin, rig.PackId, BatteryTesting.South, confirm: true);

        Assert.Null((await StatusChangeTests.Service(rig).ChangeAsync(PublicationTesting.Team, rig.PackId, new StatusChange(StatusEvent.Waste, await StatusChangeTests.CurrentAsync(rig)))).Problem);
        Assert.Equal(HandOverStates.Waiting, (await rig.Store.GetAsync<HandOver>(asked.HandOver!.Id))!.State); // waste alone: still active

        Assert.Null(await PassportMarkTests.Service(rig).MarkForDeletionAsync(PublicationTesting.Team, rig.PackId));

        Assert.Equal(HandOverStates.Cancelled, (await rig.Store.GetAsync<HandOver>(asked.HandOver.Id))!.State);
        Assert.Empty(await HandOverTests.Service(rig).WaitingForAsync(SouthAdmin));
        Assert.Contains("cancelled: the passport was marked for deletion", (await LastCancelAsync(rig))["message"].AsString, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LinkingAnotherOperatorsNewPassport_ShouldCancelTheWaitingHandOver()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var asked = await HandOverTests.Service(rig).AskAsync(NorthAdmin, rig.PackId, BatteryTesting.South, confirm: true);
        Assert.Null((await StatusChangeTests.Service(rig).ChangeAsync(PublicationTesting.Team, rig.PackId, new StatusChange(StatusEvent.Repurposed, await StatusChangeTests.CurrentAsync(rig)))).Problem);
        Assert.Equal(HandOverStates.Waiting, (await rig.Store.GetAsync<HandOver>(asked.HandOver!.Id))!.State); // waiting for a new passport: still active

        var details = new OtherOperator("urn:test:operator:remanufacturer", "Example Remanufacturing AB", "https://passports.example.com/p/1");
        Assert.Null(await SuccessionTests.Service(rig).SaveOtherOperatorAsync(PublicationTesting.Team, rig.PackId, details, link: true));

        Assert.Equal(DppStatuses.Inactive, await rig.Store.PassportStatusAsync(rig.PackId));
        Assert.Equal(HandOverStates.Cancelled, (await rig.Store.GetAsync<HandOver>(asked.HandOver.Id))!.State);
        Assert.Contains("the passport is inactive", (await LastCancelAsync(rig))["message"].AsString, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MarkingThePassport_ShouldWriteNoCancelLine_WhenNoHandOverWaits()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();

        await new PassportMarks(rig.Store, TestDemo.For(rig), new ApplicationAuditService(rig.Context), rig.Clock).MarkInvalidAsync(PublicationTesting.Team, rig.PackId, "Wrong figures");

        Assert.Equal(0, await Audit(rig).CountDocumentsAsync(Builders<BsonDocument>.Filter.Eq("eventType", HandOverService.CancelledEvent)));
    }

    [Fact]
    public async Task AHandOverLeftWaitingByAnEarlierVersion_ShouldBeCancelled_WhenTheReceiverLists()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var asked = await HandOverTests.Service(rig).AskAsync(NorthAdmin, rig.PackId, BatteryTesting.South, confirm: true);
        // An earlier version made the passport inactive without ending the hand-over.
        var active = (await rig.Store.GetActiveVersionAsync(rig.PackId))!;
        await rig.Store.SetVersionStatusAsync(active.Id, DppStatuses.Invalid, rig.Clock.GetUtcNow().UtcDateTime);

        Assert.Empty(await HandOverTests.Service(rig).WaitingForAsync(SouthAdmin));

        var ended = (await rig.Store.GetAsync<HandOver>(asked.HandOver!.Id))!;
        Assert.Equal((HandOverStates.Cancelled, HandOverEnding.ByTheApp), (ended.State, ended.AnsweredBy));
        Assert.Equal(HandOverEnding.PassportNotActive, (await LastCancelAsync(rig))["metadata"]["reason"].AsString);
    }

    [Fact]
    public async Task AnActivePassport_ShouldKeepItsHandOverWaiting_WhenTheReceiverLists()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        await HandOverTests.Service(rig).AskAsync(NorthAdmin, rig.PackId, BatteryTesting.South, confirm: true);

        Assert.Single(await HandOverTests.Service(rig).WaitingForAsync(SouthAdmin));
        Assert.NotNull(await rig.Store.FindWaitingHandOverAsync(rig.PackId));
    }

    private static IMongoCollection<BsonDocument> Audit(PublicationRig rig) =>
        rig.Context.Database!.GetCollection<BsonDocument>("applicationAuditEvents");

    private static async Task<BsonDocument> LastCancelAsync(PublicationRig rig) =>
        await Audit(rig)
            .Find(Builders<BsonDocument>.Filter.Eq("eventType", HandOverService.CancelledEvent))
            .Sort(Builders<BsonDocument>.Sort.Descending("_id"))
            .FirstAsync();
}
