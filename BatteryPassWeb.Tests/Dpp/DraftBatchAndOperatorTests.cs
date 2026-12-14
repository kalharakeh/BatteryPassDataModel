using System.Reflection;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Finding U17 (decision 138, point 4): a draft changes its batch (to another batch of its model; the manager, 14 Dec
/// 2026) and its economic operator, with the create page's demo rule, and each change writes an audit line. A published
/// battery never does; a new passport's draft keeps its battery's batch (decision 34) but may change its operator.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class DraftBatchAndOperatorTests(MongoFixture mongo)
{
    private const string Who = "team@example.com";

    [Fact]
    public async Task ADraft_ShouldChangeItsBatch_WhenTheBatchIsOfItsModel()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var other = await AddBatchAsync(rig, "batch-other-year", rig.Seed.Sources.Model.Id);

        Assert.Null(await BatteryTesting.Pages(rig).SetBatchAsync(Who, rig.PackId, other.Id));

        Assert.Equal(other.Id, (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.BatchId);
        var line = await LastAsync(rig, BatteryPages.BatchChangedEvent);
        Assert.Equal((rig.Seed.Sources.Batch.Id, other.Id), (line["metadata"]["from"].AsString, line["metadata"]["to"].AsString));
        Assert.Equal(Who, line["actor"].AsString);
        Assert.Contains("batch changed from", line["message"].AsString, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADraft_ShouldKeepItsBatch_WhenTheBatchIsOfAnotherModel()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var other = await AddBatchAsync(rig, "batch-other-model", "model-other");

        Assert.Equal(BatteryPages.SameModelOnly, await BatteryTesting.Pages(rig).SetBatchAsync(Who, rig.PackId, other.Id));
        Assert.Equal(rig.Seed.Sources.Batch.Id, (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.BatchId);
        Assert.Equal("choose a batch", await BatteryTesting.Pages(rig).SetBatchAsync(Who, rig.PackId, "no-such-batch"));
    }

    [Fact]
    public async Task ADraft_ShouldChangeItsOperator_WithAnAuditLine()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var other = await AddOperatorAsync(rig, "operator-other", demo: false);

        Assert.Null(await BatteryTesting.Pages(rig).SetOperatorAsync(Who, rig.PackId, other.Id));

        Assert.Equal(other.Id, (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.OperatorId);
        var line = await LastAsync(rig, BatteryPages.OperatorChangedEvent);
        Assert.Equal(other.Id, line["metadata"]["to"].AsString);
        Assert.Contains("economic operator changed from", line["message"].AsString, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APublishedBattery_ShouldNeverChangeItsBatchOrOperator()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var batch = await AddBatchAsync(rig, "batch-other-year", rig.Seed.Sources.Model.Id);
        var other = await AddOperatorAsync(rig, "operator-other", demo: false);

        Assert.Equal(BatteryPages.OnlyADraft, await BatteryTesting.Pages(rig).SetBatchAsync(Who, rig.PackId, batch.Id));
        Assert.Equal(BatteryPages.OnlyADraft, await BatteryTesting.Pages(rig).SetOperatorAsync(Who, rig.PackId, other.Id));

        var pack = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!;
        Assert.Equal((rig.Seed.Sources.Batch.Id, rig.Seed.Sources.Operator.Id), (pack.BatchId, pack.OperatorId));
        var page = (await BatteryTesting.Pages(rig).BatteryAsync(rig.PackId))!;
        Assert.Empty(page.BatchChoices);
        Assert.Empty(page.OperatorChoices);
    }

    [Fact]
    public async Task ARealBattery_ShouldNotTakeADemoOperator()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        Assert.True(DemoDataRule.HasRealId((await rig.Store.GetAsync<BatteryPack>(rig.PackId))!));
        var demo = await AddOperatorAsync(rig, "operator-demo", demo: true);

        var problem = await BatteryTesting.Pages(rig).SetOperatorAsync(Who, rig.PackId, demo.Id);

        Assert.StartsWith("The serial number is a real battery ID, but the economic operator", problem, StringComparison.Ordinal);
        Assert.Equal(rig.Seed.Sources.Operator.Id, (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.OperatorId);
    }

    [Fact]
    public async Task ANewPassportsDraft_ShouldKeepItsBatch_ButChangeItsOperator()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var batch = await AddBatchAsync(rig, "batch-other-year", rig.Seed.Sources.Model.Id);
        var other = await AddOperatorAsync(rig, "operator-other", demo: false);
        await rig.Context.Database!.GetCollection<BsonDocument>(DppStore.Packs)
            .UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", rig.PackId), Builders<BsonDocument>.Update.Set("SuccessorOf", "pack-earlier"));

        Assert.Equal(BatteryPages.SuccessorKeepsBatch, await BatteryTesting.Pages(rig).SetBatchAsync(Who, rig.PackId, batch.Id));
        Assert.Null(await BatteryTesting.Pages(rig).SetOperatorAsync(Who, rig.PackId, other.Id));
        var page = (await BatteryTesting.Pages(rig).BatteryAsync(rig.PackId))!;
        Assert.Empty(page.BatchChoices);
        Assert.NotEmpty(page.OperatorChoices);
    }

    [Fact]
    public async Task ADraftsPage_ShouldListTheBatchesOfItsModelOnly_AndEveryOperator()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await AddBatchAsync(rig, "batch-other-year", rig.Seed.Sources.Model.Id);
        await AddBatchAsync(rig, "batch-other-model", "model-other");
        await AddOperatorAsync(rig, "operator-other", demo: false);

        var page = (await BatteryTesting.Pages(rig).BatteryAsync(rig.PackId))!;

        Assert.Equal(new[] { "batch-other-year", rig.Seed.Sources.Batch.Id }.Order(StringComparer.Ordinal), page.BatchChoices.Select(choice => choice.Id).Order(StringComparer.Ordinal));
        Assert.Contains(page.OperatorChoices, choice => choice.Id == "operator-other");
        Assert.Contains(page.OperatorChoices, choice => choice.Id == rig.Seed.Sources.Operator.Id);
    }

    [Fact]
    public async Task ThePage_ShouldSayWhatChanged()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var other = await AddOperatorAsync(rig, "operator-other", demo: false);
        var team = BatteriesControllerTests.Controller(rig, new Dictionary<string, string>());

        var done = Assert.IsType<RedirectResult>(await team.SetOperator(rig.PackId, other.Id, CancellationToken.None));
        Assert.Equal(BatteryPages.BatteryHref(rig.PackId), done.Url);
        Assert.Equal("Economic operator changed.", team.TempData[BatteriesController.CardStatusKey]);

        var refused = BatteriesControllerTests.Controller(rig, new Dictionary<string, string>());
        await refused.SetBatch(rig.PackId, "batch-nowhere", CancellationToken.None);
        Assert.Equal("The batch wasn't changed: choose a batch.", refused.TempData[BatteriesController.CardErrorKey]);
    }

    [Theory]
    [InlineData(nameof(BatteriesController.SetBatch), "{packId}/batch")]
    [InlineData(nameof(BatteriesController.SetOperator), "{packId}/operator")]
    public void TheTwoChanges_ShouldBeTheTeamsPostsWithTheFormToken(string action, string route)
    {
        // Role table (METHOD 10): the team's controller only (AdminOnly), a POST with the anti-forgery token.
        Assert.Equal("AdminOnly", typeof(BatteriesController).GetCustomAttribute<AuthorizeAttribute>()?.Policy);
        var method = typeof(BatteriesController).GetMethod(action)!;
        Assert.Equal(route, method.GetCustomAttribute<HttpPostAttribute>()?.Template);
        Assert.NotNull(method.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>());
        Assert.Null(method.GetCustomAttribute<AllowAnonymousAttribute>());
    }

    private static async Task<ProductionBatch> AddBatchAsync(PublicationRig rig, string id, string modelId)
    {
        var batch = new ProductionBatch { Id = id, ModelId = modelId, SiteId = rig.Seed.Sources.Batch.SiteId, Year = 2025 };
        await rig.Store.InsertAsync(batch);
        return batch;
    }

    private static async Task<EconomicOperator> AddOperatorAsync(PublicationRig rig, string id, bool demo)
    {
        var item = new EconomicOperator { Id = id, Name = $"Operator {id}", IsDemo = demo };
        await rig.Store.InsertAsync(item);
        return item;
    }

    private static async Task<BsonDocument> LastAsync(PublicationRig rig, string eventType) =>
        await rig.Context.Database!.GetCollection<BsonDocument>("applicationAuditEvents")
            .Find(Builders<BsonDocument>.Filter.Eq("eventType", eventType))
            .Sort(Builders<BsonDocument>.Sort.Descending("_id"))
            .FirstAsync();
}
