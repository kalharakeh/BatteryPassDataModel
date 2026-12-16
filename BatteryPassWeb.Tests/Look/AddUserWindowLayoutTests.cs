using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Look;

/// <summary>Package UC: on a phone, "Add user" has text boxes as tall as its drop-downs, and a long access name that the
/// box cuts off is written out under it.</summary>
public sealed class AddUserWindowLayoutTests
{
    private static string TeamPage => File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Admin", "Clusters.cshtml"));

    private static string CustomerPage => File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "ClusterAdmin", "Users.cshtml"));

    private static string Css => File.ReadAllText(DppTestFiles.RepoFile("web", "wwwroot", "css", "bp-user-forms.css")).ReplaceLineEndings("\n");

    [Fact]
    public void BothAddUserWindows_ShouldHaveBoxesAsTallAsTheDropDowns_OnAPhone()
    {
        foreach (var page in new[] { TeamPage, CustomerPage })
        {
            Assert.Contains("bp-dialog-wide bp-console-form-card bp-user-dialog\" aria-labelledby=\"add-user-title\" data-password-place>", page, StringComparison.Ordinal);
        }

        Assert.Contains(".bp-user-dialog input:not([type=\"checkbox\"]) {\n    min-height: 44px;\n  }", Css, StringComparison.Ordinal);
    }

    [Fact]
    public void ALongAccessName_ShouldBeWrittenOutUnderTheChoice_InTheWindowAndInTheRow()
    {
        var page = TeamPage;
        var script = File.ReadAllText(DppTestFiles.RepoFile("web", "wwwroot", "js", "bp-admin-pages.js"));

        Assert.Equal(2, page.Split("<select name=\"systemRole\" data-access-choice>").Length - 1);
        Assert.Equal(2, page.Split("<small class=\"text-secondary bp-access-full\" data-access-full aria-hidden=\"true\" hidden></small>").Length - 1);
        Assert.Contains("full.hidden = !choice.value.startsWith('li');", script, StringComparison.Ordinal);
        Assert.Contains("full.textContent = choice.options[choice.selectedIndex].text;", script, StringComparison.Ordinal);
    }
}
