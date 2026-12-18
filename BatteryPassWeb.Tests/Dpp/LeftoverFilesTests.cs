using System.Net;
using System.Reflection;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Look;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Decision 138, point 5 (package CL): stored files that nothing points to any more are listed for the team, with their
/// size and date, and never deleted. A file counts as used while a document record, a family's or model's picture, a
/// passport version or a battery names it. Document records whose model, batch, site, operator, battery or software
/// version is gone are listed too: they keep a file that nothing shows.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class LeftoverFilesTests(MongoFixture mongo)
{
    private const string Report = "resultsOfTestReportsProvingCompliance";

    private static async Task<DppDocument> UploadAsync(PublicationRig rig, string batchId, string text) =>
        (await PageTesting.Documents(rig).UploadAsync(PublicationTesting.Team, TargetKind.Batch, batchId, Report, new DocumentUpload("tests.pdf", DocumentTesting.Pdf(text), "Tests", "en-GB"))).Document!;

    private static async Task<string> EverythingAsync(PublicationRig rig)
    {
        var database = rig.Context.Database!;
        var names = (await (await database.ListCollectionNamesAsync()).ToListAsync()).Order(StringComparer.Ordinal);
        var lines = new List<string>();
        foreach (var name in names)
        {
            lines.Add($"{name}: {string.Join(",", (await database.GetCollection<BsonDocument>(name).Find(FilterDefinition<BsonDocument>.Empty).ToListAsync()).Select(document => document["_id"].ToString()))}");
        }

        return string.Join("\n", lines);
    }

    [Fact]
    public async Task AFileNothingPointsTo_ShouldBeListedWithItsSizeAndDate_AndNothingDeleted()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var documents = new DocumentStore(rig.Context);
        var used = await UploadAsync(rig, "batch-test-2026", "tests");
        var picture = await documents.UploadFileAsync("family.png", [1, 2, 3]);
        await rig.Store.SetFamilyPictureAsync("family-test", picture, "image/png");
        var leftover = await documents.UploadFileAsync("forgotten.pdf", DocumentTesting.Pdf("forgotten"));
        var before = await EverythingAsync(rig);

        var report = await LeftoverFiles.FindAsync(rig.Context.Database!);

        var file = Assert.Single(report.Files);
        Assert.Equal((leftover, "forgotten.pdf", (long)DocumentTesting.Pdf("forgotten").Length), (file.FileId, file.FileName, file.Length));
        Assert.InRange(file.UploadedAtUtc, DateTime.UtcNow.AddMinutes(-5), DateTime.UtcNow.AddMinutes(1));
        Assert.Equal(3, report.StoredFiles);
        Assert.DoesNotContain(report.Files, item => item.FileId == used.FileId || item.FileId == picture);
        Assert.Equal(before, await EverythingAsync(rig));
    }

    [Fact]
    public async Task AFileAPassportVersionOrABatteryNames_ShouldNotBeListed()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var documents = new DocumentStore(rig.Context);
        var inVersion = await documents.UploadFileAsync("in-version.pdf", DocumentTesting.Pdf("version"));
        var inBattery = await documents.UploadFileAsync("in-battery.pdf", DocumentTesting.Pdf("battery"));
        var database = rig.Context.Database!;
        await database.GetCollection<BsonDocument>(DppStore.Versions).InsertOneAsync(new BsonDocument { ["_id"] = "version-x", ["note"] = $"/files/{inVersion}" });
        await database.GetCollection<BsonDocument>(DppStore.Packs).UpdateOneAsync(
            Builders<BsonDocument>.Filter.Eq("_id", rig.PackId),
            Builders<BsonDocument>.Update.Set("someFile", inBattery));

        var report = await LeftoverFiles.FindAsync(database);

        Assert.Empty(report.Files);
    }

    [Fact]
    public async Task ADocumentRecordWhoseBatchIsGone_ShouldBeListed()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var kept = await UploadAsync(rig, "batch-test-2026", "tests");
        var database = rig.Context.Database!;
        await database.GetCollection<DppDocument>(DocumentStore.Records).InsertOneAsync(new DppDocument
        {
            Id = "doc-left-behind",
            OwnerKind = TargetKind.Batch,
            OwnerId = "batch-that-was-never-stored",
            Property = Report,
            FileName = kept.FileName,
            ContentType = kept.ContentType,
            Length = kept.Length,
            Sha256 = kept.Sha256,
            FileId = kept.FileId,
            Title = kept.Title,
            UploadedAtUtc = kept.UploadedAtUtc,
            UploadedBy = kept.UploadedBy,
        });

        var report = await LeftoverFiles.FindAsync(database);

        Assert.Empty(report.Files); // the file is still used by the batch's own record
        var record = Assert.Single(report.Records);
        Assert.Equal(("doc-left-behind", "batch", "batch-that-was-never-stored", "tests.pdf"), (record.DocumentId, record.OwnerKind, record.OwnerId, record.FileName));
    }

    [Fact]
    public async Task ACleanDatabase_ShouldListNothing()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await UploadAsync(rig, "batch-test-2026", "tests");

        var report = await LeftoverFiles.FindAsync(rig.Context.Database!);

        Assert.Empty(report.Files);
        Assert.Empty(report.Records);
    }

    [Fact]
    public void TheReport_ShouldBeTheTeamsOnly_AndOnlyRead()
    {
        Assert.Equal("AdminOnly", typeof(LeftoverFilesController).GetCustomAttribute<AuthorizeAttribute>()!.Policy);
        var actions = typeof(LeftoverFilesController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        var action = Assert.Single(actions);
        var verbs = action.GetCustomAttributes<HttpMethodAttribute>().SelectMany(attribute => attribute.HttpMethods).ToArray();
        Assert.Equal(["GET"], verbs);
    }

    [Fact]
    public async Task ARealRequest_ShouldBeRefusedToACustomerAdminAndAVisitor_AndServedToTheTeam()
    {
        // CL review: the role row above reads the attributes; this asks the running pipeline.
        await using var site = await ShellSite.StartAsync(mongo.NewContext());
        await new DocumentStore(site.Services.GetRequiredService<MongoContext>()).UploadFileAsync("forgotten.pdf", DocumentTesting.Pdf("forgotten"));
        const string path = "/admin/leftover-files";

        var visitor = await site.GetAsync(path);
        var customerAdmin = await site.GetAsync(path, claims: "admin@customer.example.test|Customer admin|clusterAdmin");
        var team = await site.GetAsync(path, claims: "team@example.test|Team|admin");

        Assert.Equal(HttpStatusCode.Redirect, visitor.Status);
        Assert.StartsWith("/login?ReturnUrl=", visitor.Location, StringComparison.Ordinal);
        Assert.Equal((HttpStatusCode.Redirect, "/not-allowed"), (customerAdmin.Status, customerAdmin.Location)); // the app's 403
        Assert.DoesNotContain("forgotten.pdf", visitor.Body + customerAdmin.Body, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, team.Status);
        Assert.Contains("forgotten.pdf", team.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePage_ShouldShowTheReport()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await new DocumentStore(rig.Context).UploadFileAsync("forgotten.pdf", DocumentTesting.Pdf("forgotten"));

        var page = Assert.IsType<ViewResult>(await new LeftoverFilesController(rig.Context).Index(CancellationToken.None));

        var report = Assert.IsType<LeftoverFilesReport>(page.Model);
        Assert.Equal("forgotten.pdf", Assert.Single(report.Files).FileName);
    }
}
