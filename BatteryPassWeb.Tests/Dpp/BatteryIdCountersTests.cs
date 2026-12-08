using System.Net;
using System.Text.RegularExpressions;
using BatteryPassWeb.Dpp.Demo;
using BatteryPassWeb.Dpp.Identifiers;
using BatteryPassWeb.Tests.Demo;
using BatteryPassWeb.Tests.Look;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>Finding U18: the four boxes of the Battery IDs page count real IDs and test IDs apart.</summary>
[Collection(MongoCollection.Name)]
public sealed class BatteryIdCountersTests(MongoFixture mongo)
{
    private const string Who = DemoRig.Who;

    [Fact]
    public async Task TheCounts_ShouldKeepRealAndTestIdsApart()
    {
        using var rig = await DemoRig.StartAsync(mongo, dunsIds: true);
        await rig.Demo.SeedAsync(Who);
        var pool = rig.Services.GetRequiredService<BatteryIdPool>();
        var before = await pool.CountsAsync();

        await pool.ReleaseAsync(Who, new ReleaseRequest("PO 1", null, [], "VPC-12221\nVPC-12222"));
        await pool.ReleaseAsync(Who, new ReleaseRequest("Try-out", null, [], "TRY-0001", IsDemo: true));
        var after = await pool.CountsAsync();

        Assert.Equal(before.Real[ReleasedIdStatuses.Available] + 2, after.Real[ReleasedIdStatuses.Available]);
        Assert.Equal(before.Test[ReleasedIdStatuses.Available] + 1, after.Test[ReleasedIdStatuses.Available]);
        Assert.Equal(after.Real, await pool.RealCountsAsync());
        Assert.Equal(ReleasedIdStatuses.All, after.Test.Keys);
    }

    [Fact]
    public async Task AnIdThatSaysTest_ShouldCountAsTest_EvenWithoutTheDemoMark()
    {
        using var rig = await DemoRig.StartAsync(mongo, dunsIds: true);
        await rig.Demo.SeedAsync(Who);
        var pool = rig.Services.GetRequiredService<BatteryIdPool>();
        await pool.ReleaseAsync(Who, new ReleaseRequest("Try-out", null, [], "TRY-0001", IsDemo: true));
        var before = await pool.CountsAsync();

        await rig.Store.ReleasedIds.UpdateOneAsync(item => item.SerialNumber == "TRY-0001", Builders<ReleasedBatteryId>.Update.Set(item => item.IsDemo, false));
        var after = await pool.CountsAsync();

        Assert.Equal(before.Test, after.Test);
        Assert.Equal(before.Real, after.Real);
    }

    [Fact]
    public async Task ThePage_ShouldShowBothCountsInEachBox()
    {
        await using var site = await ShellSite.StartAsync(mongo.NewContext());
        await site.Services.GetRequiredService<DemoDataService>().ResetAsync(Who);
        await ToDoPageViewTests.AddTeamAsync(site);

        var (status, body, _) = await site.GetAsync("/admin/battery-ids", ToDoPageViewTests.Team);

        Assert.Equal(HttpStatusCode.OK, status);
        var boxes = Regex.Matches(WebUtility.HtmlDecode(body), "<dt>[^<]+</dt>\\s*<dd>(\\d+) <small>real</small></dd>\\s*<dd class=\"bp-ids-test\">(\\d+) test</dd>");
        Assert.Equal(ReleasedIdStatuses.All.Count(), boxes.Count);
        Assert.All(boxes, box => Assert.Equal("0", box.Groups[1].Value));
        Assert.Contains(boxes, box => box.Groups[2].Value != "0");
        Assert.Contains("Real IDs and test IDs are counted apart.", WebUtility.HtmlDecode(body), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutATestId_ThePage_ShouldShowTheRealCountsOnly()
    {
        await using var site = await ShellSite.StartAsync(mongo.NewContext());
        await ToDoPageViewTests.AddTeamAsync(site);

        var (status, body, _) = await site.GetAsync("/admin/battery-ids", ToDoPageViewTests.Team);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(ReleasedIdStatuses.All.Count(), Regex.Matches(body, "<small>real</small>").Count);
        Assert.DoesNotContain("bp-ids-test", body, StringComparison.Ordinal);
    }
}
