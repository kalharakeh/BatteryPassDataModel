using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Decision 138, point 5 (package CL): a batch that starts from an earlier batch (BC1) is added whole or not at all. The
/// test database is a single server, not a replica set, so there is no transaction: the new batch's document records are
/// stored first, where nothing links them, and the batch itself last, in one write. A copy that stops before that write
/// removes what it staged, and no batch with dead document links is ever seen.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class BatchCopyAllOrNothingTests(MongoFixture mongo)
{
    private const string Who = "other@example.com";
    private const string Earlier = "batch-test-2026";
    private const string Report = "resultsOfTestReportsProvingCompliance";
    private const string Declaration = "euDeclarationOfConformity";

    private static async Task<DppDocument> UploadAsync(PublicationRig rig, string property, string text) =>
        (await PageTesting.Documents(rig).UploadAsync(PublicationTesting.Team, TargetKind.Batch, Earlier, property, new DocumentUpload($"{property}.pdf", DocumentTesting.Pdf(text), $"Title of {text}", "en-GB"))).Document!;

    private static Task<long> CountAsync(PublicationRig rig, string collection) =>
        rig.Context.Database!.GetCollection<BsonDocument>(collection).CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty);

    private static async Task<string> StateAsync(PublicationRig rig) =>
        $"{await CountAsync(rig, DppStore.Batches)} batches, {await CountAsync(rig, DocumentStore.Records)} document records, {await CountAsync(rig, $"{DocumentStore.Bucket}.files")} files";

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ACopyThatStopsPartWay_ShouldAddNothing_AndNoBatchShouldBeSeenBeforeItsDocuments(int stopAt)
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await UploadAsync(rig, Report, "tests");
        await UploadAsync(rig, Declaration, "declaration");
        var before = await StateAsync(rig);
        var pages = PageTesting.Pages(rig);
        var seen = 0;
        var batchesWhileStaging = new List<long>();
        pages.CopyStepHook = async step =>
        {
            if (step != ProductDataPages.BatchDocumentStep)
            {
                return;
            }

            batchesWhileStaging.Add(await CountAsync(rig, DppStore.Batches));
            if (++seen == stopAt)
            {
                throw new MongoException("the database went away");
            }
        };

        await Assert.ThrowsAsync<MongoException>(() => pages.AddBatchAsync(Who, "model-test", 2027, "site-test", Earlier));

        Assert.Equal(before, await StateAsync(rig));
        Assert.Single(await rig.Store.ListBatchesAsync("model-test"));
        Assert.All(batchesWhileStaging, count => Assert.Equal(1, count)); // only the earlier batch, never a half-made one
        Assert.Equal(2, (await new DocumentStore(rig.Context).ListOwnedAsync(TargetKind.Batch, Earlier)).Count);
    }

    [Fact]
    public async Task ACopyIntoATakenYearAndSite_ShouldRemoveTheDocumentsItStaged()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await UploadAsync(rig, Report, "tests");
        await UploadAsync(rig, Declaration, "declaration");
        var before = await StateAsync(rig);

        var copy = await PageTesting.Pages(rig).AddBatchAsync(Who, "model-test", 2026, "site-test", Earlier);

        Assert.Contains("already has a 2026 batch", copy.Problem);
        Assert.Equal(before, await StateAsync(rig));
    }

    [Fact]
    public async Task ACopyWhoseBrowserGoesAwayOnceItsDocumentsAreStaged_ShouldStillBeAddedWhole()
    {
        // CL review: a cancelled request must not leave a stored batch whose document records were taken away again.
        var rig = await PublicationTesting.RigAsync(mongo);
        await UploadAsync(rig, Report, "tests");
        await UploadAsync(rig, Declaration, "declaration");
        var pages = PageTesting.Pages(rig);
        using var request = new CancellationTokenSource();
        var seen = 0;
        pages.CopyStepHook = step =>
        {
            if (step == ProductDataPages.BatchDocumentStep && ++seen == 2)
            {
                request.Cancel(); // the browser disconnects as the batch is about to be stored
            }

            return Task.CompletedTask;
        };

        var copy = await pages.AddBatchAsync(Who, "model-test", 2027, "site-test", Earlier, request.Token);

        Assert.Null(copy.Problem);
        Assert.Equal(2, (await rig.Store.ListBatchesAsync("model-test")).Count);
        Assert.Equal(2, (await new DocumentStore(rig.Context).ListOwnedAsync(TargetKind.Batch, copy.BatchId!)).Count);
    }

    [Fact]
    public async Task AWholeCopy_ShouldStillComeWithItsDocuments()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await UploadAsync(rig, Report, "tests");
        await UploadAsync(rig, Declaration, "declaration");
        var pages = PageTesting.Pages(rig);
        var steps = new List<string>();
        pages.CopyStepHook = step =>
        {
            steps.Add(step);
            return Task.CompletedTask;
        };

        var copy = await pages.AddBatchAsync(Who, "model-test", 2027, "site-test", Earlier);

        Assert.Null(copy.Problem);
        Assert.Equal(2, copy.Documents);
        Assert.Equal([ProductDataPages.BatchDocumentStep, ProductDataPages.BatchDocumentStep], steps);
        Assert.Equal(2, (await new DocumentStore(rig.Context).ListOwnedAsync(TargetKind.Batch, copy.BatchId!)).Count);
    }
}
