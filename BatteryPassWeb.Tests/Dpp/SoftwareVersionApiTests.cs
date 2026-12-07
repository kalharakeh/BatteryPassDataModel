using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Store;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package SV1b: the API's create-battery call takes the battery's software version by its number. Left out, the
/// model's only version is used; with none or several to choose from, the call is refused saying which there are.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class SoftwareVersionApiTests(MongoFixture mongo)
{
    private static readonly ChangeSender Team = ChangeSender.Team("team@example.com");

    [Fact]
    public async Task LeftOut_ShouldUseTheModelsOnlyVersion()
    {
        var rig = await PublicationTesting.RigAsync(mongo);

        var created = await CreateAsync(rig, "VPC9-5001", null);

        Assert.Null(created.Problem);
        Assert.Equal(DppTestSeed.VersionId, created.Pack!.SoftwareVersionId);
        Assert.Equal(PackCreationService.VersionSetAtCreation, Assert.Single(created.Pack.SoftwareHistory).Note);
    }

    [Fact]
    public async Task LeftOut_ShouldBeRefused_WhenTheModelHasSeveral()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await SoftwareVersionChangeTests.InsertVersionAsync(rig, "version-other", "01.33.00", _ => { });

        var created = await CreateAsync(rig, "VPC9-5002", null);

        Assert.Null(created.Pack);
        Assert.Equal($"softwareVersion is required: model {rig.Seed.Sources.Model.Name} has 01.33.00, 01.32.07", created.Problem);
    }

    [Theory]
    [InlineData("01.33.00", "version-other")]
    [InlineData(" 01.32.07 ", DppTestSeed.VersionId)]
    public async Task Given_ShouldBeTheModelsVersionOfThatNumber(string number, string versionId)
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await SoftwareVersionChangeTests.InsertVersionAsync(rig, "version-other", "01.33.00", _ => { });

        var created = await CreateAsync(rig, "VPC9-5003", number);

        Assert.Null(created.Problem);
        Assert.Equal(versionId, created.Pack!.SoftwareVersionId);
    }

    [Fact]
    public async Task AnUnknownNumber_ShouldBeRefused_NamingTheModelsVersions()
    {
        var rig = await PublicationTesting.RigAsync(mongo);

        var created = await CreateAsync(rig, "VPC9-5004", "09.99.99");

        Assert.Null(created.Pack);
        Assert.Equal($"model {rig.Seed.Sources.Model.Name} has no software version 09.99.99; it has 01.32.07", created.Problem);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("01.32.07")]
    [InlineData("09.99.99")]
    public async Task ADemoToken_ShouldGetTheAnswerOfAnUnknownBatch_ForARealBatch(string? version)
    {
        // The seed's batch and model are real: to a demo-only token they are as unknown, versions included (finding R03).
        var rig = await PublicationTesting.RigAsync(mongo);
        await SoftwareVersionChangeTests.InsertVersionAsync(rig, "version-other", "01.33.00", _ => { });
        var demo = ChangeSender.Team("api-token:demo") with { DemoOnly = true };
        var api = BatteryApiTests.Api(rig);
        var values = new Dictionary<string, JsonNode?> { ["batterySerialNumber"] = "VPC9-5005" };

        var real = await api.CreateAsync(demo, rig.Seed.Sources.Batch.Id, rig.Seed.Sources.Operator.Id, null, values, version);
        var unknown = await api.CreateAsync(demo, "batch-nowhere", rig.Seed.Sources.Operator.Id, null, values, version);

        Assert.Null(real.Pack);
        Assert.Equal(unknown.Problem!.Replace("batch-nowhere", rig.Seed.Sources.Batch.Id, StringComparison.Ordinal), real.Problem);
        Assert.DoesNotContain("01.3", real.Problem, StringComparison.Ordinal);
    }

    private static async Task<PackCreationResult> CreateAsync(PublicationRig rig, string serial, string? version)
    {
        var api = BatteryApiTests.Api(rig);
        var choices = await api.ChoicesAsync();
        return await api.CreateAsync(Team, choices.Batches.Single().BatchId, choices.Operators.Single().Id, null, new Dictionary<string, JsonNode?> { ["batterySerialNumber"] = serial }, version);
    }
}
