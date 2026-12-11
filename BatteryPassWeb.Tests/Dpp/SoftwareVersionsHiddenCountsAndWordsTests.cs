using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Identifiers;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Signing;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;
using BatteryPassWeb.Services;
using static BatteryPassWeb.Tests.Dpp.SoftwareVersionsHiddenTesting;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package SVS review (decision 127): with the software versions hidden, a model's missing Performance values count on
/// its batch page and in the families list as on its chip, as before SV1; and a Performance value sent to a battery is
/// refused in the model's words, not the software version's.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class SoftwareVersionsHiddenCountsAndWordsTests(MongoFixture mongo)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AModelsMissingPerformanceValue_ShouldCountAlike_OnItsChipBatchPageAndFamiliesList_WhenHidden(bool on)
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await rig.Store.SetValuesAsync<SoftwareVersion>(DppTestSeed.VersionId, new Dictionary<string, AttributeValue>(), ["ratedCapacity"]); // #57
        var pages = Pages(rig, on ? SoftwareVersionsSwitch.On : SoftwareVersionsSwitch.Off);

        var chip = Assert.Single((await pages.FamilyAsync("family-test", "model-test"))!.Models, chip => chip.Model.Id == "model-test");
        var batch = (await pages.BatchAsync(rig.Seed.Sources.Batch.Id))!;
        var family = Assert.Single((await pages.FamiliesAsync()).Families, row => row.Family.Id == "family-test");
        var batchMissing = RecordEditor.CountMissing(TargetKind.Batch, rig.Seed.Sources.Batch.Values, BatteryPassWeb.Dpp.Catalog.ModelAnswers.NotAnswered);

        if (on)
        {
            Assert.Equal(0, chip.Missing); // SV1: #57 is the version's, listed on its own page
            Assert.Equal((true, "Complete"), batch.ModelState);
            Assert.Equal(batchMissing, family.Missing);
        }
        else
        {
            Assert.Equal(1, chip.Missing);
            Assert.Equal((false, "1 missing"), batch.ModelState);
            Assert.Equal(1 + batchMissing, family.Missing);
        }
    }

    [Theory]
    [InlineData(false, "#57 is stored on the model, not on the pack")]
    [InlineData(true, "#57 is stored on the software version, not on the pack")]
    public async Task APerformanceValueSentToABattery_ShouldBeRefusedInTheModelsWords_WhenHidden(bool on, string refusal)
    {
        var (store, context, seed) = await DppStoreTesting.SeededStoreAsync(mongo);
        var pipeline = new SavePipeline(
            store,
            TestDemo.For(store, context),
            new AttributeValueNormalizer(DppStoreTesting.Schemas),
            new AttributeValueValidator(DppStoreTesting.Schemas),
            new ApplicationAuditService(context),
            new FixedTimeProvider(DppStoreTesting.Now),
            DocumentTesting.Links,
            [],
            on ? SoftwareVersionsSwitch.On : SoftwareVersionsSwitch.Off);
        var capacity = JsonNode.Parse("""{"amperehourMiliamperehourValue":321,"ampereHourMiliamperehourUnit":"Ah"}""");

        var result = await pipeline.SaveAsync(ChangeSender.Team("team@example.com"), new ChangeSet(TargetKind.Pack, seed.Sources.Pack.Id, new Dictionary<string, JsonNode?> { ["ratedCapacity"] = capacity }, "api"));

        var key = Assert.Single(result.Keys);
        Assert.Equal((KeyOutcome.Rejected, refusal), (key.Outcome, key.Message));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABatteryWhoseModelTheStepCouldntFinish_ShouldBeBlockedWithoutNamingASoftwareVersion_WhenHidden(bool on)
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await rig.Store.DeleteAsync<SoftwareVersion>(DppTestSeed.VersionId); // as if the one-off step hadn't finished the model
        var publication = new PublicationService(
            rig.Store,
            TestDemo.For(rig.Store, rig.Context),
            new PublicationChecks(DppStoreTesting.Schemas),
            new PassportSigner(SigningTesting.Keys),
            new TestIdentifierScheme(),
            new ApplicationAuditService(rig.Context),
            rig.Clock,
            softwareVersions: on ? SoftwareVersionsSwitch.On : SoftwareVersionsSwitch.Off);

        var blocking = (await publication.CheckAsync(rig.PackId))!.Blocking;

        Assert.Contains(on ? PublicationService.NoSoftwareVersion : PublicationService.PerformanceValuesNotReady, blocking);
        Assert.Equal(on, blocking.Any(line => line.Contains("oftware version", StringComparison.Ordinal)));
        Assert.Null(await rig.Store.GetAsync<SoftwareVersion>(DppTestSeed.VersionId)); // a check makes nothing
    }
}
