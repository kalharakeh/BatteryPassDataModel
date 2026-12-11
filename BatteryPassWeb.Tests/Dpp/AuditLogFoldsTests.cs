using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Look;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>Finding U22: the audit log shows 20 events at a time, each day in a fold that says how many it has.</summary>
[Collection(MongoCollection.Name)]
public sealed class AuditLogFoldsTests(MongoFixture mongo)
{
    private static readonly DateTime Noon = new(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>A site whose audit log holds this many events on each day, newest day first.</summary>
    private async Task<ShellSite> SiteAsync(params int[] perDay)
    {
        var site = await ShellSite.StartAsync(mongo.NewContext());
        await ToDoPageViewTests.AddTeamAsync(site);
        var events = site.Services.GetRequiredService<MongoContext>().Database!.GetCollection<BsonDocument>("applicationAuditEvents");
        await events.DeleteManyAsync(FilterDefinition<BsonDocument>.Empty);
        for (var day = 0; day < perDay.Length; day++)
        {
            for (var number = 0; number < perDay[day]; number++)
            {
                await events.InsertOneAsync(new BsonDocument
                {
                    ["eventId"] = $"event-{day}-{number:000}",
                    ["eventType"] = "cluster.created",
                    ["category"] = "admin",
                    ["entityType"] = "cluster",
                    ["entityId"] = $"cluster-{day}",
                    ["actor"] = day == 0 ? "first.person@example.test" : "second.person@example.test",
                    ["message"] = "Cluster created.",
                    ["metadata"] = new BsonDocument(),
                    ["createdAt"] = Noon.AddDays(-day).AddSeconds(-number).ToString("O", CultureInfo.InvariantCulture),
                });
            }
        }

        return site;
    }

    private static async Task<string> PageAsync(ShellSite site, string path)
    {
        var (status, body, _) = await site.GetAsync(path, ToDoPageViewTests.Team);
        Assert.Equal(HttpStatusCode.OK, status);
        return WebUtility.HtmlDecode(body);
    }

    private static (bool Open, string Count, int Lines)[] Folds(string body) => Regex
        .Split(body, "(?=<details class=\"bp-auditlog-fold\")")
        .Skip(1)
        .Select(fold => (
            Regex.IsMatch(fold, "^<details class=\"bp-auditlog-fold\" open"),
            Regex.Match(fold, "<span class=\"bp-auditlog-fold-count\">([^<]+)</span>").Groups[1].Value,
            Regex.Matches(fold, "<details class=\"bp-auditlog-item").Count))
        .ToArray();

    [Fact]
    public async Task ThePage_ShouldShowTheTwentyNewestEvents_WithTheNewestDayOpen()
    {
        await using var site = await SiteAsync(12, 27, 5);

        var body = await PageAsync(site, "/admin/audit");

        Assert.Equal([(true, "12 events", 12), (false, "8 of 27 events", 8)], Folds(body));
        Assert.Contains("href=\"/admin/audit?show=40\">Show 20 more</a>", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ShowMore_ShouldOpenTheDaysThatGotNewEvents()
    {
        await using var site = await SiteAsync(12, 27, 5);

        var second = await PageAsync(site, "/admin/audit?show=40");
        var third = await PageAsync(site, "/admin/audit?show=60");

        Assert.Equal([(true, "12 events", 12), (true, "27 events", 27), (true, "1 of 5 events", 1)], Folds(second));
        Assert.Equal([(true, "12 events", 12), (false, "27 events", 27), (true, "5 events", 5)], Folds(third));
        Assert.DoesNotContain("Show 20 more", third, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheDayCounts_ShouldFollowTheFilters_AndShowMoreShouldKeepThem()
    {
        await using var site = await SiteAsync(30, 45);

        var body = await PageAsync(site, "/admin/audit?actor=second.person@example.test");

        Assert.Equal([(true, "20 of 45 events", 20)], Folds(body));
        Assert.Contains("href=\"/admin/audit?actor=second.person%40example.test&show=40\">Show 20 more</a>", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADayCutOffByTheLongestList_ShouldNotClaimItsTotal()
    {
        await using var site = await SiteAsync(10, 1100);

        var body = await PageAsync(site, "/admin/audit");

        Assert.Equal("10 of 990+ events", Folds(body)[1].Count);
    }

    [Fact]
    public async Task WithAFilter_ADayTheReadCutsOff_ShouldNotClaimItsTotal()
    {
        await using var site = await SiteAsync(10, 1100);

        var cut = await PageAsync(site, "/admin/audit?actor=second.person@example.test");
        var whole = await PageAsync(site, "/admin/audit?actor=first.person@example.test");

        Assert.Equal([(true, "20 of 990+ events", 20)], Folds(cut));
        Assert.Equal([(true, "10 events", 10)], Folds(whole)); // newer than everything left unread
    }

    [Fact]
    public async Task EveryDayAsOldAsTheCut_ShouldNotClaimItsTotal()
    {
        await using var site = await SiteAsync(5, 1100);
        await site.Services.GetRequiredService<MongoContext>().Database!.GetCollection<BsonDocument>("batteryAuditEvents").InsertOneAsync(new BsonDocument
        {
            ["eventId"] = "event-older",
            ["eventType"] = "battery.updated",
            ["batteryId"] = "battery-older",
            ["actor"] = "first.person@example.test",
            ["message"] = "Battery updated.",
            ["metadata"] = new BsonDocument(),
            ["createdAt"] = Noon.AddDays(-3).ToString("O", CultureInfo.InvariantCulture),
        });

        var body = await PageAsync(site, "/admin/audit?actor=first.person@example.test");

        Assert.Equal(["5 events", "1+ events"], Folds(body).Select(fold => fold.Count));
    }

    [Fact]
    public async Task AListExactlyAsLongAsTheLongest_ShouldClaimItsTotals()
    {
        await using var site = await SiteAsync(1000);

        var body = await PageAsync(site, "/admin/audit");

        Assert.Equal("20 of 1000 events", Folds(body)[0].Count);
    }

    [Fact]
    public async Task OneEvent_ShouldBeCalledOneEvent()
    {
        await using var site = await SiteAsync(1);

        var body = await PageAsync(site, "/admin/audit");

        Assert.Equal([(true, "1 event", 1)], Folds(body));
        Assert.DoesNotContain("Show 20 more", body, StringComparison.Ordinal);
    }
}
