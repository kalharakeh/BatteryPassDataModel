using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BatteryPassWeb.Dpp.Audit;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Services;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Decision 139 (package G3): the links from other pages into a family's page (the battery page's "Answer" and "Fill in",
/// its module description, the batch and software version pages, the audit log) name the section they open
/// (?model=…&amp;section=…), so they work without JavaScript, and each names a section the family page has.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class FamilyLinksTests(MongoFixture mongo)
{
    private static readonly string[] LinkingFiles =
    [
        "web/Dpp/Pages/BatteryPages.cs",
        "web/Dpp/Audit/AuditLines.cs",
        "web/Views/ProductData/Batch.cshtml",
        "web/Views/ProductData/SoftwareVersion.cshtml",
        "web/Views/ProductData/Family.cshtml",
        "web/Controllers/ProductDataController.cs",
    ];

    private static string Source(string path) => File.ReadAllText(DppTestFiles.RepoFile(path.Split('/')));

    private static string SectionOf(string href)
    {
        var match = Regex.Match(href, "[?&]section=([a-z]+)");
        Assert.True(match.Success, $"{href} names no section");
        return match.Groups[1].Value;
    }

    private static async Task AssertOpensItsSectionAsync(PublicationRig rig, string href)
    {
        Assert.StartsWith("/admin/families/family-test?model=model-test&section=", href, StringComparison.Ordinal);
        var section = SectionOf(href);
        var page = (await PageTesting.Pages(rig).FamilyAsync("family-test", "model-test"))!;
        Assert.Contains(section, FamilySections.Groups(page).SelectMany(group => group.Sections).Select(entry => entry.Id));
        Assert.Equal(section, FamilySections.Nav(page, section, "model-test", editorMessage: false).Chosen);
    }

    [Fact]
    public async Task TheBatteryPagesLinks_ShouldOpenTheirSectionOfTheFamilyPage()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await rig.Store.SetModelAnswersAsync("model-test", null, null, null);
        var page = (await BatteryTesting.Pages(rig).BatteryAsync(rig.PackId))!;

        await AssertOpensItsSectionAsync(rig, page.Publication.QuestionsHref!);
        Assert.Equal("questions", SectionOf(page.Publication.QuestionsHref!));
        await AssertOpensItsSectionAsync(rig, page.Cards.ModuleDescriptionHref!);
        Assert.Equal("modules", SectionOf(page.Cards.ModuleDescriptionHref!));
        foreach (var group in page.Publication.Missing.Where(group => group.Href.StartsWith("/admin/families/", StringComparison.Ordinal)))
        {
            await AssertOpensItsSectionAsync(rig, group.Href);
        }
    }

    [Fact]
    public async Task TheAuditLogsLinkToAModel_ShouldOpenItsPassportValues()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await rig.Pipeline.SaveAsync(PublicationTesting.Team, new ChangeSet(
            TargetKind.Model,
            "model-test",
            new Dictionary<string, JsonNode?> { ["batteryMass"] = JsonNode.Parse("""{"gramKilogramValue":601,"gramKilogramUnit":"kg"}""") },
            "form"));
        var events = await new ApplicationAuditService(rig.Context).ListApplicationAuditEventsAsync(new ApplicationAuditFilter());
        var lines = await new AuditLines(rig.Store, new DocumentStore(rig.Context), AttributeFormsTests.Forms, rig.Context).DescribeAsync(events);

        var href = lines.Where(line => line.EventType == SavePipeline.AuditEventType)
            .SelectMany(line => line.Facts).Single(fact => fact.Term == "Record").Href!;

        Assert.EndsWith("&section=values#editor", href, StringComparison.Ordinal);
        await AssertOpensItsSectionAsync(rig, href.Split('#')[0]);
    }

    [Fact]
    public void NoLinkToAFamilyPage_ShouldUseAnAnchorInsteadOfASection()
    {
        var web = Path.GetDirectoryName(DppTestFiles.RepoFile("web", "BatteryPassWeb.csproj"))!;
        var anchored = Directory.EnumerateFiles(web, "*.*", SearchOption.AllDirectories)
            .Where(file => file.EndsWith(".cs", StringComparison.Ordinal) || file.EndsWith(".cshtml", StringComparison.Ordinal))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(file => Regex.IsMatch(File.ReadAllText(file), @"FamilyHref\([^()]*(\([^()]*\))?[^()]*\)\)?\}?#"))
            .Select(Path.GetFileName)
            .ToArray();

        Assert.Empty(anchored);
    }

    [Fact]
    public async Task EverySectionALinkNames_ShouldBeOnTheFamilyPagesMenu()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var page = (await PageTesting.Pages(rig).FamilyAsync("family-test", "model-test"))!; // software versions shown
        var sections = FamilySections.Groups(page).SelectMany(group => group.Sections).Select(entry => entry.Id).ToHashSet();
        var constants = typeof(FamilySections).GetFields()
            .Where(field => field.IsLiteral && field.Name != nameof(FamilySections.SectionKey))
            .ToDictionary(field => field.Name, field => (string)field.GetRawConstantValue()!);

        var named = LinkingFiles
            .SelectMany(file => Regex.Matches(Source(file), @"FamilySections\.Href\([^;]*?FamilySections\.(\w+)\)").Select(match => match.Groups[1].Value))
            .Concat(Regex.Matches(Source("web/Controllers/ProductDataController.cs"), @"FamilySection\([^;]*?FamilySections\.(\w+)\)").Select(match => match.Groups[1].Value))
            .Distinct()
            .ToArray();

        Assert.Equal(["Batches", "Family", "Models", "Modules", "Questions", "Values", "Versions"], named.Order(StringComparer.Ordinal));
        Assert.All(named, name => Assert.Contains(constants[name], sections));
    }
}
