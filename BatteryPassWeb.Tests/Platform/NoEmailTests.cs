using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Platform;

/// <summary>
/// Decision 144: the app sends no e-mails at all. Nothing of the Power Automate flow is left in the code or the settings,
/// there is no mail sender, no forgot-password post, and the code that handles passwords logs nothing.
/// </summary>
public sealed class NoEmailTests
{
    private static string Web => Path.GetDirectoryName(DppTestFiles.RepoFile("web", "Program.cs"))!;

    private static IEnumerable<string> ProductFiles() =>
        Directory.EnumerateFiles(Web, "*", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}lib{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && Path.GetExtension(path) is ".cs" or ".cshtml" or ".json" or ".js" or ".example" or ".csproj" or ".config");

    [Fact]
    public void NoPowerAutomate_ShouldBeLeftInTheCodeOrTheSettings()
    {
        var files = ProductFiles().ToList();
        Assert.Contains(files, path => path.EndsWith("Program.cs", StringComparison.Ordinal)); // the scan sees the code

        foreach (var path in files)
        {
            var text = File.ReadAllText(path);
            foreach (var word in new[] { "POWER_AUTOMATE", "PowerAutomate", "PASSWORD_RESET_APP_NAME", "PasswordResetAppName", "IEmailSender", "HandOverMailer", "OneTimePasswordMailQueue", "ResetLimits" })
            {
                Assert.False(text.Contains(word, StringComparison.Ordinal), $"{Path.GetRelativePath(Web, path)} still says {word}");
            }
        }
    }

    [Fact]
    public void Program_ShouldRegisterNoMailSender_AndNoHttpClientForIt()
    {
        var program = File.ReadAllText(Path.Combine(Web, "Program.cs"));

        Assert.DoesNotContain("AddHttpClient<", program, StringComparison.Ordinal);
        Assert.DoesNotContain("EmailSender", program, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(Web, "Services", "EmailSender.cs")));
        Assert.Null(typeof(AuthService).Assembly.GetType("BatteryPassWeb.Services.PowerAutomateEmailSender"));
        Assert.Null(typeof(AuthService).Assembly.GetType("BatteryPassWeb.Services.IEmailSender"));
    }

    [Fact]
    public void ThereShouldBeNoForgotPasswordPost_NorItsRateLimit()
    {
        var login = File.ReadAllText(Path.Combine(Web, "Controllers", "LoginController.cs"));
        Assert.DoesNotContain("forgot-password\")]", login, StringComparison.Ordinal);
        Assert.Null(typeof(Controllers.LoginController).GetMethod("ForgotPassword"));
        foreach (var path in ProductFiles().Where(path => path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".cshtml", StringComparison.Ordinal)))
        {
            Assert.False(File.ReadAllText(path).Contains("forgot-password", StringComparison.OrdinalIgnoreCase), $"{Path.GetRelativePath(Web, path)} still posts to forgot-password");
        }
    }

    [Fact]
    public void TheCodeThatHandlesPasswords_ShouldLogNothing()
    {
        // The one-time and temporary passwords pass through these files; none of them has a logger, so none can log one.
        foreach (var file in new[]
        {
            Path.Combine("Services", "AuthService.cs"),
            Path.Combine("Services", "PasswordShownOnce.cs"),
            Path.Combine("Services", "Invitations.cs"),
            Path.Combine("Controllers", "AdminController.cs"),
            Path.Combine("Controllers", "ClusterAdminController.cs"),
            Path.Combine("Controllers", "GuestAccessController.cs"),
            Path.Combine("Controllers", "LoginController.cs"),
        })
        {
            var text = File.ReadAllText(Path.Combine(Web, file));
            Assert.False(text.Contains("ILogger", StringComparison.Ordinal), $"{file} has a logger");
            Assert.False(text.Contains("Console.Write", StringComparison.Ordinal), $"{file} writes to the console");
        }
    }

    [Fact]
    public void TheOldMailWords_ShouldBeGoneFromThePages()
    {
        foreach (var path in Directory.EnumerateFiles(Path.Combine(Web, "Views"), "*.cshtml", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(path);
            foreach (var words in new[] { "we e-mail", "We e-mail", "e-mailed", "by e-mail", "Send a new invitation", "could not be sent", "couldn't be sent", "has been sent" })
            {
                Assert.False(text.Contains(words, StringComparison.Ordinal), $"{Path.GetRelativePath(Web, path)} still says \"{words}\"");
            }
        }
    }
}
