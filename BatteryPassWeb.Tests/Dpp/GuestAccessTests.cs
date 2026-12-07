using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Catalog;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// R13 (E6a): the guest reader, "a third party acting on the purchaser's behalf". On a battery named in an open grant a
/// guest reads as the battery's own cluster user; anywhere else as a visitor. The end date counts to its last minute in
/// Stockholm.
/// </summary>
public sealed class GuestAccessTests
{
    internal const string NamedPack = "pack-named";
    internal const string OtherPack = "pack-other";
    internal const string Batch = "batch-named";
    internal const string Model = "model-named";

    /// <summary>A guest whose open grant names <see cref="NamedPack"/> of <paramref name="cluster"/>.</summary>
    internal static Reader Guest(string cluster = AudienceRulesTests.OwnCluster) =>
        new(new HashSet<ReaderRole>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase), "guest@example.com")
        {
            Guest = new GuestReach(
                new Dictionary<string, string>(StringComparer.Ordinal) { [NamedPack] = cluster },
                new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal) { [Batch] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { cluster } },
                new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal) { [Model] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { cluster } }),
        };

    [Theory]
    [InlineData(ReaderRole.MarketSurveillance)]
    [InlineData(ReaderRole.NotifiedBody)]
    [InlineData(ReaderRole.Commission)]
    [InlineData(ReaderRole.LiRepair)]
    [InlineData(ReaderRole.LiRecycling)]
    [InlineData(ReaderRole.LiTreatment)]
    public void AReaderOfEveryPublishedBattery_ShouldNotGetTheCustomerColumnByBeingAGuest(ReaderRole role)
    {
        // Review S1: being a guest of one customer shows a guest-only reader that customer, not every battery's customer.
        Assert.False(BatteryPassWeb.Dpp.Pages.RegistryList.ShowsClusters(Guest() with { Roles = new HashSet<ReaderRole> { role } }));
        Assert.True(BatteryPassWeb.Dpp.Pages.RegistryList.ShowsClusters(Guest()));
    }

    [Fact]
    public void TheZone_ShouldBeStockholmsAndNeverTheServersOwn()
    {
        // Review N5: no silent fall-back to the server's zone; the zone is read when the services are added (at start).
        Assert.Contains(GuestAccess.Zone.Id, new[] { "Europe/Stockholm", "W. Europe Standard Time" });
        var source = File.ReadAllText(DppTestFiles.RepoFile("web", "Dpp", "Access", "GuestAccess.cs"));
        Assert.DoesNotContain("TimeZoneInfo.Local", source, StringComparison.Ordinal);
        var wiring = File.ReadAllText(DppTestFiles.RepoFile("web", "Dpp", "DppServiceCollectionExtensions.cs"));
        Assert.Contains("GuestAccess.Zone", wiring, StringComparison.Ordinal);
    }

    [Fact]
    public void OnANamedBattery_AGuestShouldReadAsItsClusterUser()
    {
        var reader = GuestAccess.On(Guest(), NamedPack);

        Assert.Equal([ReaderRole.ClusterUser], reader.Roles);
        Assert.Equal([AudienceRulesTests.OwnCluster], reader.ClusterIds);
        Assert.Equal("guest@example.com", reader.Who);
        Assert.True(AudienceRules.MaySee(reader, AttributeCatalog.ByNumber(63), [AudienceRulesTests.OwnCluster]));
        Assert.True(AudienceRules.MaySeePurchaserData(reader, [AudienceRulesTests.OwnCluster]));
    }

    [Fact]
    public void OnAnyOtherBattery_AGuestShouldReadAsAVisitor()
    {
        var reader = GuestAccess.On(Guest(), OtherPack);

        Assert.Empty(reader.Roles);
        Assert.Empty(reader.ClusterIds);
        Assert.All(AttributeCatalog.All, attribute =>
            Assert.Equal(attribute.Audience == Audience.Public, AudienceRules.MaySee(reader, attribute, [AudienceRulesTests.OwnCluster])));
        Assert.False(AudienceRules.MaySeePurchaserData(reader, [AudienceRulesTests.OwnCluster]));
    }

    [Fact]
    public void ANamedBatterysModelAndBatch_ShouldReadAsTheClusterUsersToo()
    {
        Assert.Equal([ReaderRole.ClusterUser], GuestAccess.OnModel(Guest(), Model).Roles);
        Assert.Equal([ReaderRole.ClusterUser], GuestAccess.OnBatch(Guest(), Batch).Roles);
        Assert.Empty(GuestAccess.OnModel(Guest(), "another-model").Roles);
        Assert.Empty(GuestAccess.OnBatch(Guest(), "another-batch").Roles);
    }

    [Fact]
    public void AReaderWithoutAGrant_ShouldStayAsItIs()
    {
        var user = Reader.With("user@example.com", ReaderRole.ClusterUser, "north");

        Assert.Same(user, GuestAccess.On(user, NamedPack));
        Assert.Same(Reader.Anonymous, GuestAccess.On(Reader.Anonymous, NamedPack));
        Assert.False(GuestAccess.IsGuest(user));
        Assert.True(GuestAccess.IsGuest(Guest()));
    }

    [Theory]
    [InlineData("2026-12-10T22:59:00Z", true)] // 23:59 in Stockholm (winter time, UTC+1) on the end date
    [InlineData("2026-12-10T23:00:00Z", false)] // midnight in Stockholm: the day after
    [InlineData("2026-12-09T12:00:00Z", true)]
    public void AGrant_ShouldBeOpenToTheEndOfItsEndDateInStockholm(string now, bool open) =>
        Assert.Equal(open, GuestAccess.IsOpen(new DateOnly(2026, 12, 10), DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void InSummerTime_TheEndShouldStillBeStockholmsMidnight()
    {
        Assert.True(GuestAccess.IsOpen(new DateOnly(2027, 6, 10), DateTimeOffset.Parse("2027-06-10T21:59:00Z", System.Globalization.CultureInfo.InvariantCulture)));
        Assert.False(GuestAccess.IsOpen(new DateOnly(2027, 6, 10), DateTimeOffset.Parse("2027-06-10T22:00:00Z", System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData("2026-12-07", GuestAccess.EndDateTooSoon)] // today
    [InlineData("2026-12-06", GuestAccess.EndDateTooSoon)]
    [InlineData("2026-12-08", null)] // tomorrow
    [InlineData("2027-12-07", null)] // a year ahead
    [InlineData("2027-12-08", GuestAccess.EndDateTooFar)]
    public void TheEndDate_ShouldBeFromTomorrowToAYearAhead(string endDate, string? problem)
    {
        // 7 Dec 2026, 23:30 in Stockholm: still the 7th there, already the 8th nowhere it matters.
        var now = DateTimeOffset.Parse("2026-12-07T22:30:00Z", System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(problem, GuestAccess.EndDateProblem(DateOnly.ParseExact(endDate, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), now));
        Assert.Equal(12, GuestAccess.MaxMonths);
    }

    [Fact]
    public void Today_ShouldBeStockholmsDate()
    {
        Assert.Equal(new DateOnly(2026, 12, 8), GuestAccess.Today(DateTimeOffset.Parse("2026-12-07T23:30:00Z", System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(new DateOnly(2026, 12, 7), GuestAccess.Today(DateTimeOffset.Parse("2026-12-07T22:30:00Z", System.Globalization.CultureInfo.InvariantCulture)));
    }
}
