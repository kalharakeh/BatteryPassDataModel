using System.Net;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// G5 review: "Send a new invitation" through the app's own routes, with its sign-in and its policies. A plain member (and a
/// visitor) is turned away by both routes before anything is made or mailed; the team and the customer's admin get through
/// the same request.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class SendInvitationRouteTests(MongoFixture mongo)
{
    private const string Team = "route.team@example.test";
    private const string NorthAdmin = "route.north.admin@example.test";
    private const string NorthUser = "route.north.user@example.test";
    private const string Invited = "route.invited@example.test";
    private const string TeamRoute = "/admin/clusters/send-invitation";
    private const string ClusterAdminRoute = "/cluster-admin/users/send-invitation";

    private async Task<ShellSite> SiteAsync()
    {
        var site = await ShellSite.StartAsync(mongo.NewContext());
        var clusters = site.Services.GetRequiredService<ClusterRepository>();
        var hash = BCrypt.Net.BCrypt.HashPassword("route-test-password-1", 4);
        await clusters.UpsertClusterAsync("north", "Customer North");
        await clusters.UpsertUserAsync(Team, "Team", [AccessControlService.RoleAdmin], hash);
        await clusters.UpsertUserAsync(NorthAdmin, "North Admin", [AccessControlService.RoleNormalUser], hash);
        await clusters.UpsertClusterMembershipAsync(NorthAdmin, "north", AccessControlService.RoleClusterAdmin);
        await clusters.UpsertUserAsync(NorthUser, "North User", [AccessControlService.RoleNormalUser], hash);
        await clusters.UpsertClusterMembershipAsync(NorthUser, "north", AccessControlService.RoleNormalUser);
        Assert.True(await clusters.CreateAccountInClusterAsync(Invited, "Invited Person", string.Empty, "north"));
        await clusters.UpsertClusterMembershipAsync(Invited, "north", AccessControlService.RoleNormalUser);
        Assert.True((await site.Services.GetRequiredService<AuthService>().InviteAsync(Invited)).Invited);
        return site;
    }

    private static async Task<long> OneTimePasswordsAsync(ShellSite site) =>
        await site.Services.GetRequiredService<MongoContext>().Database!.GetCollection<BsonDocument>("passwordResetRequests")
            .CountDocumentsAsync(Builders<BsonDocument>.Filter.Eq("email", Invited));

    [Theory]
    [InlineData(TeamRoute)]
    [InlineData(ClusterAdminRoute)]
    public async Task APlainMemberOrAVisitor_ShouldBeTurnedAway_ByTheRoute(string route)
    {
        await using var site = await SiteAsync();
        var before = await OneTimePasswordsAsync(site);

        var (memberStatus, _, memberLocation) = await site.PostFormAsync(route, NorthUser, ("email", Invited));
        var (visitorStatus, _, visitorLocation) = await site.PostFormAsync(route, null, ("email", Invited));

        Assert.Equal(HttpStatusCode.Redirect, memberStatus);
        Assert.Equal("/not-allowed", memberLocation);
        Assert.Equal(HttpStatusCode.Redirect, visitorStatus);
        Assert.StartsWith("/login?ReturnUrl=", visitorLocation, StringComparison.Ordinal);
        Assert.Equal(before, await OneTimePasswordsAsync(site));
    }

    [Theory]
    [InlineData(TeamRoute, Team, "/admin/clusters?tab=users&openUser=")]
    [InlineData(ClusterAdminRoute, NorthAdmin, "/cluster-admin/users?openUser=")]
    public async Task TheTeamAndTheCustomersAdmin_ShouldGetThroughTheSameRoute(string route, string who, string back)
    {
        await using var site = await SiteAsync();
        var before = await OneTimePasswordsAsync(site);

        var (status, _, location) = await site.PostFormAsync(route, who, ("email", Invited));

        Assert.Equal(HttpStatusCode.Redirect, status);
        Assert.Equal(back + Uri.EscapeDataString(Invited), location);
        Assert.Equal(before + 1, await OneTimePasswordsAsync(site)); // a new one-time password (this site has no flow, so it isn't sent)
    }
}
