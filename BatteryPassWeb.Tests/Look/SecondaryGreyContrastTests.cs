namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// L02: the secondary grey (--bp-muted) was #6e829f, 3.9 : 1 on white (3.7 on the page grey), under the 4.5 : 1 that normal
/// text needs. On the team's battery list, the battery page and the public page 8, 16 and 30 texts were below it.
/// </summary>
public sealed class SecondaryGreyContrastTests
{
    private static readonly string[] LightGrounds = ["#ffffff", "#f6f7f9", "#eef2f8", "#e9eff9"]; // card, page, two pale blue tints
    private static readonly string[] DarkGrounds = ["#07111f", "#0d1b2f", "#0b1628"]; // page, card, the passport's panels

    [Fact]
    public void TheLightSecondaryGrey_ShouldReachFourAndAHalfToOneOnTheCardsAndTheirTints()
    {
        var grey = ContrastRatio.Variable(ContrastRatio.Css("site.css"), ":root {", "--bp-muted");

        Assert.All(LightGrounds, ground => Assert.True(ContrastRatio.Between(grey, ground) >= 4.5, $"{grey} on {ground}"));
    }

    [Fact]
    public void TheDarkSecondaryGrey_ShouldReachFourAndAHalfToOneOnTheDarkCards()
    {
        var css = ContrastRatio.Css("site.css");
        var grey = ContrastRatio.Variable(css, "[data-theme=\"dark\"] {", "--bp-muted");

        Assert.All(DarkGrounds, ground => Assert.True(ContrastRatio.Between(grey, ground) >= 4.5, $"{grey} on {ground}"));
    }

    [Fact]
    public void TheGreysThatHadTheirOwnColours_ShouldFollowTheVariableOrKeepTheirContrast()
    {
        var product = ContrastRatio.Css("bp-product-data.css");
        var status = ContrastRatio.Css("bp-status.css");

        Assert.Contains(".bp-battery-fixed-note {\n  margin: 8px 4px 0;\n  color: var(--bp-muted);", product, StringComparison.Ordinal); // was #6b7a90, 4.1 : 1
        Assert.Contains("opacity: 1; /* was 0.72", status.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal); // the badge's KIND word, 3.6 : 1
        Assert.True(ContrastRatio.Between("#2058a8", "#e5edf7") >= 4.5); // the side menu's chosen entry, on its blue tint
        Assert.True(ContrastRatio.Between("#4ade80", "#0d1b2f") >= 4.5); // the done tick in dark mode (was 3.5)
        Assert.Contains("[data-theme=\"dark\"] :is(.bp-hero-compact .bp-passport-modules small", status, StringComparison.Ordinal); // the passport's #667085 labels, 3.3 : 1 in dark
    }
}
