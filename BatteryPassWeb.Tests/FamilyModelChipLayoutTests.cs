using System.Text.RegularExpressions;

namespace BatteryPassWeb.Tests;

/// <summary>
/// MS1: a model's card on the family page looks like one button, but only its name was a link, so a click on
/// "x missing · x of y filled" did nothing. The link now covers the whole card.
/// </summary>
public sealed class FamilyModelChipLayoutTests
{
    [Fact]
    public void ModelChip_ShouldBeOpenedByItsLinkAnywhereOnIt_WhenClicked()
    {
        var css = File.ReadAllText(RepoFile("web", "wwwroot", "css", "bp-product-data.css"));

        var chip = Rule(css, ".bp-product-version-tab.bp-product-version-chip");
        var cover = Rule(css, ".bp-product-version-chip .bp-product-version-tab-main::after");

        Assert.Contains("position: relative;", chip);
        Assert.Contains("content: \"\";", cover);
        Assert.Contains("position: absolute;", cover);
        Assert.Contains("inset: -1px;", cover); // out over the card's 1 px border too
    }

    [Fact]
    public void ModelChip_ShouldKeepOneLinkWithItsCurrentPageMarkAndTooltip_WhenCovered()
    {
        var view = File.ReadAllText(RepoFile("web", "Views", "ProductData", "Family.cshtml"));
        var chip = Regex.Match(view, "<article class=\"bp-product-version-tab bp-product-version-chip.*?</article>", RegexOptions.Singleline).Value;
        var link = Regex.Match(chip, "<a class=\"bp-product-version-tab-main\".*?</a>", RegexOptions.Singleline).Value;

        Assert.Single(Regex.Matches(chip, "<a "));
        Assert.DoesNotContain("aria-current", chip); // the menu's entry is the page's one current mark (G3); the card has is-active
        Assert.Contains("is-active", chip);
        Assert.Contains("#editor", link);

        // The link's cover lies over the line under the name, so the tooltip that explains it sits on the link.
        Assert.Contains("title=\"@(chip.Missing > 0", link);
        Assert.DoesNotContain("title=", chip.Replace(link, string.Empty, StringComparison.Ordinal));
    }

    private static string Rule(string css, string selector)
    {
        var match = Regex.Match(css, $@"(?m)^{Regex.Escape(selector)} \{{(?<body>[^}}]*)\}}");
        Assert.True(match.Success, $"No rule for {selector}");
        return match.Groups["body"].Value;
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
