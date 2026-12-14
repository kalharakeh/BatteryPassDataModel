using System.Text.Json.Nodes;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Identifiers;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Demo;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Decision 139 (package G3): on the family page every save, upload, removal and addition comes back to its own
/// section (?section=), with its message there, also when it is refused; a save that asks first still asks.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class FamilyPageRedirectTests(MongoFixture mongo)
{
    private const string Who = "team@example.com";
    private const string Family = "/admin/families/family-test?section=family";
    private const string Models = "/admin/families/family-test?section=models";
    private const string Values = "/admin/families/family-test?model=model-test&section=values#editor";
    private const string Questions = "/admin/families/family-test?model=model-test&section=questions";
    private const string Modules = "/admin/families/family-test?model=model-test&section=modules";
    private const string Versions = "/admin/families/family-test?model=model-test&section=versions";
    private const string Batches = "/admin/families/family-test?model=model-test&section=batches";

    private static FormFile Upload(byte[] bytes, string name) => new(new MemoryStream(bytes), 0, bytes.Length, "file", name);

    private static string Url(IActionResult result) => Assert.IsType<RedirectResult>(result).Url;

    [Fact]
    public async Task TheFamilysForms_ShouldReturnToFamily()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await PageTesting.Pages(rig).CreateFamilyAsync(Who, "Other family");

        var renamed = PageTesting.Controller(rig);
        Assert.Equal(Family, Url(await renamed.RenameFamily("family-test", "Renamed family", CancellationToken.None)));
        Assert.Equal("Name saved.", renamed.TempData[ProductDataController.StatusKey]);

        var taken = PageTesting.Controller(rig);
        Assert.Equal(Family, Url(await taken.RenameFamily("family-test", "Other family", CancellationToken.None)));
        Assert.StartsWith("The name wasn't changed", (string)taken.TempData[ProductDataController.ErrorKey]!, StringComparison.Ordinal);

        var picture = PageTesting.Controller(rig);
        Assert.Equal(Family, Url(await picture.UploadFamilyPicture("family-test", null, CancellationToken.None)));
        Assert.Equal("Choose a PNG or JPEG picture first.", picture.TempData[ProductDataController.ErrorKey]);

        var saved = PageTesting.Controller(rig);
        Assert.Equal(Family, Url(await saved.UploadFamilyPicture("family-test", Upload(DocumentTesting.Png(), "family.png"), CancellationToken.None)));
        Assert.Equal("Picture saved.", saved.TempData[ProductDataController.StatusKey]);

        var removal = PageTesting.Controller(rig);
        Assert.Equal(Family, Url(await removal.RemoveFamily("family-test", CancellationToken.None))); // it has models
        Assert.StartsWith("The battery family wasn't removed", (string)removal.TempData[ProductDataController.ErrorKey]!, StringComparison.Ordinal);

        var copy = PageTesting.Controller(rig);
        Assert.Equal(Family, Url(await copy.CopyFamilyAsReal("family-test", "Copy", CancellationToken.None))); // not demo data
        Assert.NotNull(copy.TempData[ProductDataController.ErrorKey]);
    }

    [Fact]
    public async Task AddingAndRemovingAModel_ShouldReturnToModels_OrToTheNewModelsValues()
    {
        var rig = await PublicationTesting.RigAsync(mongo);

        var unnamed = PageTesting.Controller(rig);
        Assert.Equal(Models, Url(await unnamed.CreateModel("family-test", " ", null, CancellationToken.None)));
        Assert.Equal("Give the new battery model a name.", unnamed.TempData[ProductDataController.ErrorKey]);

        var taken = PageTesting.Controller(rig);
        Assert.Equal(Models, Url(await taken.CreateModel("family-test", "EXB-NMC-100", null, CancellationToken.None)));
        Assert.StartsWith("The battery model wasn't added", (string)taken.TempData[ProductDataController.ErrorKey]!, StringComparison.Ordinal);

        var added = PageTesting.Controller(rig);
        var url = Url(await added.CreateModel("family-test", "EXB-NMC-200", null, CancellationToken.None));
        var newId = (await rig.Store.ListModelsAsync("family-test")).Single(model => model.Name == "EXB-NMC-200").Id;
        Assert.Equal($"/admin/families/family-test?model={newId}&section=values#editor", url);
        Assert.Equal("Battery model added. Fill in its passport values below.", added.TempData[ProductDataController.EditorStatusKey]);

        var refused = PageTesting.Controller(rig);
        Assert.Equal(Values, Url(await refused.RemoveModel("model-test", CancellationToken.None))); // it has a batch
        Assert.StartsWith("The battery model wasn't removed", (string)refused.TempData[ProductDataController.EditorErrorKey]!, StringComparison.Ordinal);

        var removed = PageTesting.Controller(rig);
        Assert.Equal(Models, Url(await removed.RemoveModel(newId, CancellationToken.None)));
        Assert.Equal("Battery model EXB-NMC-200 removed.", removed.TempData[ProductDataController.StatusKey]);
    }

    [Fact]
    public async Task SavingTheModelsValues_ShouldReturnToPassportValues()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var form = PageTesting.ShownForm(TargetKind.Model, (await rig.Store.GetAsync<BatteryModel>("model-test"))!.Values);
        form["v.batteryMass"] = "520";
        var controller = PageTesting.Controller(rig, form);

        Assert.Equal(Values, Url(await controller.SaveModel("model-test", confirmed: false, CancellationToken.None)));
        Assert.Equal("1 value saved.", controller.TempData[ProductDataController.EditorStatusKey]);

        var nothing = PageTesting.Controller(rig, PageTesting.ShownForm(TargetKind.Model, (await rig.Store.GetAsync<BatteryModel>("model-test"))!.Values));
        Assert.Equal(Values, Url(await nothing.SaveModel("model-test", confirmed: false, CancellationToken.None)));
        Assert.Equal("Nothing changed.", nothing.TempData[ProductDataController.EditorInfoKey]);
    }

    [Fact]
    public async Task ARefusedValue_ShouldShowThePageAgainAtPassportValues()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var form = PageTesting.ShownForm(TargetKind.Model, (await rig.Store.GetAsync<BatteryModel>("model-test"))!.Values);
        form["v.batteryMass"] = "heavy";
        var controller = PageTesting.Controller(rig, form);

        var view = Assert.IsType<ViewResult>(await controller.SaveModel("model-test", confirmed: false, CancellationToken.None));

        Assert.Equal("Family", view.ViewName);
        Assert.Equal(FamilySections.Values, controller.ViewData[FamilySections.SectionKey]);
        Assert.Contains("not saved", (string)controller.ViewData[ProductDataController.EditorErrorKey]!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASaveThatAsksFirst_ShouldAskAtPassportValues_ThenPublish()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var form = PageTesting.ShownForm(TargetKind.Model, (await rig.Store.GetAsync<BatteryModel>("model-test"))!.Values);
        form["v.batteryMass"] = "521";

        var asking = PageTesting.Controller(rig, form);
        var asked = Assert.IsType<ViewResult>(await asking.SaveModel("model-test", confirmed: false, CancellationToken.None));
        Assert.NotEmpty(Assert.IsType<FamilyPage>(asked.Model).ModelEditor!.Confirm);
        Assert.Equal(FamilySections.Values, asking.ViewData[FamilySections.SectionKey]);
        Assert.Equal(1, (await rig.Store.GetActiveVersionAsync(rig.PackId))?.Number);

        var confirmed = PageTesting.Controller(rig, form);
        Assert.Equal(Values, Url(await confirmed.SaveModel("model-test", confirmed: true, CancellationToken.None)));
        Assert.Equal(2, (await rig.Store.GetActiveVersionAsync(rig.PackId))?.Number);
    }

    [Fact]
    public async Task AModelsUpload_ShouldReturnToPassportValues_AlsoWithoutAFile()
    {
        var rig = await PublicationTesting.RigAsync(mongo);

        var empty = PageTesting.Controller(rig);
        Assert.Equal(Values, Url(await empty.UploadModelDocument("model-test", "dismantlingInformation", null, null, null, confirmed: false, CancellationToken.None)));
        Assert.Equal("Choose a file first.", empty.TempData[ProductDataController.EditorErrorKey]);

        var uploaded = PageTesting.Controller(rig);
        Assert.Equal(Values, Url(await uploaded.UploadModelDocument("model-test", "dismantlingInformation", Upload(DocumentTesting.Pdf("manual"), "manual.pdf"), null, null, confirmed: false, CancellationToken.None)));
        Assert.Equal("manual.pdf uploaded.", uploaded.TempData[ProductDataController.EditorStatusKey]);
    }

    [Fact]
    public async Task CopyingADemoFamilyAsReal_ShouldOpenTheCopysFamilySection()
    {
        var rig = await DemoRig.StartAsync(mongo, dunsIds: true);
        await rig.Demo.SeedAsync(DemoRig.Who);
        var compact = (await rig.Store.ListAsync<BatteryFamily>()).Single(family => family.Name == "Compact").Id;
        var http = new DefaultHttpContext { User = TestAccounts.SignedIn(rig.Services.GetRequiredService<MongoContext>(), DemoRig.Who, AccessControlService.RoleAdmin) };
        var controller = new ProductDataController(rig.Services.GetRequiredService<ProductDataPages>(), rig.Services.GetRequiredService<RecordEditor>(), rig.Store, rig.Services.GetRequiredService<DocumentService>())
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new TempDataDictionary(http, new NoTempDataKept()),
        };

        var url = Url(await controller.CopyFamilyAsReal(compact, "Compact S", CancellationToken.None));

        var copy = (await rig.Store.ListAsync<BatteryFamily>()).Single(family => family.Name == "Compact S").Id;
        Assert.Equal($"/admin/families/{copy}?section=family", url);
        Assert.StartsWith("Real product data made", (string)controller.TempData[ProductDataController.StatusKey]!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AModelsUploadThatWouldPublish_ShouldBeRefusedAtPassportValues_UntilTicked()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);

        var refused = PageTesting.Controller(rig);
        Assert.Equal(Values, Url(await refused.UploadModelDocument("model-test", "dismantlingInformation", Upload(DocumentTesting.Pdf("manual"), "manual.pdf"), null, null, confirmed: false, CancellationToken.None)));
        Assert.Contains("would publish new versions of 1 passport", (string)refused.TempData[ProductDataController.EditorErrorKey]!, StringComparison.Ordinal);

        var ticked = PageTesting.Controller(rig);
        Assert.Equal(Values, Url(await ticked.UploadModelDocument("model-test", "dismantlingInformation", Upload(DocumentTesting.Pdf("manual"), "manual.pdf"), null, null, confirmed: true, CancellationToken.None)));
        Assert.StartsWith("manual.pdf uploaded.", (string)ticked.TempData[ProductDataController.EditorStatusKey]!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnswersThatAskFirst_OrChangeNothing_ShouldReturnToThreeQuestions()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await rig.Store.SetModelAnswersAsync("model-test", false, true, true);
        await rig.Pipeline.SaveAsync(PublicationTesting.Team, new ChangeSet(TargetKind.Pack, rig.PackId, new Dictionary<string, JsonNode?>(), "form", Removals: ["warrantyPeriod"]));
        Assert.Null((await rig.Publication.PublishAsync(PublicationTesting.Team, rig.PackId)).Problem);

        var asking = PageTesting.Controller(rig);
        Assert.Equal(Questions, Url(await asking.SetAnswers("model-test", "yes", "yes", "yes", confirmed: false, CancellationToken.None)));
        Assert.Equal("model-test|warranty=yes|cycling=yes|cadmiumOrLead=yes", asking.TempData[ProductDataController.PendingAnswersKey]);

        var nothing = PageTesting.Controller(rig);
        Assert.Equal(Questions, Url(await nothing.SetAnswers("model-test", "no", "yes", "yes", confirmed: false, CancellationToken.None)));
        Assert.Equal("Nothing changed.", nothing.TempData[ProductDataController.InfoKey]);
    }

    [Fact]
    public async Task TheThreeQuestions_ShouldReturnToThreeQuestions()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await rig.Store.SetModelAnswersAsync("model-test", null, null, null);
        var controller = PageTesting.Controller(rig);

        Assert.Equal(Questions, Url(await controller.SetAnswers("model-test", "yes", "no", "no", confirmed: false, CancellationToken.None)));
        Assert.NotNull(controller.TempData[ProductDataController.StatusKey]);
    }

    [Fact]
    public async Task ThePictureAndModulesForms_ShouldReturnToPictureAndModules()
    {
        var rig = await PublicationTesting.RigAsync(mongo);

        var noPicture = PageTesting.Controller(rig);
        Assert.Equal(Modules, Url(await noPicture.UploadModelPicture("model-test", null, CancellationToken.None)));
        Assert.Equal("The picture was not saved: choose a PNG or JPEG picture first.", noPicture.TempData[ProductDataController.ErrorKey]);

        var picture = PageTesting.Controller(rig);
        Assert.Equal(Modules, Url(await picture.UploadModelPicture("model-test", Upload(DocumentTesting.Png(), "model.png"), CancellationToken.None)));
        Assert.Equal(Modules, Url(await PageTesting.Controller(rig).RemoveModelPicture("model-test", CancellationToken.None)));

        var description = PageTesting.Controller(rig);
        Assert.Equal(Modules, Url(await description.SetModuleDescription("model-test", "8 modules", CancellationToken.None)));
        Assert.NotNull(description.TempData[ProductDataController.StatusKey]);

        var tooLong = PageTesting.Controller(rig);
        Assert.Equal(Modules, Url(await tooLong.SetModuleDescription("model-test", new string('x', ModuleList.MaxDescriptionLength + 1), CancellationToken.None)));
        Assert.StartsWith("The module description wasn't saved", (string)tooLong.TempData[ProductDataController.ErrorKey]!, StringComparison.Ordinal);

        var format = PageTesting.Controller(rig);
        Assert.Equal(Modules, Url(await format.SetSerialFormat("model-test", "no spaces allowed", confirmed: false, new TestIdentifierScheme(), CancellationToken.None)));
        Assert.StartsWith("The serial number format wasn't saved", (string)format.TempData[ProductDataController.ErrorKey]!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheBatchesAndVersions_ShouldReturnToTheirSections()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var pages = PageTesting.Pages(rig);

        var noSite = PageTesting.Controller(rig);
        Assert.Equal(Batches, Url(await noSite.CreateBatch("model-test", 2027, null, null, CancellationToken.None)));
        Assert.StartsWith("The batch was not added", (string)noSite.TempData[ProductDataController.ErrorKey]!, StringComparison.Ordinal);

        var added = await pages.AddBatchAsync(Who, "model-test", 2030, "site-test", null);
        var removed = PageTesting.Controller(rig);
        Assert.Equal(Batches, Url(await removed.RemoveBatch(added.BatchId!, CancellationToken.None)));
        Assert.NotNull(removed.TempData[ProductDataController.StatusKey]);

        var version = PageTesting.Controller(rig);
        Assert.Equal(Versions, Url(await version.AddSoftwareVersion("model-test", "09.99.01", CancellationToken.None)));
        Assert.StartsWith("Software version 09.99.01 added", (string)version.TempData[ProductDataController.StatusKey]!, StringComparison.Ordinal);

        var unnamed = PageTesting.Controller(rig);
        Assert.Equal(Versions, Url(await unnamed.AddSoftwareVersion("model-test", " ", CancellationToken.None)));
        Assert.NotNull(unnamed.TempData[ProductDataController.ErrorKey]);

        var newVersion = (await rig.Store.ListAsync<SoftwareVersion>()).Single(item => item.Number == "09.99.01");
        Assert.Equal(Versions, Url(await PageTesting.Controller(rig).RemoveSoftwareVersion(newVersion.Id, CancellationToken.None)));
    }
}
