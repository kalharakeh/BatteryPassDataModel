using System.Xml.Linq;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// Package ET, items 10 and 11 (decisions 126, 129 and 130): #23 shows the crossed-out wheeled bin, drawn in the app, with
/// its document as a link under it; each value's source line is calmer: a value that changes keeps a short date, and the
/// full line (when and how, never who) sits behind a small ⓘ shown while the mouse or the focus is on the value.
/// </summary>
public sealed class CalmerSourceLineTests
{
    private static string Read(params string[] parts) => File.ReadAllText(DppTestFiles.RepoFile(parts)).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string Tabs => Read("web", "Views", "Passport", "_PassportTabs.cshtml");

    [Fact]
    public void TheCollectionSymbol_ShouldBeTheCrossedOutWheeledBin_WithItsDocumentUnderIt()
    {
        Assert.Contains("var collectionSymbol = tab.Values.FirstOrDefault(value => value.Attribute.Number == 23);", Tabs, StringComparison.Ordinal);
        Assert.Contains("<img src=\"~/images/symbols/crossed-out-wheeled-bin.svg\" width=\"72\" height=\"94\" alt=\"Crossed-out wheeled bin\" asp-append-version=\"true\" />", Tabs, StringComparison.Ordinal);
        Assert.Contains("Don't throw the battery away with household or unsorted waste: it is collected separately.", Tabs, StringComparison.Ordinal);
        Assert.Contains("var documents = tab.Values.Where(value => IsDocument(value) && !ReferenceEquals(value, collectionSymbol)).ToArray();", Tabs, StringComparison.Ordinal);
        Assert.Contains("id=\"@KeyFigures.Anchor(23)\"", Tabs, StringComparison.Ordinal); // the key figures' links still land
    }

    [Fact]
    public void TheSymbolsPicture_ShouldBeAnSvgDrawnInTheApp()
    {
        var svg = XDocument.Parse(Read("web", "wwwroot", "images", "symbols", "crossed-out-wheeled-bin.svg"));

        Assert.Equal("svg", svg.Root!.Name.LocalName);
        Assert.DoesNotContain("<script", svg.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("href=\"http", svg.ToString(), StringComparison.OrdinalIgnoreCase); // nothing loaded from elsewhere
    }

    [Fact]
    public void TheSourceLine_ShouldBeAShortDateAndAnInfoMark_WithoutTheSectionLine()
    {
        Assert.DoesNotContain("All values in this section: ", Tabs, StringComparison.Ordinal);
        Assert.DoesNotContain("commonOrigin", Tabs, StringComparison.Ordinal);
        Assert.Contains("<span class=\"bp-origin-date\">@(origin.Measured ? \"Measured\" : \"Entered\") @ValueWords.Date(origin.GeneratedAtUtc)</span>", Tabs, StringComparison.Ordinal);
        Assert.Contains("<span class=\"bp-origin-info\" aria-hidden=\"true\">ⓘ</span>", Tabs, StringComparison.Ordinal);
        // The detail holds the source line, then the regulation's reference (G1 item 2, PlainPassportLabelsTests).
        Assert.Contains("<span class=\"bp-origin-line\">@OriginWords(origin)</span>", Tabs, StringComparison.Ordinal);
        // Only values that change keep the date; a fixed value has the ⓘ alone.
        Assert.Contains("value.Attribute.Change is BatteryPassWeb.Dpp.Catalog.ChangeRule.Live or BatteryPassWeb.Dpp.Catalog.ChangeRule.OnStatusChange or BatteryPassWeb.Dpp.Catalog.ChangeRule.RestatedOnStatusChange;", Tabs, StringComparison.Ordinal);
        // The value takes the focus, so a keyboard or a tap shows the detail too.
        Assert.Contains("data-origin-value=\"@OriginFlag(value)\" tabindex=\"@OriginTab(value)\"", Tabs, StringComparison.Ordinal);
    }

    [Fact]
    public void TheInfoMark_ShouldSayWhenAndHow_NeverWho()
    {
        Assert.Contains("$\"{(origin.Measured ? \"Measured\" : \"Entered\")} {ValueWords.Time(origin.GeneratedAtUtc)} · {PassportPages.SourceWord(origin.Source)}\";", Tabs, StringComparison.Ordinal);
        Assert.DoesNotContain("origin.Editor", Tabs, StringComparison.Ordinal);
        Assert.DoesNotContain("origin.By", Tabs, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDetail_ShouldShowOnlyWhileTheValueIsHoveredOrFocused_AndStayReadable()
    {
        var css = Read("web", "wwwroot", "css", "bp-passport-origin.css");

        Assert.Contains("[data-origin-value]:hover .bp-origin-info,", css, StringComparison.Ordinal);
        Assert.Contains("[data-origin-value]:focus-within .bp-origin-detail {", css, StringComparison.Ordinal);
        Assert.Contains("clip-path: inset(50%);", css, StringComparison.Ordinal); // hidden from sight, not from screen readers
        Assert.Contains("<link rel=\"stylesheet\" href=\"~/css/bp-passport-origin.css\" asp-append-version=\"true\" />", Read("web", "Views", "Passport", "Detail.cshtml"), StringComparison.Ordinal);
        Assert.Contains("<link rel=\"stylesheet\" href=\"~/css/bp-passport-origin.css\" asp-append-version=\"true\" />", Read("web", "Views", "Passport", "Summary.cshtml"), StringComparison.Ordinal);
    }

    [Fact]
    public void TheShortDate_ShouldBeTheDayInWords()
    {
        var utc = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);

        Assert.Equal(TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZoneInfo.Local).ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture), ValueWords.Date(utc));
        Assert.StartsWith(ValueWords.Date(utc), ValueWords.Time(utc), StringComparison.Ordinal);
    }
}
