using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package SV1a: the model's Performance and durability block lives on the battery's software version, and one lookup
/// (<see cref="SourceValues"/>) reads it: the battery's own re-stated value, then its version's. Nothing reads a
/// Performance value from a model any more.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed partial class SourceValuesTests(MongoFixture mongo)
{
    /// <summary>The Performance and durability block of the model page, as the owner pasted it (7 Dec 2026).</summary>
    private static readonly string[] Block =
        ["#57", "#59", "#64", "#65", "#66", "#67", "#69", "#70", "#71", "#72", "#74", "#78", "#79", "#81", "#82", "#84", "#85", "#88", "#89", "E10"];

    [Fact]
    public void VersionAttributes_ShouldBeTheModelsPerformanceBlock()
    {
        Assert.Equal(Block, SourceValues.VersionAttributes.Select(attribute => attribute.Label));
        Assert.Equal(["#59", "#69", "#74", "#79", "#81"], SourceValues.VersionAttributes.Where(attribute => attribute.Storage == StorageLocation.VersionWithPackOverride).Select(attribute => attribute.Label));
    }

    [Fact]
    public void TheLiveValues_ShouldStayOnTheBattery()
    {
        foreach (var label in new[] { "#63", "#83", "#87", "#92", "E21", "E22" })
        {
            Assert.Equal(StorageLocation.Pack, AttributeCatalog.All.Single(attribute => attribute.Label == label).Storage);
        }
    }

    [Fact]
    public void Of_ShouldTakeTheBatterysOwnRestatedValue_ThenItsVersions()
    {
        var sources = DppTestSeed.Load().Sources;

        Assert.Same(sources.Pack.Values["capacityFade"], SourceValues.Of(AttributeCatalog.ByNumber(59), sources)); // the battery re-states #59
        Assert.Same(sources.Version!.Values["powerFade"], SourceValues.Of(AttributeCatalog.ByNumber(69), sources)); // not re-stated: the version's
        Assert.Same(sources.Version.Values["ratedCapacity"], SourceValues.Of(AttributeCatalog.ByNumber(57), sources));
        Assert.Same(sources.Model.Values["batteryMass"], SourceValues.Of(AttributeCatalog.ByNumber(21), sources)); // a model value stays the model's
    }

    [Fact]
    public void Assemble_ShouldTakeTheVersionsValue_WhenTheModelStillHoldsAnOldOne()
    {
        var sources = DppTestSeed.Load().Sources;
        var versionCapacity = sources.Version!.Values["ratedCapacity"].Value!.ToJsonString();
        sources.Model.Values["ratedCapacity"] = Stored(JsonNode.Parse("""{"amperehourMiliamperehourValue":1,"ampereHourMiliamperehourUnit":"Ah"}""")!);
        sources.Model.Values["powerFade"] = Stored(JsonNode.Parse("""{"percentageValue":99,"percentUnit":"%"}""")!);

        var passport = PassportAssembler.Assemble(sources, DppTestSeed.Load().Header);
        var performance = passport["batteryPassportData"]!["performanceAndDurability"]!;

        Assert.Equal(versionCapacity, performance["ratedCapacity"]!.ToJsonString());
        Assert.Equal(sources.Version.Values["powerFade"].Value!.ToJsonString(), performance["powerFade"]!.ToJsonString());
    }

    [Fact]
    public void Assemble_ShouldLeaveOutTheVersionsValues_WhenTheBatteryHasNone()
    {
        var seed = DppTestSeed.Load();
        var sources = seed.Sources with { Version = null };

        var performance = PassportAssembler.Assemble(sources, seed.Header)["batteryPassportData"]!["performanceAndDurability"]!.AsObject();

        Assert.False(performance.ContainsKey("ratedCapacity"));
        Assert.False(performance.ContainsKey("powerFade"));
        Assert.True(performance.ContainsKey("capacityFade")); // the battery's own re-stated #59 stays
        Assert.True(performance.ContainsKey("stateOfChargeSoC")); // and its live values
    }

    [Fact]
    public async Task LoadSources_ShouldGiveNoVersion_WhenThePacksVersionIsAnotherModels()
    {
        var (store, _, seed) = await DppStoreTesting.SeededStoreAsync(mongo);
        await store.InsertAsync(new SoftwareVersion { Id = "version-other", ModelId = "model-other", Number = "01.32.07", CreatedAtUtc = DppStoreTesting.Now.UtcDateTime });
        Assert.Equal(DppTestSeed.VersionId, (await store.LoadSourcesAsync(seed.Sources.Pack.Id))!.Version?.Id);

        await store.SetSoftwareVersionAsync(seed.Sources.Pack.Id, DppTestSeed.VersionId, "version-other", new SoftwareChange { AtUtc = DppStoreTesting.Now.UtcDateTime, To = "01.32.07", Changed = true, Who = "test", WhoAs = "system", Note = "test" });

        Assert.Null((await store.LoadSourcesAsync(seed.Sources.Pack.Id))!.Version);
    }

    [Fact]
    public async Task SavePipeline_ShouldRefuseAPerformanceValueOnAModel_AndSaveItOnTheVersion()
    {
        var (store, context, seed) = await DppStoreTesting.SeededStoreAsync(mongo);
        var pipeline = SavePipelineTesting.Pipeline(store, context);
        var capacity = JsonNode.Parse("""{"amperehourMiliamperehourValue":321,"ampereHourMiliamperehourUnit":"Ah"}""");
        var team = ChangeSender.Team("team@example.com");

        var onModel = await pipeline.SaveAsync(team, new ChangeSet(TargetKind.Model, seed.Sources.Model.Id, new Dictionary<string, JsonNode?> { ["ratedCapacity"] = capacity }, "form"));
        var onVersion = await pipeline.SaveAsync(team, new ChangeSet(TargetKind.Version, DppTestSeed.VersionId, new Dictionary<string, JsonNode?> { ["ratedCapacity"] = capacity!.DeepClone() }, "form"));
        var model = (await store.GetAsync<BatteryModel>(seed.Sources.Model.Id))!;
        var version = (await store.GetAsync<SoftwareVersion>(DppTestSeed.VersionId))!;

        var refused = Assert.Single(onModel.Keys);
        Assert.Equal((KeyOutcome.Rejected, "#57 is stored on the software version, not on the model"), (refused.Outcome, refused.Message));
        Assert.False(model.Values.ContainsKey("ratedCapacity"));
        Assert.True(onVersion.Saved, string.Join("; ", onVersion.Keys.Select(key => $"{key.Key} {key.Outcome} {key.Message}")));
        Assert.Equal("321", version.Values["ratedCapacity"].Value!["amperehourMiliamperehourValue"]!.ToJsonString());
    }

    [Fact]
    public async Task AClusterAdmin_ShouldChangeNothingOnAVersion()
    {
        var (store, context, _) = await DppStoreTesting.SeededStoreAsync(mongo);
        var pipeline = SavePipelineTesting.Pipeline(store, context);
        var admin = ChangeSender.ClusterAdmin("admin@example.com", "cluster-a");

        var result = await pipeline.SaveAsync(admin, new ChangeSet(TargetKind.Version, DppTestSeed.VersionId, new Dictionary<string, JsonNode?> { ["capacityFade"] = JsonNode.Parse("""{"percentageValue":9,"percentUnit":"%"}""") }, "form"));

        Assert.False(result.Saved);
        Assert.Equal(KeyOutcome.Rejected, Assert.Single(result.Keys).Outcome);
    }

    /// <summary>
    /// The guard: a production file that reads a model's values is one of these, each reading only the model's own
    /// attributes (or splitting them off). A new reader of <c>model.Values</c> must read through <see cref="SourceValues"/>
    /// or be added here with its reason.
    /// </summary>
    private static readonly Dictionary<string, (int Uses, string Why)> AllowedModelValueReaders = new(StringComparer.Ordinal)
    {
        ["Dpp/Demo/DemoDataService.cs"] = (2, "splits the demo catalogue's model values into the model's and the version's"),
        ["Dpp/Editing/SavePipeline.cs"] = (1, "the model record a save targets"),
        ["Dpp/Loading/ProductDataLoader.cs"] = (1, "the loader's model rows, which hold no Performance row"),
        ["Dpp/Pages/BatteryPages.cs"] = (3, "the model's uploaded documents, and #46/#47 compared by file for the EU view's spare-parts line (EV, decision 140 c); no Performance value is a document"),
        ["Dpp/Pages/ProductDataPages.cs"] = (6, "counts over the model editor's own attributes; one non-Performance branch; the model editor's own record, with its Performance keys split off while the versions are hidden (SVS)"),
    };

    [Fact]
    public void ProductionCode_ShouldReadAModelsValuesOnlyWhereItIsAllowed()
    {
        var web = Path.GetDirectoryName(DppTestFiles.RepoFile("web", "BatteryPassWeb.csproj"))!;
        var uses = Directory.EnumerateFiles(web, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(path => (File: Path.GetRelativePath(web, path).Replace('\\', '/'), Count: ModelValues().Matches(File.ReadAllText(path)).Count))
            .Where(file => file.Count > 0 && file.File != "Dpp/Assembly/SourceValues.cs")
            .ToDictionary(file => file.File, file => file.Count, StringComparer.Ordinal);

        Assert.Equal(AllowedModelValueReaders.ToDictionary(pair => pair.Key, pair => pair.Value.Uses, StringComparer.Ordinal).OrderBy(pair => pair.Key), uses.OrderBy(pair => pair.Key));
    }

    [GeneratedRegex(@"\b[Mm]odel!?\.Values\b")]
    private static partial Regex ModelValues();

    private static AttributeValue Stored(JsonNode value) => new() { Value = value, GeneratedAtUtc = DppTestSeed.GeneratedAtUtc, Source = "seed" };
}
