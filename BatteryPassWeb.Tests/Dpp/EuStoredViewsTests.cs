using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.EuView;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// R2 round two, M2: a published version's EU views are fixed at publication. They are built once, stored with the version
/// and served as stored; only what changes without a new version (the status, the last update and the live values) is
/// filled in at each read. A version published before has none stored: its views are built on read and carry no proof.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class EuStoredViewsTests(MongoFixture mongo)
{
    private static readonly Reader Registry = DppReaders.EuRegistry("ORG-TEST");

    private static async Task<(PassportVersion Version, JsonObject Passport)> CurrentAsync(PublicationRig rig, Reader reader)
    {
        var published = (await SigningTesting.Passports(rig.Store).CurrentAsync(rig.PackId))!;
        return (published.Version, PassportFilter.Cut(published.Passport, reader, []));
    }

    private static async Task<ModelAnswersAndModel> AnswersAsync(PublicationRig rig) =>
        new(BatteryPassWeb.Dpp.Editing.ModelAnswersOf.Answers((await rig.Store.GetAsync<BatteryModel>("model-test"))!));

    private sealed record ModelAnswersAndModel(BatteryPassWeb.Dpp.Catalog.ModelAnswers Answers);

    [Fact]
    public async Task APublishedVersion_ShouldStoreItsFourEuViews_AndServeThemAsStored()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var (version, passport) = await CurrentAsync(rig, Registry);

        var stored = Assert.IsType<JsonObject>(version.EuViews);
        Assert.Equal(["pub", "res1", "res2", "res3"], stored.Select(pair => pair.Key));
        var served = EuServedViews.Served(version, passport, (await AnswersAsync(rig)).Answers);

        Assert.False(served.BuiltOnRead);
        Assert.Equal(EuProof.SignedPart(stored["pub"]!.AsObject()).ToJsonString(), EuProof.SignedPart(served.Document.Pub).ToJsonString());
        Assert.Empty(EuSchemas.Load().CheckAll(served.Document.Combined()));
    }

    /// <summary>A change to what the mapping reads after publication (here the model's cadmium-or-lead answer) changes nothing served.</summary>
    [Fact]
    public async Task AChangeToTheMappingsInputs_AfterPublication_ShouldLeaveTheServedViewAndItsProofUnchanged()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await rig.Context.Database!.GetCollection<BsonDocument>(DppStore.Models).UpdateOneAsync(
            Builders<BsonDocument>.Filter.Eq("_id", "model-test"),
            Builders<BsonDocument>.Update.Unset("Values.chemicalSymbol").Unset("Values.symbolsForCadmiumAndLead").Set("CadmiumOrLeadAboveLimit", false));
        Assert.NotNull((await rig.Publication.PublishAsync(PublicationTesting.Team, rig.PackId)).Version);
        var (version, passport) = await CurrentAsync(rig, Reader.Anonymous);
        var before = EuServedViews.Served(version, passport, (await AnswersAsync(rig)).Answers).Document.Pub;
        Assert.Equal([EuFormat.NoneSymbol], before["chemicalSymbol"]!.AsArray().Select(code => code!.GetValue<string>()));

        await rig.Store.SetModelAnswersAsync("model-test", true, true, null); // the answer is cleared after publication
        var answers = (await AnswersAsync(rig)).Answers;
        Assert.Null(EuViewMapper.Map(passport, answers).Pub["chemicalSymbol"]); // built now, the view would change

        var after = EuServedViews.Served(version, passport, answers).Document.Pub;
        Assert.Equal(before.ToJsonString(), after.ToJsonString());
        Assert.NotNull(SigningTesting.Passports(rig.Store).EuPublicProof(version, after));
    }

    [Fact]
    public async Task TheStatusTheLastUpdateAndTheLiveValues_ShouldBeAsTheyAreNow()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        await rig.Store.SetValuesAsync<BatteryPack>(rig.PackId, new Dictionary<string, AttributeValue>
        {
            ["numberOfFullChargingAndDischargingCycles"] = new() { Value = JsonValue.Create(999), GeneratedAtUtc = DppTestSeed.GeneratedAtUtc, Source = "feed" },
        });
        var (version, passport) = await CurrentAsync(rig, Registry);
        var marked = version.ServedAs(DppStatuses.Invalid);
        passport["dppHeader"]!["dppStatus"] = new JsonObject { ["dppStatusValue"] = DppStatuses.Invalid };

        var served = EuServedViews.Served(marked, passport, (await AnswersAsync(rig)).Answers).Document;

        Assert.Equal([999L], served.Res3["numberOfChargingCycles"]!.AsArray().Select(count => count!.GetValue<long>()));
        Assert.Equal(EuFormat.InstanceStatusBase + "invalidStatus", served.Pub["dppStatus"]!.GetValue<string>());
        Assert.NotNull(SigningTesting.Passports(rig.Store).EuPublicProof(marked, served.Pub)); // the proof leaves both out
    }

    /// <summary>The views a reader doesn't see stay out, stored or not: an anonymous reader gets the public view only.</summary>
    [Fact]
    public async Task TheStoredRestrictedViews_ShouldReachOnlyAReaderWhoSeesThem()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var (version, passport) = await CurrentAsync(rig, Reader.Anonymous);

        var served = EuServedViews.Served(version, passport, (await AnswersAsync(rig)).Answers).Document;

        Assert.Equal(["contentSpecificationIds"], served.Res1.Select(pair => pair.Key));
        Assert.Equal(["contentSpecificationIds"], served.Res2.Select(pair => pair.Key));
        Assert.Equal(["contentSpecificationIds"], served.Res3.Select(pair => pair.Key));
    }

    /// <summary>A version published before the views were stored: built on read, never written back, and with no proof.</summary>
    [Fact]
    public async Task AnOlderVersion_ShouldBeBuiltOnRead_WithNoProof()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        await rig.Context.Database!.GetCollection<BsonDocument>(DppStore.Versions).UpdateManyAsync(
            Builders<BsonDocument>.Filter.Eq("PackId", rig.PackId),
            Builders<BsonDocument>.Update.Unset("EuViews"));
        var (version, passport) = await CurrentAsync(rig, Reader.Anonymous);
        Assert.NotNull(version.Proof.EuPublicView); // signed, but its views weren't stored

        var served = EuServedViews.Served(version, passport, (await AnswersAsync(rig)).Answers);
        var page = (await PassportPagesTests.Pages(rig).SummaryAsync(Reader.Anonymous, PassportPagesTests.Identifier(rig)))!;

        Assert.True(served.BuiltOnRead);
        Assert.Empty(EuSchemas.Load().Check(EuViewName.Pub, served.Document.Pub));
        Assert.Null(SigningTesting.Passports(rig.Store).EuPublicProof(version, served.Document.Pub));
        Assert.NotNull(page.EuPublicData);
        Assert.Null(page.EuPublicProof);
        Assert.Null((await rig.Store.GetActiveVersionAsync(rig.PackId))!.EuViews); // nothing written on a read
    }
}
