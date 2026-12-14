namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// L03: in dark mode the passport tabs' names were the light theme's slate #334155 on the dark card (1.6 : 1), and the
/// chosen tab white on the light dark-mode blue (2.1 : 1). Dark mode gets its own colours, 4.5 : 1 or more, read here from
/// the stylesheet.
/// </summary>
public sealed class PassportTabsDarkModeTests
{
    private const string Dark = "[data-theme=\"dark\"] {";

    private static string Site => ContrastRatio.Css("site.css");

    private static string Colour(string selector, string property) =>
        ContrastRatio.Colour(ContrastRatio.Declaration(Site, selector, property), Site, Dark);

    [Fact]
    public void TheUnchosenTabs_ShouldBeReadableOnTheDarkGrounds()
    {
        var names = Colour("[data-theme=\"dark\"] .bp-tabs .nav-link", "color");

        Assert.All(new[] { "--bp-surface", "--bp-bg" }, ground => Assert.True(ContrastRatio.Between(names, ContrastRatio.Variable(Site, Dark, ground)) >= 4.5, $"{names} on {ground}"));
    }

    [Fact]
    public void TheHoveredTabs_ShouldBeReadableOnTheDarkGrounds()
    {
        var names = Colour("[data-theme=\"dark\"] .bp-tabs .nav-link:hover,\n[data-theme=\"dark\"] .bp-tabs .nav-link:focus-visible", "color");

        Assert.True(ContrastRatio.Between(names, ContrastRatio.Variable(Site, Dark, "--bp-surface")) >= 4.5);
    }

    [Fact]
    public void TheChosenTab_ShouldHaveReadableNamesOnItsFill()
    {
        var names = Colour("[data-theme=\"dark\"] .bp-tabs .nav-link.active", "color");
        var fill = Colour("[data-theme=\"dark\"] .bp-tabs .nav-link.active", "background");

        Assert.True(ContrastRatio.Between(names, fill) >= 4.5, $"{names} on {fill}");
    }

    [Fact]
    public void TheLightThemesTabs_ShouldStayAsTheyWere()
    {
        Assert.Equal("#334155", ContrastRatio.Declaration(Site, ".bp-tabs .nav-link", "color"));
        Assert.Equal("#fff", ContrastRatio.Declaration(Site, ".bp-tabs .nav-link.active", "color"));
        Assert.True(ContrastRatio.Between("#ffffff", ContrastRatio.Variable(Site, ":root {", "--bp-primary")) >= 4.5);
    }
}
