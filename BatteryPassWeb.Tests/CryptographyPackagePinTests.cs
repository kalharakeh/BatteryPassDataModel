using System.Xml.Linq;
using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests;

/// <summary>
/// W2, P11: Microsoft.IdentityModel.Tokens 8.23.0 brings Microsoft.Bcl.Cryptography 10.0.2, which has a known high-severity
/// advisory (GHSA-jhxf-6qff-p2jg; the build warned NU1903). The web project names it itself, at 10.0.16, the first
/// version NuGet's audit no longer flags; the test project gets it through the web project.
/// </summary>
public sealed class CryptographyPackagePinTests
{
    [Fact]
    public void TheWebProject_ShouldPinThePatchedCryptographyPackage()
    {
        var reference = XDocument.Load(DppTestFiles.RepoFile("web", "BatteryPassWeb.csproj"))
            .Descendants("PackageReference")
            .SingleOrDefault(element => element.Attribute("Include")?.Value == "Microsoft.Bcl.Cryptography");

        Assert.NotNull(reference);
        Assert.True(Version.TryParse(reference.Attribute("Version")?.Value, out var version), "a concrete version");
        Assert.True(version >= new Version(10, 0, 16), $"Microsoft.Bcl.Cryptography {version} has advisory GHSA-jhxf-6qff-p2jg; use 10.0.16 or newer.");
    }
}
