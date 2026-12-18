using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Decision 138, point 5 (package CL): a value "Copy as real product data" brought from the demo (decision 70) is marked
/// "Demo value" at its own field on the editing pages, and a copied demo file "Demo file", until someone changes it. The
/// marks come from the same rule as the list "Still the demo's example values" above the editor.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class DemoValueMarkerTests(MongoFixture mongo)
{
    private const string Report = "resultsOfTestReportsProvingCompliance";

    private static IEnumerable<EditorField> Fields(RecordEditorView view) => view.Sections.SelectMany(section => section.Fields);

    private static string Label(EditorField field) => $"{field.Attribute.Label} {field.Attribute.Name}";

    /// <summary>An operator value held as plain text, for the test to change.</summary>
    private static async Task<string> TextPropertyAsync(PublicationRig rig)
    {
        var item = (await rig.Store.GetAsync<EconomicOperator>("operator-test"))!;
        var shown = Fields((await PageTesting.Pages(rig).SitesAndOperatorsAsync(null, item.Id)).Editor!).Select(field => field.Attribute.Property).ToHashSet(StringComparer.Ordinal);
        return item.Values.First(pair => shown.Contains(pair.Key) && pair.Value.Value is JsonValue text && text.TryGetValue<string>(out _)).Key;
    }

    private static Task SetAsync<T>(PublicationRig rig, string id, string property, string text)
        where T : class, IDppRecord =>
        rig.Store.SetValuesAsync<T>(id, new Dictionary<string, AttributeValue>
        {
            [property] = new() { Value = JsonValue.Create(text), GeneratedAtUtc = rig.Clock.GetUtcNow().UtcDateTime, Source = "form", Who = "team@example.com" },
        });

    private static async Task<RecordEditorView> OperatorEditorAsync(PublicationRig rig) =>
        (await PageTesting.Pages(rig).SitesAndOperatorsAsync(null, "operator-test")).Editor!;

    [Fact]
    public async Task EachDemoValue_ShouldBeMarkedAtItsField_AsTheListNamesIt()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var property = await TextPropertyAsync(rig);
        await SetAsync<EconomicOperator>(rig, "operator-test", property, "Example Operator (demo)");

        var page = await PageTesting.Pages(rig).SitesAndOperatorsAsync(null, "operator-test");

        var marked = Fields(page.Editor!).Where(field => field.DemoMarker is not null).ToArray();
        var field = Assert.Single(marked);
        Assert.Equal((property, ExampleValues.DemoValueWords), (field.Attribute.Property, field.DemoMarker));
        Assert.Equal(page.Examples.SelectMany(group => group.Items).Select(item => item.Label), marked.Select(Label));
    }

    [Fact]
    public async Task TheMarker_ShouldGo_OnceSomeoneChangesTheValue()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var property = await TextPropertyAsync(rig);
        await SetAsync<EconomicOperator>(rig, "operator-test", property, "Example Operator (demo)");

        await SetAsync<EconomicOperator>(rig, "operator-test", property, "Northvolt Plant Services");

        Assert.All(Fields(await OperatorEditorAsync(rig)), field => Assert.Null(field.DemoMarker));
    }

    [Fact]
    public async Task DemoDataItself_ShouldCarryNoMarker()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var property = await TextPropertyAsync(rig);
        await SetAsync<EconomicOperator>(rig, "operator-test", property, "Example Operator (demo)");
        await rig.Context.Database!.GetCollection<EconomicOperator>(DppStore.Operators).UpdateOneAsync(
            item => item.Id == "operator-test",
            Builders<EconomicOperator>.Update.Set(item => item.IsDemo, true));

        Assert.All(Fields(await OperatorEditorAsync(rig)), field => Assert.Null(field.DemoMarker));
    }

    [Fact]
    public async Task ACopiedDemoFile_ShouldBeMarkedAsADemoFile_OnTheBatchPage()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var document = (await PageTesting.Documents(rig).UploadAsync(PublicationTesting.Team, TargetKind.Batch, "batch-test-2026", Report, new DocumentUpload("tests.pdf", DocumentTesting.Pdf("tests"), "Tests", "en-GB"))).Document!;
        await rig.Context.Database!.GetCollection<ProductionBatch>(DppStore.Batches).UpdateOneAsync(
            batch => batch.Id == "batch-test-2026",
            Builders<ProductionBatch>.Update.Set(batch => batch.ExampleDocumentIds, [document.Id]));

        var page = (await PageTesting.Pages(rig).BatchAsync("batch-test-2026"))!;

        var field = Assert.Single(Fields(page.Editor), field => field.DemoMarker is not null);
        Assert.Equal((Report, ExampleValues.DemoFileWords), (field.Attribute.Property, field.DemoMarker));
        Assert.Equal(page.Examples.SelectMany(group => group.Items).Select(item => item.Label), [Label(field)]);
    }

    [Fact]
    public void TheEditorField_ShouldShowTheMarkerBesideTheValuesName()
    {
        var markup = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "ProductData", "_EditorField.cshtml"));

        Assert.Contains("field.DemoMarker is { } demo", markup, StringComparison.Ordinal);
        Assert.Contains("data-demo-value", markup, StringComparison.Ordinal);
    }
}
