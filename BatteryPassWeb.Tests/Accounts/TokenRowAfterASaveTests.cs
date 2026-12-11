using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace BatteryPassWeb.Tests.Accounts;

/// <summary>
/// Finding U10, approved choice 11: the token list draws a row's forms only when the row is open, so after a save the
/// page comes back with that token's row open. A token on page 2 would otherwise be left on page 1, closed.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class TokenRowAfterASaveTests(MongoFixture mongo)
{
    private static ExternalApiRepository Tokens(AccountRig rig) => rig.Services.GetRequiredService<ExternalApiRepository>();

    private static async Task<string> NorthTokenAsync(AccountRig rig, ExternalTokenAccessMode mode = ExternalTokenAccessMode.ReadWrite) =>
        (await Tokens(rig).CreateTokenAsync("North", mode, ["north"], false, false, "team")).Item1["tokenId"].AsString;

    private static string UrlOf(IActionResult result) => Assert.IsType<RedirectResult>(result).Url;

    [Fact]
    public async Task TheTeam_AfterRegenerate_ShouldComeBackToTheOpenRow()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var id = await NorthTokenAsync(rig);

        var result = await AccountRig.Form(rig.TeamMember(), ("tokenId", id)).RegenerateApiToken(CancellationToken.None);

        Assert.Equal($"/admin/clusters?tab=api-tokens&openToken={id}", UrlOf(result));
    }

    [Fact]
    public async Task TheTeam_AfterReplace_ShouldComeBackToTheNewTokensRow()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var old = await NorthTokenAsync(rig, ExternalTokenAccessMode.Lifecycle);

        var result = await AccountRig.Form(rig.TeamMember(), ("tokenId", old)).ReplaceApiToken(CancellationToken.None);

        var replacement = Assert.Single(await Tokens(rig).ListTokensAsync(), token => token["tokenId"].AsString != old);
        Assert.Equal($"/admin/clusters?tab=api-tokens&openToken={replacement["tokenId"].AsString}", UrlOf(result));
    }

    [Fact]
    public async Task ACustomerAdmin_AfterRegenerate_ShouldComeBackToTheOpenRow()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var id = await NorthTokenAsync(rig);

        var result = await AccountRig.Form(rig.ClusterAdmin(AccountRig.NorthAdmin), ("tokenId", id)).RegenerateClusterApiToken(CancellationToken.None);

        Assert.Equal($"/cluster-admin/api-tokens?openToken={id}", UrlOf(result));
    }

    [Fact]
    public async Task AnIdThatIsNotThere_ShouldComeBackToThePlainList()
    {
        using var rig = await AccountRig.StartAsync(mongo);

        var regenerated = await AccountRig.Form(rig.TeamMember(), ("tokenId", "no-such-token")).RegenerateApiToken(CancellationToken.None);
        var replaced = await AccountRig.Form(rig.TeamMember(), ("tokenId", "no-such-token")).ReplaceApiToken(CancellationToken.None);

        Assert.Equal("/admin/clusters?tab=api-tokens", UrlOf(regenerated));
        Assert.Equal("/admin/clusters?tab=api-tokens", UrlOf(replaced));
    }
}
