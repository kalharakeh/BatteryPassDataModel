using System.Security.Cryptography;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.GridFS;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package DD: the same bytes are stored once. Two document records with the same file (same SHA-256 and length) share
/// one stored file, each keeping its own record, owner, title and access rules. A stored file is deleted only when no
/// record points to it any more.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class SharedDocumentFileTests(MongoFixture mongo)
{
    private const string ModelId = "model-test";
    private const string BatchId = "batch-test-2026";
    private const string Declaration = "euDeclarationOfConformity";
    private const string DueDiligence = "informationOfDueDiligenceReport";
    private const string TestReport = "resultsOfTestReportsProvingCompliance";

    [Fact]
    public async Task TheSameBytesUploadedForTwoRecords_ShouldShareOneStoredFile_EachKeepingItsOwnRecord()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var documents = PageTesting.Documents(rig);
        var bytes = DocumentTesting.Pdf("article 74");

        var onBatch = await UploadAsync(documents, TargetKind.Batch, BatchId, Declaration, new DocumentUpload("declaration.pdf", bytes, "EU declaration", "en-GB"));
        var onModel = await UploadAsync(documents, TargetKind.Model, ModelId, DueDiligence, new DocumentUpload("due-diligence.pdf", bytes, "Due diligence", "sv-SE"));

        Assert.Equal(1, await FilesAsync(rig));
        Assert.NotEqual(onBatch.Id, onModel.Id);
        Assert.Equal(onBatch.FileId, onModel.FileId);
        Assert.Equal((TargetKind.Batch, BatchId, Declaration, "declaration.pdf", "EU declaration", "en-GB"), (onBatch.OwnerKind, onBatch.OwnerId, onBatch.Property, onBatch.FileName, onBatch.Title, onBatch.Language));
        Assert.Equal((TargetKind.Model, ModelId, DueDiligence, "due-diligence.pdf", "Due diligence", "sv-SE"), (onModel.OwnerKind, onModel.OwnerId, onModel.Property, onModel.FileName, onModel.Title, onModel.Language));
        Assert.Equal(bytes, (await documents.ReadAsync(Team(), onBatch.Id))!.Content);
        Assert.Equal(bytes, (await documents.ReadAsync(Team(), onModel.Id))!.Content);
    }

    [Fact]
    public async Task DifferentBytesWithTheSameName_ShouldBeStoredApart()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var documents = PageTesting.Documents(rig);

        var first = await UploadAsync(documents, TargetKind.Batch, BatchId, Declaration, new DocumentUpload("declaration.pdf", DocumentTesting.Pdf("first")));
        var second = await UploadAsync(documents, TargetKind.Model, ModelId, DueDiligence, new DocumentUpload("declaration.pdf", DocumentTesting.Pdf("second")));

        Assert.Equal(2, await FilesAsync(rig));
        Assert.NotEqual(first.FileId, second.FileId);
        Assert.Equal(DocumentTesting.Pdf("first"), (await documents.ReadAsync(Team(), first.Id))!.Content);
        Assert.Equal(DocumentTesting.Pdf("second"), (await documents.ReadAsync(Team(), second.Id))!.Content);
    }

    [Fact]
    public async Task ARecordWithTheSameHashButAnotherLength_ShouldNotBeShared()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var store = new DocumentStore(rig.Context);
        var bytes = DocumentTesting.Pdf("length");
        var other = await store.UploadFileAsync("other.pdf", DocumentTesting.Pdf("something else entirely"));
        await store.InsertAsync(Record("doc-forged", other, Sha(bytes), bytes.LongLength + 1));

        var uploaded = await UploadAsync(PageTesting.Documents(rig), TargetKind.Batch, BatchId, Declaration, new DocumentUpload("declaration.pdf", bytes));

        Assert.NotEqual(other, uploaded.FileId);
        Assert.Equal(bytes, await store.DownloadAsync(uploaded));
    }

    [Fact]
    public async Task ARecordWhoseStoredFileIsGone_ShouldNotBeShared()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var documents = PageTesting.Documents(rig);
        var bytes = DocumentTesting.Pdf("gone");
        var first = await UploadAsync(documents, TargetKind.Batch, BatchId, Declaration, new DocumentUpload("declaration.pdf", bytes));
        await new GridFSBucket(rig.Context.Database!, new GridFSBucketOptions { BucketName = DocumentStore.Bucket }).DeleteAsync(ObjectId.Parse(first.FileId));

        var second = await UploadAsync(documents, TargetKind.Model, ModelId, DueDiligence, new DocumentUpload("declaration.pdf", bytes));

        Assert.NotEqual(first.FileId, second.FileId);
        Assert.Equal(bytes, (await documents.ReadAsync(Team(), second.Id))!.Content);
    }

    [Fact]
    public async Task ARestrictedAndAPublicRecordWithTheSameBytes_ShouldEachKeepTheirOwnRules()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var documents = PageTesting.Documents(rig);
        var bytes = DocumentTesting.Pdf("same bytes, two audiences");
        var restricted = await UploadAsync(documents, TargetKind.Batch, BatchId, TestReport, new DocumentUpload("tests.pdf", bytes));
        var open = await UploadAsync(documents, TargetKind.Batch, BatchId, Declaration, new DocumentUpload("declaration.pdf", bytes));
        Assert.Equal(restricted.FileId, open.FileId);

        Assert.Null(await documents.ReadAsync(Reader.Anonymous, restricted.Id));
        Assert.Null(await documents.OpenAsync(Reader.Anonymous, restricted.Id));
        Assert.IsType<ChallengeResult>(await PublicDocumentUploadTests.Controller(rig, null).Document(restricted.Id, CancellationToken.None));

        Assert.Equal(bytes, (await documents.ReadAsync(Reader.Anonymous, open.Id))!.Content);
        var served = Assert.IsType<FileStreamResult>(await PublicDocumentUploadTests.Controller(rig, null).Document(open.Id, CancellationToken.None));
        Assert.Equal(bytes, await PublicDocumentUploadTests.BytesAsync(served));

        var stream = (await documents.OpenAsync(Reader.Anonymous, open.Id))!;
        await stream.Content.DisposeAsync();
        Assert.True(stream.OpenToAnyone);
        Assert.Equal(open.Id, stream.Document.Id);
    }

    [Fact]
    public async Task DeletingOneOfTwoRecordsSharingAFile_ShouldKeepTheFile_AndDeletingTheLastShouldRemoveIt()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var documents = PageTesting.Documents(rig);
        var store = new DocumentStore(rig.Context);
        var bytes = DocumentTesting.Pdf("shared");
        var first = await UploadAsync(documents, TargetKind.Batch, BatchId, Declaration, new DocumentUpload("declaration.pdf", bytes));
        var second = await UploadAsync(documents, TargetKind.Model, ModelId, DueDiligence, new DocumentUpload("declaration.pdf", bytes));

        await store.DeleteAsync(first);

        Assert.Null(await store.GetAsync(first.Id));
        Assert.Equal(bytes, (await documents.ReadAsync(Team(), second.Id))!.Content);
        Assert.Equal(1, await FilesAsync(rig));

        await store.DeleteAsync(second);

        Assert.Equal(0, await FilesAsync(rig));
    }

    [Fact]
    public async Task DeleteMany_ShouldKeepAFileAnotherRecordStillUses_AndRemoveItWithTheLast()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var store = new DocumentStore(rig.Context);
        var bytes = DocumentTesting.Pdf("many");
        var documents = PageTesting.Documents(rig);
        var one = await UploadAsync(documents, TargetKind.Batch, BatchId, Declaration, new DocumentUpload("a.pdf", bytes));
        var two = await UploadAsync(documents, TargetKind.Batch, BatchId, TestReport, new DocumentUpload("b.pdf", bytes));
        var three = await UploadAsync(documents, TargetKind.Model, ModelId, DueDiligence, new DocumentUpload("c.pdf", bytes));

        await store.DeleteManyAsync([one.Id, two.Id]);

        Assert.Equal(bytes, await store.DownloadAsync(three));
        Assert.Equal(1, await FilesAsync(rig));

        await store.DeleteManyAsync([three.Id]);

        Assert.Equal(0, await FilesAsync(rig));
    }

    [Fact]
    public async Task DeleteOwned_ShouldKeepAFileAnotherOwnersRecordStillUses()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var store = new DocumentStore(rig.Context);
        var documents = PageTesting.Documents(rig);
        var bytes = DocumentTesting.Pdf("owned");
        await UploadAsync(documents, TargetKind.Batch, BatchId, Declaration, new DocumentUpload("a.pdf", bytes));
        await UploadAsync(documents, TargetKind.Batch, BatchId, TestReport, new DocumentUpload("b.pdf", bytes));
        var kept = await UploadAsync(documents, TargetKind.Model, ModelId, DueDiligence, new DocumentUpload("c.pdf", bytes));

        await store.DeleteOwnedAsync(TargetKind.Batch, BatchId);

        Assert.Empty(await store.ListOwnedAsync(TargetKind.Batch, BatchId));
        Assert.Equal(bytes, await store.DownloadAsync(kept));

        await store.DeleteOwnedAsync(TargetKind.Model, ModelId);

        Assert.Equal(0, await FilesAsync(rig));
    }

    [Fact]
    public async Task DeleteFile_ShouldKeepAFileARecordStillUses_AndDeleteOneNoRecordUses()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var store = new DocumentStore(rig.Context);
        var used = await UploadAsync(PageTesting.Documents(rig), TargetKind.Batch, BatchId, Declaration, new DocumentUpload("a.pdf", DocumentTesting.Pdf("used")));
        var picture = await store.UploadFileAsync("picture.png", DocumentTesting.Png());

        await store.DeleteFileAsync(used.FileId);
        await store.DeleteFileAsync(picture);

        Assert.Equal(DocumentTesting.Pdf("used"), await store.DownloadAsync(used));
        Assert.Equal(1, await FilesAsync(rig));
        Assert.Null(await store.FileNameAsync(picture));
    }

    [Fact]
    public async Task WithdrawingAnAccidentReport_ShouldKeepTheBytesOfAnotherRecordWithTheSameFile()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var documents = PageTesting.Documents(rig);
        var bytes = DocumentTesting.Pdf("report bytes");
        var report = (await documents.AddAccidentReportAsync(PublicationTesting.Team, rig.PackId, new DocumentUpload("accident.pdf", bytes))).Document!;
        var test = await UploadAsync(documents, TargetKind.Batch, BatchId, TestReport, new DocumentUpload("tests.pdf", bytes));
        Assert.Equal(report.FileId, test.FileId);

        Assert.Null(await documents.WithdrawAccidentReportAsync(PublicationTesting.Team, rig.PackId, report.Id, "sent by mistake"));

        Assert.Null(await documents.ReadAsync(Team(), report.Id));
        Assert.Equal(bytes, (await documents.ReadAsync(Team(), test.Id))!.Content);
    }

    [Fact]
    public async Task TheRecords_ShouldHaveAnIndexForFindingAFileByItsHash()
    {
        var context = mongo.NewContext();
        await new DocumentStore(context).EnsureIndexesAsync();

        var indexes = await (await context.Database!.GetCollection<BsonDocument>(DocumentStore.Records).Indexes.ListAsync()).ToListAsync();

        var sha = Assert.Single(indexes, index => index["name"] == "sha256_length");
        Assert.Equal(new BsonDocument { ["Sha256"] = 1, ["Length"] = 1 }, sha["key"].AsBsonDocument);
        Assert.False(sha.GetValue("unique", false).ToBoolean());
    }

    internal static async Task<long> FilesAsync(PublicationRig rig) =>
        await rig.Context.Database!.GetCollection<BsonDocument>($"{DocumentStore.Bucket}.files").CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty);

    private static Reader Team() => Reader.With("team@example.com", ReaderRole.Team);

    private static async Task<DppDocument> UploadAsync(DocumentService documents, TargetKind owner, string ownerId, string property, DocumentUpload upload)
    {
        var result = await documents.UploadAsync(PublicationTesting.Team, owner, ownerId, property, upload);
        Assert.Null(result.Problem);
        return result.Document!;
    }

    private static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static DppDocument Record(string id, string fileId, string sha256, long length) => new()
    {
        Id = id,
        OwnerKind = TargetKind.Model,
        OwnerId = "model-other",
        Property = "dismantlingInformation",
        FileName = "other.pdf",
        ContentType = "application/pdf",
        Length = length,
        Sha256 = sha256,
        FileId = fileId,
        Title = "Other",
        UploadedAtUtc = DppStoreTesting.Now.UtcDateTime,
        UploadedBy = "team@example.com",
    };
}
