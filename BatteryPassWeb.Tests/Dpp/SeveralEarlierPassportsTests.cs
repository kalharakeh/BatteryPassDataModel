using System.Reflection;
using System.Text.Json.Nodes;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Finding D17 (decision 138, point 4): a new passport links to the passports of every battery it was made from ("the
/// battery passport or passports of the original battery or batteries"). <see cref="BatteryPack.SuccessorOf"/> stays the
/// first; the others are a list that is never stored when empty. Neither the passport JSON nor the EU format 1.0.0 has a
/// field for the link, so every signed passport stays byte-identical.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class SeveralEarlierPassportsTests(MongoFixture mongo)
{
    private static readonly ChangeSender Team = PublicationTesting.Team;

    [Fact]
    public async Task ANewPassportsDraft_ShouldBeMadeFromAnotherWaitingBattery_WithAnAuditLine()
    {
        var (rig, draftId, secondId) = await TwoWaitingAsync();
        var service = SuccessionTests.Service(rig);

        Assert.Equal([secondId], (await service.EarlierChoicesAsync(Team, draftId)).Select(choice => choice.PackId));
        Assert.Null(await service.AddEarlierAsync(Team, draftId, secondId));

        Assert.Equal([secondId], (await Pack(rig, draftId)).EarlierPacks);
        Assert.Equal(rig.PackId, (await Pack(rig, draftId)).SuccessorOf); // the first stays where it was
        Assert.Equal(draftId, (await Pack(rig, secondId)).Succession!.SuccessorPackId);
        Assert.Empty(await service.EarlierChoicesAsync(Team, draftId));
        var lines = await Audit(rig).Find(Builders<BsonDocument>.Filter.Eq("eventType", SuccessionService.EarlierAddedEvent)).ToListAsync();
        Assert.Equal(new[] { draftId, secondId }.Order(StringComparer.Ordinal), lines.Select(line => line["entityId"].AsString).Order(StringComparer.Ordinal));
        var card = await StatusChangeTests.Pages(rig).CardAsync((await rig.Store.LoadSourcesAsync(draftId))!, false, "/x", forTeam: true);
        Assert.Equal(secondId, Assert.Single(card.AlsoFrom).PackId);
        var pages = StatusChangeTests.Pages(rig);
        Assert.True((await pages.CardAsync((await rig.Store.LoadSourcesAsync(secondId))!, false, "/x", forTeam: true)).Succession!.OneOfSeveral); // its cancel takes only it off
        Assert.False((await pages.CardAsync((await rig.Store.LoadSourcesAsync(rig.PackId))!, false, "/x", forTeam: true)).Succession!.OneOfSeveral);
    }

    [Fact]
    public async Task OnlyAWaitingBatteryWithTheSameStatus_ShouldBeOffered_AndOnlyToTheTeam()
    {
        var (rig, draftId, secondId) = await TwoWaitingAsync(secondStatus: StatusEvent.PlacedOnMarketAgain);
        var third = await SoftwareVersionChangeTests.PublishedSecondPackAsync(rig, "THIRD-0003", DppTestSeed.VersionId); // not waiting
        var service = SuccessionTests.Service(rig);

        Assert.Empty(await service.EarlierChoicesAsync(Team, draftId)); // re-used isn't repurposed; the third waits for nothing
        Assert.Equal(SuccessionService.NotACandidate, await service.AddEarlierAsync(Team, draftId, secondId));
        Assert.Equal(SuccessionService.NotACandidate, await service.AddEarlierAsync(Team, draftId, third));
        Assert.Equal(SuccessionService.NotACandidate, await service.AddEarlierAsync(Team, draftId, rig.PackId)); // the first already
        Assert.Equal(SuccessionService.TeamMakesIt, await service.AddEarlierAsync(ChangeSender.ClusterAdmin("north-admin@example.com", BatteryTesting.North), draftId, secondId));
        Assert.Equal(SuccessionService.NotANewDraft, await service.AddEarlierAsync(Team, rig.PackId, secondId));
        Assert.Null((await Pack(rig, draftId)).EarlierPacks);
    }

    [Fact]
    public async Task PublishingTheNewPassport_ShouldMakeEveryEarlierPassportInactive()
    {
        var (rig, draftId, secondId) = await TwoWaitingAsync();
        Assert.Null(await SuccessionTests.Service(rig).AddEarlierAsync(Team, draftId, secondId));
        await TypeWarrantyAsync(rig, draftId);

        Assert.Null((await rig.Publication.PublishAsync(Team, draftId)).Problem);

        Assert.Equal(DppStatuses.Inactive, await rig.Store.PassportStatusAsync(rig.PackId));
        Assert.Equal(DppStatuses.Inactive, await rig.Store.PassportStatusAsync(secondId));
        Assert.NotNull((await Pack(rig, secondId)).Succession!.LinkedAtUtc);
        var pages = PassportPagesTests.Pages(rig);
        var located = (await pages.LocateAsync(Text(await Pack(rig, draftId), "uniqueProductIdentifier")!))!;
        var notice = (await pages.SummaryAsync(Reader.Anonymous, located.Address))!.Notice!;
        Assert.Equal("Earlier passport", notice.LinkText);
        Assert.Equal("SECOND-0002", Assert.Single(notice.AlsoFrom).SerialNumber);
    }

    [Fact]
    public async Task TakingABatteryOff_ShouldLetItWaitAgain_AndStoreNoEmptyList()
    {
        var (rig, draftId, secondId) = await TwoWaitingAsync();
        var service = SuccessionTests.Service(rig);
        await service.AddEarlierAsync(Team, draftId, secondId);

        Assert.Null(await service.RemoveEarlierAsync(Team, draftId, secondId));

        Assert.Null((await Pack(rig, secondId)).Succession!.SuccessorPackId);
        Assert.False((await Raw(rig, draftId)).Contains(nameof(BatteryPack.EarlierPacks)));
        Assert.Equal(SuccessionService.NotAnEarlier, await service.RemoveEarlierAsync(Team, draftId, secondId));
        Assert.Equal(1, await Audit(rig).CountDocumentsAsync(Builders<BsonDocument>.Filter.And(
            Builders<BsonDocument>.Filter.Eq("eventType", SuccessionService.EarlierRemovedEvent), Builders<BsonDocument>.Filter.Eq("entityId", secondId))));
    }

    [Fact]
    public async Task CancellingByTheFirstBattery_ShouldRemoveTheDraft_AndFreeTheOthers()
    {
        var (rig, draftId, secondId) = await TwoWaitingAsync();
        var service = SuccessionTests.Service(rig);
        await service.AddEarlierAsync(Team, draftId, secondId);

        Assert.Null(await service.CancelAsync(Team, rig.PackId));

        Assert.Null(await rig.Store.GetAsync<BatteryPack>(draftId));
        var second = await Pack(rig, secondId);
        Assert.NotNull(second.Succession); // it still waits, for a new passport of its own
        Assert.Null(second.Succession!.SuccessorPackId);
    }

    [Fact]
    public async Task CancellingByAnotherBattery_ShouldKeepTheDraft_AndTakeItOff()
    {
        var (rig, draftId, secondId) = await TwoWaitingAsync();
        var service = SuccessionTests.Service(rig);
        await service.AddEarlierAsync(Team, draftId, secondId);

        Assert.Equal((BatteryPassWeb.Dpp.Pages.StatusPages.TakenOff, (string?)null), await StatusChangeTests.Pages(rig).CancelSuccessorAsync(Team, secondId)); // not "the new passport is cancelled"

        var draft = await Pack(rig, draftId);
        Assert.Null(draft.EarlierPacks);
        Assert.Equal(rig.PackId, draft.SuccessorOf);
        Assert.Null((await Pack(rig, secondId)).Succession); // its old status is back
        Assert.Equal(draftId, (await Pack(rig, rig.PackId)).Succession!.SuccessorPackId);
    }

    [Fact]
    public async Task RemovingTheDraft_ShouldFreeTheOtherBatteries()
    {
        var (rig, draftId, secondId) = await TwoWaitingAsync();
        await SuccessionTests.Service(rig).AddEarlierAsync(Team, draftId, secondId);

        Assert.Null((await BatteryTesting.Pages(rig).RemoveDraftAsync(Team.Who, draftId)).Problem);

        Assert.Null((await Pack(rig, secondId)).Succession!.SuccessorPackId);
        Assert.Equal(1, await Audit(rig).CountDocumentsAsync(Builders<BsonDocument>.Filter.And(
            Builders<BsonDocument>.Filter.Eq("eventType", SuccessionService.EarlierFreedEvent), Builders<BsonDocument>.Filter.Eq("entityId", secondId))));
    }

    [Fact]
    public async Task AnotherCustomersBattery_ShouldNeverBeOffered_ButOneWithNoCustomerShould()
    {
        // The manager's decision: the same cluster as the draft, or none; otherwise one customer's page names another's batteries.
        var (rig, draftId, secondId) = await TwoWaitingAsync();
        var service = SuccessionTests.Service(rig);
        await rig.Store.SetPackClusterAsync(draftId, BatteryTesting.North);

        await rig.Store.SetPackClusterAsync(secondId, "customer-other");
        Assert.Empty(await service.EarlierChoicesAsync(Team, draftId));
        Assert.Equal(SuccessionService.NotACandidate, await service.AddEarlierAsync(Team, draftId, secondId));
        Assert.Null((await Pack(rig, secondId)).Succession!.SuccessorPackId);

        await rig.Store.SetPackClusterAsync(secondId, null);
        Assert.Equal([secondId], (await service.EarlierChoicesAsync(Team, draftId)).Select(choice => choice.PackId));
        await rig.Store.SetPackClusterAsync(secondId, BatteryTesting.North);
        Assert.Null(await service.AddEarlierAsync(Team, draftId, secondId));
    }

    [Fact]
    public async Task TwoDrafts_ShouldNeverBothTakeTheSameBattery()
    {
        var (rig, draftId, secondId) = await TwoWaitingAsync();
        var thirdId = await WaitingAsync(rig, "THIRD-0003");
        var service = SuccessionTests.Service(rig);
        var (otherDraftId, problem) = await service.CreateSuccessorAsync(Team, thirdId, (await Pack(rig, thirdId)).OperatorId);
        Assert.Null(problem);

        var answers = await Task.WhenAll(service.AddEarlierAsync(Team, draftId, secondId), SuccessionTests.Service(rig).AddEarlierAsync(Team, otherDraftId!, secondId));

        Assert.Single(answers, answer => answer is null);
        var winner = answers[0] is null ? draftId : otherDraftId!;
        var loser = winner == draftId ? otherDraftId! : draftId;
        Assert.Equal(winner, (await Pack(rig, secondId)).Succession!.SuccessorPackId);
        Assert.Equal([secondId], (await Pack(rig, winner)).EarlierPacks);
        Assert.Null((await Pack(rig, loser)).EarlierPacks);
        Assert.False(await rig.Store.ClaimEarlierPackAsync(secondId, loser, (await Pack(rig, secondId)).Succession!.Status)); // the write itself refuses
    }

    [Fact]
    public async Task PublishingWithTwoEarlierPassports_ShouldMakeBothInactive_AndSignTheSameJson()
    {
        var (rig, draftId, secondId) = await TwoWaitingAsync();
        var thirdId = await WaitingAsync(rig, "THIRD-0003");
        var service = SuccessionTests.Service(rig);
        Assert.Null(await service.AddEarlierAsync(Team, draftId, secondId));
        Assert.Null(await service.AddEarlierAsync(Team, draftId, thirdId));
        await TypeWarrantyAsync(rig, draftId);

        Assert.Null((await rig.Publication.PublishAsync(Team, draftId)).Problem);

        foreach (var id in new[] { rig.PackId, secondId, thirdId })
        {
            Assert.Equal(DppStatuses.Inactive, await rig.Store.PassportStatusAsync(id));
        }

        // The list is no passport data: the JSON and the EU views built with it and without it are byte-identical.
        var version = (await rig.Store.GetActiveVersionAsync(draftId))!;
        var sources = (await rig.Store.LoadSourcesAsync(draftId))!;
        Assert.Equal([secondId, thirdId], sources.Pack.EarlierPacks);
        var header = new PassportHeader(version.DigitalProductPassportId, DppStatuses.Active, version.PublishedAtUtc);
        var withList = PassportAssembler.Assemble(sources, header);
        sources.Pack.EarlierPacks = null;
        var withoutList = PassportAssembler.Assemble(sources, header);
        Assert.Equal(withoutList.ToJsonString(), withList.ToJsonString());
        Assert.Equal(
            BatteryPassWeb.Dpp.EuView.EuServedViews.Build(withoutList, sources.Model.Answers()).ToJsonString(),
            BatteryPassWeb.Dpp.EuView.EuServedViews.Build(withList, sources.Model.Answers()).ToJsonString());
        foreach (var named in new[] { secondId, thirdId, "SECOND-0002", "THIRD-0003" })
        {
            Assert.DoesNotContain(named, version.StaticCore.ToJsonString(), StringComparison.Ordinal);
            Assert.DoesNotContain(named, version.EuViews!.ToJsonString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AnEarlierPassportThatFails_ShouldNotStopTheOthers_AndThePassportCheckShouldFinishIt()
    {
        var (rig, draftId, secondId) = await TwoWaitingAsync();
        var thirdId = await WaitingAsync(rig, "THIRD-0003");
        var service = SuccessionTests.Service(rig);
        Assert.Null(await service.AddEarlierAsync(Team, draftId, secondId));
        Assert.Null(await service.AddEarlierAsync(Team, draftId, thirdId));
        await TypeWarrantyAsync(rig, draftId);
        // The second earlier passport can't be read while publishing: its record is broken for a moment.
        await Packs(rig).UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", secondId), Builders<BsonDocument>.Update.Set(nameof(BatteryPack.Modules), "broken"));

        Assert.Null((await rig.Publication.PublishAsync(Team, draftId)).Problem);

        Assert.Equal(DppStatuses.Inactive, await rig.Store.PassportStatusAsync(rig.PackId));
        Assert.Equal(DppStatuses.Inactive, await rig.Store.PassportStatusAsync(thirdId)); // the one after it still done
        Assert.Equal(DppStatuses.Active, await rig.Store.PassportStatusAsync(secondId));
        Assert.Equal(1, await Audit(rig).CountDocumentsAsync(Builders<BsonDocument>.Filter.And(
            Builders<BsonDocument>.Filter.Eq("eventType", PublicationService.InactivationFailedEvent), Builders<BsonDocument>.Filter.Eq("entityId", secondId))));

        await Packs(rig).UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", secondId), Builders<BsonDocument>.Update.Set(nameof(BatteryPack.Modules), new BsonArray()));
        await rig.Publication.ReconcileAsync("check@example.com");

        Assert.Equal(DppStatuses.Inactive, await rig.Store.PassportStatusAsync(secondId));
        Assert.NotNull((await Pack(rig, secondId)).Succession!.LinkedAtUtc);
        var line = await Audit(rig).Find(Builders<BsonDocument>.Filter.And(
            Builders<BsonDocument>.Filter.Eq("eventType", PublicationService.InactiveEvent), Builders<BsonDocument>.Filter.Eq("entityId", secondId))).SingleAsync();
        Assert.Contains("finished by the passport check", line["message"].AsString, StringComparison.Ordinal);
        await rig.Publication.ReconcileAsync("check@example.com"); // a second check finds nothing left to do
        Assert.Equal(1, await Audit(rig).CountDocumentsAsync(Builders<BsonDocument>.Filter.And(
            Builders<BsonDocument>.Filter.Eq("eventType", PublicationService.InactiveEvent), Builders<BsonDocument>.Filter.Eq("entityId", secondId))));
    }

    [Fact]
    public async Task RemovingANewPassportMadeFromSeveral_ShouldRemoveEveryEarlierPassport_WithOneAuditEntry()
    {
        // The manager's choice A: the other batteries' passports go with the chain, as the first one does.
        var (rig, draftId, thirdId, secondId) = await PublishedFromThreeAsync();

        var removal = PassportRemovalTests.Removal(rig);
        var plan = (await removal.PlanAsync(draftId))!;
        Assert.Equal(new[] { draftId, rig.PackId, secondId, thirdId }, plan.Chain.Select(pack => pack.Id)); // newest first, the first one next
        Assert.Equal(3, plan.EarlierIds.Count);

        var draft = await Pack(rig, draftId);
        Assert.Null(await removal.RemoveAsync(Team, draftId, PassportRemoval.BatteryIdOf(draft)));

        foreach (var pack in plan.Chain)
        {
            Assert.False(await rig.Store.IsAnythingLeftAsync(pack.Id));
            Assert.NotNull(await rig.Store.FindRemovedAsync(PassportRemoval.BatteryIdOf(pack))); // each ID answers 410
        }

        var entry = await Audit(rig).Find(Builders<BsonDocument>.Filter.Eq("eventType", PassportRemoval.RemovedEvent)).SingleAsync();
        Assert.Equal(plan.EarlierIds, entry["metadata"]["earlierBatteryIds"].AsBsonArray.Select(id => id.AsString)); // one entry names them all
    }

    [Fact]
    public async Task AnotherBatterysOwnEarlierPassports_ShouldGoWithTheChainToo()
    {
        var (rig, draftId, thirdId, secondId) = await PublishedFromThreeAsync();
        // The second battery itself replaced an older passport: that one, inactive, goes too.
        var olderId = await SoftwareVersionChangeTests.PublishedSecondPackAsync(rig, "SECOND-0001", DppTestSeed.VersionId);
        await rig.Publication.InactivateAsync(Team, olderId, "its new passport is published");
        await Packs(rig).UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", secondId), Builders<BsonDocument>.Update.Set(nameof(BatteryPack.SuccessorOf), olderId));

        var removal = PassportRemovalTests.Removal(rig);
        var plan = (await removal.PlanAsync(draftId))!;
        Assert.Contains(olderId, plan.Chain.Select(pack => pack.Id));
        Assert.Equal(4, plan.EarlierIds.Count);

        Assert.Null(await removal.RemoveAsync(Team, draftId, PassportRemoval.BatteryIdOf(await Pack(rig, draftId))));

        Assert.False(await rig.Store.IsAnythingLeftAsync(olderId));
        Assert.False(await rig.Store.IsAnythingLeftAsync(thirdId));
    }

    /// <summary>
    /// The seed battery's new passport made also from a second and a third battery, published, then waste and marked for
    /// deletion: every earlier passport inactive.
    /// </summary>
    private async Task<(PublicationRig Rig, string DraftId, string ThirdId, string SecondId)> PublishedFromThreeAsync()
    {
        var (rig, draftId, secondId) = await TwoWaitingAsync();
        var thirdId = await WaitingAsync(rig, "THIRD-0003");
        var service = SuccessionTests.Service(rig);
        Assert.Null(await service.AddEarlierAsync(Team, draftId, secondId));
        Assert.Null(await service.AddEarlierAsync(Team, draftId, thirdId));
        await TypeWarrantyAsync(rig, draftId);
        Assert.Null((await rig.Publication.PublishAsync(Team, draftId)).Problem);
        var sources = (await rig.Store.LoadSourcesAsync(draftId))!;
        var current = StatusChangeService.RestatedAttributes(sources).ToDictionary(
            attribute => attribute.Property, attribute => SourceValues.Of(attribute, sources)!.Value?.DeepClone(), StringComparer.Ordinal);
        Assert.Null((await StatusChangeTests.Service(rig).ChangeAsync(Team, draftId, new StatusChange(StatusEvent.Waste, current))).Problem);
        Assert.Null(await PassportMarkTests.Service(rig).MarkForDeletionAsync(Team, draftId, "recycled"));
        return (rig, draftId, thirdId, secondId);
    }

    [Fact]
    public async Task APassportWithOneEarlierOrNone_ShouldBeStoredAndSignedAsBefore()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var version = (await rig.Store.GetActiveVersionAsync(rig.PackId))!;
        var raw = await Raw(rig, rig.PackId);
        var sources = (await rig.Store.LoadSourcesAsync(rig.PackId))!;
        var assembled = PassportAssembler.Assemble(sources, rig.Seed.Header).ToJsonString();

        Assert.False(raw.Contains(nameof(BatteryPack.EarlierPacks))); // nothing is written for a pack without others
        sources.Pack.EarlierPacks = ["pack-other"];
        Assert.Equal(assembled, PassportAssembler.Assemble(sources, rig.Seed.Header).ToJsonString()); // the link isn't passport data
        Assert.DoesNotContain("pack-other", assembled, StringComparison.Ordinal);

        await rig.Store.SetEarlierPacksAsync(rig.PackId, ["pack-other"]);
        await rig.Store.SetEarlierPacksAsync(rig.PackId, []);
        Assert.Equal(raw, await Raw(rig, rig.PackId)); // the stored record is as it was
        var after = (await rig.Store.GetActiveVersionAsync(rig.PackId))!;
        Assert.Equal(version.StaticCore.ToJsonString(), after.StaticCore.ToJsonString());
        Assert.Equal(version.Proof.ToBsonDocument(), after.Proof.ToBsonDocument());
    }

    [Theory]
    [InlineData(nameof(BatteriesController.AddEarlier), "{packId}/successor/earlier")]
    [InlineData(nameof(BatteriesController.RemoveEarlier), "{packId}/successor/earlier/remove")]
    public void TheTwoRoutes_ShouldBeTheTeamsPostsWithTheFormToken(string action, string route)
    {
        // Role table (METHOD 10): the team's controller only (AdminOnly), a POST with the anti-forgery token.
        Assert.Equal("AdminOnly", typeof(BatteriesController).GetCustomAttribute<AuthorizeAttribute>()?.Policy);
        var method = typeof(BatteriesController).GetMethod(action)!;
        Assert.Equal(route, method.GetCustomAttribute<HttpPostAttribute>()?.Template);
        Assert.NotNull(method.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>());
    }

    /// <summary>
    /// The seed pack repurposed with Scania's new passport made as a draft, and a second published battery repurposed
    /// too (or with <paramref name="secondStatus"/>), waiting for a new passport with none made.
    /// </summary>
    private async Task<(PublicationRig Rig, string DraftId, string SecondId)> TwoWaitingAsync(StatusEvent secondStatus = StatusEvent.Repurposed)
    {
        var rig = await new SuccessionTests(mongo).RepurposedAsync();
        var secondId = await SoftwareVersionChangeTests.PublishedSecondPackAsync(rig, "SECOND-0002", DppTestSeed.VersionId);
        var changed = await StatusChangeTests.Service(rig).ChangeAsync(Team, secondId, new StatusChange(secondStatus, await StatusChangeTests.CurrentAsync(rig)));
        Assert.Null(changed.Problem);
        var (draftId, problem) = await SuccessionTests.Service(rig).CreateSuccessorAsync(Team, rig.PackId, (await Pack(rig, rig.PackId)).OperatorId);
        Assert.Null(problem);
        return (rig, draftId!, secondId);
    }

    /// <summary>Another published battery, repurposed: it waits for a new passport with none made.</summary>
    private static async Task<string> WaitingAsync(PublicationRig rig, string serialNumber)
    {
        var id = await SoftwareVersionChangeTests.PublishedSecondPackAsync(rig, serialNumber, DppTestSeed.VersionId);
        Assert.Null((await StatusChangeTests.Service(rig).ChangeAsync(Team, id, new StatusChange(StatusEvent.Repurposed, await StatusChangeTests.CurrentAsync(rig)))).Problem);
        return id;
    }

    private static IMongoCollection<BsonDocument> Packs(PublicationRig rig) => rig.Context.Database!.GetCollection<BsonDocument>(DppStore.Packs);

    private static async Task TypeWarrantyAsync(PublicationRig rig, string packId) =>
        Assert.True((await rig.Pipeline.SaveAsync(Team, new ChangeSet(TargetKind.Pack, packId, new Dictionary<string, JsonNode?> { ["warrantyPeriod"] = "P5Y" }, "form"))).Saved);

    private static async Task<BatteryPack> Pack(PublicationRig rig, string id) => (await rig.Store.GetAsync<BatteryPack>(id))!;

    private static Task<BsonDocument> Raw(PublicationRig rig, string id) =>
        rig.Context.Database!.GetCollection<BsonDocument>(DppStore.Packs).Find(Builders<BsonDocument>.Filter.Eq("_id", id)).FirstAsync();

    private static IMongoCollection<BsonDocument> Audit(PublicationRig rig) =>
        rig.Context.Database!.GetCollection<BsonDocument>("applicationAuditEvents");

    private static string? Text(BatteryPack pack, string property) =>
        pack.Values.GetValueOrDefault(property)?.Value is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
