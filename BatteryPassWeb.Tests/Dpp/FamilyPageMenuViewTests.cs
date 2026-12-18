using System.Text.RegularExpressions;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Decision 139 (package G3): the family page as written. One section at a time, each in its own hidden block; a menu
/// of plain links and a phone picker that work without JavaScript; the battery page's script to switch without a reload;
/// the old anchors kept inside their sections so links from other pages still open them; the messages shown once.
/// </summary>
public sealed class FamilyPageMenuViewTests
{
    private static string View(string name) => File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "ProductData", name));

    [Theory]
    [InlineData("family", "Family")]
    [InlineData("models", "Models")]
    [InlineData("values", "Values")]
    [InlineData("questions", "Questions")]
    [InlineData("modules", "Modules")]
    [InlineData("versions", "Versions")]
    [InlineData("batches", "Batches")]
    public void EachSection_ShouldBeABlockOfItsOwn_HiddenUnlessOpen_WithItsMessages(string id, string constant)
    {
        var page = View("Family.cshtml");

        Assert.Contains($"<div data-section=\"{id}\" hidden=\"@Hidden(FamilySections.{constant})\">", page, StringComparison.Ordinal);
        Assert.Contains($"@{{ await MessagesAsync(FamilySections.{constant}); }}", page, StringComparison.Ordinal);
    }

    [Fact]
    public void TheMessages_ShouldShowOnce_InTheOpenSection()
    {
        var page = View("Family.cshtml");

        Assert.Single(Regex.Matches(page, "Html.PartialAsync\\(\"_Messages\"\\)"));
        Assert.Contains("if (section == nav.Chosen)", page, StringComparison.Ordinal);
        Assert.Contains("ViewData[FamilySections.SectionKey]", page, StringComparison.Ordinal); // a save shown again
    }

    [Theory]
    [InlineData("id=\"family\"")]
    [InlineData("id=\"models\"")]
    [InlineData("id=\"questions\"")]
    [InlineData("id=\"modules\"")]
    [InlineData("id=\"serial-format\"")]
    [InlineData("id=\"versions\"")]
    [InlineData("id=\"batches\"")]
    [InlineData("id=\"copy-as-real\"")]
    public void TheOldAnchors_ShouldStayInsideTheirSections_SoLinksFromOtherPagesOpenThem(string anchor)
    {
        // bp-battery-page.js opens the hidden section of a #link (the battery page's "Answer" and "Fill in", the batch page).
        Assert.Contains(anchor, View("Family.cshtml"), StringComparison.Ordinal);
        Assert.Contains("id=\"editor\"", View("_RecordEditor.cshtml"), StringComparison.Ordinal);
    }

    [Fact]
    public void ThePage_ShouldUseTheBatteryPagesMenuAndScript_AndTheShortHeader()
    {
        var page = View("Family.cshtml");

        Assert.Contains("<div class=\"bp-bpage\">", page, StringComparison.Ordinal);
        Assert.Contains("<div class=\"bp-bpanel\">", page, StringComparison.Ordinal);
        Assert.Contains("Html.PartialAsync(\"_FamilyNav\", nav)", page, StringComparison.Ordinal);
        Assert.Contains("<script src=\"~/js/bp-battery-page.js\"", page, StringComparison.Ordinal);
        Assert.Contains("<script src=\"~/js/bp-record-editor.js\"", page, StringComparison.Ordinal);
        Assert.Contains("@Words.Count(Model.Models.Count, \"model\") · product data shared by every battery made from them", page, StringComparison.Ordinal);
        Assert.Contains("@if (Model.Family.IsDemo) {<em class=\"bp-field-marker\">Demo data</em>}", page, StringComparison.Ordinal);

        // The record editor is unchanged inside its section.
        Assert.Contains("@await Html.PartialAsync(\"_RecordEditor\", modelEditor)", page, StringComparison.Ordinal);
    }

    [Fact]
    public void ThePagesOwnLinks_ShouldNameTheirSection_NotAnAnchor()
    {
        var page = View("Family.cshtml");

        Assert.DoesNotContain("@here", page, StringComparison.Ordinal);
        Assert.Contains("<a href=\"@nav.Href(FamilySections.Modules)\" class=\"ms-2\">Cancel</a>", page, StringComparison.Ordinal);
        Assert.Contains("<a href=\"@nav.Href(FamilySections.Questions)\" class=\"ms-2\">Cancel</a>", page, StringComparison.Ordinal);
        Assert.Contains("returnTo=@Uri.EscapeDataString(nav.Href(FamilySections.Batches))", page, StringComparison.Ordinal);
    }

    [Fact]
    public void TheMenu_ShouldBeLinks_AndThePhonePicker_ShouldWorkWithoutJavaScript()
    {
        var nav = View("_FamilyNav.cshtml");

        // The battery page's hooks, so its script switches sections without a reload.
        Assert.Contains("data-battery-nav", nav, StringComparison.Ordinal);
        Assert.Contains("<a href=\"@Model.Href(entry.Id)\" class=\"bp-edit-nav-button", nav, StringComparison.Ordinal);
        Assert.Contains("data-section-link=\"@entry.Id\"", nav, StringComparison.Ordinal);
        Assert.Contains("<div class=\"bp-bnav\">", nav, StringComparison.Ordinal);
        Assert.Contains("<span class=\"bp-summary-title", nav, StringComparison.Ordinal); // the group titles
        Assert.Contains("Other models:", nav, StringComparison.Ordinal);

        // The picker sends the model it shows along, and has a button without JavaScript.
        Assert.Contains("<form method=\"get\" action=\"@Model.PageHref\" class=\"bp-bpicker\">", nav, StringComparison.Ordinal);
        Assert.Contains("<input type=\"hidden\" name=\"model\" value=\"@modelId\" />", nav, StringComparison.Ordinal);
        Assert.Contains("<select name=\"section\" data-section-picker>", nav, StringComparison.Ordinal);
        Assert.Contains("<optgroup label=\"@group.Title\">", nav, StringComparison.Ordinal);
        Assert.Contains("<noscript><button type=\"submit\"", nav, StringComparison.Ordinal);
    }

    [Fact]
    public void TheBatteryPagesScript_ShouldSwitchSectionsAndFollowALinkIntoAHiddenOne()
    {
        var script = File.ReadAllText(DppTestFiles.RepoFile("web", "wwwroot", "js", "bp-battery-page.js"));

        Assert.Contains("document.querySelector('[data-battery-nav]')", script, StringComparison.Ordinal);
        Assert.Contains("url.searchParams.set('section', picker.value)", script, StringComparison.Ordinal); // keeps ?model=
        Assert.Contains("target?.closest('[data-section]')", script, StringComparison.Ordinal);
    }
}
