using System.Net;
using System.Text.RegularExpressions;
using BatteryPassWeb.Dpp.Identifiers;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Demo;
using BatteryPassWeb.Tests.Look;
using Microsoft.Extensions.DependencyInjection;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Decision 96: labels are for real battery IDs only. A test ID gets no label, and the export says "TEST, not for a real
/// battery" where its QR code would be, so that no test code can end up on a real pack.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class QrLabelsForRealIdsOnlyTests(MongoFixture mongo)
{
    private const string Team = "team@example.test|Team|admin";
    private const string Base = "https://www.sib-scania-eubp.eu";
    private const string Words = "TEST, not for a real battery";
    private static readonly PassportQrCodeService QrCodes = new();

    private static ReleasedBatteryId Id(string serial, string identifier, bool test, string release = "rel-1", int day = 24) => new()
    {
        Id = IdentifierForms.Clean(serial),
        SerialNumber = serial,
        Identifier = identifier,
        ReleaseId = release,
        Reference = release,
        Status = ReleasedIdStatuses.Available,
        ReleasedBy = "team@example.test",
        ReleasedAtUtc = new DateTime(2026, 11, day, 12, 0, 0, DateTimeKind.Utc),
        IsDemo = test,
    };

    private static ReleasedBatteryId Real(string serial, string release = "rel-1") => Id(serial, $"{Base}/25S/UN778474481-{serial}", test: false, release);

    private static ReleasedBatteryId Test(string serial, string release = "rel-test") => Id(serial, $"{Base}/25S/UN778474481-TEST-{serial}", test: true, release, day: 25);

    [Fact]
    public async Task TheExport_ShouldSayTest_WhereATestIdsQrCodeWouldBe()
    {
        using var rig = await DemoRig.StartAsync(mongo, dunsIds: true);
        var pool = rig.Services.GetRequiredService<BatteryIdPool>();
        Assert.True((await pool.ReleaseAsync(DemoRig.Who, new ReleaseRequest("PO real", null, [], "REAL-0001"))).Done);
        Assert.True((await pool.ReleaseAsync(DemoRig.Who, new ReleaseRequest("Trying out", null, [], "TRY-0001\nTRY-0002", IsDemo: true))).Done);
        var items = await pool.ListAsync(new ReleasedIdFilter(Demo: true));

        var book = XlsxPictures.Read(BatteryIdPool.Export(items, new Dictionary<string, string>()));

        var picture = Assert.Single(book.Pictures);
        Assert.Equal("REAL-0001", book.Rows[picture.Row]["A"]);
        Assert.Equal(QrCodes.GeneratePng(book.Rows[picture.Row]["C"]), picture.Image);
        foreach (var (number, row) in book.Rows.Where(row => row.Value["A"].StartsWith("TRY-", StringComparison.Ordinal)))
        {
            Assert.Equal(Words, row["I"]);
            Assert.False(book.Heights.ContainsKey(number));
        }

        Assert.Equal(2, book.Rows.Values.Count(row => row.GetValueOrDefault("I") == Words));
    }

    [Fact]
    public async Task TheExport_ShouldGiveAVoidedIdNoQrCode_AsItGetsNoLabel()
    {
        using var rig = await DemoRig.StartAsync(mongo, dunsIds: true);
        var pool = rig.Services.GetRequiredService<BatteryIdPool>();
        var release = await pool.ReleaseAsync(DemoRig.Who, new ReleaseRequest("PO real", null, [], "REAL-0001\nREAL-0002"));
        Assert.Null(await pool.VoidAsync(DemoRig.Who, "REAL-0002", "Label damaged"));
        var items = await pool.ListAsync(new ReleasedIdFilter(Reference: release.ReleaseId, Voided: true)); // as a release's export

        var book = XlsxPictures.Read(BatteryIdPool.Export(items, new Dictionary<string, string>()));

        Assert.Equal("REAL-0001", book.Rows[Assert.Single(book.Pictures).Row]["A"]);
        var voided = Assert.Single(book.Rows, row => row.Value["A"] == "REAL-0002");
        Assert.Equal(("Voided", "Voided, no QR code"), (voided.Value["H"], voided.Value["I"]));
        Assert.Equal($"{Base}/25S/UN778474481-REAL-0002", voided.Value["C"]); // the record stays whole
        Assert.False(book.Heights.ContainsKey(voided.Key));
    }

    [Theory]
    [InlineData("urn:x-battery-pass:TEST-0f8a")] // made while the ID settings weren't given
    [InlineData(Base + "/25S/UN778474481TEST0001")] // marked TEST in the ID, whatever its record says
    public void AnIdMarkedTest_ShouldGetNoQrCode(string identifier)
    {
        var book = XlsxPictures.Read(BatteryIdPool.Export([Id("TEST-0001", identifier, test: false)], new Dictionary<string, string>()));

        Assert.Empty(book.Pictures);
        Assert.Equal(Words, book.Rows[2]["I"]);
    }

    [Fact]
    public async Task ATestId_ShouldGetNoLabel_AndThePageSaysSo()
    {
        await using var site = await ShellSite.StartAsync(mongo.NewContext());
        await site.Services.GetRequiredService<DppStore>().ReleasedIds.InsertManyAsync([Real("LBL-0001"), Test("LBL-0002"), Test("LBL-0003")]);

        var (status, page, _) = await site.GetAsync("/admin/battery-ids/labels?demo=true", claims: Team);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(["LBL-0001"], Regex.Matches(page, "<div class=\"bp-label-serial\">(.*?)</div>").Select(serial => serial.Groups[1].Value));
        Assert.Contains("2 test IDs get no label: they are not for a real battery.", page, StringComparison.Ordinal);
        Assert.DoesNotContain("-TEST-", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATestRelease_ShouldOfferNoLabels_AndSayWhy()
    {
        await using var site = await ShellSite.StartAsync(mongo.NewContext());
        await site.Services.GetRequiredService<DppStore>().ReleasedIds.InsertManyAsync([Real("LBL-0001"), Test("TRY-0001")]);

        var release = (await site.GetAsync("/admin/battery-ids/releases/rel-test", claims: Team)).Body;
        var real = (await site.GetAsync("/admin/battery-ids/releases/rel-1", claims: Team)).Body;
        var list = (await site.GetAsync("/admin/battery-ids", claims: Team)).Body;
        var onlyTests = (await site.GetAsync("/admin/battery-ids?tab=ids&demo=true&q=TRY", claims: Team)).Body;
        var mixed = (await site.GetAsync("/admin/battery-ids?tab=ids&demo=true", claims: Team)).Body;
        var asked = (await site.GetAsync("/admin/battery-ids/labels?release=rel-test", claims: Team)).Body;

        Assert.DoesNotContain("/admin/battery-ids/labels", release, StringComparison.Ordinal);
        Assert.Contains("Test IDs get no labels, and no QR code in the export: they are not for a real battery.", release, StringComparison.Ordinal);
        Assert.DoesNotContain("Test IDs get no labels", real, StringComparison.Ordinal);
        Assert.Contains("labels?release=rel-1", list, StringComparison.Ordinal);
        Assert.DoesNotContain("labels?release=rel-test", list, StringComparison.Ordinal);
        Assert.DoesNotContain("/admin/battery-ids/labels", onlyTests, StringComparison.Ordinal);
        Assert.Contains("/admin/battery-ids/labels?demo=true", mixed, StringComparison.Ordinal);
        Assert.Contains("There is no ID here to print a label for.", asked, StringComparison.Ordinal); // by its address too
        Assert.Contains("1 test ID gets no label: it is not for a real battery.", asked, StringComparison.Ordinal);
    }
}
