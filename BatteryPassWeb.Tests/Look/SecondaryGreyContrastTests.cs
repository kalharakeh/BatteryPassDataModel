namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// L02: the secondary grey (--bp-muted) was #6e829f, 3.9 : 1 on white (3.7 on the page grey), under the 4.5 : 1 that normal
/// text needs. On the team's battery list, the battery page and the public page 8, 16 and 30 texts were below it. The
/// tests read the colours from the stylesheets, so a later change of a variable is measured too.
/// </summary>
public sealed class SecondaryGreyContrastTests
{
    private const string Light = ":root {";
    private const string Dark = "[data-theme=\"dark\"] {";

    // Two pale blue tints the grey also sits on (the hover and chosen fills, 8 % of the primary on a card).
    private static readonly string[] Tints = ["#eef2f8", "#e9eff9"];

    private static string Site => ContrastRatio.Css("site.css");

    private static string Var(string block, string name) => ContrastRatio.Variable(Site, block, name);

    [Fact]
    public void TheLightSecondaryGrey_ShouldReachFourAndAHalfToOneOnTheCardsAndTheirTints()
    {
        var grey = Var(Light, "--bp-muted");
        string[] grounds = [Var(Light, "--bp-surface"), Var(Light, "--bp-bg"), .. Tints];

        Assert.All(grounds, ground => Assert.True(ContrastRatio.Between(grey, ground) >= 4.5, $"{grey} on {ground}"));
    }

    [Fact]
    public void TheDarkSecondaryGrey_ShouldReachFourAndAHalfToOneOnTheDarkCards()
    {
        var grey = Var(Dark, "--bp-muted");
        string[] grounds = [Var(Dark, "--bp-bg"), Var(Dark, "--bp-surface"), Var(Dark, "--bp-scania-light")];

        Assert.All(grounds, ground => Assert.True(ContrastRatio.Between(grey, ground) >= 4.5, $"{grey} on {ground}"));
    }

    [Fact]
    public void TheGreysThatHadTheirOwnColours_ShouldFollowTheVariableOrKeepTheirContrast()
    {
        var product = ContrastRatio.Css("bp-product-data.css");
        var status = ContrastRatio.Css("bp-status.css");

        // The fixed note takes the variable (was #6b7a90, 4.1 : 1); the badge's kind word is fully opaque (was 0.72, 3.6 : 1).
        Assert.Equal("var(--bp-muted)", ContrastRatio.Declaration(product, ".bp-battery-fixed-note", "color"));
        Assert.Equal("1", ContrastRatio.Declaration(status, ".bp-badge-kind", "opacity"));

        // The side menu's chosen entry, on its blue tint.
        var chosen = ContrastRatio.Colour(ContrastRatio.Declaration(product, ".bp-bnav .bp-edit-nav-button.is-active", "color"), Site, Light);
        Assert.All(Tints, tint => Assert.True(ContrastRatio.Between(chosen, tint) >= 4.5, $"{chosen} on {tint}"));

        // The done tick in dark mode (was #15803d, 3.5 : 1), on the dark cards.
        var tick = ContrastRatio.Declaration(product, "[data-theme=\"dark\"] .bp-done-mark", "color");
        Assert.All([Var(Dark, "--bp-bg"), Var(Dark, "--bp-surface")], ground => Assert.True(ContrastRatio.Between(tick, ground) >= 4.5, $"{tick} on {ground}"));

        // The passport's #667085 labels (3.3 : 1 in dark) take the dark variable.
        Assert.Contains("[data-theme=\"dark\"] :is(.bp-hero-compact .bp-passport-modules small", status, StringComparison.Ordinal);
        Assert.Equal("var(--bp-muted)", ContrastRatio.Declaration(status, "[data-theme=\"dark\"] :is(.bp-hero-compact .bp-passport-modules small, .bp-hero-compact .bp-id-list .bp-id-label, .bp-hero-compact dt, .bp-tab-origin, .bp-fact-label, .bp-record-fullname, .bp-doc-list .bp-doc-open, .bp-doc-list .bp-doc-name, .bp-fold-chevron, .bp-tab-groups .bp-section-subtitle)", "color"));
    }
}
