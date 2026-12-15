using System.Xml.Linq;
using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Ownership;

/// <summary>
/// The owner's credit in the running app (decision 142, step 1): a small line on the log-in page only, the author meta tag on
/// every page that uses the layout, and the program's own details. The support address is not changed.
/// </summary>
public sealed class OwnershipCreditTests
{
    public const string Owner = "Kassem Al-Harakeh";
    public const string OwnerEmail = "kassem.elharakeh@gmail.com";

    [Fact]
    public void LoginPage_ShouldCarryTheDevelopedByLine()
    {
        var login = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Login", "Index.cshtml"));

        Assert.Contains($"<p class=\"bp-login-credit\">Developed by {Owner} &middot; {OwnerEmail}</p>", login, StringComparison.Ordinal);
    }

    [Fact]
    public void DevelopedByLine_ShouldBeOnTheLoginAboutAndErrorPagesOnly()
    {
        var views = Directory.GetFiles(Path.GetDirectoryName(DppTestFiles.RepoFile("web", "Views", "_ViewStart.cshtml"))!, "*.cshtml", SearchOption.AllDirectories);
        var withCredit = views.Where(view => File.ReadAllText(view).Contains("Developed by", StringComparison.Ordinal))
            .Select(view => Path.GetRelativePath(Path.GetDirectoryName(DppTestFiles.RepoFile("web", "Views", "_ViewStart.cshtml"))!, view).Replace('\\', '/'))
            .ToArray();

        Assert.Equal(["About/Index.cshtml", "Errors/NotFound.cshtml", "Home/NotAllowed.cshtml", "Login/Index.cshtml", "Shared/Error.cshtml"], withCredit.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Layout_ShouldNameTheAuthorInTheHead()
    {
        var layout = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Shared", "_Layout.cshtml"));
        var head = layout[layout.IndexOf("<head>", StringComparison.Ordinal)..layout.IndexOf("</head>", StringComparison.Ordinal)];

        Assert.Contains($"<meta name=\"author\" content=\"{Owner}\" />", head, StringComparison.Ordinal);
    }

    [Fact]
    public void ProjectFile_ShouldNameTheOwnerInTheProgramsDetails()
    {
        var project = XDocument.Load(DppTestFiles.RepoFile("web", "BatteryPassWeb.csproj"));
        string Property(string name) => project.Descendants(name).Single().Value;

        Assert.Equal("Battery Pass", Property("Product"));
        Assert.Equal(Owner, Property("Company"));
        Assert.Equal(Owner, Property("Authors"));
        Assert.Equal($"Battery Pass (c) 2026 {Owner}. Proprietary - all rights reserved.", Property("Copyright"));
        Assert.Contains($"{Owner} ({OwnerEmail})", Property("Description"), StringComparison.Ordinal);
    }
}
