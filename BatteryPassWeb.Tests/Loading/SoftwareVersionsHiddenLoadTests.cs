using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Forms;
using BatteryPassWeb.Dpp.Loading;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Tests.Dpp;
using static BatteryPassWeb.Tests.Loading.LoadTesting;

namespace BatteryPassWeb.Tests.Loading;

/// <summary>
/// Package SVS (decision 127), point 5: with DPP_SOFTWARE_VERSIONS off the Models sheet's Performance and durability
/// rows are loaded again, into each model's one software version (made when the model has none), and the "not loaded"
/// note goes. The check judges them as before SV1, removals the published passports need included.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class SoftwareVersionsHiddenLoadTests(MongoFixture mongo)
{
    private const string Cycles = "model|expectedLifetimeNumberOfChargeDischargeCycles";

    private async Task<LoadRig> EmptyHiddenAsync()
    {
        var empty = await EmptyAsync(mongo);
        return SoftwareVersionsHiddenTesting.Loader(empty.Rig);
    }

    [Fact]
    public async Task ACoreLoad_ShouldPutThePerformanceRowsOnEachModelsVersion_WithoutTheNote()
    {
        var rig = await EmptyHiddenAsync();

        var result = await rig.LoadAsync(Core()
            .Clear(ModelSheet, "model|minimumVoltage|temperatureRangeLowerBoundaryValue", "Core800")
            .Clear(ModelSheet, "model|minimumVoltage|temperatureRangeUpperBoundaryValue", "Core800"));

        Assert.True(result.Loaded, result.Message);
        Assert.DoesNotContain(ProductDataLoader.VersionRowsNote, result.Check.Notes);
        var models = await rig.Store.ListAsync<BatteryModel>();
        Assert.Equal(3, models.Count);
        foreach (var model in models)
        {
            var version = Assert.Single(await rig.Store.ListSoftwareVersionsAsync(model.Id));
            Assert.Equal((SoftwareVersionStep.IdFor(model.Id), SoftwareVersionStep.Number), (version.Id, version.Number));
            Assert.DoesNotContain(model.Values.Keys, RecordEditor.IsVersionProperty);
            var values = version.Values.ToDictionary(entry => entry.Key, entry => entry.Value.Value);
            Same("""{"amperePerAmpereHourValue":0.5,"amperePerAmpereHourUnit":"A/Ah"}""", values["cRateOfRelevantCycleLifeTest"]);
            Same("10", values["expectedLifetimeInCalendarYears"]);
            Same("""{"voltValue":640,"voltUnit":"V","temperatureRangeLowerBoundaryValue":-20,"temperatureRangeLowerBoundaryUnit":"°C","temperatureRangeUpperBoundaryValue":45,"temperatureRangeUpperBoundaryUnit":"°C"}""", values["nominalVoltage"]);
        }

        var core800 = models.Single(model => model.Name == "Core800");
        var core800Version = (await rig.Store.ListSoftwareVersionsAsync(core800.Id)).Single();
        Same("""{"voltValue":512,"voltUnit":"V"}""", core800Version.Values["minimumVoltage"].Value); // no temperature typed: no unit either
        Assert.Equal(1, RecordEditor.CountMissing(TargetKind.Model, core800.Values, core800.Answers()) + RecordEditor.CountMissing(TargetKind.Version, core800Version.Values, core800.Answers()));
    }

    [Fact]
    public async Task APerformanceCell_ShouldBeLoadedIntoTheSeedModelsVersion_AndReachItsPublishedBatteryOnce()
    {
        var rig = SoftwareVersionsHiddenTesting.Loader(await PublicationTesting.PublishedRigAsync(mongo));
        var workbook = ForTheSeedModel()
            .SetNumber(ModelSheet, "model|maximumVoltage|voltValue", "Core800", 740)
            .SetNumber(ModelSheet, "model|batteryMass|gramKilogramValue", "Core800", 480);

        var check = await rig.CheckAsync(workbook, []);
        var result = await rig.LoadAsync(workbook, []);

        Assert.Empty(check.Texts());
        Assert.DoesNotContain(check.Notes, note => note.Contains("Performance and durability", StringComparison.Ordinal));
        Assert.True(result.Loaded, result.Message);
        Assert.Equal(740, (await rig.Store.GetAsync<SoftwareVersion>(DppTestSeed.VersionId))!.Values["maximumVoltage"].Value!["voltValue"]!.GetValue<double>());
        Assert.False((await rig.Store.GetAsync<BatteryModel>("model-test"))!.Values.ContainsKey("maximumVoltage"));
        Assert.Equal(2, (await rig.Store.GetActiveVersionAsync(rig.Rig.PackId))!.Number); // one new passport version for both
    }

    [Fact]
    public async Task YesAndNoneForTheValueYesAsksFor_ShouldBeAProblem_NotAStopPartWay()
    {
        var rig = await PublishedAsync(cyclingStored: false);

        var result = await rig.LoadAsync(ForTheSeedModel().Set(ModelSheet, "model|MadeForCyclingUse", "Core800", "Yes").Set(ModelSheet, Cycles, "Core800", "none"), []);

        Assert.False(result.Loaded);
        SameLines(
            ["Models, Expected lifetime: number of charge-discharge cycles, Core800: The published passports need this value with the answers in this workbook, so it can't be removed. Change it instead, or answer the question as before"],
            result.Check.Texts());
        Assert.False((await rig.Store.GetAsync<BatteryModel>("model-test"))!.MadeForCyclingUse); // nothing saved
        Assert.True((await rig.Store.GetAsync<SoftwareVersion>(DppTestSeed.VersionId))!.Values.ContainsKey("expectedLifetimeNumberOfChargeDischargeCycles"));
        Assert.Empty(await rig.AuditAsync(ProductDataLoader.StoppedEvent));
    }

    [Fact]
    public async Task NoAndNoneForTheValueYesAskedFor_ShouldLoad_AndRemoveTheVersionsValue()
    {
        var rig = await PublishedAsync(cyclingStored: true);

        var result = await rig.LoadAsync(ForTheSeedModel().Set(ModelSheet, "model|MadeForCyclingUse", "Core800", "No").Set(ModelSheet, Cycles, "Core800", "none"), []);

        Assert.True(result.Loaded, result.Message);
        Assert.Empty(result.Check.Texts());
        Assert.False((await rig.Store.GetAsync<BatteryModel>("model-test"))!.MadeForCyclingUse);
        Assert.False((await rig.Store.GetAsync<SoftwareVersion>(DppTestSeed.VersionId))!.Values.ContainsKey("expectedLifetimeNumberOfChargeDischargeCycles"));
    }

    [Fact]
    public async Task YesKeptAndNone_ShouldStillBeRefusedInTheFormsOwnWords()
    {
        var rig = await PublishedAsync(cyclingStored: true);

        var check = await rig.CheckAsync(ForTheSeedModel().Set(ModelSheet, "model|MadeForCyclingUse", "Core800", "Yes").Set(ModelSheet, Cycles, "Core800", "none"), []);

        SameLines(["Models, Expected lifetime: number of charge-discharge cycles, Core800: The published passports need this value, so it can't be removed. Change it instead"], check.Texts());
    }

    [Fact]
    public void TheFieldsList_ShouldKnowThePerformanceRows_OnlyWhileHidden()
    {
        var hidden = new LoadFields(AttributeFormsTests.Forms, versionRowsLoaded: true);
        var shown = new LoadFields(AttributeFormsTests.Forms);

        Assert.False(hidden.SkipsVersionRows);
        Assert.True(shown.SkipsVersionRows);
        Assert.Contains("model|maximumVoltage|voltValue", hidden.Values.Keys);
        Assert.DoesNotContain("model|maximumVoltage|voltValue", shown.Values.Keys);
        Assert.DoesNotContain(hidden.Documents.Keys, key => RecordEditor.IsVersionProperty(key.Split('|')[1])); // no version value is a document
    }

    /// <summary>The workbook for the seed battery's real records only.</summary>
    private static FilledWorkbook ForTheSeedModel() => FilledWorkbook.Empty()
        .Set(FamilySheet, "family|Name", "Core", "Test battery family")
        .Set(ModelSheet, "model|Name", "Core800", "EXB-NMC-100")
        .Clear(ModelSheet, "model|Name", "Core800s")
        .Clear(ModelSheet, "model|Name", "Core700");

    private async Task<LoadRig> PublishedAsync(bool cyclingStored)
    {
        var rig = SoftwareVersionsHiddenTesting.Loader(await PublicationTesting.PublishedRigAsync(mongo));
        await rig.Store.SetModelAnswersAsync("model-test", true, cyclingStored, true);
        return rig;
    }

    private static void Same(string expected, JsonNode? actual) =>
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), actual), $"expected {expected}, got {actual?.ToJsonString()}");
}
