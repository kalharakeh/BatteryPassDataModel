using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.EuView;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Tests.Demo;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package SV1c: the one-off step that moves the models' Performance values to a software version 01.32.07 under each
/// model and gives every battery its model's 01.32.07. It runs at every start (with the other start-up steps in
/// <see cref="DppStore.EnsureIndexesAsync"/>) and changes nothing once done. The test that matters most: on a database
/// as the app before SV1 left it, with real and demo batteries published, one re-stated and one with a change waiting,
/// every battery's passport is byte-identical afterwards, its EU view too, no passport version is made and every
/// signature still verifies.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class SoftwareVersionStepTests(MongoFixture mongo)
{
    private static readonly DateTime Moment = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);

    /// <remarks>
    /// What this proves: the step undoes the shape the app before SV1 left (Performance values on the models, no
    /// versions) without changing any battery's assembled passport, EU view, signature or versions. The "before" side is
    /// this build's own passport, from the same values stored the SV1 way; the comparison with the old build's passports
    /// is the hash check on the walk copy (report, SV1c).
    /// </remarks>
    [Fact]
    public async Task TheStepOnThePreSV1Shape_ShouldKeepEveryPassportByteForByte_AndMakeNoVersion()
    {
        var (rig, restated, waiting) = await OldDatabaseAsync(mongo);
        using var _ = rig;
        var publication = rig.Services.GetRequiredService<PublicationService>();
        await publication.ReconcileAsync("test"); // the hourly check as before SV1, so what it marks is settled
        var before = await SnapshotAsync(rig);
        await ToTheShapeBeforeSV1Async(rig);
        Assert.All(await rig.Store.ListAsync<BatteryPack>(), pack => Assert.Null(pack.SoftwareVersionId));

        await rig.Store.EnsureIndexesAsync(); // the app's start

        var after = await SnapshotAsync(rig);
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        foreach (var (packId, was) in before)
        {
            Assert.Equal(was, after[packId]);
        }

        Assert.Contains("\"capacityFade\":{\"percentageValue\":7", before[restated].Passport, StringComparison.Ordinal); // its own re-stated value
        Assert.NotNull(before[waiting].Waiting);
        Assert.All(after.Values.Where(item => item.SignatureHolds is not null), item => Assert.True(item.SignatureHolds));
        var check = await publication.ReconcileAsync("test");
        Assert.Equal((0, 0, 0), (check.Marked, check.Cleared, check.Archived)); // the step leaves the hourly check nothing to do
        Assert.Equal(before.Values.Sum(item => item.Versions), (await rig.Store.ListAsync<PassportVersion>()).Count);
        var checkedAfter = await SnapshotAsync(rig); // the hourly check after the step: still nothing new, the waiting change still waits
        foreach (var (packId, was) in before)
        {
            Assert.Equal(was, checkedAfter[packId]);
        }
    }

    [Fact]
    public async Task TheStep_ShouldGiveEachModelVersion013207_WithItsValues_AndEachBatteryIt_ThenChangeNothing()
    {
        var (rig, _, _) = await OldDatabaseAsync(mongo);
        using var _ = rig;
        var oldModels = await rig.All(DppStore.Models);
        await ToTheShapeBeforeSV1Async(rig);
        var shaped = (await rig.All(DppStore.Models)).ToDictionary(model => model["_id"].AsString);

        await rig.Store.EnsureIndexesAsync();
        var versions = await rig.Store.ListAsync<SoftwareVersion>();
        var models = await rig.Store.ListAsync<BatteryModel>();
        var packs = await rig.Store.ListAsync<BatteryPack>();
        var batches = (await rig.Store.ListAsync<ProductionBatch>()).ToDictionary(batch => batch.Id);

        Assert.Equal(oldModels.Count, versions.Count);
        foreach (var model in models)
        {
            var version = Assert.Single(versions, item => item.ModelId == model.Id);
            Assert.Equal((SoftwareVersionStep.Number, model.IsDemo, SoftwareVersionStep.Who), (version.Number, version.IsDemo, version.CreatedBy));
            Assert.DoesNotContain(model.Values.Keys, SourceValues.VersionAttributes.Select(attribute => attribute.Property).Contains);
            var moved = shaped[model.Id]["Values"].AsBsonDocument.Where(element => SourceValues.VersionAttributes.Any(attribute => attribute.Property == element.Name)).ToArray();
            var versionValues = (await rig.All(DppStore.SoftwareVersions, Builders<BsonDocument>.Filter.Eq("_id", version.Id))).Single()["Values"].AsBsonDocument;
            Assert.Equal(moved.Select(element => (element.Name, element.Value.ToJson())), versionValues.Select(element => (element.Name, element.Value.ToJson()))); // the stored values, as they were
        }

        Assert.All(packs, pack =>
        {
            Assert.Equal(versions.Single(version => version.ModelId == batches[pack.BatchId].ModelId).Id, pack.SoftwareVersionId);
            var line = Assert.Single(pack.SoftwareHistory);
            Assert.Equal((null, SoftwareVersionStep.Number, true, SoftwareVersionStep.Who, SoftwareVersionStep.Note), (line.From, line.To, line.Changed, line.Who, line.Note));
        });
        var audit = Assert.Single(await AuditAsync(rig));
        Assert.Equal(SoftwareVersionStep.Message(versions.Count, packs.Count, versions.Count), audit["message"].AsString);
        Assert.StartsWith($"One-off step for software versions: {versions.Count} models got version 01.32.07", audit["message"].AsString, StringComparison.Ordinal);
        Assert.Equal((versions.Count, packs.Count, versions.Count), (audit["metadata"]["versions"].AsInt32, audit["metadata"]["batteries"].AsInt32, audit["metadata"]["models"].AsInt32));

        var versionsBefore = (await rig.All(DppStore.SoftwareVersions)).Select(document => document.ToJson()).ToArray();
        var packsBefore = (await rig.All(DppStore.Packs)).Select(document => document.ToJson()).ToArray();
        await rig.Store.EnsureIndexesAsync(); // a second start

        Assert.Equal(versionsBefore, (await rig.All(DppStore.SoftwareVersions)).Select(document => document.ToJson()));
        Assert.Equal(packsBefore, (await rig.All(DppStore.Packs)).Select(document => document.ToJson()));
        Assert.Single(await AuditAsync(rig));
    }

    [Fact]
    public async Task AStepStoppedHalfWay_ShouldBeFinishedByTheNextStart_LosingNoValue()
    {
        var (rig, _, _) = await OldDatabaseAsync(mongo);
        using var _ = rig;
        var before = await SnapshotAsync(rig);
        await ToTheShapeBeforeSV1Async(rig);
        var model = (await rig.Store.ListAsync<BatteryModel>()).First();

        // The version was made with one value, then the start stopped: the model still holds them all, no battery runs it.
        var shaped = (await rig.All(DppStore.Models, Builders<BsonDocument>.Filter.Eq("_id", model.Id))).Single()["Values"].AsBsonDocument;
        var one = shaped.First(element => SourceValues.VersionAttributes.Any(attribute => attribute.Property == element.Name));
        await rig.Database.GetCollection<BsonDocument>(DppStore.SoftwareVersions).InsertOneAsync(
            new SoftwareVersion { Id = SoftwareVersionStep.IdFor(model.Id), ModelId = model.Id, Number = SoftwareVersionStep.Number, CreatedAtUtc = Moment, CreatedBy = SoftwareVersionStep.Who, IsDemo = model.IsDemo }
                .ToBsonDocument().Set("Values", new BsonDocument(new[] { one }.AsEnumerable())));

        await rig.Store.EnsureIndexesAsync();

        var after = await SnapshotAsync(rig);
        foreach (var (packId, was) in before)
        {
            Assert.Equal(was, after[packId]);
        }
    }

    [Fact]
    public async Task ANewDatabase_ShouldGetNothing_AndNoAuditLine()
    {
        using var rig = await DemoRig.StartAsync(mongo);

        await rig.Store.EnsureIndexesAsync();

        Assert.Empty(await rig.Store.ListAsync<SoftwareVersion>());
        Assert.Empty(await AuditAsync(rig));
    }

    /// <summary>
    /// The demo data seeded and published, one demo battery made real and published (a real model then), one battery
    /// re-stating its capacity fade in a new version, and one with a change waiting behind a missing value.
    /// </summary>
    internal static async Task<(DemoRig Rig, string Restated, string Waiting)> OldDatabaseAsync(MongoFixture mongo)
    {
        var (rig, _, c7) = await SmallLetterSerialTesting.SeededAsync(mongo);
        var real = await SmallLetterSerialTesting.PublishedAsync(rig, c7);
        var publication = rig.Services.GetRequiredService<PublicationService>();
        var team = ChangeSender.Team(DemoRig.Who);
        var published = new List<string>();
        foreach (var pack in await rig.Store.ListAsync<BatteryPack>())
        {
            if (await rig.Store.GetActiveVersionAsync(pack.Id) is not null && pack.Id != real.Id)
            {
                published.Add(pack.Id);
            }
        }

        Assert.True(published.Count >= 2, "the demo publishes at least two batteries");
        var restated = published[0];
        var number = (await rig.Store.GetActiveVersionAsync(restated))!.Number;
        await rig.Store.SetValuesAsync<BatteryPack>(restated, new Dictionary<string, BatteryPassWeb.Dpp.Values.AttributeValue>
        {
            ["capacityFade"] = new() { Value = JsonNode.Parse("""{"percentageValue":7,"percentUnit":"%"}""")!, GeneratedAtUtc = Moment, Source = "form", Who = DemoRig.Who },
        });
        await publication.ValuesSavedAsync(TargetKind.Pack, restated, ["capacityFade"], team, CancellationToken.None);
        Assert.Equal(number + 1, (await rig.Store.GetActiveVersionAsync(restated))!.Number);

        var waiting = published[1];
        await rig.Store.SetValuesAsync<BatteryPack>(waiting, new Dictionary<string, BatteryPassWeb.Dpp.Values.AttributeValue>(), ["thirdPartyServiceProvider"]);
        await rig.Store.MarkChangesWaitingAsync([waiting], Moment);
        await publication.ValuesSavedAsync(TargetKind.Pack, waiting, ["thirdPartyServiceProvider"], team, CancellationToken.None);
        Assert.NotNull(await publication.WaitingAsync(waiting));
        return (rig, restated, waiting);
    }

    /// <summary>
    /// The database as the app before SV1 kept it: each model holding its Performance values (its version's, stored as
    /// they are), no software versions, no battery pointing to one.
    /// </summary>
    internal static async Task ToTheShapeBeforeSV1Async(DemoRig rig)
    {
        var models = rig.Database.GetCollection<BsonDocument>(DppStore.Models);
        foreach (var version in await rig.All(DppStore.SoftwareVersions))
        {
            var set = version["Values"].AsBsonDocument.Select(element => Builders<BsonDocument>.Update.Set($"Values.{element.Name}", element.Value)).ToArray();
            if (set.Length > 0)
            {
                await models.UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", version["ModelId"].AsString), Builders<BsonDocument>.Update.Combine(set));
            }
        }

        await rig.Database.GetCollection<BsonDocument>(DppStore.SoftwareVersions).DeleteManyAsync(FilterDefinition<BsonDocument>.Empty);
        await rig.Database.GetCollection<BsonDocument>(DppStore.Packs).UpdateManyAsync(
            FilterDefinition<BsonDocument>.Empty,
            Builders<BsonDocument>.Update.Unset("SoftwareVersionId").Unset("SoftwareHistory"));
    }

    /// <summary>Per battery: its assembled passport and that passport's EU view, its active version's signature, its versions and what waits.</summary>
    private static async Task<Dictionary<string, Snapshot>> SnapshotAsync(DemoRig rig)
    {
        var publication = rig.Services.GetRequiredService<PublicationService>();
        var reader = rig.Services.GetRequiredService<PassportReader>();
        var result = new Dictionary<string, Snapshot>(StringComparer.Ordinal);
        foreach (var pack in await rig.Store.ListAsync<BatteryPack>())
        {
            var sources = (await rig.Store.LoadSourcesAsync(pack.Id))!;
            var active = await rig.Store.GetActiveVersionAsync(pack.Id);
            var header = new PassportHeader(active?.DigitalProductPassportId ?? $"urn:test:{pack.Id}", DppStatuses.Active, Moment);
            var assembled = PassportAssembler.Assemble(sources, header);
            var passport = assembled.ToJsonString();
            var view = EuViewMapper.Map(assembled, sources.Model.Answers());
            string? eu = string.Join("\n", view.Pub.ToJsonString(), view.Res1.ToJsonString(), view.Res2.ToJsonString(), view.Res3.ToJsonString(), string.Join(";", view.Gaps));
            bool? signature = active is null ? null : reader.Check(active).Holds;
            var waiting = await publication.WaitingAsync(pack.Id);
            result[pack.Id] = new Snapshot(passport, eu, signature, (await rig.Store.ListVersionsAsync(pack.Id)).Count, waiting is null ? null : string.Join(" | ", waiting.Blocking));
        }

        return result;
    }

    internal static Task<List<BsonDocument>> AuditAsync(DemoRig rig) =>
        rig.All("applicationAuditEvents", Builders<BsonDocument>.Filter.Eq("eventType", SoftwareVersionStep.AuditEvent));

    private sealed record Snapshot(string Passport, string? Eu, bool? SignatureHolds, int Versions, string? Waiting);
}
