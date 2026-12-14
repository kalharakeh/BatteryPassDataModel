namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// E4 (found while measuring): on the team's battery page, between 768 and 1023 px the battery ID's column and the folded
/// facts sat side by side and the header ran 90 to 120 px past the window (990 px wide at 900 px). They stack in that
/// range, as on a phone; from 1024 px up the header is unchanged.
/// </summary>
public sealed class BatteryHeaderNarrowWindowTests
{
    [Fact]
    public void TheHeadersFacts_ShouldStackBetween768And1023Px_AndOnlyThere()
    {
        var css = ContrastRatio.Css("bp-product-data.css");
        var rule = "@media (min-width: 768px) and (max-width: 1023.98px) {\n  .bp-bh-facts-row {\n    grid-template-columns: minmax(0, 1fr);\n  }\n}";

        Assert.Contains(rule, css, StringComparison.Ordinal);
        // The two-column row itself is not touched: the base rule keeps the ID's column and the facts side by side.
        Assert.Contains(".bp-bh-facts-row {\n  display: grid;\n  grid-template-columns: max-content minmax(0, 1fr);", css, StringComparison.Ordinal);
        Assert.True(css.IndexOf(rule, StringComparison.Ordinal) > css.IndexOf(".bp-bh-facts-row {\n  display: grid;", StringComparison.Ordinal)); // after it, so it wins
    }
}
