using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Decision 139 (package G3): the family page has the battery page's side menu, in two groups, "Family" and
/// "Model ‹name›", each entry saying where it stands; one section at a time; a family opened without a model opens at
/// Models, with a model at its passport values.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class FamilySectionsTests(MongoFixture mongo)
{
    private const string Who = "team@example.com";

    [Fact]
    public async Task TheMenu_ShouldGroupTheFamilyThenTheModel_WithEachEntrysState()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await rig.Store.SetModelAnswersAsync("model-test", true, false, false);
        var page = (await PageTesting.Pages(rig).FamilyAsync("family-test", "model-test"))!;

        var groups = FamilySections.Groups(page);

        Assert.Equal(["Family", "Model EXB-NMC-100"], groups.Select(group => group.Title));
        Assert.Equal(["family", "models"], groups[0].Sections.Select(section => section.Id));
        Assert.Equal(["Family", "Models"], groups[0].Sections.Select(section => section.Title));
        Assert.Equal(["values", "questions", "modules", "versions", "batches"], groups[1].Sections.Select(section => section.Id));
        Assert.Equal(["Passport values", "Three questions", "Picture and modules", "Software versions", "Batches"], groups[1].Sections.Select(section => section.Title));

        var entries = groups.SelectMany(group => group.Sections).ToDictionary(section => section.Id);
        Assert.Equal("Name and picture", entries["family"].Hint);
        Assert.Equal(1, entries["models"].Count);
        Assert.Equal("Choose or add a model", entries["models"].Hint);
        Assert.Equal($"{page.ModelEditor!.Filled} of {page.ModelEditor.Total} filled", entries["values"].Hint);
        Assert.Equal("Answered", entries["questions"].Hint);
        Assert.Equal("No picture yet", entries["modules"].Hint);
        Assert.Equal("1 version", entries["versions"].Hint);
        Assert.Equal("1 batch", entries["batches"].Hint);
        Assert.All(entries.Values, entry => Assert.False(string.IsNullOrEmpty(entry.Icon)));
    }

    [Fact]
    public async Task TheMenu_ShouldSayWhatIsNotDoneYet()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await rig.Store.SetModelAnswersAsync("model-test", null, null, null);
        await rig.Store.SetFamilyPictureAsync("family-test", "file-1", "image/png");
        var pages = PageTesting.Pages(rig);
        var second = await pages.CreateModelAsync(Who, "family-test", "EXB-NMC-200");
        var page = (await pages.FamilyAsync("family-test", second))!;

        var entries = FamilySections.Groups(page).SelectMany(group => group.Sections).ToDictionary(section => section.Id);

        Assert.Equal(2, entries["models"].Count);
        Assert.Equal("Not answered yet", entries["questions"].Hint);
        Assert.Equal("The family's picture", entries["modules"].Hint);
        Assert.Equal("No versions yet", entries["versions"].Hint);
        Assert.Equal("No batches yet", entries["batches"].Hint);

        await rig.Store.SetModelPictureAsync(second!, "file-2", "image/png");
        var withPicture = FamilySections.Groups((await pages.FamilyAsync("family-test", second))!);
        Assert.Equal("Its own picture", withPicture[1].Sections.Single(section => section.Id == "modules").Hint);
    }

    [Fact]
    public async Task TheMenu_ShouldHaveNoSoftwareVersions_WhileTheyAreHidden()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var page = (await SoftwareVersionsHiddenTesting.Pages(rig).FamilyAsync("family-test", "model-test"))!;

        Assert.Equal(["values", "questions", "modules", "batches"], FamilySections.Groups(page)[1].Sections.Select(section => section.Id));
    }

    [Fact]
    public async Task AFamilyWithoutModels_ShouldHaveOnlyTheFamilyGroup_AndOpenAtModels()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var pages = PageTesting.Pages(rig);
        var familyId = await pages.CreateFamilyAsync(Who, "Empty family");
        var page = (await pages.FamilyAsync(familyId, null))!;

        var nav = FamilySections.Nav(page, asked: null, modelAsked: null, editorMessage: false);

        Assert.Equal(["Family"], nav.Groups.Select(group => group.Title));
        Assert.Equal(0, nav.Sections.Single(section => section.Id == "models").Count);
        Assert.Equal("models", nav.Chosen);
        Assert.Null(nav.ModelId);
        Assert.Empty(nav.OtherModels);
        Assert.Equal($"/admin/families/{familyId}?section=family", nav.Href("family"));

        // A model section asked for of a family without models opens Models.
        Assert.Equal("models", FamilySections.Nav(page, "values", null, editorMessage: true).Chosen);
    }

    [Theory]
    [InlineData(null, null, false, "models")] // a family opened without a model
    [InlineData(null, "model-test", false, "values")] // a model chosen
    [InlineData(null, "no-such-model", false, "models")] // an unknown model shows the first, at Models
    [InlineData("values", "no-such-model", true, "models")] // also when a model section is asked for
    [InlineData("family", "no-such-model", false, "family")]
    [InlineData(null, null, true, "values")] // the editor's message after a save
    [InlineData("questions", null, false, "questions")]
    [InlineData("batches", "model-test", false, "batches")]
    [InlineData("family", "model-test", true, "family")]
    [InlineData("nonsense", "model-test", false, "values")]
    [InlineData("nonsense", null, false, "models")]
    public async Task TheOpenSection_ShouldBeTheOneAskedFor_ElseTheValuesOfAChosenModel_ElseModels(string? asked, string? model, bool editorMessage, string expected)
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var page = (await PageTesting.Pages(rig).FamilyAsync("family-test", model))!;

        Assert.Equal(expected, FamilySections.Nav(page, asked, model, editorMessage).Chosen);
    }

    [Fact]
    public async Task EachEntry_ShouldBeALinkToItsSection_ForTheModelShown_AndOtherModelsLinked()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var pages = PageTesting.Pages(rig);
        var second = await pages.CreateModelAsync(Who, "family-test", "EXB-NMC-200");
        var page = (await pages.FamilyAsync("family-test", "model-test"))!;

        var nav = FamilySections.Nav(page, null, "model-test", false);

        Assert.Equal("/admin/families/family-test?model=model-test&section=questions", nav.Href("questions"));
        Assert.Equal("/admin/families/family-test?model=model-test&section=family", nav.Href("family"));
        Assert.Equal("/admin/families/family-test", nav.PageHref);
        var other = Assert.Single(nav.OtherModels);
        Assert.Equal("EXB-NMC-200", other.Name);
        Assert.Equal($"/admin/families/family-test?model={second}", other.Href);
    }

    [Fact]
    public void Href_ShouldEscapeTheIds()
    {
        Assert.Equal("/admin/families/a%20b?model=c%26d&section=values", FamilySections.Href("a b", "c&d", "values"));
        Assert.Equal("/admin/families/a%20b?section=models", FamilySections.Href("a b", null, "models"));
    }
}
