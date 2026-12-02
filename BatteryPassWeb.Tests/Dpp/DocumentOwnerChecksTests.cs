using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Loading;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// D5 review 1, F6 and F7. The loader sends only a public document's row to the file path (F6). A document address
/// counts as a record's own file only at the app's address, and only for that record and attribute (F7): a link typed by
/// hand to another host, or to another attribute's file, is not shown or checked as the record's file.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class DocumentOwnerChecksTests(MongoFixture mongo)
{
    private const string BatchId = "batch-test-2026";
    private const string Declaration = "euDeclarationOfConformity";

    [Theory]
    [InlineData("euDeclarationOfConformity", false, "declaration.pdf", true)]
    [InlineData("resultsOfTestReportsProvingCompliance", true, "tests.pdf", true)]
    [InlineData("webLinkToPublicCarbonFootprintStudy", false, "study.pdf", false)] // a link that isn't a public document
    [InlineData("batteryMass", false, "mass.pdf", false)]
    [InlineData("euDeclarationOfConformity", false, "https://www.example.org/declaration.pdf", false)]
    public void OnlyAPublicDocumentsRow_ShouldGoToTheFilePath(string property, bool isFile, string cell, bool file) =>
        Assert.Equal(file, ProductDataLoader.TakesASentFile(property, isFile, new FilledCell(cell, false, new CellPlace("Documents and links", "5", "E"))));

    [Fact]
    public async Task ALinkToAnotherAttributesFile_ShouldNotBeCheckedOnTheBatteryPageAsThisOne()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var restricted = (await PageTesting.Documents(rig).UploadAsync(PublicationTesting.Team, TargetKind.Batch, BatchId, "resultsOfTestReportsProvingCompliance", new DocumentUpload("tests.pdf", DocumentTesting.Pdf("tests")))).Document!;
        await SetDeclarationAsync(rig, DocumentTesting.Links.DocumentUrl(restricted.Id));

        var files = (await BatteryTesting.Pages(rig).BatteryAsync(rig.PackId))!.Publication.Files;

        Assert.Single(files, file => file.Document.Id == restricted.Id); // listed for #29 only, not again for #28
    }

    [Fact]
    public async Task AnotherHostsAddressNamingTheRecordsFile_ShouldNotCountAsTheFile()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var uploaded = await PublicDocumentUploadTests.UploadDeclarationAsync(rig);
        var elsewhere = $"https://other.example/dpp/documents/{uploaded.Id}";
        await SetDeclarationAsync(rig, elsewhere);
        var stored = (await rig.Store.GetAsync<ProductionBatch>(BatchId))!.Values;

        var files = (await BatteryTesting.Pages(rig).BatteryAsync(rig.PackId))!.Publication.Files;
        var field = (await PageTesting.Editor(rig).SectionsAsync(TargetKind.Batch, BatchId, stored, DppTestSeed.Answers)).SelectMany(section => section.Fields).Single(item => item.Attribute.Property == Declaration);

        Assert.DoesNotContain(files, file => file.Document.Id == uploaded.Id);
        Assert.Null(field.Document);
    }

    private static Task SetDeclarationAsync(PublicationRig rig, string url) =>
        rig.Store.SetValuesAsync<ProductionBatch>(BatchId, new Dictionary<string, AttributeValue>
        {
            [Declaration] = new()
            {
                Value = new JsonObject { ["contentType"] = "application/pdf", ["url"] = url, ["resourceTitle"] = "EU declaration of conformity" },
                GeneratedAtUtc = DppStoreTesting.Now.UtcDateTime,
                Source = "form",
            },
        });
}
