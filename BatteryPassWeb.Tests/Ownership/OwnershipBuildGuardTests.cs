using System.Xml.Linq;
using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Ownership;

/// <summary>
/// The build guard (decision 142, step 6; 142c point 6): the project file stops the build and every publish when an
/// authorship notice has gone, each check naming its file, and the publish script stops when the publish fails.
/// </summary>
public sealed class OwnershipBuildGuardTests
{
    private static XDocument Project() => XDocument.Load(DppTestFiles.RepoFile("web", "BatteryPassWeb.csproj"));

    private static IReadOnlyList<(string File, string Text)> Checks() =>
        Project().Descendants("BatteryPassOwnershipCheck").Select(check => (check.Attribute("Include")!.Value, Unescape(check.Attribute("Text")!.Value))).ToList();

    private static string Unescape(string text) => Uri.UnescapeDataString(text);

    [Fact]
    public void Guard_ShouldRunBeforeEveryCompileAndPublish()
    {
        var target = Project().Descendants("Target").Single(element => element.Attribute("Name")?.Value == "BatteryPassOwnershipGuard");

        Assert.Equal("CoreCompile;PrepareForPublish", target.Attribute("BeforeTargets")!.Value);
        var errors = target.Elements("Error").ToList();
        Assert.Equal(3, errors.Count);
        Assert.Contains("!Exists('%(BatteryPassOwnershipCheck.FullPath)')", errors[0].Attribute("Condition")!.Value, StringComparison.Ordinal);
        Assert.Contains(".Contains('%(BatteryPassOwnershipCheck.Text)')", errors[1].Attribute("Condition")!.Value, StringComparison.Ordinal);
        Assert.All(errors.Take(2), error => Assert.Contains("%(BatteryPassOwnershipCheck.Identity)", error.Attribute("Text")!.Value, StringComparison.Ordinal));
        Assert.Contains("'$(Company)' != 'Kassem Al-Harakeh'", errors[2].Attribute("Condition")!.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("..\\LICENSE")]
    [InlineData("..\\NOTICE")]
    [InlineData("Configuration\\HandoffWatermark.cs")]
    [InlineData("Configuration\\Ownership.cs")]
    [InlineData("Configuration\\authorship.txt")]
    [InlineData("Configuration\\AssemblyAuthorship.cs")]
    [InlineData("Configuration\\AuthorshipCheck.cs")]
    [InlineData("Program.cs")]
    [InlineData("Views\\Login\\Index.cshtml")]
    [InlineData("Views\\About\\Index.cshtml")]
    [InlineData("Views\\Shared\\_Layout.cshtml")]
    [InlineData("Views\\Help\\Guide.cshtml")]
    [InlineData("Views\\Help\\Index.cshtml")]
    [InlineData("Views\\Errors\\NotFound.cshtml")]
    [InlineData("Views\\Shared\\Error.cshtml")]
    [InlineData("Views\\Home\\NotAllowed.cshtml")]
    public void Guard_ShouldCheckEachMarkedFile(string file)
    {
        Assert.Contains(Checks(), check => check.File == file);
    }

    [Fact]
    public void Guard_ShouldCheckTheWatermarksValue_NotJustItsName()
    {
        Assert.Contains(Checks(), check => check.File == "Configuration\\HandoffWatermark.cs" && check.Text.Contains(HandoffWatermarkTests.Watermark, StringComparison.Ordinal));
        Assert.Contains(Checks(), check => check.File == "..\\NOTICE" && check.Text.Contains(HandoffWatermarkTests.Watermark, StringComparison.Ordinal));
    }

    [Fact]
    public void Guard_ShouldCheckTheBannerCodeAndItsText()
    {
        Assert.Contains(Checks(), check => check.File == "Configuration\\AuthorshipCheck.cs" && check.Text.Contains("The authorship notices in this copy of Battery Pass have been altered. See LICENSE.", StringComparison.Ordinal));
        Assert.Contains(Checks(), check => check.File == "Views\\Shared\\_Layout.cshtml" && check.Text.Contains("AuthorshipCheck.ShowNotice(", StringComparison.Ordinal));
    }

    [Fact]
    public void Guard_ShouldCheckOnlyTheNoticeFiles()
    {
        var files = Checks().Select(check => check.File).Distinct().Order(StringComparer.Ordinal).ToList();
        var expected = NoticeFiles.Order(StringComparer.Ordinal).ToList();

        Assert.Equal(expected, files);
    }

    private static readonly string[] NoticeFiles =
    [
        "..\\LICENSE", "..\\NOTICE", "Configuration\\HandoffWatermark.cs", "Configuration\\Ownership.cs", "Configuration\\authorship.txt",
        "Configuration\\AssemblyAuthorship.cs", "Configuration\\AuthorshipCheck.cs", "Program.cs", "Views\\Login\\Index.cshtml",
        "Views\\About\\Index.cshtml", "Views\\Shared\\_Layout.cshtml", "Views\\Help\\Guide.cshtml", "Views\\Help\\Index.cshtml",
        "Views\\Errors\\NotFound.cshtml", "Views\\Shared\\Error.cshtml", "Views\\Home\\NotAllowed.cshtml",
    ];

    [Fact]
    public void EveryCheck_ShouldHoldToday()
    {
        var web = Path.GetDirectoryName(DppTestFiles.RepoFile("web", "BatteryPassWeb.csproj"))!;
        foreach (var (file, text) in Checks())
        {
            var path = Path.GetFullPath(Path.Combine(web, file.Replace('\\', Path.DirectorySeparatorChar)));
            Assert.True(File.Exists(path), path);
            Assert.True(File.ReadAllText(path).Contains(text, StringComparison.Ordinal), $"{file}: {text}");
        }
    }

    [Fact]
    public void ReleaseBuilds_ShouldShipNoSymbolsAndNoBuildPaths()
    {
        var release = Project().Descendants("PropertyGroup").Single(group => group.Attribute("Condition")?.Value == "'$(Configuration)' == 'Release'");

        Assert.Equal("none", release.Element("DebugType")!.Value);
        Assert.Equal("false", release.Element("DebugSymbols")!.Value);
        Assert.Equal("true", release.Element("Deterministic")!.Value);
        Assert.EndsWith("=/_/", release.Element("PathMap")!.Value, StringComparison.Ordinal);
        Assert.Contains(Project().Descendants("None"), item => item.Attribute("Include")?.Value == "..\\LICENSE;..\\NOTICE" && item.Attribute("CopyToPublishDirectory")?.Value == "PreserveNewest");
    }

    [Fact]
    public void PublishScripts_ShouldStopWhenThePublishFails()
    {
        foreach (var script in new[] { "publish-elastic-beanstalk.ps1", "publish-portable-win-x64.ps1" })
        {
            var text = File.ReadAllText(DppTestFiles.RepoFile("scripts", script)).Replace("\r\n", "\n");
            var publish = text.IndexOf("dotnet publish", StringComparison.Ordinal);

            Assert.True(publish > 0, script);
            Assert.Contains("if ($LASTEXITCODE -ne 0) {", text[publish..], StringComparison.Ordinal);
        }
    }
}
