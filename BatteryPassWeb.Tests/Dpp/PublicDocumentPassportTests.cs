using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.EuView;
using BatteryPassWeb.Dpp.Signing;
using BatteryPassWeb.Dpp.Store;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Decision 101 (package D5, item 4): a public document kept in the app is linked by the app's download address, and the
/// passport carries that address like any web link: on the public page, in the BatteryPass-Ready data and in the EU view
/// (#28 is the only public document the EU view holds). The stored EU views and their proof (R2 round two, M2) still
/// validate with it. The team's battery page checks such a file against its SHA-256 like a restricted one.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class PublicDocumentPassportTests(MongoFixture mongo)
{
    private const string BatchId = "batch-test-2026";
    private const string Property = "euDeclarationOfConformity";

    [Fact]
    public async Task ThePublicPage_ShouldLinkTheUploadedFile_ByTheAppsAddress()
    {
        var (rig, address) = await PublishedWithAFileAsync();

        var page = (await PassportPagesTests.Pages(rig).SummaryAsync(Reader.Anonymous, PassportPagesTests.Identifier(rig)))!;

        var shown = page.Sections.SelectMany(section => section.Values).Single(value => value.Attribute.Property == Property);
        Assert.Contains(shown.Lines, line => line.Href == address && line.Text == "EU declaration of conformity");
    }

    [Fact]
    public async Task TheBatteryPassReadyData_ShouldHoldTheAppsAddress_AndItsProofShouldHold()
    {
        var (rig, address) = await PublishedWithAFileAsync();

        var data = await PublicPassportDataTests.DataAsync(PublicPassportDataTests.Controller(rig).SummaryJson(PassportPagesTests.Identifier(rig), CancellationToken.None));

        var link = PublicPassportDataTests.Find(data, AttributeCatalog.FindByProperty(Property)!)!;
        Assert.Equal(address, link["url"]!.GetValue<string>());
        Assert.Equal("application/pdf", link["contentType"]!.GetValue<string>());
        Assert.Equal(data["proof"]!["hash"]!.GetValue<string>(), CanonicalJson.Hash(PublicPassport.SignedPart(data)));
    }

    [Fact]
    public async Task TheStoredEuViews_ShouldCarryTheAppsAddress_AndStillValidate_WithTheirProof()
    {
        var (rig, address) = await PublishedWithAFileAsync();
        var published = (await SigningTesting.Passports(rig.Store).CurrentAsync(rig.PackId))!;
        var version = published.Version;
        var passport = PassportFilter.Cut(published.Passport, DppReaders.EuRegistry("ORG-TEST"), []);
        var answers = ModelAnswersOf.Answers((await rig.Store.GetAsync<BatteryModel>("model-test"))!);

        var stored = Assert.IsType<JsonObject>(version.EuViews);
        Assert.Equal(address, stored["pub"]![Property]!["url"]!.GetValue<string>());
        var served = EuServedViews.Served(version, passport, answers);

        Assert.False(served.BuiltOnRead);
        Assert.Equal(address, served.Document.Pub[Property]!["url"]!.GetValue<string>());
        Assert.Empty(EuSchemas.Load().CheckAll(served.Document.Combined()));
        Assert.True(PassportSigner.Verify(EuProof.SignedPart(stored["pub"]!.AsObject()), version.Proof!.EuPublicView!));
        Assert.NotNull(SigningTesting.Passports(rig.Store).EuPublicProof(version, served.Document.Pub));
    }

    [Fact]
    public async Task TheBatteryPage_ShouldCheckAnUploadedPublicFile_LikeARestrictedOne()
    {
        var (rig, _) = await PublishedWithAFileAsync();

        var files = (await BatteryTesting.Pages(rig).BatteryAsync(rig.PackId))!.Publication.Files;

        var file = Assert.Single(files, check => check.Document.Property == Property);
        Assert.True(file.Unchanged);
        Assert.Equal("declaration.pdf", file.Document.FileName);
    }

    /// <summary>A published battery whose batch's #28 is then a file uploaded to the app, which publishes a new version.</summary>
    private async Task<(PublicationRig Rig, string Address)> PublishedWithAFileAsync()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var before = (await rig.Store.GetActiveVersionAsync(rig.PackId))!.Number;
        var result = await PageTesting.Documents(rig).UploadAsync(PublicationTesting.Team, TargetKind.Batch, BatchId, Property, new DocumentUpload("declaration.pdf", DocumentTesting.Pdf("declaration"), "EU declaration of conformity", "en-GB"));
        Assert.Null(result.Problem);
        Assert.Equal(before + 1, (await rig.Store.GetActiveVersionAsync(rig.PackId))!.Number);
        var address = DocumentTesting.Links.DocumentUrl(result.Document!.Id);
        Assert.StartsWith("http", address, StringComparison.Ordinal);
        return (rig, address);
    }
}
