using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Docs;

/// <summary>
/// Package PX: the runbooks say what the bundle does (it carries nginx's upload limit), so the owner has nothing to
/// configure, and check 16 stays as the proof.
/// </summary>
public sealed class UploadLimitDocumentsTests
{
    private const string OldAdvice = "location /admin/product-data-load { client_max_body_size 100m; }";

    private static string Read(params string[] path) => File.ReadAllText(DppTestFiles.RepoFile(path)).Replace("\r\n", "\n");

    private static string Line(string text, string start)
    {
        var line = text.Split('\n').FirstOrDefault(candidate => candidate.StartsWith(start, StringComparison.Ordinal));
        Assert.NotNull(line);
        return line;
    }

    [Fact]
    public void TheCutoverRunbook_ShouldSayTheBundleSetsNginxsLimitItself()
    {
        var runbook = Read("docs", "aws-v3-cutover.md");
        var twelve = Line(runbook, "12. **The proxy's body limit");

        Assert.Contains(".platform/nginx/conf.d/upload-limits.conf", twelve, StringComparison.Ordinal);
        Assert.Contains("105 MB", twelve, StringComparison.Ordinal);
        Assert.Contains("nothing to configure", twelve, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CloudFront or WAF", twelve, StringComparison.Ordinal);
        Assert.DoesNotContain(OldAdvice, runbook, StringComparison.Ordinal);
    }

    [Fact]
    public void CheckSixteen_ShouldStayAsTheProofOfTheProxysLimit()
    {
        var sixteen = Line(Read("docs", "aws-v3-cutover.md"), "16. **Loading product data from the Excel**");

        Assert.Contains("section 2.12", sixteen, StringComparison.Ordinal);
        Assert.Contains("plain proxy error page (413)", sixteen, StringComparison.Ordinal);
        Assert.Contains("upload-limits.conf", sixteen, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDeployRunbook_ShouldSayTheScriptAddsNginxsLimit_AndNotAskForAProxySetting()
    {
        var deploy = Read("docs", "aws-elastic-beanstalk-deploy.md");

        Assert.Contains("`.platform/nginx/conf.d/upload-limits.conf`", Line(deploy, "The script adds"), StringComparison.Ordinal);
        var proxy = Line(deploy, "The bundle sets nginx's upload limit");
        Assert.Contains("105 MB", proxy, StringComparison.Ordinal);
        Assert.Contains("nothing to configure", proxy, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(OldAdvice, deploy, StringComparison.Ordinal);
    }
}
