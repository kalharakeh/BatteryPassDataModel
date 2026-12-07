using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Tests.Dpp;
using static BatteryPassWeb.Tests.Loading.LoadTesting;

namespace BatteryPassWeb.Tests.Loading;

/// <summary>
/// Package X1, round two, point 5: the load saves a model's answers before its values, so the check judges a removal
/// by the answers in the workbook, not by those stored now. A workbook that answers yes and removes the value that yes
/// asks for, on a model with published passports, is a problem line and stops nothing part way.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class ProductDataLoadAnswersTests(MongoFixture mongo)
{
    private const string Cycles = "model|expectedLifetimeNumberOfChargeDischargeCycles";

    /// <summary>The workbook for the seed battery's real records, its model answering the cycling question as given.</summary>
    private static FilledWorkbook ForTheSeedModel(string cycling) => FilledWorkbook.Empty()
        .Set(FamilySheet, "family|Name", "Core", "Test battery family")
        .Set(ModelSheet, "model|Name", "Core800", "EXB-NMC-100")
        .Clear(ModelSheet, "model|Name", "Core800s")
        .Clear(ModelSheet, "model|Name", "Core700")
        .Set(ModelSheet, "model|MadeForCyclingUse", "Core800", cycling)
        .Set(ModelSheet, Cycles, "Core800", "none");

    private async Task<LoadRig> PublishedAsync(bool cyclingStored)
    {
        var rig = Around(await PublicationTesting.PublishedRigAsync(mongo));
        await rig.Store.SetModelAnswersAsync("model-test", true, cyclingStored, true);
        return rig;
    }

    [Fact]
    public async Task YesAndNoneForTheValueYesAsksFor_ShouldLoadTheAnswer_AndLeaveTheVersionsValue()
    {
        // Since SV1 the cycles (#82) are the software version's: the Models sheet's row is left with a note, so "none"
        // there removes nothing. Refusing a removal the published passports need comes back with the Excel sheet of
        // software versions (SV2).
        var rig = await PublishedAsync(cyclingStored: false);

        var result = await rig.LoadAsync(ForTheSeedModel("Yes"), []);

        Assert.True(result.Loaded, result.Message);
        Assert.Empty(result.Check.Texts());
        Assert.Contains(result.Check.Notes, note => note.Contains("Performance and durability row", StringComparison.Ordinal));
        var model = (await rig.Store.GetAsync<BatteryModel>("model-test"))!;
        Assert.True(model.MadeForCyclingUse);
        Assert.True((await rig.Store.GetAsync<SoftwareVersion>(DppTestSeed.VersionId))!.Values.ContainsKey("expectedLifetimeNumberOfChargeDischargeCycles"));
        Assert.Empty(await rig.AuditAsync(BatteryPassWeb.Dpp.Loading.ProductDataLoader.StoppedEvent));
    }

    [Fact]
    public async Task NoAndNoneForTheValueYesAskedFor_ShouldLoad_AsTheNewAnswerNoLongerNeedsIt()
    {
        var rig = await PublishedAsync(cyclingStored: true);

        var result = await rig.LoadAsync(ForTheSeedModel("No"), []);

        Assert.True(result.Loaded, result.Message);
        Assert.Empty(result.Check.Texts());
        var model = (await rig.Store.GetAsync<BatteryModel>("model-test"))!;
        Assert.False(model.MadeForCyclingUse);
        Assert.False(model.Values.ContainsKey("expectedLifetimeNumberOfChargeDischargeCycles"));
        Assert.True((await rig.Store.GetAsync<SoftwareVersion>(DppTestSeed.VersionId))!.Values.ContainsKey("expectedLifetimeNumberOfChargeDischargeCycles")); // the version's, untouched
    }

    [Fact]
    public async Task YesKeptAndNone_ShouldSayNothingOfTheVersionsValue()
    {
        var rig = await PublishedAsync(cyclingStored: true);

        var check = await rig.CheckAsync(ForTheSeedModel("Yes"), []);

        Assert.Empty(check.Texts()); // the row is the software version's since SV1 (see above)
    }
}
