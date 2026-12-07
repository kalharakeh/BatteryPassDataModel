using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Identifiers;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Tests.Demo;
using Microsoft.Extensions.DependencyInjection;
using static BatteryPassWeb.Tests.Dpp.SmallLetterSerialTesting;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package R4, row R4b (G41, decisions 67 and 82): a battery with a test ID on real product data isn't demo, but it is
/// never registered in the EU's DPP Registry. The registry list, its to-do box, its section and the EU upload file all
/// leave it out.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class EuRegistryTestBatteriesTests(MongoFixture mongo)
{
    internal const string RealSerial = "VPC8C05-00001";
    internal const string TrialSerial = "TRY-0001";

    /// <summary>The Compact 7M's product data made real, a real published battery and a published trial battery with a test ID.</summary>
    internal static async Task<(DemoRig Rig, BatteryPack Real, BatteryPack Trial)> RigAsync(MongoFixture mongo)
    {
        var (rig, pool, c7) = await SeededAsync(mongo);
        var real = await PublishedAsync(rig, c7, RealSerial);
        var released = await pool.ReleaseAsync(Who, new ReleaseRequest("PO trial", null, [], TrialSerial, IsDemo: true));
        Assert.True(released.Done, released.Problem);
        var created = await rig.Services.GetRequiredService<PackCreationService>().CreateAsync(ChangeSender.Team(Who), NewBattery(c7, TrialSerial));
        Assert.True(created.Pack is not null, created.Problem);
        await ExampleValuesTests.ReplaceExamplesAsync(rig, created.Pack!.Id);
        var published = await rig.Services.GetRequiredService<PublicationService>().PublishAsync(ChangeSender.Team(Who), created.Pack.Id);
        Assert.True(published.Version is not null, string.Join(" | ", published.Report?.Blocking ?? [published.Problem ?? string.Empty]));
        return (rig, real, (await rig.Store.GetAsync<BatteryPack>(created.Pack.Id))!);
    }

    [Fact]
    public async Task TheTrialBattery_ShouldHaveATestId_OnRealProductData_AndBeActive()
    {
        var (rig, real, trial) = await RigAsync(mongo);
        using var __ = rig;

        Assert.True(IdentifierForms.IsTest(Text(trial, "uniqueProductIdentifier")));
        Assert.False(IdentifierForms.IsTest(Text(real, "uniqueProductIdentifier")));
        var rows = (await rig.Services.GetRequiredService<BatteryPages>().TeamListAsync(null)).Rows
            .Where(row => row.PackId == trial.Id || row.PackId == real.Id)
            .ToArray();
        Assert.Equal(2, rows.Length);
        Assert.All(rows, row => Assert.False(row.IsDemo)); // not demo, so only the test-ID rule can leave it out
        Assert.All(rows, row => Assert.NotNull(row.Active));
    }

    [Fact]
    public async Task TheRegistryList_ShouldLeaveATestBatteryOut_OfTheCountAndTheNarrowedList()
    {
        var (rig, real, trial) = await RigAsync(mongo);
        using var __ = rig;
        var pages = rig.Services.GetRequiredService<BatteryPages>();

        var all = await pages.TeamListAsync(null);
        var missing = await pages.TeamListAsync(null, onlyNotInTheRegistry: true);

        Assert.Equal(1, all.NotInTheRegistry);
        Assert.Equal([real.Id], missing.Rows.Select(row => row.PackId));
        Assert.Contains(all.Rows, row => row.PackId == trial.Id); // still in the battery list: only the registry leaves it out
    }

    [Fact]
    public async Task TheToDoBox_ShouldLeaveATestBatteryOut()
    {
        var (rig, real, _) = await RigAsync(mongo);
        using var __ = rig;
        var todo = new ToDoPages(
            rig.Services.GetRequiredService<BatteryPages>(),
            rig.Services.GetRequiredService<PublicationService>(),
            rig.Store,
            rig.Services.GetRequiredService<BatteryIdPool>(),
            DateTime.UtcNow);

        var box = (await todo.BuildAsync()).Boxes.Single(item => item.Key == "registry");

        Assert.Equal(1, box.Count);
        var line = Assert.Single(box.Lines);
        Assert.Equal(RealSerial, line.Title);
        Assert.Contains(real.Id, line.Href, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATestBattery_ShouldHaveNoRegistrySection_AndNoRecord()
    {
        var (rig, real, trial) = await RigAsync(mongo);
        using var __ = rig;
        var pages = rig.Services.GetRequiredService<BatteryPages>();

        Assert.Null((await pages.BatteryAsync(trial.Id))!.Registry);
        Assert.NotNull((await pages.BatteryAsync(real.Id))!.Registry);
        Assert.Equal(
            "A battery with a test ID is never registered in the EU registry.",
            await pages.RecordRegistryAsync("team@example.com", trial.Id, DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), "https://registry.example/ids/1"));
        Assert.Null((await rig.Store.GetAsync<BatteryPack>(trial.Id))!.Registry);
    }

    [Fact]
    public void TheScope_ShouldBeOneCondition_ForActiveRealBatteriesWithARealId()
    {
        const string Real = "https://www.sib-scania-eubp.eu/25S/UN778474481-VPC8C05-00001";
        const string Test = "https://www.sib-scania-eubp.eu/25S/UN778474481-TEST-TRY-0001";
        const string OldTest = "urn:x-battery-pass:TEST-0001";

        Assert.True(BatteryPages.InRegistryScope(active: true, demo: false, Real));
        Assert.False(BatteryPages.InRegistryScope(active: true, demo: false, Test));
        Assert.False(BatteryPages.InRegistryScope(active: true, demo: false, OldTest));
        Assert.False(BatteryPages.InRegistryScope(active: false, demo: false, Real));
        Assert.False(BatteryPages.InRegistryScope(active: true, demo: true, Real));
    }
}
