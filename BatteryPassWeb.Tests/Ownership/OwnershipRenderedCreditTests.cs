using System.Reflection;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Models.ViewModels;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Ownership;

/// <summary>
/// The visible, quiet credits as the pages are drawn (decision 142c): the log-in page, the About page, the end of both Help
/// pages and the error pages; never the public passport pages (only the hidden markers there).
/// </summary>
public sealed class OwnershipRenderedCreditTests
{
    private const string Developed = "<p class=\"bp-credit-line\">Developed by Kassem Al-Harakeh</p>";
    private const string HelpLine = "<p class=\"bp-credit-line\">Battery Pass is developed by Kassem Al-Harakeh.</p>";

    [Fact]
    public async Task LoginPage_ShouldShowTheDevelopedByLine()
    {
        var html = await OwnershipViews.RenderAsync("/Views/Login/Index.cshtml", new LoginViewModel(), path: "/login");

        Assert.Contains("<p class=\"bp-login-credit\">Developed by Kassem Al-Harakeh</p>", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AboutPage_ShouldShowTheNameVersionCreditAndLicence()
    {
        var html = await OwnershipViews.RenderAsync("/Views/About/Index.cshtml", new AboutPage("3.24.0"), OwnershipViews.SignedIn(AccessControlService.RoleLiRepair), "/about");

        Assert.Contains("<h1>About Battery Pass</h1>", html, StringComparison.Ordinal);
        Assert.Contains("<p class=\"bp-credit-line\">Version: 3.24.0</p>", html, StringComparison.Ordinal);
        Assert.Contains(Developed, html, StringComparison.Ordinal);
        Assert.Contains("<p class=\"bp-credit-line\">Licensed to Scania Industrial Batteries AB for internal use. See LICENSE.</p>", html, StringComparison.Ordinal);
        Assert.Contains("<h2 id=\"about-holds\">What a passport holds</h2>", html, StringComparison.Ordinal);
        Assert.Contains("<h2 id=\"about-life\">Over the battery's life</h2>", html, StringComparison.Ordinal);
        // Decision 147: plain words for every role; no technology or its version on the page, the open-source list folded.
        Assert.DoesNotContain("ASP.NET", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Built with", html, StringComparison.Ordinal);
        Assert.Contains("<details class=\"bp-about-parts-list\">", html, StringComparison.Ordinal);
        Assert.Contains("<a href=\"/help\">guide</a>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("@", html.Replace("@media", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void AboutVersion_ShouldBeTheBuildsDate_WhenNoVersionWasGiven()
    {
        Assert.Matches(@"^build of \d{1,2} [A-Z][a-z]+ \d{4}$", AboutController.Version(typeof(AboutController).Assembly));
    }

    [Fact]
    public void AboutPage_ShouldBeForEverySignedInRole_AndInTheAccountMenu()
    {
        var controller = typeof(AboutController);
        Assert.NotNull(controller.GetCustomAttribute<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>());
        Assert.Null(controller.GetCustomAttribute<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>()!.Policy);
        Assert.Null(controller.GetCustomAttribute<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>()!.Roles);
        var layout = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Shared", "_Layout.cshtml"));
        Assert.Contains("<a class=\"bp-account-item\" href=\"/about\">About Battery Pass</a>", layout, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HelpGuide_ShouldEndWithTheCredit()
    {
        var html = await OwnershipViews.RenderAsync("/Views/Help/Guide.cshtml", null, path: "/help");

        Assert.Contains(HelpLine, html, StringComparison.Ordinal);
        Assert.True(html.IndexOf(HelpLine, StringComparison.Ordinal) > html.LastIndexOf("bp-help-part", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ApiReference_ShouldEndWithTheCredit()
    {
        var html = await OwnershipViews.RenderAsync("/Views/Help/Index.cshtml", new ExternalApiHelpViewModel(), path: "/help/api");

        Assert.Contains(HelpLine, html, StringComparison.Ordinal);
        Assert.True(html.IndexOf(HelpLine, StringComparison.Ordinal) > html.LastIndexOf("</section>", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("/Views/Errors/NotFound.cshtml", "/not-found")]
    [InlineData("/Views/Shared/Error.cshtml", "/error")]
    [InlineData("/Views/Home/NotAllowed.cshtml", "/not-allowed")]
    public async Task ErrorPages_ShouldShowTheDevelopedByLine(string view, string path)
    {
        var html = await OwnershipViews.RenderAsync(view, null, path: path);

        Assert.Contains(Developed, html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Passport", "Summary.cshtml")]
    [InlineData("Passport", "Detail.cshtml")]
    [InlineData("Passport", "_PassportHero.cshtml")]
    [InlineData("Dpp", "NotAvailable.cshtml")]
    [InlineData("Dpp", "NotPublishedYet.cshtml")]
    [InlineData("Dpp", "Removed.cshtml")]
    public void PublicPassportPages_ShouldShowNoCredit(string folder, string view)
    {
        var source = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", folder, view));
        var markup = string.Join('\n', source.Split('\n').Where(line => !line.TrimStart().StartsWith("@*", StringComparison.Ordinal)));

        Assert.DoesNotContain("Kassem", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("bp-credit-line", markup, StringComparison.Ordinal);
    }
}
