using System.Text.Json.Nodes;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Audit;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// BC1, decision 111: a new batch may start from an earlier batch of the same model, with its values and documents. The
/// year, the site and the batch's label are the new batch's own, and no stored file is made twice.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class CopyEarlierBatchTests(MongoFixture mongo)
{
    private const string Who = "other@example.com";
    private const string Earlier = "batch-test-2026";
    private const string Report = "resultsOfTestReportsProvingCompliance";
    private const string Declaration = "euDeclarationOfConformity";

    [Fact]
    public async Task ACopiedBatch_ShouldStartWithTheEarlierBatchsValues_ItsYearAndSiteAsChosen()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var before = await BatchAsync(rig, Earlier);

        var copy = await PageTesting.Pages(rig).AddBatchAsync(Who, "model-test", 2027, "site-test", Earlier);

        Assert.Null(copy.Problem);
        var made = await BatchAsync(rig, copy.BatchId!);
        Assert.Equal(("model-test", 2027, "site-test", false), (made.ModelId, made.Year, made.SiteId, made.IsDemo));
        // The test seed's test report link names no stored file, so it isn't taken (a file's copy is tested below).
        Assert.True(before.Values.ContainsKey(Report));
        var expected = before.Values.Keys.Where(key => key != AttributeCatalog.BatchNumber && key != Report).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(expected, made.Values.Keys.Where(key => key != AttributeCatalog.BatchNumber).Order(StringComparer.Ordinal));
        Assert.All(expected, key => Assert.Equal(before.Values[key].Value.ToJsonString(), made.Values[key].Value.ToJsonString()));
        Assert.All(expected, key => Assert.Equal((Who, "form"), (made.Values[key].Who, made.Values[key].Source)));
        Assert.Equal(Snapshot(before), Snapshot(await BatchAsync(rig, Earlier)));
    }

    [Fact]
    public async Task ACopiedBatch_ShouldGetItsOwnLabel_NeverTheEarlierBatchs()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await SetAsync(rig, Earlier, AttributeCatalog.BatchNumber, JsonValue.Create("LOT-A"));
        var pages = PageTesting.Pages(rig);

        // No serial number format yet, so the app can make no label: the copy has none rather than the earlier one.
        var unlabelled = await pages.AddBatchAsync(Who, "model-test", 2027, "site-test", Earlier);
        await rig.Store.SetModelSerialFormatAsync("model-test", "ABC-#####");
        var labelled = await pages.AddBatchAsync(Who, "model-test", 2028, "site-test", Earlier);

        Assert.Null(BatchLabels.Of(await BatchAsync(rig, unlabelled.BatchId!)));
        var label = BatchLabels.Of(await BatchAsync(rig, labelled.BatchId!));
        Assert.StartsWith("ABC-", label);
        Assert.EndsWith("-2028", label);
    }

    [Fact]
    public async Task ACopiedBatchsDocuments_ShouldBeItsOwnRecords_OnTheSameStoredFiles()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var report = await UploadAsync(rig, Earlier, Report, "tests");
        var declaration = await UploadAsync(rig, Earlier, Declaration, "declaration");
        var documents = new DocumentStore(rig.Context);
        var files = await StoredFilesAsync(rig);
        var before = Snapshot(await BatchAsync(rig, Earlier));

        var copy = await PageTesting.Pages(rig).AddBatchAsync(Who, "model-test", 2027, "site-test", Earlier);

        Assert.Equal(2, copy.Documents);
        Assert.Equal(files, await StoredFilesAsync(rig)); // nothing stored twice
        var made = await BatchAsync(rig, copy.BatchId!);
        var owned = await documents.ListOwnedAsync(TargetKind.Batch, made.Id);
        Assert.Equal(2, owned.Count);
        foreach (var source in new[] { report, declaration })
        {
            var own = Assert.Single(owned, document => document.Property == source.Property);
            Assert.NotEqual(source.Id, own.Id);
            Assert.Equal((source.FileId, source.Sha256, source.Length, source.FileName, source.Title, source.Language), (own.FileId, own.Sha256, own.Length, own.FileName, own.Title, own.Language));
            Assert.Equal(DocumentTesting.Links.DocumentUrl(own.Id), made.Values[source.Property].Value["url"]!.GetValue<string>());
            Assert.Equal(await documents.DownloadAsync(source), await documents.DownloadAsync(own));
        }

        // The editor shows each file as the new batch's own.
        var fields = (await PageTesting.Editor(rig).SectionsAsync(TargetKind.Batch, made.Id, made.Values, DppTestSeed.Answers)).SelectMany(section => section.Fields).ToArray();
        Assert.All(new[] { Report, Declaration }, property => Assert.Equal(made.Id, fields.Single(field => field.Attribute.Property == property).Document?.OwnerId));
        Assert.Equal(before, Snapshot(await BatchAsync(rig, Earlier)));
        Assert.Equal(2, (await documents.ListOwnedAsync(TargetKind.Batch, Earlier)).Count);
    }

    [Fact]
    public async Task ACopiedBatchsDocuments_ShouldStillOpen_WhenTheEarlierBatchIsRemoved()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await UploadAsync(rig, Earlier, Report, "tests");
        var pages = PageTesting.Pages(rig);
        var documents = new DocumentStore(rig.Context);
        var middle = (await pages.AddBatchAsync(Who, "model-test", 2027, "site-test", Earlier)).BatchId!;
        var last = (await pages.AddBatchAsync(Who, "model-test", 2028, "site-test", middle)).BatchId!;

        Assert.True((await pages.RemoveAsync(Who, RecordKind.Batch, middle)).Removed);

        var own = Assert.Single(await documents.ListOwnedAsync(TargetKind.Batch, last));
        Assert.Equal(DocumentTesting.Pdf("tests"), await documents.DownloadAsync(own));
    }

    [Fact]
    public async Task ACopiedBatchsDocuments_ShouldBeReadByItsOwnBatterys_WhenOneIsPublished()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await UploadAsync(rig, Earlier, Report, "tests");
        await UploadAsync(rig, Earlier, Declaration, "declaration");
        var copy = await PageTesting.Pages(rig).AddBatchAsync(Who, "model-test", 2027, "site-test", Earlier);
        var made = await BatchAsync(rig, copy.BatchId!);

        // The team types the label the copy doesn't take; then the seed battery moves to the new batch and is published,
        // so nothing is published of the earlier one.
        await SetAsync(rig, made.Id, AttributeCatalog.BatchNumber, JsonValue.Create("LOT-2027"));
        await rig.Context.Database!.GetCollection<BatteryPack>(DppStore.Packs).UpdateOneAsync(
            pack => pack.Id == rig.PackId,
            Builders<BatteryPack>.Update.Set(pack => pack.BatchId, made.Id));
        Assert.Null((await rig.Publication.PublishAsync(PublicationTesting.Team, rig.PackId)).Problem);

        var service = PageTesting.Documents(rig);
        var documents = new DocumentStore(rig.Context);
        var authority = Reader.With("msa@example.com", ReaderRole.MarketSurveillance);
        var own = await documents.ListOwnedAsync(TargetKind.Batch, made.Id);
        var report = own.Single(document => document.Property == Report).Id;
        var declaration = own.Single(document => document.Property == Declaration).Id;
        Assert.NotNull(await service.ReadAsync(Reader.Anonymous, declaration));
        Assert.Null(await service.ReadAsync(Reader.Anonymous, report));
        Assert.NotNull(await service.ReadAsync(authority, report));
        foreach (var earlier in await documents.ListOwnedAsync(TargetKind.Batch, Earlier))
        {
            Assert.Null(await service.ReadAsync(Reader.Anonymous, earlier.Id));
        }
    }

    [Fact]
    public async Task AReplacedFile_ShouldNotComeAlong()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await UploadAsync(rig, Earlier, Report, "old tests");
        rig.Clock.Now = rig.Clock.Now.AddMinutes(1);
        var current = await UploadAsync(rig, Earlier, Report, "new tests");

        var copy = await PageTesting.Pages(rig).AddBatchAsync(Who, "model-test", 2027, "site-test", Earlier);

        var own = Assert.Single(await new DocumentStore(rig.Context).ListOwnedAsync(TargetKind.Batch, copy.BatchId!));
        Assert.Equal(current.Sha256, own.Sha256);
    }

    [Fact]
    public async Task ATestReportThatIsNotTheEarlierBatchsOwnFile_ShouldNotBeCopied()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await SetAsync(rig, Earlier, Report, new JsonObject { ["contentType"] = "application/pdf", ["url"] = DocumentTesting.Links.DocumentUrl("doc-gone"), ["resourceTitle"] = "Gone" });

        var copy = await PageTesting.Pages(rig).AddBatchAsync(Who, "model-test", 2027, "site-test", Earlier);

        Assert.False((await BatchAsync(rig, copy.BatchId!)).Values.ContainsKey(Report));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnExampleFile_ShouldStayAnExample_InTheCopy(bool demoBatch)
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var report = await UploadAsync(rig, Earlier, Report, "tests");

        // A real batch copied from the demo (decision 70) lists its example files; a demo batch's files are examples as such.
        await rig.Context.Database!.GetCollection<ProductionBatch>(DppStore.Batches).UpdateOneAsync(
            batch => batch.Id == Earlier,
            demoBatch
                ? Builders<ProductionBatch>.Update.Set(batch => batch.IsDemo, true)
                : Builders<ProductionBatch>.Update.Set(batch => batch.ExampleDocumentIds, [report.Id]));

        var copy = await PageTesting.Pages(rig).AddBatchAsync(Who, "model-test", 2027, "site-test", Earlier);

        var made = await BatchAsync(rig, copy.BatchId!);
        var own = Assert.Single(await new DocumentStore(rig.Context).ListOwnedAsync(TargetKind.Batch, made.Id));
        Assert.True(own.IsExample);
        Assert.Equal([own.Id], made.ExampleDocumentIds);
        Assert.Contains(ExampleValues.Of(made.Values, made.ExampleDocumentIds), item => item.IsFile);
    }

    [Theory]
    [InlineData("batch-of-another-model")]
    [InlineData("no-such-batch")]
    public async Task OnlyABatchOfTheSameModel_ShouldBeCopied(string copyFrom)
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var pages = PageTesting.Pages(rig);
        var other = (await pages.CreateModelAsync(Who, "family-test", "Another model"))!;
        await rig.Store.InsertAsync(new ProductionBatch { Id = "batch-of-another-model", ModelId = other, SiteId = "site-test", Year = 2025 });

        var copy = await pages.AddBatchAsync(Who, "model-test", 2027, "site-test", copyFrom);

        Assert.Null(copy.BatchId);
        Assert.Equal(ProductDataPages.NotThisModelsBatch, copy.Problem);
        Assert.Single(await rig.Store.ListBatchesAsync("model-test"));
    }

    [Fact]
    public async Task ACopyIntoATakenYearAndSite_ShouldAddNothing()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await UploadAsync(rig, Earlier, Report, "tests");

        var copy = await PageTesting.Pages(rig).AddBatchAsync(Who, "model-test", 2026, "site-test", Earlier);

        Assert.Contains("already has a 2026 batch", copy.Problem);
        Assert.Single(await rig.Store.ListBatchesAsync("model-test"));
        Assert.Equal(1, await rig.Context.Database!.GetCollection<DppDocument>(DocumentStore.Records).CountDocumentsAsync(FilterDefinition<DppDocument>.Empty));
    }

    [Theory]
    [InlineData("Example plant")]
    [InlineData("Plant (north)")]
    public async Task TheAuditLog_ShouldSayWhichBatchItWasCopiedFrom(string siteName)
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await rig.Store.RenameAsync<ManufacturingSite>("site-test", siteName);

        var copy = await PageTesting.Pages(rig).AddBatchAsync(Who, "model-test", 2027, "site-test", Earlier);

        var events = await new ApplicationAuditService(rig.Context).ListApplicationAuditEventsAsync(new ApplicationAuditFilter());
        var created = Assert.Single(events, item => item["eventType"].AsString == ProductDataPages.CreatedEvent);
        Assert.Equal($"Batch 2027 of model model-test created as a copy of batch 2026 · {siteName}", created["message"].AsString);
        Assert.Equal(copy.BatchId, created["entityId"].AsString);
        var lines = await new AuditLines(rig.Store, new DocumentStore(rig.Context), AttributeFormsTests.Forms, rig.Context).DescribeAsync(events);
        var line = Assert.Single(lines, item => item.EventType == ProductDataPages.CreatedEvent);
        Assert.Equal($"{Who} added batch 2027 · {siteName}, a copy of batch 2026 · {siteName}", line.Text);
    }

    [Theory]
    [InlineData(null, "Batch added.", false)]
    [InlineData("", "Batch added.", false)]
    [InlineData(Earlier, "Batch added with the values of Test model · 2026 · Example plant. Check them and change what differs.", true)]
    public async Task AddBatch_ShouldStartEmpty_UnlessABatchToCopyIsChosen(string? copyFrom, string message, bool copied)
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await rig.Store.RenameAsync<BatteryModel>("model-test", "Test model");
        await rig.Store.RenameAsync<ManufacturingSite>("site-test", "Example plant");
        var controller = PageTesting.Controller(rig);

        var result = Assert.IsType<RedirectResult>(await controller.CreateBatch("model-test", 2027, "site-test", copyFrom, CancellationToken.None));

        var made = Assert.Single(await rig.Store.ListBatchesAsync("model-test"), batch => batch.Year == 2027);
        Assert.Equal($"/admin/batches/{made.Id}", result.Url);
        Assert.Equal(message, controller.TempData[ProductDataController.StatusKey]);
        Assert.Equal(copied, RecordEditor.CountFilled(TargetKind.Batch, made.Values) > 0);
    }

    [Fact]
    public async Task TheMessage_ShouldNameTheDocumentsToo_WhenSomeCameAlong()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await UploadAsync(rig, Earlier, Report, "tests");
        var controller = PageTesting.Controller(rig);

        await controller.CreateBatch("model-test", 2027, "site-test", Earlier, CancellationToken.None);

        Assert.StartsWith("Batch added with the values and documents of ", (string)controller.TempData[ProductDataController.StatusKey]!);
    }

    [Fact]
    public void AddBatch_ShouldOfferTheModelsBatchesNewestFirst_WithEmptyAsTheDefault()
    {
        var view = File.ReadAllText(RepoFile("web", "Views", "ProductData", "Family.cshtml"));
        var form = view[view.IndexOf("/batches\"", StringComparison.Ordinal)..];
        form = form[..form.IndexOf("</form>", StringComparison.Ordinal)];

        Assert.Contains("<span>Start from</span>", form);
        Assert.Contains("<select name=\"copyFrom\">", form);
        Assert.Contains("<option value=\"\">Empty</option>", form);
        Assert.Contains("Model.Batches.OrderByDescending(row => row.Batch.Year).ThenBy(row => row.SiteName", form);
        Assert.Contains("<option value=\"@row.Batch.Id\">Copy of @selected.Name · @row.Batch.Year · @row.SiteName</option>", form);
        Assert.True(form.IndexOf(">Empty</option>", StringComparison.Ordinal) < form.IndexOf(">Copy of ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARecordOnAStoredFile_ShouldNotBeMade_WhenNoRecordHasTheFileAnyMore()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var report = await UploadAsync(rig, Earlier, Report, "tests");
        var documents = new DocumentStore(rig.Context);
        await documents.DeleteAsync(report);

        Assert.False(await documents.InsertSharingFileAsync(report));
        Assert.Null(await documents.GetAsync(report.Id));
    }

    private static async Task<ProductionBatch> BatchAsync(PublicationRig rig, string id) => (await rig.Store.GetAsync<ProductionBatch>(id))!;

    private static string Snapshot(ProductionBatch batch) =>
        string.Join('\n', batch.Values.OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => $"{entry.Key}={entry.Value.Value.ToJsonString()}|{entry.Value.Who}|{entry.Value.GeneratedAtUtc:O}"));

    private static Task SetAsync(PublicationRig rig, string batchId, string property, JsonNode value) =>
        rig.Store.SetValuesAsync<ProductionBatch>(batchId, new Dictionary<string, AttributeValue>
        {
            [property] = new() { Value = value, GeneratedAtUtc = rig.Clock.GetUtcNow().UtcDateTime, Source = "form", Who = "team@example.com" },
        });

    private static async Task<DppDocument> UploadAsync(PublicationRig rig, string batchId, string property, string text) =>
        (await PageTesting.Documents(rig).UploadAsync(PublicationTesting.Team, TargetKind.Batch, batchId, property, new DocumentUpload($"{property}.pdf", DocumentTesting.Pdf(text), $"Title of {text}", "en-GB"))).Document!;

    private static Task<long> StoredFilesAsync(PublicationRig rig) =>
        rig.Context.Database!.GetCollection<BsonDocument>($"{DocumentStore.Bucket}.files").CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty);

    private static string RepoFile(params string[] parts)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            var candidate = Path.Combine(new[] { directory.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Could not find repository file: {Path.Combine(parts)}");
    }
}
