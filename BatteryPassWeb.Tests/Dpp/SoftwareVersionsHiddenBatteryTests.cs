using System.Text.Json;
using System.Text.Json.Nodes;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Uploads;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using static BatteryPassWeb.Tests.Dpp.SoftwareVersionsHiddenTesting;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package SVS (decision 127), points 2 to 6, with DPP_SOFTWARE_VERSIONS off: Create battery has no picker and the
/// battery gets its model's version; the API's softwareVersion never causes a refusal and the answers leave it out; the
/// battery page has no "Software version" fact and lists a version's missing values under the model; an upload says
/// nothing of the export's software number; and a battery made this way publishes without "Software version is missing".
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class SoftwareVersionsHiddenBatteryTests(MongoFixture mongo)
{
    [Fact]
    public async Task NewBattery_ShouldOfferNoVersions_WhenHidden()
    {
        var rig = await PublicationTesting.RigAsync(mongo);

        var page = await Batteries(rig).NewAsync(batchId: rig.Seed.Sources.Batch.Id);

        Assert.False(page.ShowsSoftwareVersions);
        Assert.Empty(page.SoftwareVersions);
        Assert.Null(page.SoftwareVersionId);
        Assert.True((await Batteries(rig, SoftwareVersionsSwitch.On).NewAsync(batchId: rig.Seed.Sources.Batch.Id)).ShowsSoftwareVersions);
    }

    [Fact]
    public async Task CreateBattery_ShouldGiveTheModelsNewestVersion_WithoutAsking_WhenHidden()
    {
        var rig = await PublicationTesting.RigAsync(mongo).WithClustersAsync();
        await Version(rig, "version-older", "01.40.00", new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc)); // a higher number, made earlier
        await Version(rig, "version-newest", "01.20.00", new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));

        var (result, _) = await Batteries(rig).CreateAsync(Who, rig.Seed.Sources.Batch.Id, rig.Seed.Sources.Operator.Id, null, Form("VPC9-8001"));

        Assert.Null(result.Problem);
        Assert.Equal("version-newest", result.Pack!.SoftwareVersionId); // the seed's 01.32.07 is from 28 Oct 2026
        Assert.Equal(PackCreationService.VersionSetAtCreation, Assert.Single(result.Pack.SoftwareHistory).Note);
    }

    private static Task Version(PublicationRig rig, string id, string number, DateTime madeAtUtc) =>
        rig.Store.InsertAsync(new SoftwareVersion { Id = id, ModelId = "model-test", Number = number, Values = rig.Seed.Sources.Version!.Values, CreatedAtUtc = madeAtUtc });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheApisCreateAnswer_ShouldLeaveTheSoftwareVersionOut_WhenHidden(bool on)
    {
        var rig = await PublicationTesting.RigAsync(mongo).WithClustersAsync();
        var token = (await DppApiControllerTests.Repository(rig).CreateTokenAsync("global-write", ExternalTokenAccessMode.ReadWrite, [], false, true, "test")).PlainToken;
        var controller = ApiController(rig, token, on ? SoftwareVersionsSwitch.On : SoftwareVersionsSwitch.Off);
        var body = System.Text.Json.JsonDocument.Parse($$"""{ "batchId": "{{rig.Seed.Sources.Batch.Id}}", "operatorId": "{{rig.Seed.Sources.Operator.Id}}", "clusterId": "{{BatteryTesting.South}}", "values": { "batterySerialNumber": "VPC9-5001" } }""").RootElement;

        var answer = Assert.IsType<ObjectResult>(await controller.CreateBattery(body, CancellationToken.None));
        var refused = Assert.IsType<ObjectResult>(await controller.CreateBattery(System.Text.Json.JsonDocument.Parse("[]").RootElement, CancellationToken.None));

        Assert.Equal(StatusCodes.Status201Created, answer.StatusCode);
        var created = DppApiControllerTests.Json(answer).GetProperty("data");
        Assert.Equal(on, created.TryGetProperty("softwareVersion", out _));
        Assert.Equal("VPC9-5001", created.GetProperty("serialNumber").GetString());
        Assert.EndsWith("/publish", created.GetProperty("publishPath").GetString());
        Assert.Equal(StatusCodes.Status400BadRequest, refused.StatusCode);
        Assert.Equal(on ? DppApiController.CreateBody : DppApiController.CreateBodyWithoutVersions, DppApiControllerTests.Json(refused).GetProperty("message").GetString());
        Assert.Equal(on, DppApiControllerTests.Json(refused).GetProperty("message").GetString()!.Contains("softwareVersion", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CreateBattery_ShouldMakeTheModelsVersion_WhenItHasNone_AndHidden()
    {
        var rig = await PublicationTesting.RigAsync(mongo).WithClustersAsync();
        var pages = Pages(rig);
        var modelId = (await pages.CreateModelAsync(Who, "family-test", "C7M-9"))!;
        var (batchId, problem) = await pages.CreateBatchAsync(Who, modelId, 2026, rig.Seed.Sources.Site.Id);
        Assert.Null(problem);

        var (result, _) = await Batteries(rig).CreateAsync(Who, batchId, rig.Seed.Sources.Operator.Id, null, Form("VPC9-8002"));

        Assert.Null(result.Problem);
        var version = Assert.Single(await rig.Store.ListSoftwareVersionsAsync(modelId));
        Assert.Equal((SoftwareVersionStep.IdFor(modelId), SoftwareVersionStep.Number, version.Id), (version.Id, version.Number, result.Pack!.SoftwareVersionId));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("01.33.00")]
    [InlineData("09.99.99")]
    public async Task TheApisSoftwareVersion_ShouldNeverBeRefused_WhenHidden(string? number)
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await SoftwareVersionChangeTests.InsertVersionAsync(rig, "version-other", "01.33.00", _ => { });

        var created = await Api(rig).CreateAsync(PublicationTesting.Team, rig.Seed.Sources.Batch.Id, rig.Seed.Sources.Operator.Id, null, new Dictionary<string, JsonNode?> { ["batterySerialNumber"] = $"VPC9-81{number?.Length ?? 0:00}" }, number);

        Assert.Null(created.Problem);
        Assert.Contains(created.Pack!.SoftwareVersionId, (await rig.Store.ListSoftwareVersionsAsync("model-test")).Select(version => version.Id));
    }

    [Fact]
    public async Task TheApisRead_ShouldLeaveTheSoftwareVersionOut_WhenHidden()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var token = (await DppApiControllerTests.Repository(rig).CreateTokenAsync("global", ExternalTokenAccessMode.Read, [], false, true, "test")).PlainToken;

        var hidden = Data(await ApiController(rig, token, SoftwareVersionsSwitch.Off).Battery(PassportPagesTests.Identifier(rig), CancellationToken.None));
        var shown = Data(await ApiController(rig, token, SoftwareVersionsSwitch.On).Battery(PassportPagesTests.Identifier(rig), CancellationToken.None));

        Assert.False(hidden.TryGetProperty("softwareVersion", out _));
        Assert.Equal(DppTestSeed.VersionNumber, shown.GetProperty("softwareVersion").GetString());
        Assert.Equal(shown.GetProperty("passport").GetRawText(), hidden.GetProperty("passport").GetRawText());
    }

    [Fact]
    public async Task TheBatteryPage_ShouldHaveNoSoftwareVersionFact_AndListAVersionsMissingValueUnderTheModel_WhenHidden()
    {
        var rig = await PublicationTesting.RigAsync(mongo).WithClustersAsync();
        await rig.Store.SetValuesAsync<SoftwareVersion>(DppTestSeed.VersionId, new Dictionary<string, BatteryPassWeb.Dpp.Values.AttributeValue>(), ["ratedCapacity"]);

        var hidden = (await Batteries(rig).BatteryAsync(rig.PackId))!;
        var shown = (await Batteries(rig, SoftwareVersionsSwitch.On).BatteryAsync(rig.PackId))!;

        Assert.False(hidden.ShowsSoftwareVersion);
        Assert.True(shown.ShowsSoftwareVersion);
        var group = Assert.Single(hidden.Publication.Missing, group => group.Attributes.Any(attribute => attribute.Property == "ratedCapacity"));
        Assert.Equal($"Model {rig.Seed.Sources.Model.Name}", group.Record);
        Assert.EndsWith("#editor", group.Href, StringComparison.Ordinal);
        Assert.DoesNotContain(hidden.Publication.Missing, item => item.Record.Contains("oftware version", StringComparison.Ordinal));
        Assert.Contains(shown.Publication.Missing, item => item.Record.StartsWith("Software version", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ABatteryCreatedWhileHidden_ShouldPublish_WithoutSoftwareVersionMissing()
    {
        var rig = await PublicationTesting.RigAsync(mongo).WithClustersAsync();
        var (result, _) = await Batteries(rig).CreateAsync(Who, rig.Seed.Sources.Batch.Id, rig.Seed.Sources.Operator.Id, null, Form("VPC9-8003"));
        var values = rig.Seed.Sources.Pack.Values
            .Where(entry => entry.Key is not ("uniqueProductIdentifier" or "batteryStatus" or "informationOnAccidents" or "batterySerialNumber"))
            .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        await rig.Store.SetValuesAsync<BatteryPack>(result.Pack!.Id, values);

        var report = (await rig.Publication.CheckAsync(result.Pack.Id))!;
        var published = await rig.Publication.PublishAsync(PublicationTesting.Team, result.Pack.Id);

        Assert.DoesNotContain(PublicationService.NoSoftwareVersion, report.Blocking);
        Assert.Null(published.Problem);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUpload_ShouldSayNothingOfTheExportsSoftware_AndAddNoHistoryLine_WhenHidden(bool fromTheFeed)
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        await SoftwareVersionChangeTests.InsertVersionAsync(rig, "version-other", "01.33.00", _ => { });
        var sender = fromTheFeed ? ChangeSender.Feed("north-feed", BatteryTesting.North) : PublicationTesting.Team;

        foreach (var shown in new[] { "01.33.00", "09.99.99" })
        {
            var export = BmsExportUploadTests.Export(UploadServiceTests.Serial(rig));
            export["metadata"]!["mappingVersion"] = shown;
            var report = await Uploads(rig).RunAsync(sender, export, "page", "export.json", preview: false);
            Assert.DoesNotContain(Assert.Single(report.Batteries).Notes ?? [], note => note.Contains("software", StringComparison.OrdinalIgnoreCase));
        }

        var pack = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!;
        Assert.DoesNotContain(pack.SoftwareHistory, line => !line.Changed);
        Assert.Equal(DppTestSeed.VersionId, pack.SoftwareVersionId);
    }

    private static Func<string, string?> Form(string serial) =>
        name => name == BatteryTesting.Field("batterySerialNumber") ? serial : null;

    private static DppApiController ApiController(PublicationRig rig, string token, SoftwareVersionsSwitch position)
    {
        var http = new DefaultHttpContext();
        http.Request.Headers.Authorization = "Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(token + ":"));
        return new DppApiController(DppApiControllerTests.Repository(rig), new ClusterRepository(rig.Context), PassportApiTests.Api(rig), Api(rig, position), Uploads(rig, position), TestDemo.For(rig))
        {
            ControllerContext = new ControllerContext { HttpContext = http },
        };
    }

    private static JsonElement Data(IActionResult result)
    {
        var answer = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status200OK, answer.StatusCode);
        return DppApiControllerTests.Json(answer).GetProperty("data");
    }
}
