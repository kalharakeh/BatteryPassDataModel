using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Catalog;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package E2 with G1 narrowed (decisions 113, 138a): the passport page keeps its tabs, named by what they hold. The three
/// audience tabs become "Condition and use", "Dismantling and safety" and "Test reports" (W02), each keeping its key and
/// its "Seen by …" line; the schema's header tab is "This passport" beside the Passport badge (W08); the header names
/// the model by its name, the identifier staying under Identifiers (W09); and the passport and battery IDs show once, in
/// the header, short, the full address behind Copy (U21).
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class PassportTabsByContentTests(MongoFixture mongo)
{
    private static readonly Reader TheTeam = Reader.With("team@example.com", ReaderRole.Team);

    [Fact]
    public async Task TheAudienceTabs_ShouldBeNamedByContent_AndKeepTheirKeysAndWhoSeesThem()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();

        var page = (await PassportPagesTests.Pages(rig).DetailAsync(TheTeam, PassportPagesTests.Identifier(rig)))!;

        Assert.Equal(["purchaser", "shared", "authorities"], page.Audiences.Select(section => section.Key));
        Assert.Equal(["Condition and use", "Dismantling and safety", "Test reports"], page.Audiences.Select(section => section.Tab));
        Assert.Equal(["Condition and use", "Dismantling and safety", "Test reports"], page.Audiences.Select(section => section.Title));
        Assert.All(page.Audiences, section => Assert.StartsWith("Seen by ", section.Note, StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheHeaderTab_ShouldBeCalledThisPassport_AndLeaveTheIdsToTheHeader()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();

        var page = (await PassportPagesTests.Pages(rig).SummaryAsync(Reader.Anonymous, PassportPagesTests.Identifier(rig)))!;

        var header = page.Sections.Single(section => section.Key == AttributeDefinition.HeaderSection);
        Assert.Equal("This passport", header.Tab);
        Assert.DoesNotContain(page.Sections.SelectMany(section => section.Values), value => value.Attribute.Number is 5 or 6);
        Assert.Contains(header.Values, value => value.Attribute.Number == 1);
        Assert.False(string.IsNullOrEmpty(page.Identifier));
    }

    [Fact]
    public async Task TheHeader_ShouldNameTheModelByItsName_AndKeepItsIdentifierUnderIdentifiers()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();

        var page = (await PassportPagesTests.Pages(rig).SummaryAsync(Reader.Anonymous, PassportPagesTests.Identifier(rig)))!;

        Assert.Equal(rig.Seed.Sources.Model.Name, page.ModelName);
        Assert.Contains(page.Sections.SelectMany(section => section.Values), value => value.Attribute.Number == 10);
        var hero = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Passport", "_PassportHero.cshtml"));
        Assert.Contains("Model: @(Model.ModelName ?? Model.Text(10))", hero, StringComparison.Ordinal);
    }
}
