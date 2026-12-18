using BatteryPassWeb.Dpp.Pages;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package E2, W06 and U13: the team's battery page says a thing once. A draft's count of missing values is in its
/// overview only; the side menu says "Not ready to publish" and "To fill in" without a second and third number. A value
/// never measured says "Not measured yet" alone, without "No change in …". Once published, the battery's few own values
/// (#13) sit in the overview instead of a whole section of their own.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class BatteryPageOneCountTests(MongoFixture mongo)
{
    [Fact]
    public async Task ADraft_ShouldCountWhatIsMissingOnce()
    {
        var draft = await PublicationTesting.RigAsync(mongo);

        var page = (await BatteryTesting.Pages(draft).BatteryAsync(draft.PackId))!;

        var overview = page.Sections.Single(section => section.Id == BatterySections.Overview).Hint!;
        var values = page.Sections.Single(section => section.Id == "values").Hint!;
        Assert.Contains(overview, new[] { "Ready to publish", "Not ready to publish" });
        Assert.DoesNotContain(values, char.IsDigit);
        Assert.Equal(page.Editor.Missing > 0 ? "To fill in" : "All filled in", values);
    }

    [Fact]
    public async Task APublishedBattery_ShouldShowItsOwnValuesInTheOverview()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();

        var page = (await BatteryTesting.Pages(rig).BatteryAsync(rig.PackId))!;

        Assert.DoesNotContain(page.Sections, section => section.Id == "values");
        var view = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Batteries", "Battery.cshtml"));
        Assert.Contains("ValuesInTheOverview", view, StringComparison.Ordinal);
    }

    [Fact]
    public void AValueNeverMeasured_ShouldSayNothingAboutAChange()
    {
        var tile = new LiveTile("State of charge", "stateOfChargeSoC", null, "%", "Not measured yet", []) { Period = "7–14 Dec 2026" };
        var measured = new LiveTile("State of charge", "stateOfChargeSoC", 76, "%", "Measured 14 Dec 2026, 15:02", []) { Period = "7–14 Dec 2026" };

        Assert.Equal(string.Empty, tile.TrendWords);
        Assert.Equal("No change in 7–14 Dec 2026", measured.TrendWords);
    }
}
