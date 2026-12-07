using System.Reflection;
using System.Security.Claims;
using BatteryPassWeb.Configuration;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Forms;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Decision 101 (package D5): a public document of a model or batch may be a file uploaded to the app as well as a web
/// link. The file is kept like a restricted one, the value holds the app's address, and anyone may download it once a
/// published passport uses it. Restricted documents keep their audience.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class PublicDocumentUploadTests(MongoFixture mongo)
{
    private const string ModelId = "model-test";
    private const string BatchId = "batch-test-2026";

    [Fact]
    public void ThePublicDocumentSlots_ShouldBeEveryLinkFormOfAModelOrBatch()
    {
        var links = AttributeCatalog.All
            .Where(attribute => attribute.Storage is StorageLocation.Model or StorageLocation.Batch or StorageLocation.Version or StorageLocation.VersionWithPackOverride)
            .Where(attribute => AttributeFormsTests.Forms.For(attribute).Kind == FormKind.Link)
            .Select(attribute => attribute.Property)
            .Order(StringComparer.Ordinal);

        Assert.Equal(links, DppLinks.PublicDocumentProperties.Order(StringComparer.Ordinal));
        Assert.Equal([23, 24, 25, 28, 38, 54, 55, 56], DppLinks.PublicDocumentProperties.Select(property => AttributeCatalog.FindByProperty(property)!.Number).Order());
        Assert.Empty(DppLinks.PublicDocumentProperties.Intersect(DppLinks.RestrictedDocumentProperties));
    }

    [Theory]
    [InlineData(TargetKind.Batch, BatchId, "euDeclarationOfConformity")]
    [InlineData(TargetKind.Model, ModelId, "informationOfDueDiligenceReport")]
    public async Task UploadForAPublicDocument_ShouldStoreTheFileAndLinkTheAttributeToTheAppsAddress(TargetKind owner, string ownerId, string property)
    {
        var rig = await PublicationTesting.RigAsync(mongo);

        var result = await PageTesting.Documents(rig).UploadAsync(PublicationTesting.Team, owner, ownerId, property, new DocumentUpload("C:\\docs\\declaration.pdf", DocumentTesting.Pdf("doc"), "EU declaration", "en-GB"));

        Assert.Null(result.Problem);
        var document = result.Document!;
        Assert.Equal(("declaration.pdf", "application/pdf", property, owner), (document.FileName, document.ContentType, document.Property, document.OwnerKind));
        var values = owner == TargetKind.Batch ? (await rig.Store.GetAsync<ProductionBatch>(ownerId))!.Values : (await rig.Store.GetAsync<BatteryModel>(ownerId))!.Values;
        var link = values[property].Value;
        Assert.Equal(DocumentTesting.Links.DocumentUrl(document.Id), link["url"]!.GetValue<string>());
        Assert.Equal("application/pdf", link["contentType"]!.GetValue<string>());
        Assert.Equal("EU declaration", link["resourceTitle"]!.GetValue<string>());
        Assert.Equal("en-GB", link["language"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("not a pdf at all", 0, "only PDF, PNG and JPEG")]
    [InlineData("", 0, "empty")]
    [InlineData("%PDF-1.7 a little too long", 10, "upload limit")]
    public async Task AnUnacceptableFileForAPublicDocument_ShouldBeRefusedAndNothingStored(string text, long limit, string expected)
    {
        var rig = await PublicationTesting.RigAsync(mongo);

        var result = await DocumentServiceTests.Service(rig, maxUploadBytes: limit).UploadAsync(PublicationTesting.Team, TargetKind.Batch, BatchId, "euDeclarationOfConformity", new DocumentUpload("doc.pdf", System.Text.Encoding.ASCII.GetBytes(text)));

        Assert.Contains(expected, result.Problem, StringComparison.Ordinal);
        Assert.Empty(await new DocumentStore(rig.Context).ListAsync(TargetKind.Batch, BatchId, "euDeclarationOfConformity"));
    }

    [Theory]
    [InlineData("cluster-admin", TargetKind.Batch, BatchId, "euDeclarationOfConformity", "only the team")]
    [InlineData("team", TargetKind.Model, ModelId, "batteryMass", "isn't a document")]
    [InlineData("team", TargetKind.Model, ModelId, "euDeclarationOfConformity", "batch")]
    public async Task AWrongPublicUpload_ShouldBeRefused(string sender, TargetKind owner, string ownerId, string property, string expected)
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var who = sender == "team" ? PublicationTesting.Team : ChangeSender.ClusterAdmin("admin@example.com", "cluster-test");

        var result = await PageTesting.Documents(rig).UploadAsync(who, owner, ownerId, property, new DocumentUpload("file.pdf", DocumentTesting.Pdf()));

        Assert.Null(result.Document);
        Assert.Contains(expected, result.Problem, StringComparison.Ordinal);
        Assert.Empty(await new DocumentStore(rig.Context).ListOwnedAsync(owner, ownerId));
    }

    [Fact]
    public async Task APublishedPublicFile_ShouldBeServedToAnAnonymousVisitor_WithItsTypeAndASafeName()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var uploaded = await UploadDeclarationAsync(rig, "Declaration \"final\"\r\nX-Bad: 1.pdf");
        var controller = Controller(rig, null);

        var result = Assert.IsType<FileStreamResult>(await controller.Document(uploaded.Id, CancellationToken.None));

        Assert.Equal("application/pdf", result.ContentType);
        Assert.Equal(DocumentTesting.Pdf("declaration"), await BytesAsync(result));
        var headers = controller.Response.Headers;
        Assert.Equal("nosniff", headers.XContentTypeOptions.ToString());
        var disposition = headers.ContentDisposition.ToString();
        Assert.StartsWith("inline; filename=", disposition, StringComparison.Ordinal);
        Assert.Equal("Declaration _final___X-Bad_ 1.pdf", uploaded.FileName); // no control characters, quotes or colons
        Assert.Contains("filename=\"Declaration _final___X-Bad_ 1.pdf\"", disposition, StringComparison.Ordinal);
        Assert.DoesNotContain('\r', disposition);
        Assert.DoesNotContain('\n', disposition);
        Assert.False(headers.ContainsKey("X-Restricted-Data-Notice"));
    }

    [Fact]
    public async Task AnUnpublishedPublicFile_ShouldStayTheTeams()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var uploaded = await UploadDeclarationAsync(rig);

        Assert.IsType<ChallengeResult>(await Controller(rig, null).Document(uploaded.Id, CancellationToken.None));
        await BytesAsync(Assert.IsType<FileStreamResult>(await Controller(rig, "team@example.com", AccessControlService.RoleAdmin).Document(uploaded.Id, CancellationToken.None)));
    }

    [Fact]
    public async Task ARestrictedFile_ShouldStillBeRefusedToAnAnonymousVisitor()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var documents = PageTesting.Documents(rig);
        var restricted = (await documents.UploadAsync(PublicationTesting.Team, TargetKind.Batch, BatchId, "resultsOfTestReportsProvingCompliance", new DocumentUpload("tests.pdf", DocumentTesting.Pdf()))).Document!;
        var open = await UploadDeclarationAsync(rig);

        Assert.IsType<ChallengeResult>(await Controller(rig, null).Document(restricted.Id, CancellationToken.None));
        Assert.Null(await documents.ReadAsync(Reader.Anonymous, restricted.Id));
        Assert.NotNull(await documents.ReadAsync(Reader.Anonymous, open.Id));
    }

    [Fact]
    public async Task ReplacingAPublishedPublicFile_ShouldKeepTheOldFileForTheOldVersion()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var first = await UploadDeclarationAsync(rig);
        var firstVersion = (await rig.Store.GetActiveVersionAsync(rig.PackId))!.Number;

        var second = (await PageTesting.Documents(rig).UploadAsync(PublicationTesting.Team, TargetKind.Batch, BatchId, "euDeclarationOfConformity", new DocumentUpload("declaration-2.pdf", DocumentTesting.Pdf("second")))).Document!;

        Assert.Equal(firstVersion + 1, (await rig.Store.GetActiveVersionAsync(rig.PackId))!.Number);
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(DocumentTesting.Links.DocumentUrl(second.Id), (await rig.Store.GetAsync<ProductionBatch>(BatchId))!.Values["euDeclarationOfConformity"].Value["url"]!.GetValue<string>());
        var old = Assert.IsType<FileStreamResult>(await Controller(rig, null).Document(first.Id, CancellationToken.None));
        Assert.Equal(DocumentTesting.Pdf("declaration"), await BytesAsync(old));
        Assert.Equal(DocumentTesting.Pdf("second"), await BytesAsync(Assert.IsType<FileStreamResult>(await Controller(rig, null).Document(second.Id, CancellationToken.None))));
    }

    [Fact]
    public void TheDocumentAddress_ShouldHaveThePublicReadLimit()
    {
        var method = typeof(DppController).GetMethod(nameof(DppController.Document))!;

        Assert.Equal(SecurityRateLimitPolicyNames.PublicDataRead, method.GetCustomAttribute<EnableRateLimitingAttribute>()?.PolicyName);
    }

    /// <summary>The bytes a streamed download sends; the stream is disposed.</summary>
    internal static async Task<byte[]> BytesAsync(FileStreamResult result)
    {
        using var copy = new MemoryStream();
        await using (result.FileStream)
        {
            await result.FileStream.CopyToAsync(copy);
        }

        return copy.ToArray();
    }

    internal static async Task<DppDocument> UploadDeclarationAsync(PublicationRig rig, string fileName = "declaration.pdf")
    {
        var result = await PageTesting.Documents(rig).UploadAsync(PublicationTesting.Team, TargetKind.Batch, BatchId, "euDeclarationOfConformity", new DocumentUpload(fileName, DocumentTesting.Pdf("declaration"), "EU declaration of conformity", "en-GB"));
        Assert.Null(result.Problem);
        return result.Document!;
    }

    internal static DppController Controller(PublicationRig rig, string? email, string role = "member")
    {
        var http = new DefaultHttpContext
        {
            User = email is null ? new ClaimsPrincipal(new ClaimsIdentity()) : TestAccounts.SignedIn(rig.Context, email, role),
        };
        var documents = PageTesting.Documents(rig);
        return new DppController(new DppReaders(new ClusterRepository(rig.Context)), documents, new ReaderPages(rig.Store, documents))
        {
            ControllerContext = new ControllerContext { HttpContext = http },
        };
    }
}
