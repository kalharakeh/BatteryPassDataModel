using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Ownership;

/// <summary>
/// The footer (decision 142a): no copyright line at all. Scania's "Copyright … All rights reserved." goes and no software
/// credit takes its place; the company's address line stays as it was.
/// </summary>
public sealed class OwnershipFooterTests
{
    private static string Footer()
    {
        var layout = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Shared", "_Layout.cshtml"));
        var start = layout.IndexOf("<footer class=\"bp-footer\">", StringComparison.Ordinal);
        return layout[start..layout.IndexOf("</footer>", start, StringComparison.Ordinal)];
    }

    [Fact]
    public void Footer_ShouldKeepTheCompanyLineOnly()
    {
        Assert.Contains("<p class=\"bp-footer-copy\">Scania Industrial Batteries AB, SE-151 87 Stockholm, Sweden. Tel: +46-8-55 38 10 00</p>", Footer(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Copyright")]
    [InlineData("All rights reserved")]
    [InlineData("&copy;")]
    [InlineData("©")]
    [InlineData("Kassem")]
    [InlineData("Software")]
    public void Footer_ShouldHoldNoCopyrightOrSoftwareCredit(string word)
    {
        Assert.DoesNotContain(word, Footer(), StringComparison.Ordinal);
    }
}
