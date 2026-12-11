using System.Net;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Mvc;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// D5 review 1, F2: a document is streamed from the database, not read whole into memory. A public file that anyone may
/// download (its record has a published passport) may be kept by the browser: an ETag of its SHA-256, a public
/// Cache-Control, and 304 when the browser already has it. A restricted file, and the team's read of a file not yet open
/// to anyone, stay "private, no-store".
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class PublicDocumentDownloadTests(MongoFixture mongo)
{
    [Fact]
    public async Task APublishedPublicFile_ShouldBeStreamed_WithItsHashAsETag_AndBeCacheable()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var uploaded = await PublicDocumentUploadTests.UploadDeclarationAsync(rig);
        var controller = PublicDocumentUploadTests.Controller(rig, null);

        var result = Assert.IsType<FileStreamResult>(await controller.Document(uploaded.Id, CancellationToken.None));

        Assert.Equal("application/pdf", result.ContentType);
        Assert.Equal($"\"{uploaded.Sha256}\"", result.EntityTag?.Tag.ToString());
        Assert.True(result.EnableRangeProcessing);
        Assert.Equal("public, max-age=3600", controller.Response.Headers.CacheControl.ToString());
        using var copy = new MemoryStream();
        await using (result.FileStream)
        {
            await result.FileStream.CopyToAsync(copy);
        }

        Assert.Equal(DocumentTesting.Pdf("declaration"), copy.ToArray());
    }

    [Fact]
    public async Task ARestrictedFile_ShouldBeStreamed_ButNeverCached()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var restricted = (await PageTesting.Documents(rig).UploadAsync(PublicationTesting.Team, TargetKind.Batch, "batch-test-2026", "resultsOfTestReportsProvingCompliance", new DocumentUpload("tests.pdf", DocumentTesting.Pdf("tests")))).Document!;
        var controller = PublicDocumentUploadTests.Controller(rig, "team@example.com", AccessControlService.RoleAdmin);

        var result = Assert.IsType<FileStreamResult>(await controller.Document(restricted.Id, CancellationToken.None));
        await result.FileStream.DisposeAsync();

        Assert.Null(result.EntityTag);
        Assert.Equal("private, no-store", controller.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task TheTeamsReadOfAPublicFileNotYetOpenToAnyone_ShouldNotBeCached()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var uploaded = await PublicDocumentUploadTests.UploadDeclarationAsync(rig);
        var controller = PublicDocumentUploadTests.Controller(rig, "team@example.com", AccessControlService.RoleAdmin);

        var result = Assert.IsType<FileStreamResult>(await controller.Document(uploaded.Id, CancellationToken.None));
        await result.FileStream.DisposeAsync();

        Assert.Null(result.EntityTag);
        Assert.Equal("private, no-store", controller.Response.Headers.CacheControl.ToString());
    }

    /// <summary>Over real HTTP: a visitor's browser that has the file gets 304 and no body.</summary>
    [Fact]
    public async Task ABrowserThatHasThePublicFile_ShouldGet304()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var uploaded = await PublicDocumentUploadTests.UploadDeclarationAsync(rig);
        await using var site = await PublicDataHttpTests.SiteForAsync(rig);
        var address = $"/dpp/documents/{uploaded.Id}";

        using var first = await site.SendAsync(new HttpRequestMessage(HttpMethod.Get, address));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(DocumentTesting.Pdf("declaration"), await first.Content.ReadAsByteArrayAsync());
        Assert.Equal($"\"{uploaded.Sha256}\"", first.Headers.ETag?.Tag);
        Assert.True(first.Headers.CacheControl?.Public);
        Assert.Equal("nosniff", first.Headers.GetValues("X-Content-Type-Options").Single());

        var again = new HttpRequestMessage(HttpMethod.Get, address);
        again.Headers.TryAddWithoutValidation("If-None-Match", first.Headers.ETag!.Tag);
        using var second = await site.SendAsync(again);

        Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);
        Assert.Empty(await second.Content.ReadAsByteArrayAsync());
    }
}
