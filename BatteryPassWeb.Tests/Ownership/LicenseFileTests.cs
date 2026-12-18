using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Ownership;

/// <summary>
/// The proprietary LICENSE at the repository's root (decision 142, step 3): Scania Industrial Batteries AB may install and run
/// the app for its own internal use; everything else needs the owner's written permission. The third-party work keeps its own
/// licence (see NOTICE).
/// </summary>
public sealed class LicenseFileTests
{
    private static string Text() => File.ReadAllText(DppTestFiles.RepoFile("LICENSE")).Replace("\r\n", "\n");

    /// <summary>The licence with its lines joined, so that a phrase is found wherever the text wraps.</summary>
    private static string License() => System.Text.RegularExpressions.Regex.Replace(Text(), @"\s+", " ");

    [Fact]
    public void License_ShouldStateTheOwnerAndTheOneLicensee()
    {
        var license = License();

        Assert.StartsWith("Battery Pass - Proprietary Software Licence\n", Text(), StringComparison.Ordinal);
        Assert.Contains("Copyright (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. All rights reserved.", license, StringComparison.Ordinal);
        Assert.Contains("Scania Industrial Batteries AB", license, StringComparison.Ordinal);
        Assert.Contains("install and run the Software for its own internal use", license, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("copy the Software")]
    [InlineData("distribute, sell, rent, lend, sublicense")]
    [InlineData("modify the Software or make derivative works")]
    [InlineData("reverse engineer, decompile or disassemble")]
    [InlineData("remove, alter or hide any copyright, authorship or licence notice")]
    [InlineData("the response headers")]
    [InlineData("the watermark")]
    public void License_ShouldForbidWithoutTheOwnersWrittenPermission(string forbidden)
    {
        var license = License();

        Assert.Contains("Without the Owner's prior written permission", license, StringComparison.Ordinal);
        Assert.Contains(forbidden, license, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("NO WARRANTY")]
    [InlineData("LIMITATION OF LIABILITY")]
    [InlineData("TERMINATION")]
    [InlineData("CONTACT")]
    public void License_ShouldHaveTheUsualParts(string heading)
    {
        Assert.Contains(heading, License(), StringComparison.Ordinal);
    }

    [Fact]
    public void License_ShouldLeaveTheThirdPartyWorkUnderItsOwnLicence()
    {
        var license = License();

        Assert.Contains("does not cover the third-party work listed in NOTICE", license, StringComparison.Ordinal);
        Assert.Contains("web/wwwroot/lib/", license, StringComparison.Ordinal);
        Assert.Contains("web/Dpp/Schemas/", license, StringComparison.Ordinal);
        Assert.Contains("Earlier versions of this repository contained the BatteryPass Data Model (CC-BY-4.0); it is no longer part of this app.", license, StringComparison.Ordinal);
    }
}
