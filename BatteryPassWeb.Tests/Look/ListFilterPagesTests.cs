using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Demo;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Demo;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// Finding U10, the pages as a browser gets them: the filters and pages of the team's battery list, the Registry and a
/// customer admin's batteries. No reader sees a battery they don't see without a filter, not even by typing an address.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed partial class ListFilterPagesTests(MongoFixture mongo)
{
    private const string NorthAdmin = "demo.north.admin@example.test";
    private const string NorthUser = "demo.north.user@example.test";
    private const string Msa = "demo.msa@example.test";
    private const string Repair = "demo.repair@example.test";
    private const string GuestEmail = "guest.lists@example.test";
    private const string Team = ToDoPageViewTests.Team;

    [GeneratedRegex("class=\"bp-battery-link[^\"]*\"[^>]*>([^<]+)</a>")]
    private static partial Regex Serial();

    [GeneratedRegex("<select name=\"(status|cluster|model)\">(.*?)</select>", RegexOptions.Singleline)]
    private static partial Regex Select();

    [GeneratedRegex("<option value=\"([^\"]*)\"[^>]*>([^<]*) \\((\\d+)\\)</option>")]
    private static partial Regex Option();

    private static string[] Serials(string body) => Serial().Matches(body).Select(match => match.Groups[1].Value).Order(StringComparer.Ordinal).ToArray();

    private static Dictionary<string, (string Value, int Count)[]> Filters(string body) => Select().Matches(body).ToDictionary(
        match => match.Groups[1].Value,
        match => Option().Matches(match.Groups[2].Value).Select(option => (option.Groups[1].Value, int.Parse(option.Groups[3].Value, CultureInfo.InvariantCulture))).ToArray());

    private static async Task<string> PageAsync(ShellSite site, string path, string email)
    {
        var (status, body, _) = await site.GetAsync(path, email);
        Assert.Equal(HttpStatusCode.OK, status);
        return WebUtility.HtmlDecode(body);
    }

    private async Task<ShellSite> SiteAsync()
    {
        var site = await ShellSite.StartAsync(mongo.NewContext());
        await site.Services.GetRequiredService<DemoDataService>().ResetAsync(DemoRig.Who);
        await ToDoPageViewTests.AddTeamAsync(site);
        return site;
    }

    /// <summary>A guest with one battery of Demo North named, until next year.</summary>
    private static async Task AddGuestAsync(ShellSite site)
    {
        await site.Services.GetRequiredService<ClusterRepository>().UpsertUserAsync(GuestEmail, "Gus Guest", ["member"], BCrypt.Net.BCrypt.HashPassword("guest-password-123456", 4));
        var named = (await Packs(site).Find(new BsonDocument("Values.batterySerialNumber.Value", "DEMO-C7M-0001")).FirstAsync())["_id"].AsString;
        Assert.True(await site.Services.GetRequiredService<GuestGrants>().AddAsync(
            new GuestGrant { Id = "grant-lists", ClusterId = "demo-north", Email = GuestEmail, PackIds = [named], EndDate = DateTime.UtcNow.AddDays(200).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), GrantedBy = Team },
            Team));
    }

    private static IMongoCollection<BsonDocument> Packs(ShellSite site) =>
        site.Services.GetRequiredService<MongoContext>().Database!.GetCollection<BsonDocument>("dpp_packs");

    /// <summary>The serial numbers on every page of a list: the first page says how many rows it has (an empty list says none).</summary>
    private static async Task<string[]> EveryPageAsync(ShellSite site, string path, string email)
    {
        var first = await PageAsync(site, path, email);
        var serials = Serials(first).ToList();
        if (serials.Count == 0)
        {
            return [];
        }

        var total = int.Parse(Regex.Match(first, "of (\\d+) batter").Groups[1].Value, CultureInfo.InvariantCulture);
        for (var page = 2; page <= (total + 49) / 50; page++)
        {
            serials.AddRange(Serials(await PageAsync(site, $"{path}{(path.Contains('?', StringComparison.Ordinal) ? '&' : '?')}page={page}", email)));
        }

        Assert.Equal(total, serials.Count);
        return serials.Order(StringComparer.Ordinal).ToArray();
    }

    /// <summary>Copies of the demo's draft battery.</summary>
    private static async Task AddDraftsAsync(ShellSite site, int count, string prefix)
    {
        var packs = Packs(site);
        var draft = await packs.Find(new BsonDocument("Values.batterySerialNumber.Value", "DEMO-C7M-0002")).FirstAsync();
        for (var number = 1; number <= count; number++)
        {
            await packs.InsertOneAsync(Copy(draft, prefix, number));
        }
    }

    /// <summary>Copies of a published battery and its passport versions, as batteries of a cluster.</summary>
    private static async Task AddPublishedAsync(ShellSite site, string serial, int count, string prefix, string clusterId)
    {
        var packs = Packs(site);
        var versions = site.Services.GetRequiredService<MongoContext>().Database!.GetCollection<BsonDocument>("dpp_passport_versions");
        var source = await packs.Find(new BsonDocument("Values.batterySerialNumber.Value", serial)).FirstAsync();
        var published = await versions.Find(new BsonDocument("PackId", source["_id"])).ToListAsync();
        for (var number = 1; number <= count; number++)
        {
            var copy = Copy(source, prefix, number);
            copy["ClusterId"] = clusterId;
            await packs.InsertOneAsync(copy);
            foreach (var version in published)
            {
                var next = version.DeepClone().AsBsonDocument;
                next["_id"] = $"{version["_id"].AsString}-{prefix}{number:00}";
                next["PackId"] = copy["_id"];
                next["DigitalProductPassportId"] = $"{version["DigitalProductPassportId"].AsString}-{prefix}{number:00}";
                await versions.InsertOneAsync(next);
            }
        }
    }

    /// <summary>A pack as another battery: its own serial number and ID, since lists show one row per battery.</summary>
    private static BsonDocument Copy(BsonDocument pack, string prefix, int number)
    {
        var copy = pack.DeepClone().AsBsonDocument;
        copy["_id"] = $"pack-{prefix}-{number:00}";
        copy["ItemKey"] = $"{prefix}{number:00}";
        copy["Values"]["batterySerialNumber"]["Value"] = $"DEMO-{prefix}-{number:00}";
        var identifier = copy["Values"]["uniqueProductIdentifier"]["Value"].AsString;
        copy["Values"]["uniqueProductIdentifier"]["Value"] = $"{identifier}-{prefix}{number:00}";
        return copy;
    }

    public static TheoryData<string, string> Lists => new()
    {
        { "/admin/batteries", Team },
        { "/registry", Team },
        { "/registry", NorthUser },
        { "/registry", GuestEmail },
        { "/registry", Msa },
        { "/registry", Repair },
        { "/cluster-admin/batteries", NorthAdmin },
    };

    [Theory]
    [MemberData(nameof(Lists))]
    public async Task EveryChoiceOffered_ShouldNarrowTheReadersOwnList_ToAsManyAsItSays(string path, string email)
    {
        await using var site = await SiteAsync();
        await AddGuestAsync(site);

        var plain = await PageAsync(site, path, email);
        var all = await EveryPageAsync(site, path, email);
        Assert.NotEmpty(all);

        var filters = Filters(plain);
        Assert.Contains("status", filters.Keys);
        foreach (var (name, choices) in filters)
        {
            foreach (var (value, count) in choices)
            {
                var narrowed = await EveryPageAsync(site, $"{path}?{name}={Uri.EscapeDataString(value)}", email);
                Assert.Equal(count, narrowed.Length);
                Assert.Subset(all.ToHashSet(StringComparer.Ordinal), narrowed.ToHashSet(StringComparer.Ordinal));
            }
        }
    }

    [Theory]
    [InlineData(Msa, "cluster=demo-north")]
    [InlineData(Repair, "cluster=demo-fleet")]
    [InlineData(Msa, "status=draft")]
    [InlineData(NorthUser, "status=draft")]
    [InlineData(NorthUser, "status=waiting")]
    [InlineData(NorthUser, "cluster=demo-south")]
    [InlineData(NorthAdmin, "cluster=demo-fleet&status=inactive")]
    [InlineData(GuestEmail, "cluster=demo-south&model=Core&status=draft")]
    public async Task AnAddressWithAFilterTheReaderIsNotOffered_ShouldShowTheirOwnListAndNothingElse(string email, string query)
    {
        await using var site = await SiteAsync();
        await AddGuestAsync(site);

        var list = email == NorthAdmin ? "/cluster-admin/batteries" : "/registry"; // a customer admin's one list (decision 124)
        var plain = await PageAsync(site, list, email);
        var asked = await PageAsync(site, $"{list}?{query}", email);

        Assert.Equal(Serials(plain), Serials(asked));
        Assert.Equal(Filters(plain).Keys, Filters(asked).Keys);
    }

    [Theory]
    [InlineData(Msa)]
    [InlineData(Repair)]
    public async Task AReaderWithoutTheCustomerColumn_ShouldGetNoCustomerFilter(string email)
    {
        await using var site = await SiteAsync();

        var body = await PageAsync(site, "/registry", email);

        Assert.DoesNotContain("name=\"cluster\"", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Demo North Operations", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheTeamsList_ShouldShowFiftyAPage_AndKeepTheFiltersOnItsPagerLinks()
    {
        await using var site = await SiteAsync();
        await AddDraftsAsync(site, 60, "MORE");

        var first = await PageAsync(site, "/admin/batteries", Team);
        var second = await PageAsync(site, "/admin/batteries?page=2", Team);

        Assert.Equal(50, Serials(first).Length);
        Assert.Equal(18, Serials(second).Length);
        Assert.Equal(68, Serials(first).Concat(Serials(second)).Distinct().Count());
        Assert.Contains("1–50 of 68 batteries", first, StringComparison.Ordinal);
        Assert.Contains("51–68 of 68 batteries", second, StringComparison.Ordinal);
        Assert.Contains("href=\"/admin/batteries?page=2\"", first, StringComparison.Ordinal);

        var drafts = await PageAsync(site, "/admin/batteries?status=draft&model=Compact%207M", Team);
        Assert.Contains("1–50 of 61 batteries that match", drafts, StringComparison.Ordinal);
        Assert.Contains("href=\"/admin/batteries?status=draft&model=Compact%207M&page=2\"", drafts, StringComparison.Ordinal);
        Assert.Contains("<a href=\"/admin/batteries\">Clear filters</a>", drafts, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("-3", "1–50 of 68 batteries")]
    [InlineData("0", "1–50 of 68 batteries")]
    [InlineData("999999999", "51–68 of 68 batteries")]
    [InlineData("2147483647", "51–68 of 68 batteries")]
    [InlineData("99999999999999999999", "1–50 of 68 batteries")]
    [InlineData("two", "1–50 of 68 batteries")]
    public async Task ATypedPageNumber_ShouldStayInsideTheList(string page, string line)
    {
        await using var site = await SiteAsync();
        await AddDraftsAsync(site, 60, "MORE");

        var body = await PageAsync(site, $"/admin/batteries?page={page}", Team);

        Assert.Contains(line, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACustomerAdmin_OnPageTwoOfAFilter_ShouldSeeOnlyTheirOwn()
    {
        await using var site = await SiteAsync();
        var published = Serials(await PageAsync(site, "/cluster-admin/batteries?status=active", NorthAdmin))[0];
        await AddPublishedAsync(site, published, 60, "NORTH", "demo-north");
        await AddPublishedAsync(site, published, 60, "SOUTH", "demo-south");

        var own = await EveryPageAsync(site, "/cluster-admin/batteries?status=active", NorthAdmin);
        var second = await PageAsync(site, "/cluster-admin/batteries?status=active&page=2", NorthAdmin);

        Assert.Contains($"51–{own.Length} of {own.Length} batteries that match", second, StringComparison.Ordinal);
        Assert.Equal(own.Length - 50, Serials(second).Length);
        Assert.Equal(60, own.Count(serial => serial.StartsWith("DEMO-NORTH-", StringComparison.Ordinal)));
        Assert.DoesNotContain(own, serial => serial.StartsWith("DEMO-SOUTH-", StringComparison.Ordinal));
        Assert.Contains("href=\"/cluster-admin/batteries?status=active\"", second, StringComparison.Ordinal); // back to page 1, still filtered
    }

    [Fact]
    public async Task ASearchAndAFilterThatFindNothing_ShouldNameBoth()
    {
        await using var site = await SiteAsync();

        var body = await PageAsync(site, "/registry?q=nothing-like-this&status=active", Msa);

        Assert.Contains("No battery matches this search and these filters.", body, StringComparison.Ordinal);
    }

    [Fact]
    public void AListWithoutFilters_ShouldCountEveryRowItDraws()
    {
        var rows = Enumerable.Range(1, 60).Select(number => new BatteryRow($"pack-{number}", $"S-{number}", $"id-{number}", "Family", "Model", "Batch", null, "", null)).ToArray();
        var list = new BatteryListView("/registry", "", rows, false, _ => "", _ => null!, _ => false);

        Assert.Equal(60, list.Shown.Count);
        Assert.Equal("1–60 of 60 batteries", list.CountLine);
    }

    [Fact]
    public async Task ASingleListPage_ShouldHaveNoPager()
    {
        await using var site = await SiteAsync();

        var body = await PageAsync(site, "/admin/batteries", Team);

        Assert.DoesNotContain("bp-pager", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASearchThatFindsNothing_ShouldSayWhat_AndOfferToClearIt()
    {
        await using var site = await SiteAsync();

        var body = await PageAsync(site, "/registry?q=nothing-like-this", Msa);

        Assert.Contains("No battery matches “nothing-like-this”.", body, StringComparison.Ordinal);
        Assert.Contains("<a href=\"/registry\">Clear filters</a>", body, StringComparison.Ordinal);
        Assert.Contains("name=\"status\"", body, StringComparison.Ordinal); // the filters stay in sight
    }

    [Fact]
    public async Task TheListOfBatteriesNotInTheRegistry_ShouldStayThatListWhileFiltering()
    {
        await using var site = await SiteAsync();

        var body = await PageAsync(site, "/admin/batteries?registry=missing", Team);

        Assert.Contains("<input type=\"hidden\" name=\"registry\" value=\"missing\" />", body, StringComparison.Ordinal);
    }
}
