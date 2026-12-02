using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Loading;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Tests.Dpp;
using MongoDB.Bson;
using MongoDB.Driver;
using static BatteryPassWeb.Tests.Loading.LoadTesting;

namespace BatteryPassWeb.Tests.Loading;

/// <summary>
/// Package DD: a file named on several rows of one load is stored once (Alexandra's 8.5 MB PDF on 18 rows), each row
/// keeping its own document. A later load or the team's page reuses it, and a load that stops part way never takes a
/// stored file from a record that stays.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class SharedFilesLoadTests(MongoFixture mongo)
{
    private const string Declaration = "euDeclarationOfConformity";
    private const string DueDiligence = "informationOfDueDiligenceReport";

    private static IReadOnlyList<SentFile> FilesWith(params SentFile[] more) => [.. CoreFiles(), .. more];

    [Fact]
    public async Task OneLoadNamingTheSameFileOnSeveralRows_ShouldStoreItOnce_AndEveryRowsRecordShouldDownloadIt()
    {
        var rig = await EmptyAsync(mongo);
        var bytes = DocumentTesting.Pdf("article 74, the same on every row");
        var workbook = Core()
            .Document("Core800", "batch", Declaration, "article-74.pdf", "EU declaration of conformity", "en-GB")
            .Document("Core800", "model", DueDiligence, "article-74.pdf", "Due diligence report", "en-GB");

        var result = await rig.LoadAsync(workbook, FilesWith(new SentFile("article-74.pdf", bytes)));

        Assert.True(result.Loaded, result.Message);
        var rows = await RowsAsync(rig);
        Assert.Equal(6, rows.Count); // three models and three batches
        Assert.Equal(6, rows.Select(document => document.Id).Distinct().Count());
        Assert.Single(rows.Select(document => document.FileId).Distinct());
        foreach (var document in rows)
        {
            Assert.Equal(bytes, await rig.Documents.DownloadAsync(document));
        }

        // Every stored file is one distinct content: the five restricted files (each named on several rows too), this
        // one, and the pictures (which have no document record).
        var all = await AllRecordsAsync(rig);
        Assert.Equal(all.Select(document => document.Sha256).Distinct().Count(), all.Select(document => document.FileId).Distinct().Count());
        var pictures = (await rig.Store.ListAsync<BatteryModel>()).Select(model => model.PictureFileId)
            .Concat((await rig.Store.ListAsync<BatteryFamily>()).Select(family => family.PictureFileId))
            .OfType<string>()
            .Distinct()
            .Count();
        Assert.Equal(6, all.Select(document => document.FileId).Distinct().Count());
        Assert.Equal(6 + pictures, await FilesAsync(rig));
    }

    [Fact]
    public async Task ASecondLoadOrTheTeamsPageWithTheSameBytes_ShouldReuseTheStoredFile()
    {
        var rig = await EmptyAsync(mongo);
        var bytes = DocumentTesting.Pdf("reused");
        Assert.True((await rig.LoadAsync(Core().Document("Core800", "batch", Declaration, "declaration.pdf", "EU declaration of conformity", "en-GB"), FilesWith(new SentFile("declaration.pdf", bytes)))).Loaded);
        var before = await FilesAsync(rig);
        var fileId = (await RowsAsync(rig)).Select(document => document.FileId).Distinct().Single();

        var second = await rig.LoadAsync(
            Core().Document("Core800", "batch", Declaration, "declaration.pdf", "EU declaration of conformity", "en-GB").Document("Core800", "model", DueDiligence, "due-diligence.pdf", "Due diligence report", "en-GB"),
            FilesWith(new SentFile("declaration.pdf", bytes), new SentFile("due-diligence.pdf", bytes)));
        Assert.True(second.Loaded, second.Message);

        var batch = (await rig.Store.ListAsync<ProductionBatch>()).First();
        var page = await PageTesting.Documents(rig.Rig).UploadAsync(PublicationTesting.Team, TargetKind.Batch, batch.Id, "resultsOfTestReportsProvingCompliance", new DocumentUpload("from-the-page.pdf", bytes));
        Assert.Null(page.Problem);

        Assert.Equal(before, await FilesAsync(rig));
        Assert.Equal(fileId, page.Document!.FileId);
        Assert.All(await RowsAsync(rig), document => Assert.Equal(fileId, document.FileId));
        Assert.Equal(6, (await RowsAsync(rig)).Count);
    }

    [Fact]
    public async Task ALoadThatStopsPartWay_ShouldNotTakeTheStoredFileFromARecordThatStays()
    {
        var rig = Around(await PublicationTesting.PublishedRigAsync(mongo));
        var bytes = DocumentTesting.Pdf("kept for the seed batch");
        var kept = (await PageTesting.Documents(rig.Rig).UploadAsync(PublicationTesting.Team, TargetKind.Batch, "batch-test-2026", Declaration, new DocumentUpload("declaration.pdf", bytes))).Document!;
        var batches = 0;
        rig.Loader.StepHook = step => step == "batch" && ++batches == 2 ? throw new InvalidOperationException("the database went away") : Task.CompletedTask;

        var stopped = await rig.LoadAsync(Core().Document("Core800", "batch", Declaration, "declaration.pdf", "EU declaration of conformity", "en-GB"), FilesWith(new SentFile("declaration.pdf", bytes)));

        Assert.False(stopped.Loaded);
        Assert.Single(await rig.Documents.ListOwnedAsync(TargetKind.Batch, "batch-test-2026"), document => document.Property == Declaration);
        Assert.Equal(bytes, await rig.Documents.DownloadAsync((await rig.Documents.GetAsync(kept.Id))!));
        var used = (await AllRecordsAsync(rig)).Select(document => document.FileId).ToHashSet();
        var stored = await rig.Rig.Context.Database!.GetCollection<BsonDocument>($"{DocumentStore.Bucket}.files").Find(FilterDefinition<BsonDocument>.Empty).ToListAsync();
        Assert.Contains(kept.FileId, stored.Select(file => file["_id"].ToString()));
        Assert.All(used, fileId => Assert.Contains(fileId, stored.Select(file => file["_id"].ToString())));
    }

    private static async Task<IReadOnlyList<DppDocument>> RowsAsync(LoadRig rig) =>
        (await AllRecordsAsync(rig)).Where(document => document.Property is Declaration or DueDiligence).ToArray();

    private static async Task<IReadOnlyList<DppDocument>> AllRecordsAsync(LoadRig rig) =>
        await rig.Rig.Context.Database!.GetCollection<DppDocument>(DocumentStore.Records).Find(FilterDefinition<DppDocument>.Empty).ToListAsync();

    private static Task<long> FilesAsync(LoadRig rig) => SharedDocumentFileTests.FilesAsync(rig.Rig);
}
