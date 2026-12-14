using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// Step 6a, tap targets (WCAG 2.5.8, at least 24 px): on the team's battery page at 375 px the header's "Change" button
/// (19 px) and the Batch and Economic operator links (21 px) sat too close to each other and to the toolbar to pass the
/// rule's spacing exception (R6b phone pass, step 5's review). The text buttons and the header facts' links get a box at
/// least 24 px tall, in bp-product-data.css (site.css unchanged).
/// </summary>
public sealed class TapTargetTests
{
    private static string Css() =>
        File.ReadAllText(DppTestFiles.RepoFile("web", "wwwroot", "css", "bp-product-data.css")).Replace("\r\n", "\n");

    [Fact]
    public void TheTextButtons_ShouldBeAtLeast24PxTall() =>
        Assert.Contains(".bp-text-button {\n  display: inline-flex;\n  align-items: center;\n  min-height: 24px;", Css(), StringComparison.Ordinal);

    [Fact]
    public void TheHeaderFactsLinks_ShouldBeAtLeast24PxTall() =>
        Assert.Contains(".bp-bh-facts dd a {\n  display: inline-flex;\n  align-items: center;\n  min-height: 24px;\n}", Css(), StringComparison.Ordinal);

    [Fact]
    public void TheHeadersChangeButton_ShouldNotPushTheClusterValueDown() =>
        Assert.Contains(".bp-bh-facts dt .bp-text-button {\n  position: relative;\n  z-index: 1;\n  margin-block: -4px;", Css(), StringComparison.Ordinal); // drawn above the value it overhangs (step 6c)

    // P06 (E4): the one-line links and folds that were still 19 to 22 px tall on v3.21 (breadcrumbs 22, the detail page's
    // jump links 19, the accident link 20, the folds 19 to 22, the footer links 19, a list heading's "?" 22).
    [Fact]
    public void TheBreadcrumbLinks_ShouldBeAtLeast24PxTall() =>
        Assert.Contains(".bp-breadcrumb a {\n  display: inline-flex;\n  align-items: center;\n  min-height: 24px;", Css(), StringComparison.Ordinal);

    [Fact]
    public void TheJumpLinksOnTheDetailPage_ShouldBeAtLeast24PxTall() =>
        Assert.Contains("gap: 8px; min-height: 24px; color: inherit;", Shared("bp-status.css"), StringComparison.Ordinal);

    [Fact]
    public void TheAccidentLinkAndTheFolds_ShouldBeAtLeast24PxTall()
    {
        var status = Shared("bp-status.css");

        Assert.Contains(".bp-tap-link,\n.bp-tap-fold > summary,\n.bp-bh-details > summary,", status, StringComparison.Ordinal);
        // A summary stays a list item: "display: flex" took its opening triangle away.
        Assert.Contains(".bp-tap-fold > summary,\n.bp-attr-audience summary {\n  line-height: 24px;\n}", status, StringComparison.Ordinal);
        Assert.Contains("  min-height: 24px;\n}\n\n.bp-tap-link,\n.bp-accident-readers a {\n  display: inline-flex;", status, StringComparison.Ordinal);
        Assert.Contains("class=\"bp-tap-link\" href=\"@ReaderPages.AccidentsHref(Model.Version.PackId)\"", File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Passport", "_PassportTabs.cshtml")), StringComparison.Ordinal);
        Assert.Contains("<details class=\"mt-1 bp-tap-fold\">", File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Passport", "_PassportTabs.cshtml")), StringComparison.Ordinal);
    }

    [Fact]
    public void TheFooterLinksAndTheListHeadingsHelpButton_ShouldBeAtLeast24Px()
    {
        Assert.Contains(".bp-footer-link-row a {\n  display: inline-flex;\n  align-items: center;\n  min-height: 24px;", Shared("site.css"), StringComparison.Ordinal);
        Assert.Contains("th .bp-status-help-button {\n  justify-content: center;\n  width: 24px;\n  height: 24px;", Shared("bp-status.css"), StringComparison.Ordinal);
    }

    private static string Shared(string file) =>
        File.ReadAllText(DppTestFiles.RepoFile("web", "wwwroot", "css", file)).Replace("\r\n", "\n");
}
