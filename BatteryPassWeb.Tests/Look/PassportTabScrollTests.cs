using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Look;

/// <summary>Decision 145, item 3: a passport tab the reader picks scrolls its content into view, below the header.</summary>
public sealed class PassportTabScrollTests
{
    private static string Script => File.ReadAllText(DppTestFiles.RepoFile("web", "wwwroot", "js", "bp-passport-page.js")).Replace("\r\n", "\n", StringComparison.Ordinal);

    [Fact]
    public void APickedTab_ShouldScrollItsContentIntoView_OnlyWhenTheReaderPickedIt()
    {
        var script = Script;
        var part = script[script.IndexOf("// 3. A passport tab scrolls", StringComparison.Ordinal)..];

        Assert.Contains("const row = document.querySelector('#passport-tabs');", part, StringComparison.Ordinal);
        Assert.Contains("document.addEventListener('DOMContentLoaded', bpTabScroll);", part, StringComparison.Ordinal); // the script sits above the tabs
        Assert.Contains("row.addEventListener('shown.bs.tab'", part, StringComparison.Ordinal); // a click and the keyboard both end here
        Assert.Contains("row.addEventListener('pointerdown', note, true);", part, StringComparison.Ordinal); // before Bootstrap shows the tab
        Assert.Contains("row.addEventListener('keydown'", part, StringComparison.Ordinal);
        Assert.Contains("if (Date.now() - asked > 1500) return;", part, StringComparison.Ordinal); // not on the first load
        Assert.Contains(".bp-topbar", part, StringComparison.Ordinal); // below the header that stays in place
        Assert.Contains("prefers-reduced-motion: reduce", part, StringComparison.Ordinal);
        Assert.Contains("behavior: still ? 'instant' : 'smooth'", part, StringComparison.Ordinal); // the page's CSS makes 'auto' smooth
    }

    [Fact]
    public void BothPassportPages_ShouldLoadTheScript_UnderTheTabs()
    {
        var hero = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Passport", "_PassportHero.cshtml"));
        var tabs = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Passport", "_PassportTabs.cshtml"));

        Assert.Contains("<script src=\"~/js/bp-passport-page.js\" asp-append-version=\"true\"></script>", hero, StringComparison.Ordinal);
        Assert.Contains("id=\"passport-tabs\" role=\"tablist\"", tabs, StringComparison.Ordinal);
    }
}
