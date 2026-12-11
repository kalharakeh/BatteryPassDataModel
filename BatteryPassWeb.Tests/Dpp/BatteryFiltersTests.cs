using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Finding U10: the battery lists narrow by Status, Cluster (or Customer) and Model, each choice with its count, and show
/// 50 a page. The step works on the rows the reader may already see, so it can only narrow them.
/// </summary>
public sealed class BatteryFiltersTests
{
    private static PassportVersion Version(string status) => new()
    {
        Id = "version-" + status,
        PackId = "pack",
        Number = 1,
        DigitalProductPassportId = "id",
        DppStatus = status,
        PublishedAtUtc = new DateTime(2026, 11, 3, 12, 0, 0, DateTimeKind.Utc),
        LastUpdatedUtc = new DateTime(2026, 11, 3, 12, 0, 0, DateTimeKind.Utc),
        PublishedBy = "team",
        StaticCore = null!,
        Proof = null!,
    };

    private static BatteryRow Row(string serial, string? cluster = "north", string model = "Core", string status = "active", string family = "Core family", bool waiting = false) =>
        new("pack-" + serial, serial, "https://example.test/" + serial, family, model, "2026 · Plant", cluster,
            cluster is null ? string.Empty : "Customer " + cluster,
            status == DppStatuses.Active ? Version(status) : null)
        {
            Latest = status == "draft" ? null : Version(status),
            ChangesWaiting = waiting,
        };

    private static readonly BatteryRow[] Rows =
    [
        Row("A1"),
        Row("A2", waiting: true),
        Row("A3", cluster: "south", model: "Compact"),
        Row("A4", cluster: "south", status: "draft"),
        Row("A5", cluster: null, model: "Compact", status: DppStatuses.Invalid),
        Row("A6", status: DppStatuses.MarkedForDeletion),
        Row("A7", status: DppStatuses.Inactive),
    ];

    private static BatteryFiltering Team(BatteryPick pick, int size = ListPages.Size) =>
        BatteryFilters.Apply(Rows, Rows, pick, teamStatuses: true, showClusters: true, "Cluster", size);

    private static string[] Serials(BatteryFiltering filtering) => filtering.Page.Items.Select(row => row.SerialNumber).ToArray();

    private static string[] Words(IEnumerable<FilterChoice> choices) => choices.Select(choice => $"{choice.Words} ({choice.Count})").ToArray();

    [Fact]
    public void TheTeamsList_ShouldOfferEachStatusClusterAndModel_WithItsCount()
    {
        var filtering = Team(new BatteryPick());

        Assert.Equal(["Draft (1)", "Active (3)", "Changes waiting (1)", "Inactive (1)", "Invalid (1)", "Marked for deletion (1)"], Words(filtering.Statuses));
        Assert.Equal(["Customer north (4)", "Customer south (2)", "No cluster yet (1)"], Words(filtering.Clusters));
        Assert.Equal(["Compact (2)", "Core (5)"], Words(filtering.Models));
        Assert.Equal(7, filtering.Page.Total);
        Assert.False(filtering.Picked);
    }

    [Theory]
    [InlineData("draft", "A4")]
    [InlineData("active", "A1,A2,A3")]
    [InlineData("waiting", "A2")]
    [InlineData("inactive", "A7")]
    [InlineData("invalid", "A5")]
    [InlineData("marked", "A6")]
    public void AStatus_ShouldKeepItsBatteries(string status, string serials)
    {
        var filtering = Team(new BatteryPick(Status: status));

        Assert.Equal(serials.Split(','), Serials(filtering));
        Assert.True(filtering.Picked);
        Assert.Equal(status, filtering.Status);
    }

    [Fact]
    public void PickedFilters_ShouldNarrowTogether_AndEachChoiceCountWhatPickingItWouldGive()
    {
        var filtering = Team(new BatteryPick(Cluster: "south", Model: "Compact"));

        Assert.Equal(["A3"], Serials(filtering));
        // The status counts follow the cluster and model picked; the cluster counts the model; the model counts the cluster.
        Assert.Equal(["Draft (0)", "Active (1)", "Changes waiting (0)", "Inactive (0)", "Invalid (0)", "Marked for deletion (0)"], Words(filtering.Statuses));
        Assert.Equal(["Customer north (0)", "Customer south (1)", "No cluster yet (1)"], Words(filtering.Clusters));
        Assert.Equal(["Compact (1)", "Core (1)"], Words(filtering.Models));
    }

    [Fact]
    public void BatteriesWithoutACluster_ShouldHaveAChoiceOfTheirOwn()
    {
        Assert.Equal(["A5"], Serials(Team(new BatteryPick(Cluster: BatteryFilters.NoCluster))));
    }

    [Fact]
    public void EveryChoice_ShouldGiveAsManyBatteriesAsItSays()
    {
        var offered = Team(new BatteryPick());

        Assert.All(offered.Statuses, choice => Assert.Equal(choice.Count, Team(new BatteryPick(Status: choice.Value)).Page.Total));
        Assert.All(offered.Clusters, choice => Assert.Equal(choice.Count, Team(new BatteryPick(Cluster: choice.Value)).Page.Total));
        Assert.All(offered.Models, choice => Assert.Equal(choice.Count, Team(new BatteryPick(Model: choice.Value)).Page.Total));
    }

    [Theory]
    [InlineData("draft")]
    [InlineData("waiting")]
    [InlineData("inactive")]
    [InlineData("nonsense")]
    public void AListThatNeverShowsAStatus_ShouldNotTakeItFromTheAddress(string status)
    {
        var filtering = BatteryFilters.Apply(Rows, Rows, new BatteryPick(Status: status), teamStatuses: false, showClusters: true, "Customer");

        Assert.Equal(["active", "invalid", "marked"], filtering.Statuses.Select(choice => choice.Value));
        Assert.Equal(string.Empty, filtering.Status);
        Assert.Equal(7, filtering.Page.Total);
    }

    [Fact]
    public void AReaderWhoSeesNoClusters_ShouldNotFilterByOne_EvenByTheAddress()
    {
        var filtering = BatteryFilters.Apply(Rows, Rows, new BatteryPick(Cluster: "south"), teamStatuses: false, showClusters: false, "Customer");

        Assert.Empty(filtering.Clusters);
        Assert.Equal(string.Empty, filtering.Cluster);
        Assert.Equal(7, filtering.Page.Total);
    }

    [Theory]
    [InlineData("elsewhere", null)]
    [InlineData(null, "No such model")]
    public void AValueTheReaderIsNotOffered_ShouldBeLeftAside(string? cluster, string? model)
    {
        var filtering = Team(new BatteryPick(Cluster: cluster, Model: model));

        Assert.False(filtering.Picked);
        Assert.Equal(7, filtering.Page.Total);
    }

    [Fact]
    public void AFilterWithOneChoice_ShouldNotBeShown()
    {
        BatteryRow[] one = [Row("B1"), Row("B2")];

        var filtering = BatteryFilters.Apply(one, one, new BatteryPick(), teamStatuses: false, showClusters: true, "Customer");

        Assert.Empty(filtering.Clusters);
        Assert.Empty(filtering.Models);
        Assert.NotEmpty(filtering.Statuses);
    }

    [Fact]
    public void TheSearch_ShouldNarrowTheCounts_ButNotTakeAwayAChoice()
    {
        BatteryRow[] found = [Rows[0]]; // the search keeps A1 only

        var filtering = BatteryFilters.Apply(found, Rows, new BatteryPick(Cluster: "south"), teamStatuses: true, showClusters: true, "Cluster");

        Assert.Equal("south", filtering.Cluster); // still picked, and it finds nothing
        Assert.Equal(0, filtering.Page.Total);
        Assert.Equal(["Customer north (1)", "Customer south (0)", "No cluster yet (0)"], Words(filtering.Clusters));
    }

    [Fact]
    public void ModelsOfTheSameName_ShouldBeToldApartByTheirFamily()
    {
        BatteryRow[] rows = [Row("C1", family: "Old"), Row("C2", family: "New"), Row("C3", model: "Compact")];

        var filtering = BatteryFilters.Apply(rows, rows, new BatteryPick(Model: "Core · New"), teamStatuses: true, showClusters: true, "Cluster");

        Assert.Equal(["Compact (1)", "Core · New (1)", "Core · Old (1)"], Words(filtering.Models));
        Assert.Equal(["C2"], Serials(filtering));
    }

    [Theory]
    [InlineData(null, 1, "A1,A2,A3", 1, 3)]
    [InlineData(2, 2, "A4,A5,A6", 4, 6)]
    [InlineData(3, 3, "A7", 7, 7)]
    [InlineData(99, 3, "A7", 7, 7)]
    [InlineData(0, 1, "A1,A2,A3", 1, 3)]
    [InlineData(-4, 1, "A1,A2,A3", 1, 3)]
    public void Pages_ShouldKeepTheListsOrder_AndStayInsideIt(int? asked, int number, string serials, int first, int last)
    {
        var page = Team(new BatteryPick(Page: asked), size: 3).Page;

        Assert.Equal(number, page.Number);
        Assert.Equal(3, page.Pages);
        Assert.Equal(7, page.Total);
        Assert.Equal(serials.Split(','), page.Items.Select(row => row.SerialNumber));
        Assert.Equal(first, page.First);
        Assert.Equal(last, page.Last);
    }

    [Fact]
    public void APageHolds_FiftyBatteries()
    {
        var many = Enumerable.Range(1, 101).Select(number => Row($"M{number:000}")).ToArray();

        var filtering = BatteryFilters.Apply(many, many, new BatteryPick(Page: 3), teamStatuses: true, showClusters: true, "Cluster");

        Assert.Equal(50, ListPages.Size);
        Assert.Equal(3, filtering.Page.Pages);
        Assert.Equal("M101", Assert.Single(filtering.Page.Items).SerialNumber);
    }

    [Fact]
    public void AnEmptyList_ShouldBeOnePageOfNothing()
    {
        var filtering = BatteryFilters.Apply([], [], new BatteryPick(Page: 2), teamStatuses: true, showClusters: true, "Cluster");

        Assert.Equal((1, 1, 0, 0, 0), (filtering.Page.Number, filtering.Page.Pages, filtering.Page.Total, filtering.Page.First, filtering.Page.Last));
    }

    [Theory]
    [InlineData(1, 1, "1")]
    [InlineData(2, 7, "1,2,3,4,5,6,7")]
    [InlineData(1, 20, "1,2,3,4,…,20")]
    [InlineData(5, 20, "1,…,4,5,6,…,20")]
    [InlineData(4, 20, "1,2,3,4,5,…,20")]
    [InlineData(20, 20, "1,…,17,18,19,20")]
    public void ThePager_ShouldShortenALongRowOfPages(int page, int pages, string shown) =>
        Assert.Equal(shown, string.Join(",", ListPages.Numbers(page, pages).Select(number => number?.ToString() ?? "…")));
}
