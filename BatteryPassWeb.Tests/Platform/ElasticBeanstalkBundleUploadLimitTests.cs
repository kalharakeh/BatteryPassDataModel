using System.Text.RegularExpressions;
using BatteryPassWeb.Dpp.Loading;
using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Platform;

/// <summary>
/// Package PX: the Elastic Beanstalk bundle carries nginx's upload limit. On Amazon Linux 2023 nginx sits in front of the app with
/// its default 1 MB body limit, so every upload over 1 MB would get nginx's own 413 page (the Excel load sends up to 100 MB).
/// The publish script writes <c>.platform/nginx/conf.d/upload-limits.conf</c> into the bundle; Elastic Beanstalk includes it
/// in nginx's http block. The app keeps its own, smaller limits behind it.
/// </summary>
public sealed class ElasticBeanstalkBundleUploadLimitTests
{
    private const string LimitLine = "client_max_body_size 105M;";

    private static string Script() =>
        File.ReadAllText(DppTestFiles.RepoFile("scripts", "publish-elastic-beanstalk.ps1")).Replace("\r\n", "\n");

    [Fact]
    public void PublishScript_ShouldWriteTheNginxUploadLimitFileIntoTheBundle()
    {
        var script = Script();

        Assert.Contains("\".platform/nginx/conf.d\"", script, StringComparison.Ordinal);
        Assert.Contains("\"upload-limits.conf\"", script, StringComparison.Ordinal);
        Assert.Contains($"\"{LimitLine}`n\"", script, StringComparison.Ordinal);
    }

    [Fact]
    public void PublishScript_ShouldWriteTheFileWithLineFeedsAndNoByteOrderMark()
    {
        var script = Script();

        // nginx reads the file on Linux: LF line ends, no BOM (Set-Content would add CRLF, and a BOM in Windows PowerShell).
        Assert.Contains("[System.Text.UTF8Encoding]::new($false)", script, StringComparison.Ordinal);
        Assert.Contains("[System.IO.File]::WriteAllText($nginxLimitPath,", script, StringComparison.Ordinal);
        Assert.DoesNotContain("client_max_body_size", script.Replace(LimitLine, string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void TheLimit_ShouldAllowTheWholeExcelLoadPlusItsFormOverhead()
    {
        var match = Regex.Match(Script(), @"client_max_body_size (\d+)M;");

        Assert.True(match.Success);
        var megabytes = long.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(megabytes * 1024 * 1024 > LoadLimits.MaxRequestBytes, "nginx must let through everything the app's own load limit does.");
        Assert.True(megabytes * 1024 * 1024 - LoadLimits.MaxRequestBytes < 16L * 1024 * 1024, "the proxy limit should stay close to the app's, which enforces the real limits.");
    }

    [Fact]
    public void PublishScript_ShouldWriteTheFileBeforeTheZipIsMadeAndKeepDotFoldersInIt()
    {
        var script = Script();

        var written = script.IndexOf("upload-limits.conf", StringComparison.Ordinal);
        Assert.True(written >= 0, "the script must write upload-limits.conf.");
        Assert.True(
            written < script.IndexOf("[System.IO.Compression.ZipArchive]::new", StringComparison.Ordinal),
            "the file must be in the publish folder before the zip is written.");
        // The zip is made from every file under the publish folder, hidden or not, so ".platform" lands at the zip's root beside the Procfile.
        Assert.Contains("Get-ChildItem -Path $publishDir -Recurse -File -Force", script, StringComparison.Ordinal);
        // The ".env*" clean-up looks at the top folder only and can't remove ".platform".
        Assert.Contains("Get-ChildItem -Path $publishDir -Force -Filter \".env*\" | Remove-Item -Force", script, StringComparison.Ordinal);
    }
}
