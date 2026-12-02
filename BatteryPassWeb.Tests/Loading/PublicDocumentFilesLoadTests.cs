using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Loading;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Tests.Dpp;
using static BatteryPassWeb.Tests.Loading.LoadTesting;

namespace BatteryPassWeb.Tests.Loading;

/// <summary>
/// Decision 101 (package D5, item 3): on the sheet "Documents and links" a public row may name a file sent with the
/// workbook instead of a web link. The file is uploaded as on the team's pages, once per row; a web link works as
/// before, and the check says which rows are files and which are links.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class PublicDocumentFilesLoadTests(MongoFixture mongo)
{
    private const string Declaration = "euDeclarationOfConformity";
    private const string DueDiligence = "informationOfDueDiligenceReport";

    private static IReadOnlyList<SentFile> FilesWith(params SentFile[] more) => [.. CoreFiles(), .. more];

    private static FilledWorkbook WithDeclarationFile(string file = "declaration.pdf") =>
        Core().Document("Core800", "batch", Declaration, file, "EU declaration of conformity", "en-GB");

    [Fact]
    public async Task APublicRowNamingASentFile_ShouldUploadItForEveryBatch_AndKeepTheOtherRowsLinks()
    {
        var rig = await EmptyAsync(mongo);

        var result = await rig.LoadAsync(WithDeclarationFile(), FilesWith(new SentFile("declaration.pdf", DocumentTesting.Pdf("declaration"))));

        Assert.True(result.Loaded, result.Message);
        var batches = await rig.Store.ListAsync<ProductionBatch>();
        Assert.Equal(3, batches.Count);
        var ids = new HashSet<string>();
        foreach (var batch in batches)
        {
            var document = Assert.Single(await rig.Documents.ListAsync(TargetKind.Batch, batch.Id, Declaration));
            Assert.True(ids.Add(document.Id)); // one stored document per row
            Assert.Equal(("declaration.pdf", "application/pdf", "EU declaration of conformity", "en-GB"), (document.FileName, document.ContentType, document.Title, document.Language));
            Assert.Equal(DocumentTesting.Pdf("declaration"), await rig.Documents.DownloadAsync(document));
            var value = batch.Values[Declaration].Value;
            Assert.Equal(DocumentTesting.Links.DocumentUrl(document.Id), value["url"]!.GetValue<string>());
            Assert.Equal("application/pdf", value["contentType"]!.GetValue<string>());
        }

        var model = (await rig.Store.ListAsync<BatteryModel>()).Single(item => item.Name == "Core800");
        Assert.Equal($"{Web}/core/due-diligence-report.pdf", model.Values[DueDiligence].Value["url"]!.GetValue<string>());
        Assert.Empty(await rig.Documents.ListAsync(TargetKind.Model, model.Id, DueDiligence));
    }

    [Fact]
    public async Task TheCheck_ShouldSayWhichPublicRowsAreFilesAndWhichAreLinks()
    {
        var rig = await EmptyAsync(mongo);

        var check = await rig.CheckAsync(WithDeclarationFile(), FilesWith(new SentFile("declaration.pdf", DocumentTesting.Pdf("declaration"))));

        Assert.Empty(check.Texts());
        var batch = check.Records.First(record => record.Record == LoadRecord.Batch);
        Assert.StartsWith("File declaration.pdf (a PDF, 1 KB)", batch.Documents.Single(document => document.Name == "EU declaration of conformity").Detail, StringComparison.Ordinal);
        Assert.StartsWith("Web link ", batch.Documents.Single(document => document.Name == "Carbon footprint label").Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSameFileOnSeveralRows_ShouldBeFine_EachRowGettingItsOwnDocument()
    {
        var rig = await EmptyAsync(mongo);
        var workbook = WithDeclarationFile("core-documents.pdf")
            .Document("Core800", "model", DueDiligence, "core-documents.pdf", "Due diligence report", "en-GB");

        var result = await rig.LoadAsync(workbook, FilesWith(new SentFile("core-documents.pdf", DocumentTesting.Pdf("all"))));

        Assert.True(result.Loaded, result.Message);
        var models = await rig.Store.ListAsync<BatteryModel>();
        var batches = await rig.Store.ListAsync<ProductionBatch>();
        var stored = new List<DppDocument>();
        foreach (var model in models)
        {
            stored.Add(Assert.Single(await rig.Documents.ListAsync(TargetKind.Model, model.Id, DueDiligence)));
        }

        foreach (var batch in batches)
        {
            stored.Add(Assert.Single(await rig.Documents.ListAsync(TargetKind.Batch, batch.Id, Declaration)));
        }

        Assert.Equal(6, stored.Select(document => document.Id).Distinct().Count());
        Assert.Single(stored.Select(document => document.Sha256).Distinct());
    }

    [Fact]
    public async Task ASecondLoadOfTheSameFile_ShouldUploadNothing_AndAReplacingFileShouldKeepTheFirst()
    {
        var rig = await EmptyAsync(mongo);
        Assert.True((await rig.LoadAsync(WithDeclarationFile(), FilesWith(new SentFile("declaration.pdf", DocumentTesting.Pdf("first"))))).Loaded);
        var batch = (await rig.Store.ListAsync<ProductionBatch>()).First();
        var first = Assert.Single(await rig.Documents.ListAsync(TargetKind.Batch, batch.Id, Declaration));

        var again = await rig.CheckAsync(WithDeclarationFile(), FilesWith(new SentFile("declaration.pdf", DocumentTesting.Pdf("first"))));
        Assert.Equal(LoadStates.Same, again.Records.First(record => record.Record == LoadRecord.Batch).Documents.Single(document => document.Name == "EU declaration of conformity").State);
        Assert.False(again.CanLoad);

        var replaced = await rig.LoadAsync(WithDeclarationFile(), FilesWith(new SentFile("declaration.pdf", DocumentTesting.Pdf("second"))));

        Assert.True(replaced.Loaded, replaced.Message);
        var documents = await rig.Documents.ListAsync(TargetKind.Batch, batch.Id, Declaration);
        Assert.Equal(2, documents.Count);
        Assert.Equal(DocumentTesting.Pdf("first"), await rig.Documents.DownloadAsync(documents.Single(document => document.Id == first.Id)));
        var now = documents.Single(document => document.Id != first.Id);
        Assert.Equal(DocumentTesting.Pdf("second"), await rig.Documents.DownloadAsync(now));
        Assert.Equal(DocumentTesting.Links.DocumentUrl(now.Id), (await rig.Store.GetAsync<ProductionBatch>(batch.Id))!.Values[Declaration].Value["url"]!.GetValue<string>());
    }

    [Fact]
    public async Task AWebLinkAfterAFile_ShouldReplaceTheValue_AndKeepTheFile()
    {
        var rig = await EmptyAsync(mongo);
        Assert.True((await rig.LoadAsync(WithDeclarationFile(), FilesWith(new SentFile("declaration.pdf", DocumentTesting.Pdf("first"))))).Loaded);

        var result = await rig.LoadAsync(WithDeclarationFile($"{Web}/core/declaration.pdf"));

        Assert.True(result.Loaded, result.Message);
        var batch = (await rig.Store.ListAsync<ProductionBatch>()).First();
        Assert.Equal($"{Web}/core/declaration.pdf", batch.Values[Declaration].Value["url"]!.GetValue<string>());
        Assert.Single(await rig.Documents.ListAsync(TargetKind.Batch, batch.Id, Declaration));
    }

    [Fact]
    public async Task APublicFileNamedButNotSent_ShouldBeStillToCome()
    {
        var rig = await EmptyAsync(mongo);

        var check = await rig.CheckAsync(WithDeclarationFile());

        Assert.Empty(check.Texts());
        Assert.Contains(check.Pending, pending => pending.Document == "EU declaration of conformity" && pending.Missing == "the file declaration.pdf wasn't sent");
    }

    [Theory]
    [InlineData("www.sib-scania-eubp.eu/declaration.pdf", "www.sib-scania-eubp.eu/declaration.pdf is neither a web link nor a file's name. Write the whole address, starting with https://, or the name of a file you send with this Excel")]
    [InlineData("declaration.txt", "declaration.txt: only PDF, PNG and JPEG files are accepted, recognised by their content")]
    public async Task AWrongPublicRow_ShouldBeAProblem(string cell, string expected)
    {
        var rig = await EmptyAsync(mongo);

        var check = await rig.CheckAsync(WithDeclarationFile(cell), FilesWith(new SentFile("declaration.txt", "just words"u8.ToArray())));

        Assert.Contains($"Documents and links, EU declaration of conformity (Core800), File name or web link: {expected}", check.Texts());
    }

    [Fact]
    public async Task APublicFileWithoutTitleOrLanguage_ShouldBeJudgedAtTheCheck_AsTheFormWouldJudgeIt()
    {
        var rig = await EmptyAsync(mongo);
        var workbook = Core().Document("Core800", "batch", Declaration, "declaration.pdf");
        var files = FilesWith(new SentFile("declaration.pdf", DocumentTesting.Pdf("declaration")));

        var check = await rig.CheckAsync(workbook, files);

        Assert.Empty(check.Texts());
        var result = await rig.LoadAsync(workbook, files);
        Assert.True(result.Loaded, result.Message);
        var document = Assert.Single(await rig.Documents.ListAsync(TargetKind.Batch, (await rig.Store.ListAsync<ProductionBatch>()).First().Id, Declaration));
        Assert.Equal(("declaration.pdf", null), (document.Title, document.Language)); // the file's name is its title, as on the page
    }

    [Fact]
    public async Task TheWorkbookAsSentOn13November_ShouldTakeAPublicFileToo()
    {
        var rig = await EmptyAsync(mongo);
        var old = Core(FilledWorkbook.SentOn13November()).Document("Core800", "batch", Declaration, "declaration.pdf", "EU declaration of conformity", "en-GB");

        var result = await rig.LoadAsync(old, FilesWith(new SentFile("declaration.pdf", DocumentTesting.Pdf("declaration"))));

        Assert.True(result.Loaded, result.Message);
        Assert.Equal(3, (await rig.Store.ListAsync<ProductionBatch>()).Count(batch => batch.Values[Declaration].Value["url"]!.GetValue<string>().StartsWith(DocumentTesting.BaseUrl + "/dpp/documents/", StringComparison.Ordinal)));
    }
}
