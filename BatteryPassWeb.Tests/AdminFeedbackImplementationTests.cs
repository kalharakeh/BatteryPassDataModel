namespace BatteryPassWeb.Tests;

public sealed class AdminFeedbackImplementationTests
{

    [Fact]
    public void CreateUserDropdown_ShouldIncludeGlobalReportRoles()
    {
        var clustersView = File.ReadAllText(RepoFile("web", "Views", "Admin", "Clusters.cshtml"));
        var createFormStart = clustersView.IndexOf("<dialog id=\"add-user-dialog\"", StringComparison.Ordinal);
        Assert.True(createFormStart >= 0);
        var createFormEnd = clustersView.IndexOf("</form>", createFormStart, StringComparison.Ordinal);
        Assert.True(createFormEnd > createFormStart);
        var createForm = clustersView[createFormStart..createFormEnd];

        Assert.Contains("globalAccessOptions", createForm);
        Assert.Contains("[\"notifiedBody\"]", clustersView);
        Assert.Contains("[\"marketSurveillanceAuthority\"]", clustersView);
        Assert.Contains("[\"commission\"]", clustersView);
        Assert.Contains("[\"liRepair\"]", clustersView);
        Assert.Contains("[\"liRecycling\"]", clustersView);
        Assert.Contains("[\"liTreatment\"]", clustersView);
    }

    [Fact]
    public void ExternalApi_ShouldListAccessibleClustersAndUseLifecycleTokens()
    {
        var api = File.ReadAllText(RepoFile("web", "Controllers", "DppApiController.cs"));
        var repository = File.ReadAllText(RepoFile("web", "Services", "ExternalApiRepository.cs"));
        var adminController = File.ReadAllText(RepoFile("web", "Controllers", "AdminController.cs"));
        var clusterAdminController = File.ReadAllText(RepoFile("web", "Controllers", "ClusterAdminController.cs"));
        var adminView = File.ReadAllText(RepoFile("web", "Views", "Admin", "Clusters.cshtml"));
        var clusterTokenView = File.ReadAllText(RepoFile("web", "Views", "ClusterAdmin", "ApiTokens.cshtml"));
        var helpView = File.ReadAllText(RepoFile("web", "Views", "Help", "Index.cshtml"));

        Assert.Contains("[HttpGet(\"clusters\")]", api);
        Assert.Contains("[HttpGet(\"clusters/{clusterId}/batteries\")]", api);
        Assert.Contains("ExternalTokenAccessMode.Lifecycle", repository);
        Assert.Contains("readWriteSign", repository);
        Assert.Contains("\"readwritesign\"", adminController.ToLowerInvariant());
        Assert.Contains("\"readwritesign\"", clusterAdminController.ToLowerInvariant());
        Assert.Contains("value=\"readWriteSign\"", adminView);
        Assert.DoesNotContain("value=\"readWriteSign\"", clusterTokenView); // a cluster token only reads or sends live values (decision 30)
        Assert.Contains("@Model.BasePath/clusters", helpView);
    }

    [Fact]
    public void PasswordsWithoutEmail_ShouldBeDocumented_AndThePowerAutomateSetupGone()
    {
        var env = File.ReadAllText(RepoFile("web", ".env.example"));

        Assert.DoesNotContain("POWER_AUTOMATE", env);
        Assert.DoesNotContain("PASSWORD_RESET_APP_NAME", env);
        Assert.DoesNotContain("EMAIL_SMTP", env);
        Assert.Contains("PASSWORD_HELP_EMAIL=", env);
        Assert.False(File.Exists(RepoPath("docs", "power-automate-password-reset.md")));
        var docs = File.ReadAllText(RepoPath("docs", "passwords-without-e-mail.md"));
        Assert.Contains("sends **no e-mails at all**", docs);
        Assert.Contains("Set a temporary password", docs);
        Assert.Contains("Make a new one-time password", docs);
        Assert.Contains("PASSWORD_HELP_EMAIL", docs);
        Assert.Contains("7 days", docs);
    }

    private static string RepoPath(params string[] parts)
    {
        var root = Path.GetDirectoryName(RepoFile("web", "Program.cs"))!;
        return Path.Combine(new[] { Directory.GetParent(root)!.FullName }.Concat(parts).ToArray());
    }

    private static string RepoFile(params string[] parts)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            var candidate = Path.Combine(new[] { directory.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Could not find repository file: {Path.Combine(parts)}");
    }
}
