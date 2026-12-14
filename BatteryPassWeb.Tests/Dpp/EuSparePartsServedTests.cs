using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.EuView;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Decision 140 (c), package EV, on the path a battery really takes: two uploaded documents for #46 and #47, a published
/// version, the EU view as the registry is served it and the line on the team's battery page.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class EuSparePartsServedTests(MongoFixture mongo)
{
    private const string ModelId = "model-test";
    private static readonly Reader Registry = DppReaders.EuRegistry("ORG-TEST");

    private static BatteryPages Pages(PublicationRig rig) => new(
        rig.Store,
        PageTesting.Editor(rig),
        BatteryTesting.Creation(rig),
        rig.Publication,
        new DocumentStore(rig.Context),
        DocumentTesting.Links,
        new ClusterRepository(rig.Context),
        new ApplicationAuditService(rig.Context),
        StatusChangeTests.Pages(rig),
        passports: SigningTesting.Passports(rig.Store));

    private static async Task<(string PartNumbers, string Sources)> UploadAsync(PublicationRig rig, byte[] partNumbers, byte[] sources)
    {
        var service = DocumentServiceTests.Service(rig);
        var first = await service.UploadAsync(PublicationTesting.Team, TargetKind.Model, ModelId, "partNumbersForComponents", new DocumentUpload("part-numbers.pdf", partNumbers));
        var second = await service.UploadAsync(PublicationTesting.Team, TargetKind.Model, ModelId, "informationOnSourcesOfSpareParts", new DocumentUpload("sources.pdf", sources));
        Assert.Null(first.Problem);
        Assert.Null(second.Problem);
        return (DocumentTesting.Links.DocumentUrl(first.Document!.Id), DocumentTesting.Links.DocumentUrl(second.Document!.Id));
    }

    private const string Line = "Spare parts document: only one document can be sent: #46 Part numbers for components was sent, #47 Information on sources of spare parts wasn't";

    [Fact]
    public async Task TwoDifferentUploadedDocuments_ShouldSendThePartNumbers_AndSayOnTheBatteryPageThatOnlyOneWasSent()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var (partNumbers, _) = await UploadAsync(rig, DocumentTesting.Pdf("part numbers"), DocumentTesting.Pdf("sources of spare parts"));
        Assert.Null((await rig.Publication.PublishAsync(PublicationTesting.Team, rig.PackId)).Problem);

        var published = (await SigningTesting.Passports(rig.Store).CurrentAsync(rig.PackId))!;
        var model = (await rig.Store.GetAsync<BatteryPassWeb.Dpp.Store.BatteryModel>(ModelId))!;
        var served = EuServedViews.Served(published.Version, PassportFilter.Cut(published.Passport, Registry, []), BatteryPassWeb.Dpp.Editing.ModelAnswersOf.Answers(model));

        Assert.Equal(partNumbers, served.Document.Res1["sparePartReplacementDetails"]!["url"]!.GetValue<string>());
        Assert.Empty(EuSchemas.Load().Check(EuViewName.Res1, served.Document.Res1));
        var check = (await Pages(rig).BatteryAsync(rig.PackId))!.EuView!;
        Assert.True(check.Passes);
        Assert.Equal([Line], check.SentInPart);
    }

    [Fact]
    public async Task TwoUploadsOfTheSameFile_ShouldBeOneDocument_WithNoLineOnTheBatteryPage()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var same = DocumentTesting.Pdf("one catalogue for both");
        var (partNumbers, sources) = await UploadAsync(rig, same, same);
        Assert.NotEqual(partNumbers, sources); // each upload has its own address
        Assert.Null((await rig.Publication.PublishAsync(PublicationTesting.Team, rig.PackId)).Problem);

        var check = (await Pages(rig).BatteryAsync(rig.PackId))!.EuView!;

        Assert.True(check.Passes);
        Assert.Empty(check.SentInPart);
    }
}
