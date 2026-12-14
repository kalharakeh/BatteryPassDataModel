namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// P01: on a phone the battery page's five icon links (Public page, Detail page, QR code, Save QR, History) printed their
/// labels over each other at 375 px. Re-measured on v3.21 at 360 to 430 px: they sit in five equal columns, icon over
/// label, and the labels wrap inside their columns, with no text over another. These tests keep that arrangement.
/// </summary>
public sealed class PhoneIconLabelsTests
{
    [Fact]
    public void OnAPhone_TheFiveLinksShouldSitInEqualColumns_TheLabelUnderTheIconAndCentred()
    {
        var css = ContrastRatio.Css("bp-product-data.css");
        var phone = css[css.IndexOf("  .bp-bh-open {\n    display: grid;\n    grid-template-columns: repeat(5, minmax(0, 1fr));", StringComparison.Ordinal)..];

        Assert.Contains("grid-template-columns: repeat(5, minmax(0, 1fr));", phone, StringComparison.Ordinal); // minmax(0, …): a column never grows past its share
        Assert.Contains("  .bp-ilink {\n    flex-direction: column;\n    gap: 3px;\n    padding: 6px 2px;\n    font-size: 0.7rem;\n    text-align: center;", phone, StringComparison.Ordinal);
    }

    [Fact]
    public void TheLinksLabels_ShouldBeWordsOnTheLink_SoTheyWrapInsteadOfPrintingOverTheNextOne()
    {
        var page = File.ReadAllText(BatteryPassWeb.Tests.Dpp.DppTestFiles.RepoFile("web", "Views", "Batteries", "Battery.cshtml")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var nav = page[page.IndexOf("<nav class=\"bp-bh-open\"", StringComparison.Ordinal)..];
        nav = nav[..nav.IndexOf("</nav>", StringComparison.Ordinal)];

        foreach (var label in new[] { ">Public page</a>", ">Detail page</a>", ">QR code</a>", ">Save QR</a>", ">History</a>" })
        {
            Assert.Contains(label, nav, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("white-space: nowrap", ContrastRatio.Css("bp-product-data.css")[ContrastRatio.Css("bp-product-data.css").IndexOf(".bp-ilink {", StringComparison.Ordinal)..ContrastRatio.Css("bp-product-data.css").IndexOf(".bp-ilink:hover", StringComparison.Ordinal)], StringComparison.Ordinal);
    }
}
