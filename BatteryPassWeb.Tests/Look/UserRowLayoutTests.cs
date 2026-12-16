using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Look;

/// <summary>Package UC and decision 144: a user's row, on the team's page and on a customer admin's, has two cards side by
/// side and "Set a temporary password" across; its field and buttons are on one line with the hint under them; and "Name and
/// access" says a new temporary password comes with access across the app only once such an access is picked.</summary>
public sealed class UserRowLayoutTests
{
    private static string TeamPage => File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Admin", "Clusters.cshtml"));

    private static string CustomerPage => File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "ClusterAdmin", "Users.cshtml"));

    private static string Css => File.ReadAllText(DppTestFiles.RepoFile("web", "wwwroot", "css", "bp-user-forms.css")).ReplaceLineEndings("\n");

    private static string Script => File.ReadAllText(DppTestFiles.RepoFile("web", "wwwroot", "js", "bp-admin-pages.js"));

    public static TheoryData<string> Pages => new() { "team", "customer" };

    private static string Page(string which) => which == "team" ? TeamPage : CustomerPage;

    [Theory]
    [MemberData(nameof(Pages))]
    public void AUsersRow_ShouldHaveTwoColumns_AndTheNewPasswordAcross(string which)
    {
        var page = Page(which);

        Assert.Contains("href=\"~/css/bp-user-forms.css\"", page, StringComparison.Ordinal);
        Assert.Contains("<div class=\"bp-row-panel bp-console-form-card bp-user-panel\">", page, StringComparison.Ordinal);
        Assert.Contains("<section class=\"bp-subcard bp-panel-wide bp-invitation\">", page, StringComparison.Ordinal);
        Assert.Matches("<section class=\"bp-subcard bp-panel-wide\">\\s*<h3>Set a temporary password</h3>", page);
        Assert.Contains(".bp-row-panel.bp-user-panel {\n  grid-template-columns: repeat(2, minmax(0, 1fr));\n}", Css, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public void TheNewPassword_ShouldPutBothFieldsOnOneLine_WithTheHintUnderTheRow(string which)
    {
        var page = Page(which);
        var card = page[page.IndexOf("<h3>Set a temporary password</h3>", StringComparison.Ordinal)..];
        card = card[..card.IndexOf("</form>", StringComparison.Ordinal)];

        Assert.Contains("class=\"bp-password-pair\" autocomplete=\"off\">", card, StringComparison.Ordinal);
        // The hint is under both fields, not inside the first one's label, and the field still names it.
        Assert.Contains("aria-describedby=\"password-hint-@user.Email\"", card, StringComparison.Ordinal);
        Assert.Matches("</label>\\s*<small id=\"password-hint-@user.Email\" class=\"text-secondary bp-pair-full\">At least 12 characters.</small>", card);
        Assert.Contains("<div class=\"bp-pair-button\">", card, StringComparison.Ordinal);
        Assert.Contains(">Set this password</button>", card, StringComparison.Ordinal);
        Assert.Contains("<button type=\"submit\" name=\"make\" value=\"1\" class=\"bp-secondary-button\" formnovalidate>Make one</button>", card, StringComparison.Ordinal);
        Assert.DoesNotContain("passwordConfirmation", card, StringComparison.Ordinal);
        Assert.Contains(".bp-password-pair .bp-password-reveal {\n  block-size: auto;\n}", Css, StringComparison.Ordinal);
    }

    [Fact]
    public void NameAndAccess_ShouldSayWhyItAsksForAPassword_AndShowTheFieldsWithoutJavaScript()
    {
        // Rendered in sight: only the script puts them away.
        Assert.Contains("<p class=\"text-secondary small mb-0\" data-access-password>", TeamPage, StringComparison.Ordinal);
        Assert.Contains("Access across the app comes with a new temporary password, shown here once after saving: someone else may know the old one, so it stops working.", TeamPage, StringComparison.Ordinal);
        Assert.Contains("<select name=\"systemRole\" data-access-choice>", TeamPage, StringComparison.Ordinal);
        // display: grid would otherwise win over the hidden attribute.
        Assert.Contains(".bp-password-pair[hidden] {\n  display: none;\n}", Css, StringComparison.Ordinal);
    }

    [Fact]
    public void TheAccessPasswordFields_ShouldBePutAwayAndNotSent_UntilAnAccessAcrossTheAppIsPicked()
    {
        var script = Script;

        Assert.Contains("password.hidden = choice.value === 'member';", script, StringComparison.Ordinal);
        Assert.Contains("input.disabled = password.hidden;", script, StringComparison.Ordinal);
        Assert.Contains("choice.addEventListener('change', show);", script, StringComparison.Ordinal);
        // A browser going back restores the choice after the script has run.
        Assert.Contains("window.addEventListener('pageshow', show);", script, StringComparison.Ordinal);
    }
}
