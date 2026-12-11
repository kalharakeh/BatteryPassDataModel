using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Store;
using Microsoft.AspNetCore.Mvc;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// D5 review 1, F5: a passport a newer one replaced (inactive) stays readable by anyone, so the public files it links
/// must still download for a visitor rather than send them to the sign-in page. Restricted files keep J-6 as it was: an
/// inactive passport doesn't open them.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class ReplacedPassportPublicFileTests(MongoFixture mongo)
{
    [Fact]
    public async Task APublicFileOfAReplacedPassport_ShouldStillDownloadForAVisitor()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var uploaded = await PublicDocumentUploadTests.UploadDeclarationAsync(rig);
        var restricted = (await PageTesting.Documents(rig).UploadAsync(PublicationTesting.Team, TargetKind.Batch, "batch-test-2026", "resultsOfTestReportsProvingCompliance", new DocumentUpload("tests.pdf", DocumentTesting.Pdf("tests")))).Document!;

        await rig.Publication.InactivateAsync(PublicationTesting.Team, rig.PackId, "replaced by a new passport");
        Assert.Equal(DppStatuses.Inactive, await rig.Store.PassportStatusAsync(rig.PackId));

        var result = Assert.IsType<FileStreamResult>(await PublicDocumentUploadTests.Controller(rig, null).Document(uploaded.Id, CancellationToken.None));
        Assert.Equal(DocumentTesting.Pdf("declaration"), await PublicDocumentUploadTests.BytesAsync(result));
        Assert.NotNull(await PageTesting.Documents(rig).ReadAsync(Reader.Anonymous, uploaded.Id));
        Assert.Null(await PageTesting.Documents(rig).ReadAsync(Reader.Anonymous, restricted.Id));
        Assert.IsType<ChallengeResult>(await PublicDocumentUploadTests.Controller(rig, null).Document(restricted.Id, CancellationToken.None));
    }
}
