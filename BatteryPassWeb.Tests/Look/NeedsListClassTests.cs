using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// Decision 145, item 6: the battery page's "Nothing needs you." was a 300 px empty box: it borrowed <c>.bp-todo</c>, the
/// home page's to-do card. It has its own class now, and the home page's card is unchanged.
/// </summary>
public sealed class NeedsListClassTests
{
    private static string Repo(params string[] parts) => File.ReadAllText(DppTestFiles.RepoFile(parts)).ReplaceLineEndings("\n");

    [Fact]
    public void TheBatteryPage_ShouldUseItsOwnClass_NotTheHomePagesCard()
    {
        var battery = Repo("web", "Views", "Batteries", "Battery.cshtml");
        var css = Repo("web", "wwwroot", "css", "bp-product-data.css");

        Assert.Contains("<ul class=\"bp-needs-list\"><li class=\"is-none\">Nothing needs you.</li></ul>", battery, StringComparison.Ordinal);
        Assert.DoesNotContain("class=\"bp-todo\"", battery, StringComparison.Ordinal);
        Assert.Contains(".bp-needs-list {\n  display: grid;", css, StringComparison.Ordinal);
        Assert.Contains(".bp-needs-list li.is-none {", css, StringComparison.Ordinal);
        Assert.DoesNotContain(".bp-todo", css.Replace("site.css's .bp-todo", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void TheHomePagesToDoCard_ShouldStayAsItWas()
    {
        var site = Repo("web", "wwwroot", "css", "site.css");
        var start = Repo("web", "Views", "Admin", "Start.cshtml");

        Assert.Contains(".bp-todo {", site, StringComparison.Ordinal);
        Assert.Contains("min-height: 236px", site, StringComparison.Ordinal);
        Assert.Contains("<section class=\"bp-todo@(box.Count == 0 ? \" is-clear\" : string.Empty)\"", start, StringComparison.Ordinal);
    }
}
