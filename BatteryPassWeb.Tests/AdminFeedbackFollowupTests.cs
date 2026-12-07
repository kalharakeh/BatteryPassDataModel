using BatteryPassWeb.Services;
using MongoDB.Bson;

namespace BatteryPassWeb.Tests;

public sealed class AdminFeedbackFollowupTests
{
    [Fact]
    public void PassportReportHero_ShouldNotShowPassportStatusAbovePassportId()
    {
        var hero = File.ReadAllText(RepoFile("web", "Views", "Passport", "_PassportHero.cshtml"));

        Assert.DoesNotContain("bp-pill bp-pill-muted", hero);
        Assert.Contains("@await Html.PartialAsync(\"_StatusBadge\", StatusBadge.Passport(", hero); // the badge shows it (redesign R3)
    }

    [Fact]
    public void ReportActions_ShouldUseConsistentIconButtonsWithDesignedTooltips()
    {
        var registry = File.ReadAllText(RepoFile("web", "Views", "Registry", "Index.cshtml"));
        var hero = File.ReadAllText(RepoFile("web", "Views", "Passport", "_PassportHero.cshtml"));
        var css = File.ReadAllText(RepoFile("web", "wwwroot", "css", "site.css"));

        var rowActions = File.ReadAllText(RepoFile("web", "Views", "Shared", "_RowActions.cshtml")); // the lists' icons since R5
        var combined = string.Join(Environment.NewLine, registry, hero, rowActions);
        Assert.Contains("bp-report-action", combined);
        Assert.Contains("View more about this passport", hero);
        Assert.Contains("Back to the public page", hero);
        Assert.Contains("bp-report-action-icon", combined);
        Assert.Contains(".bp-report-action::after", css);
        Assert.Contains("top: calc(-100% -", css);
    }

    [Fact]
    public void ReportActions_ShouldUseHeroCtaWithoutOldHeaderRailLabels()
    {
        var hero = File.ReadAllText(RepoFile("web", "Views", "Passport", "_PassportHero.cshtml"));
        var css = File.ReadAllText(RepoFile("web", "wwwroot", "css", "site.css"));

        Assert.Contains("bp-report-header", hero);
        Assert.Contains("bp-report-title-block", hero);
        Assert.Contains("bp-report-hero-cta", hero);
        Assert.Contains("View more about this passport", hero);
        Assert.Contains("Back to the public page", hero);
        Assert.DoesNotContain("bp-report-header-actions", hero);
        Assert.DoesNotContain("bp-report-action-strip", hero);
        Assert.DoesNotContain("bp-report-action-label", hero);
        Assert.DoesNotContain(">Latest</span>", hero);
        Assert.DoesNotContain(">Detailed report</span>", hero);
        Assert.Contains(">Open the current version</a>", hero); // one link, under the badges (R6)
        Assert.Contains(".bp-report-title-block", css);
        Assert.Contains(".bp-report-hero-cta", css);
        Assert.Contains("font-weight: 400;", css);
        Assert.DoesNotContain(".bp-report-action-label", css);
    }

    [Fact]
    public void PassportReportHero_ShouldUseApprovedSplitHeaderDesign()
    {
        var hero = File.ReadAllText(RepoFile("web", "Views", "Passport", "_PassportHero.cshtml"));
        var tabs = File.ReadAllText(RepoFile("web", "Views", "Passport", "_PassportTabs.cshtml"));
        var summary = File.ReadAllText(RepoFile("web", "Views", "Passport", "Summary.cshtml"));
        var css = File.ReadAllText(RepoFile("web", "wwwroot", "css", "site.css"));

        Assert.Contains("bp-report-hero-card", hero);
        Assert.Contains("bp-report-wide-section", File.ReadAllText(RepoFile("web", "Views", "Passport", "_KeyFigures.cshtml"))); // the report card is Key figures since R5
        Assert.Contains("bp-report-wide-section", tabs);
        Assert.Contains("bp-report-hero-layout", hero);
        Assert.Contains("bp-report-hero-media", hero);
        Assert.Contains("View more about this passport", hero);
        Assert.Contains("Back to the public page", hero);
        Assert.Contains("bp-qr-pop", hero);
        Assert.Contains(".bp-report-hero-card", css);
        Assert.Contains(".bp-report-wide-section", css);
        Assert.Contains("width: min(1860px, calc(100vw - 96px));", css);
        Assert.Contains("grid-template-columns: repeat(4, minmax(120px, 1fr));", css);
        Assert.Contains(".bp-report-hero-media .bp-image-wrap", css);
        Assert.Contains("background: transparent;", css);
        Assert.Contains(".bp-report-hero-cta", css);
        Assert.Contains("font-weight: 400;", css);
    }

    [Fact]
    public void AdminManagementViews_ShouldUseDesignedConfirmationsAndStructuredLayouts()
    {
        var clusters = File.ReadAllText(RepoFile("web", "Views", "Admin", "Clusters.cshtml"));
        var clusterUsers = File.ReadAllText(RepoFile("web", "Views", "ClusterAdmin", "Users.cshtml"));
        var clusterTokens = File.ReadAllText(RepoFile("web", "Views", "ClusterAdmin", "ApiTokens.cshtml"));
        var css = File.ReadAllText(RepoFile("web", "wwwroot", "css", "site.css"));

        Assert.DoesNotContain("confirm(", clusters);
        Assert.DoesNotContain("confirm(", clusterTokens);
        Assert.Contains("_ConfirmModal", clusters);
        Assert.Contains("_ConfirmModal", clusterTokens);
        Assert.Contains("data-confirm-action", clusters);
        Assert.Contains("<details class=\"bp-row\" data-open-user", clusterUsers);
        Assert.DoesNotContain("class=\"bp-tag\"", clusters);
        Assert.DoesNotContain("class=\"bp-tag\"", clusterUsers);
        Assert.Contains(".bp-confirm-modal", css);
        Assert.Contains(".bp-token-cluster-chip-picker", css);
    }

    [Fact]
    public void PublicSearchEmptyCopy_ShouldSayActivePublicPassport()
    {
        var home = File.ReadAllText(RepoFile("web", "Views", "Home", "Index.cshtml"));

        Assert.Contains("No published battery passport was found", home);
        Assert.DoesNotContain("No published, verified battery passport ID was found", home);
    }

    [Fact]
    public void ReportCharts_ShouldBeTheKeyFiguresCard()
    {
        // The "Summary report" card became "Key figures" (redesign R5); its legend is a list beside one bar.
        var card = File.ReadAllText(RepoFile("web", "Views", "Passport", "_KeyFigures.cshtml"));

        Assert.Contains("</span>Key figures</h2>", card);
        Assert.Contains("bp-kf-legend", card);
    }

    [Fact]
    public void FollowupReportHeader_ShouldUseFixedThreeColumnIdentityGrid()
    {
        var hero = File.ReadAllText(RepoFile("web", "Views", "Passport", "_PassportHero.cshtml"));
        var summary = File.ReadAllText(RepoFile("web", "Views", "Passport", "Summary.cshtml"));
        var css = File.ReadAllText(RepoFile("web", "wwwroot", "css", "site.css"));

        Assert.Contains("bp-report-identity-grid", hero);
        Assert.Contains("bp-report-identity-panel--battery", hero);
        Assert.Contains("bp-report-identity-panel--identifiers", hero);
        Assert.Contains("bp-qr-hover", hero); // the QR code behind its button (owner, 7 Dec 2026)
        Assert.DoesNotContain("bp-report-media-code-row", hero);
        Assert.Contains("CultureInfo.InvariantCulture", File.ReadAllText(RepoFile("web", "Views", "Passport", "_KeyFigures.cshtml"))); // the percent widths, in Key figures since R5
        Assert.Contains("grid-template-columns: minmax(220px, 1fr) minmax(280px, 1.2fr) minmax(160px, 220px);", css);
        Assert.Contains(".bp-report-identity-panel--qr", css);
        Assert.Contains("@media (max-width: 1180px)", css);
        Assert.Contains("@media (max-width: 760px)", css);
    }

    [Fact]
    public void FollowupUserAndClusterUx_ShouldPreserveInputAndDrawerState()
    {
        var adminController = File.ReadAllText(RepoFile("web", "Controllers", "AdminController.cs"));
        var clusterAdminController = File.ReadAllText(RepoFile("web", "Controllers", "ClusterAdminController.cs"));
        var clusters = File.ReadAllText(RepoFile("web", "Views", "Admin", "Clusters.cshtml"));
        var clusterUsers = File.ReadAllText(RepoFile("web", "Views", "ClusterAdmin", "Users.cshtml"));
        var css = File.ReadAllText(RepoFile("web", "wwwroot", "css", "site.css"));

        Assert.Contains("TempData[\"ClusterCreateName\"]", adminController);
        Assert.Contains("TempData[\"ClusterCreateId\"]", adminController);
        Assert.Contains("Cluster ID already exists.", adminController);
        Assert.Contains("[\"member\"] = \"Cluster member (sees only their clusters' batteries)\"", clusters);
        Assert.Contains("selected=\"@(option.Key.Equals(\"member\"", clusters);
        Assert.Contains("data-open-user", clusters);
        Assert.Contains("data-open-user", clusterUsers);
        Assert.Contains("openUser", adminController);
        Assert.Contains("openUser", clusterAdminController);
        Assert.Contains("::-ms-reveal", css);
        Assert.Contains("::-ms-clear", css);
    }

    private static string RepoFile(params string[] parts)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            var candidate = Path.Combine(new[] { directory.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Could not find repository file: {Path.Combine(parts)}");
    }
}
