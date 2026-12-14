using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using Microsoft.AspNetCore.Mvc;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package SV1: the model page lists its software versions and adds one by its number, so a new model's batteries can
/// be created. The first version starts empty; a later one starts as a copy of the newest (decisions 4, 5 and 14). The
/// greyed copy with its "these changed" confirm comes with package SV2.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class SoftwareVersionPagesTests(MongoFixture mongo)
{
    private const string Who = "team@example.com";

    [Fact]
    public async Task ANewModelsFirstVersion_ShouldStartEmpty_AndTheNextACopyOfTheNewest()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var pages = PageTesting.Pages(rig);
        var modelId = (await pages.CreateModelAsync(Who, "family-test", "C7M-9"))!;
        Assert.Empty(await rig.Store.ListSoftwareVersionsAsync(modelId));

        var (first, firstProblem) = await pages.AddSoftwareVersionAsync(Who, modelId, " 01.32.07 ");
        await rig.Store.SetValuesAsync<SoftwareVersion>(first!, new Dictionary<string, BatteryPassWeb.Dpp.Values.AttributeValue> { ["ratedCapacity"] = rig.Seed.Sources.Version!.Values["ratedCapacity"] });
        var (second, secondProblem) = await pages.AddSoftwareVersionAsync(Who, modelId, "01.33.00");

        Assert.Null(firstProblem);
        Assert.Null(secondProblem);
        var versions = await rig.Store.ListSoftwareVersionsAsync(modelId);
        Assert.Equal(["01.33.00", "01.32.07"], versions.Select(version => version.Number));
        Assert.Equal(first, versions[1].Id);
        Assert.DoesNotContain(versions[1].Values.Keys, key => SourceValues.VersionAttributes.Any(attribute => attribute.Property == key && key != "ratedCapacity"));
        Assert.Equal((first, true), (versions[0].CreatedFrom, versions[0].Values.ContainsKey("ratedCapacity")));
        Assert.Equal(second, versions[0].Id);
    }

    [Fact]
    public async Task ANumberTheModelHasAlready_ShouldBeRefused()
    {
        var rig = await PublicationTesting.RigAsync(mongo);

        var (id, problem) = await PageTesting.Pages(rig).AddSoftwareVersionAsync(Who, rig.Seed.Sources.Model.Id, "01.32.07");

        Assert.Null(id);
        Assert.Equal("this model already has software version 01.32.07", problem);
    }

    [Fact]
    public async Task NewBattery_ShouldOfferTheModelsVersions_AndPreselectTheOnlyOne()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var batch = rig.Seed.Sources.Batch.Id;

        var one = await BatteryTesting.Pages(rig).NewAsync(batchId: batch);
        await SoftwareVersionChangeTests.InsertVersionAsync(rig, "version-other", "01.33.00", _ => { });
        var two = await BatteryTesting.Pages(rig).NewAsync(batchId: batch);

        Assert.Equal([(DppTestSeed.VersionId, rig.Seed.Sources.Model.Id, "01.32.07")], one.SoftwareVersions.Select(version => (version.Id, version.ModelId, version.Number)));
        Assert.Equal(DppTestSeed.VersionId, one.SoftwareVersionId);
        Assert.Equal(["01.33.00", "01.32.07"], two.SoftwareVersions.Select(version => version.Number));
        Assert.Null(two.SoftwareVersionId); // two to choose from: the team picks
    }

    [Fact]
    public async Task NewBattery_ShouldBeRefusedWithoutAVersion()
    {
        var rig = await PublicationTesting.RigAsync(mongo);

        var (result, _) = await BatteryTesting.Pages(rig).CreateAsync(Who, rig.Seed.Sources.Batch.Id, rig.Seed.Sources.Operator.Id, null, _ => null);

        Assert.Null(result.Pack);
        Assert.Equal(BatteryPages.ChooseSoftwareVersion, result.Problem);
    }

    [Fact]
    public async Task TheFormsPost_ShouldAddTheVersion_AndOpenTheModelsList()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var controller = PageTesting.Controller(rig, new Dictionary<string, string>());

        var redirect = Assert.IsType<RedirectResult>(await controller.AddSoftwareVersion(rig.Seed.Sources.Model.Id, "01.33.00", CancellationToken.None));

        Assert.EndsWith("&section=versions", redirect.Url, StringComparison.Ordinal);
        Assert.Contains(await rig.Store.ListSoftwareVersionsAsync(rig.Seed.Sources.Model.Id), version => version.Number == "01.33.00");
        Assert.StartsWith("Software version 01.33.00 added", (string)controller.TempData[ProductDataController.StatusKey]!, StringComparison.Ordinal);
    }
}
