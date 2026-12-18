using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using static BatteryPassWeb.Tests.Dpp.SoftwareVersionsHiddenTesting;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package SVS (decision 127), point 1: with DPP_SOFTWARE_VERSIONS off the model page has no "Software versions" list
/// and no "Add version"; its editor has the Performance and durability section again, which saves to the model's one
/// software version behind the scenes (made when the model has none). The version pages are closed.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class SoftwareVersionsHiddenModelPageTests(MongoFixture mongo)
{
    private const string Efficiency = "v.initialRoundTripEnergyEfficiency";

    [Fact]
    public async Task TheModelPage_ShouldHaveNoVersionsList_AndThePerformanceSectionWithTheVersionsValues_WhenHidden()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var version = (await rig.Store.GetAsync<SoftwareVersion>(DppTestSeed.VersionId))!;

        var page = (await Pages(rig).FamilyAsync("family-test", "model-test"))!;

        Assert.False(page.ShowsSoftwareVersions);
        Assert.Empty(page.SoftwareVersions);
        var section = Assert.Single(page.ModelEditor!.Sections, section => section.Title == "Performance and durability");
        Assert.Equal(RecordEditor.AttributesOf(TargetKind.Version).Count, section.Fields.Count);
        Assert.All(section.Fields, field => Assert.Equal(version.Values.ContainsKey(field.Attribute.Property), field.HasValue));
        Assert.Equal("Fades and expected lifetime are starting values; each battery re-states them when its status changes.", section.Note);
        var chip = Assert.Single(page.Models);
        Assert.Equal(RecordEditor.AttributesOf(TargetKind.Model).Count + RecordEditor.AttributesOf(TargetKind.Version).Count, chip.Total);
        Assert.Equal(page.ModelEditor.Filled, chip.Filled);
    }

    [Fact]
    public async Task TheModelPage_ShouldStayAsSv1BuiltIt_WhenShown()
    {
        var rig = await PublicationTesting.RigAsync(mongo);

        var page = (await Pages(rig, SoftwareVersionsSwitch.On).FamilyAsync("family-test", "model-test"))!;

        Assert.True(page.ShowsSoftwareVersions);
        Assert.Single(page.SoftwareVersions);
        Assert.DoesNotContain(page.ModelEditor!.Sections, section => section.Title == "Performance and durability");
    }

    [Fact]
    public async Task APerformanceValueSaved_ShouldGoToTheModelsVersion_WhenHidden()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var form = await ShownFormAsync(rig, "model-test");
        form[Efficiency] = "91";
        var controller = Controller(rig, form);

        var result = Assert.IsType<RedirectResult>(await controller.SaveModel("model-test", confirmed: false, CancellationToken.None));

        Assert.Equal("/admin/families/family-test?model=model-test&section=values#editor", result.Url);
        Assert.Equal("1 value saved.", controller.TempData[ProductDataController.EditorStatusKey]);
        var version = (await rig.Store.GetAsync<SoftwareVersion>(DppTestSeed.VersionId))!;
        Assert.Equal("91", version.Values["initialRoundTripEnergyEfficiency"].Value!["percentageValue"]!.ToJsonString());
        Assert.DoesNotContain((await rig.Store.GetAsync<BatteryModel>("model-test"))!.Values.Keys, RecordEditor.IsVersionProperty);
    }

    [Fact]
    public async Task AModelWithoutAVersion_ShouldGetOneWhenAPerformanceValueIsSaved_WithoutAnAuditLineNamingIt()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var modelId = (await Pages(rig).CreateModelAsync(Who, "family-test", "C7M-9"))!;
        Assert.Empty(await rig.Store.ListSoftwareVersionsAsync(modelId));
        var form = await ShownFormAsync(rig, modelId);
        form[Efficiency] = "91";
        form["name"] = "C7M-9";

        Assert.IsType<RedirectResult>(await Controller(rig, form).SaveModel(modelId, confirmed: false, CancellationToken.None));

        var version = Assert.Single(await rig.Store.ListSoftwareVersionsAsync(modelId));
        Assert.Equal((SoftwareVersionStep.IdFor(modelId), SoftwareVersionStep.Number), (version.Id, version.Number));
        Assert.True(version.Values.ContainsKey("initialRoundTripEnergyEfficiency"));
        var audit = await rig.Context.Database!.GetCollection<BsonDocument>("applicationAuditEvents").Find(FilterDefinition<BsonDocument>.Empty).ToListAsync();
        Assert.DoesNotContain(audit, entry => entry.GetValue("message", string.Empty).ToString()!.Contains("Software version", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AModelAndAPerformanceChange_ShouldBeAskedOnce_AndGiveThePublishedBatteryOneNewVersion()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var form = await ShownFormAsync(rig, "model-test");
        form["v.batteryMass"] = "520";
        form[Efficiency] = "91";

        var asked = Assert.IsType<ViewResult>(await Controller(rig, form).SaveModel("model-test", confirmed: false, CancellationToken.None));
        Assert.Single(Assert.IsType<FamilyPage>(asked.Model).ModelEditor!.Confirm);
        Assert.Equal(1, (await rig.Store.GetActiveVersionAsync(rig.PackId))!.Number);
        Assert.False((await rig.Store.GetAsync<SoftwareVersion>(DppTestSeed.VersionId))!.Values["initialRoundTripEnergyEfficiency"].Value!["percentageValue"]!.ToJsonString() == "91");

        var controller = Controller(rig, form);
        Assert.IsType<RedirectResult>(await controller.SaveModel("model-test", confirmed: true, CancellationToken.None));

        Assert.Equal(2, (await rig.Store.GetActiveVersionAsync(rig.PackId))!.Number);
        Assert.Equal("2 values saved. 1 passport got a new version.", controller.TempData[ProductDataController.EditorStatusKey]);
        Assert.Equal("91", (await rig.Store.GetAsync<SoftwareVersion>(DppTestSeed.VersionId))!.Values["initialRoundTripEnergyEfficiency"].Value!["percentageValue"]!.ToJsonString());
    }

    [Fact]
    public async Task ARefusedPerformanceValue_ShouldShowTheModelPageAgainWithWhatWasTyped()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var form = await ShownFormAsync(rig, "model-test");
        form[Efficiency] = "120";
        var controller = Controller(rig, form);

        var view = Assert.IsType<ViewResult>(await controller.SaveModel("model-test", confirmed: false, CancellationToken.None));

        Assert.Equal("Family", view.ViewName);
        var field = Assert.IsType<FamilyPage>(view.Model).ModelEditor!.Sections.SelectMany(section => section.Fields).Single(f => f.Attribute.Number == 71);
        Assert.NotNull(field.Refusal);
        Assert.Equal("120", field.Text(Efficiency));
        Assert.Contains("1 value not saved", (string)controller.ViewData[ProductDataController.EditorErrorKey]!);
    }

    [Fact]
    public async Task TheVersionPagesAndAddVersion_ShouldBeClosed_WhenHidden()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var controller = Controller(rig, new Dictionary<string, string> { [Efficiency] = "91" });

        Assert.IsType<NotFoundResult>(await controller.SoftwareVersion(DppTestSeed.VersionId, CancellationToken.None));
        Assert.IsType<NotFoundResult>(await controller.SaveSoftwareVersion(DppTestSeed.VersionId, confirmed: true, CancellationToken.None));
        Assert.IsType<NotFoundResult>(await controller.RemoveSoftwareVersion(DppTestSeed.VersionId, CancellationToken.None));
        Assert.IsType<NotFoundResult>(await controller.AddSoftwareVersion("model-test", "01.33.00", CancellationToken.None));
        Assert.Single(await rig.Store.ListSoftwareVersionsAsync("model-test"));
        Assert.IsType<ViewResult>(await Controller(rig, position: SoftwareVersionsSwitch.On).SoftwareVersion(DppTestSeed.VersionId, CancellationToken.None));
    }

    /// <summary>The model's editor as the page shows it with the versions hidden: its own fields and its version's.</summary>
    internal static async Task<Dictionary<string, string>> ShownFormAsync(PublicationRig rig, string modelId)
    {
        var model = (await rig.Store.GetAsync<BatteryModel>(modelId))!;
        var form = PageTesting.ShownForm(TargetKind.Model, model.Values);
        var version = (await rig.Store.ListSoftwareVersionsAsync(modelId)).FirstOrDefault();
        foreach (var (name, text) in PageTesting.ShownForm(TargetKind.Version, version?.Values ?? []))
        {
            form[name] = text;
        }

        form["name"] = model.Name;
        return form;
    }
}
