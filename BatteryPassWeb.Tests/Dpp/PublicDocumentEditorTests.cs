using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Forms;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Decision 101 (package D5, item 2): on a model's and a batch's page, a public document field offers "Upload a file"
/// beside its web link, the same upload the restricted documents have; after an upload it shows the file's name and a
/// link that downloads it.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class PublicDocumentEditorTests(MongoFixture mongo)
{
    private const string ModelId = "model-test";
    private const string BatchId = "batch-test-2026";

    private static string View(string name) => File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "ProductData", name));

    [Theory]
    [InlineData(TargetKind.Model, new[] { 23, 24, 38, 45, 46, 47, 48, 54, 55, 56 })]
    [InlineData(TargetKind.Batch, new[] { 25, 28, 29 })]
    public async Task EveryDocumentFieldOfAModelOrBatch_ShouldTakeAFile(TargetKind kind, int[] numbers)
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var id = kind == TargetKind.Model ? ModelId : BatchId;
        var stored = kind == TargetKind.Model ? (await rig.Store.GetAsync<BatteryModel>(id))!.Values : (await rig.Store.GetAsync<ProductionBatch>(id))!.Values;

        var fields = (await PageTesting.Editor(rig).SectionsAsync(kind, id, stored, DppTestSeed.Answers)).SelectMany(section => section.Fields).ToArray();

        Assert.Equal(numbers, fields.Where(field => field.TakesAFile).Select(field => field.Attribute.Number).Order());
        Assert.All(fields.Where(field => field.TakesAFile && field.Form.Kind == FormKind.Link), field => Assert.Null(field.Document)); // the seed's values are web links
    }

    /// <summary>The section notes no longer say public documents are only links.</summary>
    [Fact]
    public async Task TheSectionNotes_ShouldSayAPublicDocumentMayBeALinkOrAFile()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var stored = (await rig.Store.GetAsync<BatteryModel>(ModelId))!.Values;

        var notes = (await PageTesting.Editor(rig).SectionsAsync(TargetKind.Model, ModelId, stored, DppTestSeed.Answers)).ToDictionary(section => section.Id, section => section.Note);

        Assert.Equal("Public documents are a link to your website or a file you upload here; test reports are uploaded and shown only to authorities.", notes["section-symbolsLabelsAndDocumentationOfConformity"]);
        Assert.StartsWith("A link to your supply chain due diligence report, or the report as a file.", notes["section-supplyChainDueDiligence"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task APublicFieldWithAnUploadedFile_ShouldShowThatFile_AndAWebLinkNone()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var documents = PageTesting.Documents(rig);
        var older = (await documents.UploadAsync(PublicationTesting.Team, TargetKind.Batch, BatchId, "euDeclarationOfConformity", new DocumentUpload("declaration-1.pdf", DocumentTesting.Pdf("1")))).Document!;
        var uploaded = (await documents.UploadAsync(PublicationTesting.Team, TargetKind.Batch, BatchId, "euDeclarationOfConformity", new DocumentUpload("declaration-2.pdf", DocumentTesting.Pdf("2")))).Document!;
        var stored = (await rig.Store.GetAsync<ProductionBatch>(BatchId))!.Values;

        var fields = (await PageTesting.Editor(rig).SectionsAsync(TargetKind.Batch, BatchId, stored, DppTestSeed.Answers)).SelectMany(section => section.Fields).ToDictionary(field => field.Attribute.Property);

        var declaration = fields["euDeclarationOfConformity"];
        Assert.Equal(FormKind.Link, declaration.Form.Kind); // the web link's inputs stay
        Assert.Equal(uploaded.Id, declaration.Document?.Id); // the file the value links, not merely the newest
        Assert.NotEqual(older.Id, declaration.Document?.Id);
        Assert.Equal(DocumentTesting.Links.DocumentUrl(uploaded.Id), declaration.Texts.Values.Single(text => text.StartsWith("https://", StringComparison.Ordinal)));
        Assert.Null(fields["carbonFootprintLabel"].Document);
    }

    [Fact]
    public async Task AWebLinkElsewhereNamingADocumentAddress_ShouldNotCountAsTheRecordsFile()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var other = (await PageTesting.Documents(rig).UploadAsync(PublicationTesting.Team, TargetKind.Model, ModelId, "informationOfDueDiligenceReport", new DocumentUpload("report.pdf", DocumentTesting.Pdf()))).Document!;
        var stored = new Dictionary<string, AttributeValue>((await rig.Store.GetAsync<ProductionBatch>(BatchId))!.Values)
        {
            ["euDeclarationOfConformity"] = new()
            {
                Value = System.Text.Json.Nodes.JsonNode.Parse($$"""{"contentType":"application/pdf","url":"{{DocumentTesting.Links.DocumentUrl(other.Id)}}","resourceTitle":"A model's file"}""")!,
                GeneratedAtUtc = DppStoreTesting.Now.UtcDateTime,
                Source = "form",
            },
        };

        var field = (await PageTesting.Editor(rig).SectionsAsync(TargetKind.Batch, BatchId, stored, DppTestSeed.Answers)).SelectMany(section => section.Fields).Single(item => item.Attribute.Property == "euDeclarationOfConformity");

        Assert.Null(field.Document); // a file of another record or attribute isn't this field's
    }

    [Fact]
    public void ThePages_ShouldGiveEveryFieldThatTakesAFileTheSameUpload()
    {
        var editor = View("_RecordEditor.cshtml");
        var field = View("_EditorField.cshtml");

        Assert.Contains("fields.Where(field => field.TakesAFile)", editor, StringComparison.Ordinal);
        Assert.DoesNotContain("fields.Where(field => field.Form.Kind == FormKind.Upload)", editor, StringComparison.Ordinal);
        // One upload block, written once and used by the restricted documents and beside a public document's web link.
        Assert.Equal(1, Count(field, "<fieldset class=\"bp-attr-upload\">"));
        Assert.Equal(2, Count(field, "await FileUpload("));
        Assert.Contains("if (field.TakesAFile)", field, StringComparison.Ordinal);
        Assert.Contains("A link to the document on your website, or a file you upload here.", field, StringComparison.Ordinal);
        Assert.DoesNotContain("<style", field, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("style=\"", field, StringComparison.OrdinalIgnoreCase);
    }

    private static int Count(string text, string part) => (text.Length - text.Replace(part, string.Empty, StringComparison.Ordinal).Length) / part.Length;
}
