using BatteryPassWeb.Dpp.Identifiers;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Demo;
using Microsoft.Extensions.DependencyInjection;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Decision 96: the Battery IDs Excel export carries each row's QR code as a picture, so that labels can be printed
/// before the passports exist. No QR decoder is among the test packages, so a picture is compared byte for byte with
/// what the app's own <see cref="PassportQrCodeService"/> draws for the address in that picture's row.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class BatteryIdExportPicturesTests(MongoFixture mongo)
{
    private const string Who = DemoRig.Who;
    private const string Base = "https://www.sib-scania-eubp.eu";
    private static readonly string[] Todays = ["Serial number", "Battery ID", "QR code address", "Model", "Reference", "Released by", "Released (UTC)", "Status"];
    private static readonly PassportQrCodeService QrCodes = new();

    /// <summary>110 pixels in the drawing's units (9,525 to a pixel).</summary>
    private const long Side = 110 * 9525;

    private async Task<(DemoRig Rig, IReadOnlyList<ReleasedBatteryId> Items, XlsxPictures Book)> ExportedAsync(params string[] serials)
    {
        var rig = await DemoRig.StartAsync(mongo, dunsIds: true);
        var pool = rig.Services.GetRequiredService<BatteryIdPool>();
        var release = await pool.ReleaseAsync(Who, new ReleaseRequest("PO labels", null, [], string.Join('\n', serials)));
        Assert.True(release.Done, release.Problem);
        var items = await pool.ListAsync(new ReleasedIdFilter(Reference: release.ReleaseId, Voided: true));
        return (rig, items, XlsxPictures.Read(BatteryIdPool.Export(items, new Dictionary<string, string>())));
    }

    [Fact]
    public async Task TheExport_ShouldPutEachRowsQrCodeInThatRow_HoldingThatRowsAddress()
    {
        // Released in another order than the list sorts them, so that a picture one row off is seen.
        var (rig, items, book) = await ExportedAsync("VPC8C05s-00059", "VPC7C05-01120", "VPC8C05-02492", "VPC7C05-01119");
        using var _ = rig;

        Assert.Equal("QR code", book.Rows[1]["I"]);
        Assert.Equal(items.Count, book.Pictures.Count);
        Assert.Equal(Enumerable.Range(2, items.Count), book.Pictures.Select(picture => picture.Row).Order());
        foreach (var picture in book.Pictures)
        {
            var row = book.Rows[picture.Row];
            Assert.Equal(8, picture.Column); // column I, the QR code's
            Assert.Equal(QrCodes.GeneratePng(row["C"]), picture.Image);
            Assert.Equal($"QR code of {row["A"]}", picture.Description);
            Assert.Equal((Side, Side), (picture.Width, picture.Height));
            Assert.Equal(86, book.Heights[picture.Row]); // the row holds the whole picture
        }

        Assert.Equal(items.Count, book.Pictures.Select(picture => Convert.ToHexString(picture.Image)).Distinct().Count());
        Assert.False(book.Heights.ContainsKey(1)); // the header row stays as it was
        // Without a sheet view, Excel on a screen scaled to 150 % draws a set height at two thirds, over the next row.
        Assert.True(book.HasView);
    }

    [Fact]
    public async Task ACore800sSerial_ShouldKeepItsSmallS_InItsRowAndItsQrCode()
    {
        var (rig, _, book) = await ExportedAsync("VPC8C05s-00002");
        using var _ = rig;

        var row = book.Rows[2];
        Assert.Equal("VPC8C05s-00002", row["A"]);
        Assert.Equal("UN778474481-VPC8C05s-00002", row["B"]);
        Assert.Equal($"{Base}/25S/UN778474481-VPC8C05s-00002", row["C"]);
        var picture = Assert.Single(book.Pictures);
        Assert.Equal(QrCodes.GeneratePng($"{Base}/25S/UN778474481-VPC8C05s-00002"), picture.Image);
        Assert.NotEqual(QrCodes.GeneratePng($"{Base}/25S/UN778474481-VPC8C05S-00002"), picture.Image);
    }

    [Fact]
    public async Task TheExport_ShouldKeepTodaysColumnsAndValues_WithTheQrCodeLast()
    {
        var (rig, items, book) = await ExportedAsync("VPC8C05-04437", "VPC8C05-04438");
        using var _ = rig;

        Assert.Equal([.. Todays, "QR code"], Cells(book.Rows[1]));
        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            var row = book.Rows[index + 2];
            Assert.Equal(
                [item.SerialNumber, IdentifierForms.Display(item.Identifier), item.Identifier, "Any model", "PO labels", Who],
                new[] { row["A"], row["B"], row["C"], row["D"], row["E"], row["F"] });
            Assert.Equal(item.ReleasedAtUtc, DateTime.FromOADate(double.Parse(row["G"], System.Globalization.CultureInfo.InvariantCulture)), TimeSpan.FromMilliseconds(1));
            Assert.Equal("Available", row["H"]);
            Assert.False(row.ContainsKey("I")); // the picture sits over an empty cell
        }
    }

    [Fact]
    public void AnExportWithoutReleases_ShouldStillWork_WithItsHeadingsAndNoPictureParts()
    {
        var book = XlsxPictures.Read(BatteryIdPool.Export([], new Dictionary<string, string>()));

        Assert.Equal([.. Todays, "QR code"], Cells(Assert.Single(book.Rows).Value));
        Assert.Empty(book.Pictures);
        Assert.Equal(
            ["[Content_Types].xml", "_rels/.rels", "docProps/app.xml", "docProps/core.xml", "xl/_rels/workbook.xml.rels", "xl/styles.xml", "xl/workbook.xml", "xl/worksheets/sheet1.xml"],
            book.Parts.Keys.Order(StringComparer.Ordinal));
    }

    private static string[] Cells(Dictionary<string, string> row) =>
        row.OrderBy(cell => cell.Key, StringComparer.Ordinal).Select(cell => cell.Value).ToArray();
}
