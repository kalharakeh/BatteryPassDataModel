using System.Net;
using System.Text.RegularExpressions;
using BatteryPassWeb.Dpp.Demo;
using BatteryPassWeb.Tests.Demo;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.Extensions.DependencyInjection;

namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// W2, P3 (the manager's walk-through of v3.22): the app says "log in" and "log out" (the Log in page, Log out in the
/// account menu), but the team's Clusters and Users tabs said "sign in", "Signing out" and "Sign out after". The words a
/// person reads are now "log in/out" everywhere; the setting's key and stored values stay as they were. The sign-in keys
/// (the cookie keys in the database) are a technical name in start-up log lines, not page text, and keep it.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed partial class LogInWordsTests(MongoFixture mongo)
{
    [GeneratedRegex(@"\bsign(?:s|ed|ing)?[ -]?(?:in|out)s?\b", RegexOptions.IgnoreCase)]
    private static partial Regex SignWords();

    private static IEnumerable<string> Hits(string text) =>
        SignWords().Matches(text).Select(match => text.Substring(Math.Max(0, match.Index - 50), Math.Min(text.Length - Math.Max(0, match.Index - 50), 110)).Trim());

    [Fact]
    public async Task TheTeamsAndTheCustomerAdminsPages_ShouldSayLogInAndLogOut()
    {
        await using var site = await ShellSite.StartAsync(mongo.NewContext());
        await site.Services.GetRequiredService<DemoDataService>().ResetAsync(DemoRig.Who);
        await ToDoPageViewTests.AddTeamAsync(site);

        var found = new List<string>();
        foreach (var (path, email) in new[]
        {
            ("/admin/clusters?tab=clusters", ToDoPageViewTests.Team),
            ("/admin/clusters?tab=users", ToDoPageViewTests.Team),
            ("/admin/audit", ToDoPageViewTests.Team),
            ("/cluster-admin/users", "demo.north.admin@example.test"),
            ("/cluster-admin/batteries", "demo.north.admin@example.test"),
            ("/account", "demo.north.admin@example.test"),
        })
        {
            var (status, body, _) = await site.GetAsync(path, email);
            Assert.True(status == HttpStatusCode.OK, $"{path}: {status}");
            found.AddRange(Hits(CustomerWordTests.ReadableText(body)).Select(hit => $"{path}: {hit}"));
        }

        Assert.True(found.Count == 0, string.Join("\n", found.Distinct()));
    }

    [Fact]
    public async Task TheUsersTab_ShouldKeepTheSettingsKey()
    {
        await using var site = await ShellSite.StartAsync(mongo.NewContext());
        await ToDoPageViewTests.AddTeamAsync(site);

        var (_, body, _) = await site.GetAsync("/admin/clusters?tab=users", ToDoPageViewTests.Team);

        Assert.Contains("<h2>Logging out</h2>", body, StringComparison.Ordinal);
        Assert.Contains("Everyone is logged out after this long without activity.", body, StringComparison.Ordinal);
        Assert.Contains("<select name=\"sessionTimeoutMinutes\" aria-label=\"Log out after\">", body, StringComparison.Ordinal);
        Assert.Contains("action=\"/admin/clusters/session-timeout\"", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("wwwroot", "js", "bp-product-data-load.js")] // the upload check's message on the page
    [InlineData("Services", "AuthService.cs")] // the audit entry of an expired invitation, read in the audit log
    public void TheMessagesAPersonReads_ShouldSayLogIn(params string[] path)
    {
        // The quoted texts of each line that isn't a comment.
        var quoted = File.ReadAllLines(DppTestFiles.RepoFile(["web", .. path]))
            .Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal) && !line.TrimStart().StartsWith('*'))
            .SelectMany(line => Regex.Matches(line, "(['\"])(?:(?!\\1).)*\\1").Select(match => match.Value))
            .Where(literal => SignWords().IsMatch(literal) && !literal.Contains("sign-in key", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.True(quoted.Count == 0, string.Join("\n", quoted));
    }
}
