using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Look;

/// <summary>Package UC, the owner's remarks of 3 Dec: an opened cluster's three cards share the width, and the written
/// authorisation has the checkbox across the card with the date and "Record" on the row under it.</summary>
public sealed class ClusterCardLayoutTests
{
    private static string Page => File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Admin", "Clusters.cshtml"));

    private static string Css => File.ReadAllText(DppTestFiles.RepoFile("web", "wwwroot", "css", "bp-user-forms.css")).ReplaceLineEndings("\n");

    [Fact]
    public void TheClusterCard_ShouldShareTheRowInFixedColumns_WhenTheScreenIsWide()
    {
        Assert.Contains("<link rel=\"stylesheet\" href=\"~/css/bp-user-forms.css\" asp-append-version=\"true\" />", Page, StringComparison.Ordinal);
        Assert.Contains("<div class=\"bp-row-panel bp-console-form-card bp-cluster-panel\">", Page, StringComparison.Ordinal);
        // auto-fit kept empty columns alive beside the full-width delete line, so the columns are fixed.
        Assert.Contains(".bp-row-panel.bp-cluster-panel {\n  grid-template-columns: minmax(0, 1fr) minmax(0, 1.3fr) minmax(0, 1fr);\n}", Css, StringComparison.Ordinal);
    }

    [Fact]
    public void TheAuthorisation_ShouldPutTheCheckboxAcrossTheCard_AboveTheDateAndRecord()
    {
        Assert.Contains(".bp-cluster-panel [data-authorisation] .bp-checkbox-option {\n  grid-column: 1 / -1;\n}", Css, StringComparison.Ordinal);
        Assert.Contains(".bp-cluster-panel [data-authorisation] button {\n  justify-self: start;\n}", Css, StringComparison.Ordinal);
    }
}
