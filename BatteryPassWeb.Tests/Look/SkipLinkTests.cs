using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// P04: a "Skip to content" link, the first stop on every page (the team had eight stops before the content, a visitor
/// five). Out of sight until it has the keyboard's focus; it jumps to the page's main area.
/// </summary>
public sealed class SkipLinkTests
{
    private static string Layout() =>
        File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Shared", "_Layout.cshtml")).Replace("\r\n", "\n", StringComparison.Ordinal);

    [Fact]
    public void TheLayout_ShouldStartWithTheSkipLink_BeforeTheTopBar()
    {
        var layout = Layout();
        var link = layout.IndexOf("<a class=\"bp-skip-link\" href=\"#main-content\">Skip to content</a>", StringComparison.Ordinal);

        Assert.True(link > layout.IndexOf("<body>", StringComparison.Ordinal));
        Assert.True(link < layout.IndexOf("<header class=\"bp-topbar", StringComparison.Ordinal));
        Assert.True(link < layout.IndexOf("<nav", StringComparison.Ordinal));
    }

    [Fact]
    public void TheLink_ShouldLandOnTheMainArea_WhichTakesTheFocusWithoutAFrame()
    {
        Assert.Contains("<main id=\"main-content\" tabindex=\"-1\" class=\"bp-main @mainClass\">", Layout(), StringComparison.Ordinal);
        Assert.Contains("main:focus {\n  outline: none;\n}", ContrastRatio.Css("site.css"), StringComparison.Ordinal);
    }

    [Fact]
    public void TheLink_ShouldBeOutOfSightUntilFocused_ThenShowAFocusRingOfItsOwn()
    {
        var css = ContrastRatio.Css("site.css");

        Assert.Contains(".bp-skip-link {\n  position: absolute;", css, StringComparison.Ordinal);
        Assert.Contains("transform: translateY(-200%);", css, StringComparison.Ordinal);
        Assert.Contains(".bp-skip-link:focus,\n.bp-skip-link:focus-visible {\n  transform: none;\n  outline: 3px solid var(--bp-primary);", css, StringComparison.Ordinal);
        Assert.DoesNotContain("display: none", css[css.IndexOf(".bp-skip-link {", StringComparison.Ordinal)..css.IndexOf("main:focus", StringComparison.Ordinal)], StringComparison.Ordinal); // hidden links can't be tabbed to
    }

    [Fact]
    public void EveryPageWithItsOwnHtml_ShouldBeAPrintedSheet_NotAScreenPage()
    {
        // Only the QR label sheet (a print page) leaves the shared layout; everything else gets the link from it.
        var own = Directory.EnumerateFiles(Path.GetDirectoryName(DppTestFiles.RepoFile("web", "Views", "Shared", "_Layout.cshtml"))! + "/..", "*.cshtml", SearchOption.AllDirectories)
            .Where(file => File.ReadAllText(file).Contains("Layout = null", StringComparison.Ordinal))
            .Select(file => Path.GetFileName(file)).Order().ToArray();

        Assert.Equal(["Labels.cshtml"], own);
    }

    [Fact]
    public void OnlyTheLayoutAndThePrintedSheet_ShouldHaveAMainElement_SoThePagesDoNotNestOne()
    {
        var views = Path.GetDirectoryName(DppTestFiles.RepoFile("web", "Views", "Shared", "_Layout.cshtml"))! + "/..";
        var withMain = Directory.EnumerateFiles(views, "*.cshtml", SearchOption.AllDirectories)
            .Where(file => File.ReadAllText(file).Contains("<main", StringComparison.Ordinal))
            .Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(["Labels.cshtml", "_Layout.cshtml"], withMain);
    }
}
