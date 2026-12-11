using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using MongoDB.Bson;
using MongoDB.Driver.GridFS;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// D5 review 1, F1: the battery page checks each uploaded file against its SHA-256 once. A stored file never changes (a
/// new upload is a new document and a new file), so the page keeps the result by document, file and hash and doesn't
/// pull the files from the database again on each view. A file found changed or missing is checked again next time.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class BatteryFileCheckCacheTests(MongoFixture mongo)
{
    [Fact]
    public async Task ASecondView_ShouldNotReadTheFilesAgain()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var uploaded = (await PageTesting.Documents(rig).UploadAsync(PublicationTesting.Team, TargetKind.Batch, "batch-test-2026", "euDeclarationOfConformity", new DocumentUpload("declaration.pdf", DocumentTesting.Pdf("declaration")))).Document!;
        var pages = BatteryTesting.Pages(rig);
        Assert.True(Check(await pages.BatteryAsync(rig.PackId), uploaded).Unchanged);

        // The bytes go: a page that read them again would say the file changed.
        await RemoveBytesAsync(rig, uploaded);

        Assert.True(Check(await pages.BatteryAsync(rig.PackId), uploaded).Unchanged);
        Assert.False(Check(await BatteryTesting.Pages(rig).BatteryAsync(rig.PackId), uploaded).Unchanged); // a fresh start reads them
    }

    [Fact]
    public async Task AFileFoundChanged_ShouldBeCheckedAgain_NotRemembered()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var uploaded = (await PageTesting.Documents(rig).UploadAsync(PublicationTesting.Team, TargetKind.Batch, "batch-test-2026", "euDeclarationOfConformity", new DocumentUpload("declaration.pdf", DocumentTesting.Pdf("declaration")))).Document!;
        var pages = BatteryTesting.Pages(rig);

        Assert.False(await pages.UnchangedAsync(OtherHash(uploaded)));
        Assert.True(await pages.UnchangedAsync(uploaded));
        await RemoveBytesAsync(rig, uploaded);
        Assert.False(await pages.UnchangedAsync(OtherHash(uploaded)));
    }

    /// <summary>
    /// The stored bytes go while the record stays (DeleteFileAsync keeps a file a record uses, package DD).
    /// </summary>
    private static Task RemoveBytesAsync(PublicationRig rig, DppDocument document) =>
        new GridFSBucket(rig.Context.Database!, new GridFSBucketOptions { BucketName = DocumentStore.Bucket }).DeleteAsync(ObjectId.Parse(document.FileId));

    /// <summary>The same document as if a different hash had been recorded: the file doesn't match it.</summary>
    private static DppDocument OtherHash(DppDocument d) => new()
    {
        Id = d.Id, OwnerKind = d.OwnerKind, OwnerId = d.OwnerId, Property = d.Property, FileName = d.FileName, ContentType = d.ContentType,
        Length = d.Length, Sha256 = new string('0', 64), FileId = d.FileId, Title = d.Title, Language = d.Language,
        UploadedAtUtc = d.UploadedAtUtc, UploadedBy = d.UploadedBy,
    };

    private static FileCheck Check(BatteryPage? view, DppDocument document) =>
        Assert.Single(view!.Publication.Files, file => file.Document.Id == document.Id);
}
