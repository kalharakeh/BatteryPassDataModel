using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Look;

/// <summary>Package UC: an account with no access across the app is named by what it sees, in the same words on the row and
/// in the choice, so it no longer reads as a second role beside "User" in a cluster.</summary>
public sealed class UserAccessWordsTests
{
    private static string Page => File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Admin", "Clusters.cshtml"));

    [Fact]
    public void AnAccountWithoutAccessAcrossTheApp_ShouldBeNamedByWhatItSees_OnTheRowAndInTheChoice()
    {
        var page = Page;

        Assert.Contains("[\"member\"] = \"Only their clusters' batteries\",", page, StringComparison.Ordinal);
        Assert.Contains("_ => \"Only their clusters' batteries\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Cluster member", page, StringComparison.Ordinal);
    }

    [Fact]
    public void TheClustersCard_ShouldSayWhatTheTwoRolesCanDo()
    {
        Assert.Contains("A user sees the cluster's batteries. A cluster admin also looks after them, its users and its API tokens.", Page, StringComparison.Ordinal);
    }
}
