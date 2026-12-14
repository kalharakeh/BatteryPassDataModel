namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// W2, P1 (the manager's walk-through of v3.22): on the detail page's Live values tab at 390 px the page scrolled sideways
/// (417 px wide), because the two histogram cards' grid column was at least 380 px inside a 316 px box. The column's
/// least width is now the box's width when the box is narrower, so the cards stack and shrink on a phone; where the box
/// has room for two 380 px columns (at 1280 px) they stand side by side as before.
/// </summary>
public sealed class LiveHistogramsNarrowWindowTests
{
    private static string Rule(string css, string selector)
    {
        var start = css.IndexOf("\n" + selector + " {", StringComparison.Ordinal);
        Assert.True(start >= 0, selector);
        return css[start..css.IndexOf('}', start)];
    }

    [Fact]
    public void TheHistogramCards_ShouldNeverAskForMoreThanTheBoxIsWide()
    {
        var rule = Rule(ContrastRatio.Css("bp-status.css"), ".bp-live-hists");

        Assert.Contains("grid-template-columns: repeat(auto-fit, minmax(min(100%, 380px), 1fr));", rule, StringComparison.Ordinal);
        Assert.DoesNotContain("minmax(380px", rule, StringComparison.Ordinal);
    }

    [Fact]
    public void EachCard_ShouldBeAllowedToShrinkBelowItsContent()
    {
        Assert.Contains("min-width: 0;", Rule(ContrastRatio.Css("bp-status.css"), ".bp-live-card"), StringComparison.Ordinal);
    }
}
