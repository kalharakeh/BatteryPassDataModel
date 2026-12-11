using System.IO.Compression;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.EuView;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package ET, item 8 (Jessica's test comments of 10 Dec 2026): #70 is named "Power limit", as the EU format calls it,
/// on every page, in the EU view's table and in the product data workbook. Its property stays, so stored values and
/// workbooks filled before keep loading.
/// </summary>
public sealed class PowerLimitNameTests
{
    [Fact]
    public void Attribute70_ShouldBeNamedPowerLimit_WhenShownAnywhere()
    {
        var attribute = AttributeCatalog.ByNumber(70);

        Assert.Equal("Power limit", attribute.Name);
        Assert.Equal("maximumPermittedBatteryPower", attribute.Property);
    }

    [Fact]
    public void EuField_ShouldNamePowerLimit_InTheAppsWords()
    {
        Assert.Equal("Power limit", EuFields.Named("powerLimit").Words);
    }

    [Fact]
    public void Workbook_ShouldNamePowerLimit_AndKeepItsRowKeys()
    {
        var path = DppTestFiles.RepoFile("web", "Dpp", "Loading", "Workbooks", "core-family-data-to-fill.xlsx");
        using var zip = ZipFile.OpenRead(path);
        var text = string.Concat(zip.Entries.Where(entry => entry.FullName.StartsWith("xl/worksheets/", StringComparison.Ordinal))
            .Select(entry => new StreamReader(entry.Open()).ReadToEnd()));

        Assert.DoesNotContain("Maximum permitted battery power", text, StringComparison.Ordinal);
        Assert.Contains(">Power limit<", text, StringComparison.Ordinal);
        Assert.Contains("model|maximumPermittedBatteryPower|wattValue", text, StringComparison.Ordinal);
    }
}
