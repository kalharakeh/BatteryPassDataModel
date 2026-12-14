using BatteryPassWeb.Dpp.Catalog;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// G1 item 2, narrowed (decisions 113, 138a; manager's answer to E2): on the passport pages a value's label is the
/// attribute's own name (after decision 140) in sentence case, without the "#" number or the E-code. The regulation's
/// reference moves behind the value's small ⓘ (decision 130's): "#21 · Battery weight", the number and the page's own
/// name (never an old one; E2 review), or "E22 · " and the name for a value added beyond the file. Team pages keep their numbers; the plain style is scoped to the passport tabs only.
/// </summary>
public sealed class PlainPassportLabelsTests
{
    private static string Tabs => File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Passport", "_PassportTabs.cshtml"));

    private static string Css(string file) => File.ReadAllText(DppTestFiles.RepoFile("web", "wwwroot", "css", file));

    [Theory]
    [InlineData(79, "#79 · Internal resistance increase")]
    [InlineData(45, "#45 · Dismantling information")]
    [InlineData(43, "#43 · Detailed composition (cathode, anode, electrolyte)")]
    [InlineData(21, "#21 · Battery weight")]
    [InlineData(70, "#70 · Power limit")]
    [InlineData(92, "#92 · Negative events (such as accidents)")]
    [InlineData(1022, "E22 · Time at each state of charge")]
    [InlineData(1005, "E5 · Manufacturing locality")]
    public void TheReference_ShouldGiveTheNumberAndThePagesOwnName_NeverAnOldOne(int number, string expected)
    {
        Assert.Equal(expected, AttributeCatalog.Reference(AttributeCatalog.ByNumber(number)));
    }

    [Fact]
    public void TheReference_ShouldBeTheLabelAndTheName_ForEveryValue()
    {
        Assert.All(AttributeCatalog.All, attribute => Assert.Equal($"{attribute.Label} · {attribute.Name}", AttributeCatalog.Reference(attribute)));
    }

    [Fact]
    public void ThePassportLabels_ShouldBeTheNameAlone_AndTheReferenceSitsBehindTheInfoMark()
    {
        var tabs = Tabs;

        Assert.Contains("private static string Name(ShownValue value) => value.Attribute.Name;", tabs, StringComparison.Ordinal);
        Assert.DoesNotContain("$\"{value.Attribute.Label} · {name}\"", tabs, StringComparison.Ordinal);
        Assert.Contains("<span class=\"bp-origin-reference\">@BatteryPassWeb.Dpp.Catalog.AttributeCatalog.Reference(value.Attribute)</span>", tabs, StringComparison.Ordinal);
        Assert.Contains("<section class=\"bp-card bp-report-wide-section bp-plain-labels\">", tabs, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryValue_ShouldHaveTheInfoMark_EvenWithoutASourceLine()
    {
        var tabs = Tabs;

        Assert.Contains("private static string? OriginFlag(ShownValue value) => string.Empty;", tabs, StringComparison.Ordinal);
        // No new tab stops: only a value with a source line takes the focus, and never one that holds a link.
        Assert.Contains("value.Origin is null || value.Lines.Any(line => line.Href is not null) ? null : \"0\";", tabs, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSentenceCase_ShouldBeScopedToThePassportTabs_AndOtherPagesKeepTheirCapitals()
    {
        var origin = Css("bp-passport-origin.css");

        Assert.Contains(".bp-plain-labels .bp-field-grid dt {", origin, StringComparison.Ordinal);
        Assert.Contains("text-transform: none;", origin, StringComparison.Ordinal);
        Assert.Contains(".bp-field-grid dt {\n  color: var(--bp-muted);\n  font-size: 0.72rem;\n  text-transform: uppercase;", Css("site.css"), StringComparison.Ordinal);
        Assert.DoesNotContain("bp-plain-labels", Css("site.css"), StringComparison.Ordinal);
        Assert.DoesNotContain("bp-plain-labels", Css("bp-status.css"), StringComparison.Ordinal);
        Assert.DoesNotContain("bp-plain-labels", Css("bp-product-data.css"), StringComparison.Ordinal);
    }

    [Fact]
    public void TheTeamPages_ShouldKeepTheirNumbers()
    {
        Assert.Equal("#79", AttributeCatalog.ByNumber(79).Label);
        var editor = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "ProductData", "_EditorField.cshtml"));
        Assert.Contains("Label", editor, StringComparison.Ordinal);
    }
}
