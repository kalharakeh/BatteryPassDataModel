using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// The owner's tidy-up of the passport pages (7 Dec 2026, layout A, rounds 2 and 3): the details in a card of their own,
/// the QR code behind a button, one title look for the cards, the phone layout and the header on narrow phones, and a
/// calmer tab (short values as tiles, documents as a group, long texts folding, the "Entered" line once).
/// </summary>
public sealed class PassportTidyUpTests
{
    private static string Read(params string[] parts) => File.ReadAllText(DppTestFiles.RepoFile(parts)).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string Hero() => Read("web", "Views", "Passport", "_PassportHero.cshtml");

    [Fact]
    public void TheDetails_ShouldSitInTheirOwnCard_InTheOwnersOrder()
    {
        var hero = Hero();
        var facts = hero[hero.IndexOf("bp-hero-facts-panel", StringComparison.Ordinal)..hero.IndexOf("</dl>", StringComparison.Ordinal)];

        Assert.Contains("<use href=\"#i-values\" /></svg></span>Details</h2>", facts, StringComparison.Ordinal);
        var order = new[] { "Battery family", "Category", "Modules", "Weight", "<dt>Manufactured</dt>", "Manufactured by", "Last updated", "Signature" };
        var at = order.Select(words => facts.IndexOf(words, StringComparison.Ordinal)).ToArray();
        Assert.All(at, place => Assert.True(place >= 0));
        Assert.Equal(at.Order().ToArray(), at); // the product first, then the record
        Assert.DoesNotContain("Manufactured date", hero, StringComparison.Ordinal);
        // The tick only when the signature check holds, never from the words.
        Assert.Contains("@if (Model.Signature.Holds) {<svg class=\"bp-i\" aria-hidden=\"true\"><use href=\"#i-check\" /></svg>}@Model.Signature.Words", facts, StringComparison.Ordinal);
    }

    [Fact]
    public void TheQrCode_ShouldSitBehindAButton_AndStillPrint()
    {
        var hero = Hero();
        var css = Read("web", "wwwroot", "css", "bp-status.css");
        var print = Read("web", "wwwroot", "css", "bp-print.css");
        var script = Read("web", "wwwroot", "js", "bp-passport-page.js");

        Assert.Contains("<button type=\"button\" class=\"bp-qr-button\" aria-expanded=\"false\" aria-controls=\"bp-qr-pop\">", hero, StringComparison.Ordinal);
        Assert.Contains("<div class=\"bp-qr-pop\" id=\"bp-qr-pop\">", hero, StringComparison.Ordinal);
        Assert.Contains("<img src=\"@PassportPages.QrHref(Model.Identifier)\"", hero, StringComparison.Ordinal);
        Assert.Contains("href=\"@PassportPages.QrDownloadHref(Model.Identifier)\"", hero, StringComparison.Ordinal);
        Assert.Contains("<script src=\"~/js/bp-passport-page.js\" asp-append-version=\"true\"></script>", hero, StringComparison.Ordinal);
        Assert.DoesNotContain("bp-report-identity-panel--qr", hero, StringComparison.Ordinal); // no QR card of its own

        // A hover (only where there is one) shows it; a click, a tap or Enter opens it; Escape and a click elsewhere close it.
        Assert.Contains("@media (hover: hover) {\n  .bp-hero-compact .bp-qr-hover:hover .bp-qr-pop {", css, StringComparison.Ordinal);
        Assert.Contains(".bp-hero-compact .bp-qr-hover.is-open .bp-qr-pop {\n  display: block;", css, StringComparison.Ordinal);
        Assert.DoesNotContain("bp-qr-hover:focus-within", css, StringComparison.Ordinal); // focus kept it open after Escape
        Assert.Contains("button.setAttribute('aria-expanded', open ? 'true' : 'false');", script, StringComparison.Ordinal);
        Assert.Contains("if (event.key === 'Escape')", script, StringComparison.Ordinal);

        // On paper the code shows beside the IDs and the button doesn't.
        Assert.Contains(".bp-qr-button {\n  display: none !important;\n}", print, StringComparison.Ordinal);
        Assert.Contains(".bp-qr-pop {\n  display: block !important;\n  position: static !important;", print, StringComparison.Ordinal);
    }

    [Fact]
    public void TheButtons_ShouldBeOneFilledAndOneOutlined_WithABackArrowThatExists()
    {
        var hero = Hero();
        var icons = Read("web", "Views", "Shared", "_Icons.cshtml");
        var css = Read("web", "wwwroot", "css", "bp-status.css");

        Assert.Contains("<a class=\"bp-report-hero-cta is-secondary\" href=\"@PassportPages.SummaryHref(Model.Address)\"><svg class=\"bp-i\" aria-hidden=\"true\"><use href=\"#i-back\" />", hero, StringComparison.Ordinal);
        Assert.Contains("<symbol id=\"i-back\"", icons, StringComparison.Ordinal); // the arrow was missing: an empty gap
        Assert.Contains(".bp-hero-compact .bp-hero-ctas .bp-report-hero-cta.is-secondary {\n  background: #fff;", css, StringComparison.Ordinal);
    }

    [Fact]
    public void APhone_ShouldKeepTheNameAndTheHeaderOnScreen()
    {
        var css = Read("web", "wwwroot", "css", "bp-status.css");

        Assert.Contains(".bp-hero-compact .bp-report-identity-panel--battery h1 {\n    font-size: clamp(1.5rem, 8vw, 2rem);", css, StringComparison.Ordinal);
        Assert.Contains(".bp-hero-compact .bp-report-identity-panel--battery h1 {\n  overflow-wrap: anywhere;", css, StringComparison.Ordinal);
        Assert.Contains("@media (max-width: 359px) {\n  .bp-topbar-product,\n  .bp-topbar-divider {\n    display: none;", css, StringComparison.Ordinal);
    }

    [Fact]
    public void TheTabs_ShouldKeepThePlainLayout_AndOnlyTheThreeFixedTabsChange()
    {
        // The owner (7 Dec 2026): "i dont like those boxes at all", keep the plain layout; fix only Symbols, Materials and
        // Circularity, in line with the plain layout of the other tabs.
        var tabs = Read("web", "Views", "Passport", "_PassportTabs.cshtml");
        var css = Read("web", "wwwroot", "css", "bp-status.css");

        Assert.Equal(2, tabs.Split("<h2 class=\"h5 mb-2\">@tab.Title</h2>").Length - 1); // the plain titles, with and without the mark button
        Assert.Contains("else if (!MadeOver(tab.Key))", tabs, StringComparison.Ordinal);
        Assert.Contains("key is \"circularityAndResourceEfficiency\" or \"symbolsLabelsAndDocumentationOfConformity\" or \"batteryMaterialsAndComposition\";", tabs, StringComparison.Ordinal);
        Assert.DoesNotContain(".bp-field-grid.bp-tab-grid > div {", css, StringComparison.Ordinal); // no boxes around values
        Assert.Contains(".bp-record-card {\n  padding: 0;\n  border: 0;", css, StringComparison.Ordinal);
        Assert.Contains(".bp-section-title {\n  display: flex;", css, StringComparison.Ordinal); // the top card's titles keep their look
    }

    [Fact]
    public void ATab_ShouldGroupItsValues_AndSayWhereTheyCameFromOnceWhenTheyAllAgree()
    {
        var tabs = Read("web", "Views", "Passport", "_PassportTabs.cshtml");

        // Long texts fold; values with several parts (pack, module, cell) stay tiles, so no number hides behind a fold.
        Assert.Contains("value.Lines.Count == 1 && value.Lines[0] is { Label: null, Href: null } line && line.Text.Length > 160;", tabs, StringComparison.Ordinal);
        Assert.Contains("private static bool IsDocument(ShownValue value) => value.Lines.Count == 1 && value.Lines[0].Href is not null;", tabs, StringComparison.Ordinal);
        Assert.Contains("<details class=\"bp-fold-row\" id=\"@KeyFigures.Anchor(value.Attribute.Number)\">", tabs, StringComparison.Ordinal);
        Assert.Contains("<li id=\"@KeyFigures.Anchor(value.Attribute.Number)\">", tabs, StringComparison.Ordinal);
        Assert.Contains("<div id=\"@KeyFigures.Anchor(value.Attribute.Number)\">", tabs, StringComparison.Ordinal); // every value keeps its anchor

        // The "Entered … typed in the app" line: once when every value agrees, else beside each value as before.
        Assert.Contains("var commonOrigin = origins.Length > 0 && origins.All(words => words is not null && words == origins[0]) ? origins[0] : null;", tabs, StringComparison.Ordinal);
        Assert.Contains("All values in this section: ", tabs, StringComparison.Ordinal);
        Assert.Contains("@if (commonOrigin is null && value.Origin is { } origin)", tabs, StringComparison.Ordinal);

        // Subtitles only when a tab has more than one kind; Circularity's say what they hold.
        Assert.Contains("@if (groups > 1)", tabs, StringComparison.Ordinal);
        Assert.Contains("\"circularityAndResourceEfficiency\" => (\"Recycled and renewable content\", \"Documents (Article 74)\", \"End of life\"),", tabs, StringComparison.Ordinal);
    }

    [Fact]
    public void FoldedTexts_ShouldOpenOnPaperAndWhereALinkLands()
    {
        var script = Read("web", "wwwroot", "js", "bp-passport-page.js");
        var links = Read("web", "wwwroot", "js", "bp-passport-links.js");

        Assert.Contains("window.addEventListener('beforeprint', () => {", script, StringComparison.Ordinal);
        Assert.Contains("opened = [...document.querySelectorAll('details.bp-fold-row:not([open])')];", script, StringComparison.Ordinal);
        Assert.Contains("for (let folded = entry.closest('details:not([open])');", links, StringComparison.Ordinal); // the entry itself, when folded
    }

    [Fact]
    public void TheSymbolsTab_ShouldShowTheLabelsOwnSymbols_OnlyThoseItsTextNames_WithTheFullTextBelow()
    {
        // The owner (7 Dec 2026): "should this be the actual symbol with the meaning instead of all texts?"
        var tabs = Read("web", "Views", "Passport", "_PassportTabs.cshtml");

        var files = System.Text.RegularExpressions.Regex.Matches(tabs, "new[(]\"([a-z-]+[.](?:png|svg))\", \"[^\"]+\", \"[^\"]+\", \"[^\"]+\"[)]")
            .Select(match => match.Groups[1].Value)
            .ToArray();
        Assert.Equal(21, files.Length);
        Assert.All(files, file => Assert.True(File.Exists(DppTestFiles.RepoFile("web", "wwwroot", "images", "symbols", file)), file));
        Assert.Contains("group.Symbols.Where(symbol => text.Contains(symbol.Named, StringComparison.OrdinalIgnoreCase))", tabs, StringComparison.Ordinal);
        Assert.Contains("<img src=\"~/images/symbols/@symbol.File\" alt=\"\" loading=\"lazy\" asp-append-version=\"true\" />", tabs, StringComparison.Ordinal);
        // The owner (7 Dec 2026): no folded full text under the symbols; the signs with no picture yet show with the "no" sign.
        Assert.Contains("texts = texts.Where(value => !ReferenceEquals(value, symbolText)).ToArray();", tabs, StringComparison.Ordinal);
        Assert.Contains("<section class=\"bp-tab-group bp-symbols\" id=\"@KeyFigures.Anchor(symbolText.Attribute.Number)\">", tabs, StringComparison.Ordinal);
        Assert.Equal(6, files.Count(file => file.EndsWith(".svg", StringComparison.Ordinal))); // drawn until the label artwork comes
    }
}
