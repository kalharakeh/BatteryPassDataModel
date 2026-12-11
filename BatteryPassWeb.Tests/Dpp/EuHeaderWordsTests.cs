using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.EuView;
using BatteryPassWeb.Dpp.Pages;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package ET, item 6 (decision 125): the passport shows #1 and #3 in the EU format's values, as the EU view sends them:
/// the EU batteries data format's version for #1, and "item" for #3. The signed passport keeps its own values
/// ("BatteryPass-Ready 2.0.1"), so no published version changes.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class EuHeaderWordsTests(MongoFixture mongo)
{
    [Fact]
    public async Task SchemaVersionAndGranularity_ShouldReadAsTheEuFormat_OnBothPages()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var pages = PassportPagesTests.Pages(rig);
        var id = PassportPagesTests.Identifier(rig);

        foreach (var page in new[] { (await pages.SummaryAsync(Reader.Anonymous, id))!, (await pages.DetailAsync(Reader.With("team@example.com", ReaderRole.Team), id))! })
        {
            Assert.Equal("EU batteries data format 1.0.0", page.Text(1));
            Assert.Equal("item", page.Text(3));
        }
    }

    [Fact]
    public void TheWords_ShouldComeFromTheEuViewsOwnRelease()
    {
        Assert.EndsWith("/product/batteries/1.0.0", EuFormat.ContentSpecificationIds[1], StringComparison.Ordinal);
        Assert.Equal("EU batteries data format 1.0.0", EuFormat.BatteriesFormatWords);
        Assert.Equal("item", EuFormat.Granularity);
    }

    [Fact]
    public async Task ThePassportsData_ShouldKeepItsOwnSchemaVersion()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var page = (await PassportPagesTests.Pages(rig).SummaryAsync(Reader.Anonymous, PassportPagesTests.Identifier(rig)))!;

        Assert.Contains("\"dppSchemaVersion\":\"BatteryPass-Ready 2.0.1\"", page.PublicData!.ToJsonString(), StringComparison.Ordinal);
    }
}
