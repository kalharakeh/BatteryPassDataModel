using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Tests.Demo;
using MongoDB.Bson;
using MongoDB.Driver;
using static BatteryPassWeb.Tests.Dpp.SoftwareVersionStepTests;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package SV1c, review round: the one-off step's harder cases. A value the version holds otherwise stays on its model
/// and is counted; one model that fails doesn't stop the others and is named in the audit line; a model with batteries
/// but no Performance values gets an empty version; successors and batteries no longer active are given their model's
/// version without a new passport version; a battery whose model is missing is left alone.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class SoftwareVersionStepCasesTests(MongoFixture mongo)
{
    private static readonly DateTime Moment = new(2026, 12, 8, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task AValueTheVersionHoldsOtherwise_ShouldStayOnTheModel_AndBeCountedInTheAuditLine()
    {
        var (rig, _, _) = await OldDatabaseAsync(mongo);
        using var _ = rig;
        await ToTheShapeBeforeSV1Async(rig);
        var model = await RealModelAsync(rig);
        var moving = PerformanceOf(model);
        var (property, modelsValue) = (moving[0].Name, moving[0].Value);
        var handMade = modelsValue.AsBsonDocument.DeepClone().AsBsonDocument.Set("Source", "typed by hand");
        await rig.Database.GetCollection<BsonDocument>(DppStore.SoftwareVersions).InsertOneAsync(
            new SoftwareVersion { Id = SoftwareVersionStep.IdFor(model["_id"].AsString), ModelId = model["_id"].AsString, Number = SoftwareVersionStep.Number, CreatedAtUtc = Moment, CreatedBy = "team@example.com" }
                .ToBsonDocument().Set("Values", new BsonDocument(property, handMade)));

        await rig.Store.EnsureIndexesAsync();

        var version = (await rig.All(DppStore.SoftwareVersions, Builders<BsonDocument>.Filter.Eq("_id", SoftwareVersionStep.IdFor(model["_id"].AsString)))).Single()["Values"].AsBsonDocument;
        var after = (await rig.All(DppStore.Models, Builders<BsonDocument>.Filter.Eq("_id", model["_id"]))).Single()["Values"].AsBsonDocument;
        Assert.Equal(handMade, version[property]); // the version's own stays
        Assert.Equal(modelsValue, after[property]); // and so does the model's, for a person to compare
        Assert.All(moving.Skip(1), element => Assert.Equal(element.Value, version[element.Name]));
        Assert.DoesNotContain(after.Names, name => name != property && SourceValues.VersionAttributes.Any(attribute => attribute.Property == name));
        var audit = Assert.Single(await AuditAsync(rig));
        Assert.Contains("1 value differs from the version's, left on the model", audit["message"].AsString, StringComparison.Ordinal);
        Assert.Equal(1, audit["metadata"]["differing"].AsInt32);

        await rig.Store.EnsureIndexesAsync(); // a later start finds it again: a warning, no second line
        Assert.Single(await AuditAsync(rig));
        Assert.Equal(modelsValue, (await rig.All(DppStore.Models, Builders<BsonDocument>.Filter.Eq("_id", model["_id"]))).Single()["Values"][property]);
    }

    [Fact]
    public async Task AModelThatFails_ShouldNotStopTheNext_AndBeNamedInTheAuditLine()
    {
        var (rig, _, _) = await OldDatabaseAsync(mongo);
        using var _ = rig;
        await ToTheShapeBeforeSV1Async(rig);
        var model = await RealModelAsync(rig);
        var models = rig.Database.GetCollection<BsonDocument>(DppStore.Models);
        var realModels = (await rig.All(DppStore.Models)).Count;

        // "A broken model" comes first by name; its version's id is taken by a stray version of another model, so the step
        // can neither make its version nor find it.
        await models.InsertOneAsync(new BsonDocument { ["_id"] = "model-broken", ["Name"] = "A broken model", ["FamilyId"] = model["FamilyId"], ["Values"] = new BsonDocument(PerformanceOf(model).Take(1)) });
        await rig.Database.GetCollection<BsonDocument>(DppStore.SoftwareVersions).InsertOneAsync(
            new SoftwareVersion { Id = SoftwareVersionStep.IdFor("model-broken"), ModelId = "model-elsewhere", Number = SoftwareVersionStep.Number, CreatedAtUtc = Moment, CreatedBy = "test" }.ToBsonDocument());

        await rig.Store.EnsureIndexesAsync();

        Assert.Equal(realModels, (await rig.All(DppStore.SoftwareVersions)).Count(version => version["ModelId"] != "model-elsewhere"));
        Assert.All(await rig.Store.ListAsync<BatteryPack>(), pack => Assert.NotNull(pack.SoftwareVersionId));
        Assert.NotEmpty(PerformanceOf((await rig.All(DppStore.Models, Builders<BsonDocument>.Filter.Eq("_id", "model-broken"))).Single())); // nothing lost
        var audit = Assert.Single(await AuditAsync(rig));
        Assert.EndsWith("; not finished for model A broken model (the next start tries again)", audit["message"].AsString, StringComparison.Ordinal);
        Assert.Equal(new BsonArray { "A broken model" }, audit["metadata"]["failed"]);
        Assert.Equal(realModels, audit["metadata"]["versions"].AsInt32);
    }

    [Fact]
    public async Task AModelWithBatteriesButNoPerformanceValues_ShouldGetAnEmptyVersion_AndItsBatteriesIt()
    {
        var (rig, _, _) = await OldDatabaseAsync(mongo);
        using var _ = rig;
        await ToTheShapeBeforeSV1Async(rig);
        var model = await RealModelAsync(rig);
        await rig.Database.GetCollection<BsonDocument>(DppStore.Models).UpdateOneAsync(
            Builders<BsonDocument>.Filter.Eq("_id", model["_id"]),
            Builders<BsonDocument>.Update.Combine(PerformanceOf(model).Select(element => Builders<BsonDocument>.Update.Unset($"Values.{element.Name}"))));

        await rig.Store.EnsureIndexesAsync();

        var version = Assert.Single(await rig.Store.ListSoftwareVersionsAsync(model["_id"].AsString));
        Assert.Equal(SoftwareVersionStep.Number, version.Number);
        Assert.Empty(version.Values);
        var batches = (await rig.Store.ListAsync<ProductionBatch>()).Where(batch => batch.ModelId == model["_id"].AsString).Select(batch => batch.Id).ToHashSet();
        var packs = (await rig.Store.ListAsync<BatteryPack>()).Where(pack => batches.Contains(pack.BatchId)).ToArray();
        Assert.NotEmpty(packs);
        Assert.All(packs, pack => Assert.Equal(version.Id, pack.SoftwareVersionId));
    }

    [Fact]
    public async Task SuccessorsAndBatteriesNoLongerActive_ShouldGetTheirModelsVersion_AndNoNewPassportVersion()
    {
        var (rig, _, _) = await OldDatabaseAsync(mongo);
        using var _ = rig;
        await ToTheShapeBeforeSV1Async(rig);
        var before = (await rig.Store.ListAsync<PassportVersion>()).GroupBy(version => version.PackId).ToDictionary(group => group.Key, group => group.Count());

        await rig.Store.EnsureIndexesAsync();

        var packs = await rig.Store.ListAsync<BatteryPack>();
        var batches = (await rig.Store.ListAsync<ProductionBatch>()).ToDictionary(batch => batch.Id);
        var versions = (await rig.Store.ListAsync<SoftwareVersion>()).ToDictionary(version => version.ModelId);
        var passports = await rig.Store.ListAsync<PassportVersion>();
        var successors = packs.Where(pack => pack.SuccessorOf is not null).ToArray();
        var notActive = packs.Where(pack => passports.Where(version => version.PackId == pack.Id).MaxBy(version => version.Number) is { } newest && newest.DppStatus != DppStatuses.Active).ToArray();
        Assert.NotEmpty(successors); // the demo data repurposes a battery twice
        Assert.NotEmpty(notActive); // and has passports no longer active
        Assert.All(successors.Concat(notActive), pack =>
        {
            Assert.Equal(versions[batches[pack.BatchId].ModelId].Id, pack.SoftwareVersionId);
            Assert.Equal(SoftwareVersionStep.Note, Assert.Single(pack.SoftwareHistory).Note);
        });
        Assert.Equal(before, passports.GroupBy(version => version.PackId).ToDictionary(group => group.Key, group => group.Count()));
    }

    [Fact]
    public async Task ABatteryWhoseModelIsMissing_ShouldBeLeftAlone_AndTheStepGoOn()
    {
        var (rig, _, _) = await OldDatabaseAsync(mongo);
        using var _ = rig;
        await ToTheShapeBeforeSV1Async(rig);
        var orphan = (await rig.Store.ListAsync<BatteryPack>()).First();
        await rig.Database.GetCollection<BsonDocument>(DppStore.Batches).InsertOneAsync(new BsonDocument { ["_id"] = "batch-orphan", ["ModelId"] = "model-gone", ["Year"] = 2026 });
        await rig.Database.GetCollection<BsonDocument>(DppStore.Packs).UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", orphan.Id), Builders<BsonDocument>.Update.Set("BatchId", "batch-orphan"));

        await rig.Store.EnsureIndexesAsync();

        Assert.Null((await rig.Store.GetAsync<BatteryPack>(orphan.Id))!.SoftwareVersionId);
        Assert.All((await rig.Store.ListAsync<BatteryPack>()).Where(pack => pack.Id != orphan.Id), pack => Assert.NotNull(pack.SoftwareVersionId));
        var audit = Assert.Single(await AuditAsync(rig));
        Assert.Empty(audit["metadata"]["failed"].AsBsonArray);
    }

    private static async Task<BsonDocument> RealModelAsync(DemoRig rig) =>
        (await rig.All(DppStore.Models)).First(model => PerformanceOf(model).Length > 1);

    private static BsonElement[] PerformanceOf(BsonDocument model) =>
        (model.GetValue("Values", new BsonDocument()) as BsonDocument ?? new BsonDocument())
            .Where(element => SourceValues.VersionAttributes.Any(attribute => attribute.Property == element.Name))
            .ToArray();
}
