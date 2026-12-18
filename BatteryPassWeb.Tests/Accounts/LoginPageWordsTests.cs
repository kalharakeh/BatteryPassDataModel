using BatteryPassWeb.Configuration;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Models.ViewModels;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace BatteryPassWeb.Tests.Accounts;

/// <summary>
/// Finding U03 and decision 144: the login page says how to get an account, and "Forgot password?" is a line with a
/// mailto: link to the password helper (the app sends no e-mail): subject and text set, the typed address in the text.
/// With no helper address set, it says to ask an administrator.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class LoginPageWordsTests(MongoFixture mongo)
{
    private const string Helper = "kassem.al-harakeh@ib.scania.com";

    private static string Page => File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Login", "Index.cshtml"));

    [Fact]
    public void TheLoginPage_ShouldSendNothing_AndSayNothingWasSent()
    {
        Assert.DoesNotContain("has been sent", Page, StringComparison.Ordinal);
        Assert.DoesNotContain("ForgotPassword", Page, StringComparison.Ordinal);
        Assert.DoesNotContain("forgot-password", Page, StringComparison.Ordinal);
        Assert.Contains("PasswordHelp.MailTo(", Page, StringComparison.Ordinal);
        Assert.Contains("PasswordHelp.Line", Page, StringComparison.Ordinal);
        Assert.Contains("PasswordHelp.LinkText", Page, StringComparison.Ordinal);
        Assert.Contains("PasswordHelp.NoHelper", Page, StringComparison.Ordinal);
        Assert.Contains("src=\"~/js/bp-login.js\"", Page, StringComparison.Ordinal);
    }

    [Fact]
    public void TheLoginPage_ShouldSayHowToGetAnAccount() =>
        Assert.Contains("No account yet? Ask your contact at Scania.", Page, StringComparison.Ordinal);

    [Fact]
    public void TheWords_ShouldBeTheOwnersWords()
    {
        Assert.Equal("Forgot your password? E-mail us and we'll set a temporary one for you.", PasswordHelp.Line);
        Assert.Equal("E-mail a password request", PasswordHelp.LinkText);
        Assert.Equal("Ask your Battery Pass administrator to set a temporary password for you.", PasswordHelp.NoHelper);
        Assert.Equal("Battery Pass: please reset my password", PasswordHelp.Subject);
        Assert.Equal("Please reset the Battery Pass password for: ", PasswordHelp.BodyStart);
    }

    [Fact]
    public void TheMailTo_ShouldCarryTheSubjectAndTheTypedAddress_Encoded()
    {
        var link = PasswordHelp.MailTo(Helper, "o'neil+test&x=1@example.test");

        Assert.Equal(
            "mailto:kassem.al-harakeh@ib.scania.com?subject=Battery%20Pass%3A%20please%20reset%20my%20password"
            + "&body=Please%20reset%20the%20Battery%20Pass%20password%20for%3A%20o%27neil%2Btest%26x%3D1%40example.test",
            link);
        Assert.Equal(
            "mailto:kassem.al-harakeh@ib.scania.com?subject=Battery%20Pass%3A%20please%20reset%20my%20password&body=Please%20reset%20the%20Battery%20Pass%20password%20for%3A%20",
            PasswordHelp.MailTo(Helper, null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-an-address")]
    [InlineData("two@example.test,three@example.test")]
    [InlineData("someone@example.test?cc=other@example.test")]
    [InlineData("Name <someone@example.test>")]
    [InlineData("someone@example.test\r\nBcc: x@example.test")]
    public void AnEmptyOrOddHelperAddress_ShouldGiveNoLink(string? setting)
    {
        Assert.Equal(string.Empty, PasswordHelp.Address(setting));
        Assert.Null(PasswordHelp.MailTo(PasswordHelp.Address(setting), "someone@example.test"));
    }

    [Fact]
    public void TheSetting_ShouldDefaultToTheOwnersAddress_AndBeOverriddenByTheEnvironment()
    {
        var settings = File.ReadAllText(DppTestFiles.RepoFile("web", "appsettings.json"));
        var program = File.ReadAllText(DppTestFiles.RepoFile("web", "Program.cs"));

        Assert.Contains("\"PasswordHelpEmail\": \"kassem.al-harakeh@ib.scania.com\"", settings, StringComparison.Ordinal);
        Assert.Equal("PASSWORD_HELP_EMAIL", PasswordHelp.Setting);
        Assert.Contains("Environment.GetEnvironmentVariable(PasswordHelp.Setting) ?? builder.Configuration[\"BatteryPass:PasswordHelpEmail\"]", program, StringComparison.Ordinal);
        Assert.Equal(Helper, PasswordHelp.Address(" " + Helper + " "));
    }

    [Theory]
    [InlineData(Helper, true)]
    [InlineData("", false)]
    public async Task TheLoginPage_ShouldGetTheHelperAddress_FromTheSettings(string helper, bool link)
    {
        using var rig = await AccountRig.StartAsync(mongo, options => options.PasswordHelpEmail = helper);
        var page = rig.LoginPage();

        var model = Assert.IsType<LoginViewModel>(Assert.IsType<ViewResult>(page.Index(null, null, false)).Model);

        Assert.Equal(helper, model.PasswordHelpEmail);
        Assert.Equal(link, PasswordHelp.MailTo(model.PasswordHelpEmail, model.Email) is not null);
    }
}
