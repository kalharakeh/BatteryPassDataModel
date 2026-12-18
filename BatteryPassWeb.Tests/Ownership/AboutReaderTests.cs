using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Services;

namespace BatteryPassWeb.Tests.Ownership;

/// <summary>
/// The About page's "Your view" box (decision 147): each role is told, in plain words, which parts of a passport it sees,
/// matching the passport's own rules (AudienceRules), and what else it can do.
/// </summary>
public sealed class AboutReaderTests
{
    private static AboutReader For(ReaderRole role) => AboutReader.For(Reader.With("someone", role, "cluster-1"));

    [Fact]
    public void Team_AndMarketSurveillance_ShouldSeeEveryPart()
    {
        foreach (var role in new[] { ReaderRole.Team, ReaderRole.MarketSurveillance })
        {
            var view = For(role);
            Assert.Contains(view.Sees, line => line.StartsWith("Every part of every passport", StringComparison.Ordinal));
        }

        Assert.Equal("the Scania team admin", For(ReaderRole.Team).Role); // decision 149a
        Assert.Contains(For(ReaderRole.MarketSurveillance).Does, line => line.Contains("invalid", StringComparison.Ordinal));
    }

    [Fact]
    public void CustomerAdmin_AndUser_ShouldSeeTheirOwnBatteriesMore_AndOthersPublicOnly()
    {
        var admin = For(ReaderRole.ClusterAdmin);
        var user = For(ReaderRole.ClusterUser);
        foreach (var view in new[] { admin, user })
        {
            Assert.Contains(view.Sees, line => line.Contains("Condition and use", StringComparison.Ordinal) && line.Contains("Dismantling and safety", StringComparison.Ordinal));
            Assert.Contains(view.Sees, line => line == "For other companies' batteries: the public part only.");
            Assert.DoesNotContain(view.Sees, line => line.Contains("Test reports", StringComparison.Ordinal));
        }

        Assert.Contains(admin.Does, line => line.Contains("written authorisation", StringComparison.Ordinal));
        Assert.Contains(user.Does, line => line.EndsWith("ask them.", StringComparison.Ordinal));
    }

    [Fact]
    public void NotifiedBody_AndCommission_ShouldSeeDismantlingAndTestReports_NotConditionAndUse()
    {
        foreach (var role in new[] { ReaderRole.NotifiedBody, ReaderRole.Commission })
        {
            var view = For(role);
            Assert.Contains(view.Sees, line => line.StartsWith("Test reports", StringComparison.Ordinal));
            Assert.Contains(view.Sees, line => line.StartsWith("Dismantling and safety", StringComparison.Ordinal));
            Assert.DoesNotContain(view.Sees, line => line.Contains("Condition and use", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void LegitimateInterest_ShouldSeeTheSharedValuesMeantForThem_Only()
    {
        var view = For(ReaderRole.LiRepair);
        Assert.Contains("repairers", view.Role, StringComparison.Ordinal);
        Assert.Contains(view.Sees, line => line.StartsWith("Dismantling and safety: the values the regulation shares with repairers", StringComparison.Ordinal));
        Assert.DoesNotContain(view.Sees, line => line.Contains("Test reports", StringComparison.Ordinal) || line.Contains("Condition and use", StringComparison.Ordinal));
    }

    [Fact]
    public void Guest_ShouldSeeTheirNamedBatteriesAsTheCustomersUser()
    {
        var guest = Reader.Anonymous with
        {
            Who = "guest",
            Guest = new GuestReach(new Dictionary<string, string> { ["pack-1"] = "cluster-1" }, new Dictionary<string, IReadOnlySet<string>>(), new Dictionary<string, IReadOnlySet<string>>()),
        };
        var view = AboutReader.For(guest);
        Assert.Equal("a guest", view.Role);
        Assert.Contains(view.Sees, line => line.StartsWith("For the batteries you were given access to", StringComparison.Ordinal));
    }

    [Fact]
    public void NoRole_ShouldSeeThePublicPartOnly()
    {
        var view = AboutReader.For(Reader.Anonymous);
        Assert.Equal("a signed-in reader", view.Role);
        Assert.Single(view.Sees);
        Assert.Empty(view.Does);
    }

    [Fact]
    public async Task AboutPage_ShouldShowTheReadersOwnView_First()
    {
        var html = await OwnershipViews.RenderAsync("/Views/About/Index.cshtml", new AboutPage("3.29.0", Reader: For(ReaderRole.Team)), OwnershipViews.SignedIn(AccessControlService.RoleAdmin), "/about");

        Assert.Contains("<h2 id=\"about-you\">Your view</h2>", html, StringComparison.Ordinal);
        Assert.Contains("You are signed in as the Scania team admin.", html, StringComparison.Ordinal);
        Assert.True(html.IndexOf("about-you", StringComparison.Ordinal) < html.IndexOf("about-holds", StringComparison.Ordinal));
    }
}
