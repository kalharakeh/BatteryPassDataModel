namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// L03: in dark mode the passport tabs' names were the light theme's slate #334155 on the dark card (1.6 : 1), and the
/// chosen tab white on the light dark-mode blue (2.1 : 1). Dark mode gets its own colours, 4.5 : 1 or more.
/// </summary>
public sealed class PassportTabsDarkModeTests
{
    private static string Dark(string name) => ContrastRatio.Variable(ContrastRatio.Css("site.css"), "[data-theme=\"dark\"] {", name);

    [Fact]
    public void TheUnchosenTabs_ShouldUseTheDarkThemesTextColour()
    {
        Assert.Contains("[data-theme=\"dark\"] .bp-tabs .nav-link {\n  color: var(--bp-text);", ContrastRatio.Css("site.css"), StringComparison.Ordinal);
        Assert.True(ContrastRatio.Between(Dark("--bp-text"), Dark("--bp-surface")) >= 4.5);
        Assert.True(ContrastRatio.Between(Dark("--bp-text"), Dark("--bp-bg")) >= 4.5);
    }

    [Fact]
    public void TheChosenTab_ShouldHaveDarkNamesOnTheLightBlue()
    {
        var css = ContrastRatio.Css("site.css");

        Assert.Contains("[data-theme=\"dark\"] .bp-tabs .nav-link.active {\n  background: var(--bp-primary);\n  color: #04152b;", css, StringComparison.Ordinal);
        Assert.True(ContrastRatio.Between("#04152b", Dark("--bp-primary")) >= 4.5);
    }

    [Fact]
    public void TheLightThemesTabs_ShouldStayAsTheyWere()
    {
        var css = ContrastRatio.Css("site.css");

        Assert.Contains(".bp-tabs .nav-link {\n  border: 0;\n  color: #334155;", css, StringComparison.Ordinal);
        Assert.Contains(".bp-tabs .nav-link.active {\n  background: var(--bp-primary);\n  color: #fff;\n}", css, StringComparison.Ordinal);
        Assert.True(ContrastRatio.Between("#ffffff", ContrastRatio.Variable(css, ":root {", "--bp-primary")) >= 4.5);
    }
}
