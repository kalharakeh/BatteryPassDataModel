using System.Globalization;
using BatteryPassWeb.Dpp.Identifiers;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Decision 96: in the Battery IDs export each "QR code address" cell is a link to its address, as in the file made by
/// hand on 24 Nov, with its text unchanged.
/// </summary>
public sealed class BatteryIdExportLinksTests
{
    private const string Base = "https://www.sib-scania-eubp.eu";

    private static ReleasedBatteryId Id(string serial, string? identifier = null, string status = ReleasedIdStatuses.Available, bool test = false) => new()
    {
        Id = IdentifierForms.Clean(serial),
        SerialNumber = serial,
        Identifier = identifier ?? $"{Base}/25S/UN778474481-{serial}",
        ReleaseId = "rel-1",
        Reference = "PO links",
        Status = status,
        ReleasedBy = "team@example.test",
        ReleasedAtUtc = new DateTime(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc),
        IsDemo = test,
    };

    private static XlsxPictures Exported(params ReleasedBatteryId[] items) =>
        XlsxPictures.Read(BatteryIdPool.Export(items, new Dictionary<string, string>()));

    [Fact]
    public void EachRowsQrCodeAddress_ShouldBeALinkToThatAddress_WithItsTextUnchanged()
    {
        ReleasedBatteryId[] items = [Id("VPC8C05s-00059"), Id("VPC7C05-01120"), Id("VPC8C05-02492", status: ReleasedIdStatuses.Voided)];

        var book = Exported(items);

        Assert.Equal(["C2", "C3", "C4"], book.Links.Keys.Order(StringComparer.Ordinal));
        for (var index = 0; index < items.Length; index++)
        {
            var row = index + 2;
            Assert.Equal(items[index].Identifier, book.Rows[row]["C"]);
            Assert.Equal(items[index].Identifier, book.Links[string.Create(CultureInfo.InvariantCulture, $"C{row}")]);
            Assert.True(book.Underlined(string.Create(CultureInfo.InvariantCulture, $"C{row}"))); // it looks like a link
            Assert.False(book.Underlined(string.Create(CultureInfo.InvariantCulture, $"A{row}")));
        }

        Assert.False(book.Underlined("C1"));
        Assert.Equal(2, book.Pictures.Count); // the pictures are still there beside the links
    }

    [Fact]
    public void ATestReleasesAddresses_ShouldBeLinks_ThoughItHasNoPicture()
    {
        var book = Exported(Id("TRY-0001", $"{Base}/25S/UN778474481-TEST-TRY-0001", test: true));

        Assert.Equal($"{Base}/25S/UN778474481-TEST-TRY-0001", book.Links["C2"]);
        Assert.Empty(book.Pictures);
    }

    [Fact]
    public void AnAddressThatIsNoWebAddress_ShouldStayPlainText()
    {
        var book = Exported(Id("TEST-0001", "urn:x-battery-pass:TEST-0f8a"), Id("LBL-0001"));

        Assert.Equal("urn:x-battery-pass:TEST-0f8a", book.Rows[2]["C"]);
        Assert.Equal(["C3"], book.Links.Keys);
    }

    [Fact]
    public void ASheet_ShouldLinkNoMoreCellsThanExcelAllows()
    {
        var rows = Enumerable.Range(1, XlsxWriter.MaxLinks + 1)
            .Select(number => (IReadOnlyList<object?>)[new XlsxLink(string.Create(CultureInfo.InvariantCulture, $"{Base}/{number}"), string.Create(CultureInfo.InvariantCulture, $"{Base}/{number}"))])
            .ToArray();

        var book = XlsxPictures.Read(XlsxWriter.Write("Links", ["Address"], rows));

        Assert.Equal(65_530, book.Links.Count);
        Assert.Equal($"{Base}/65531", book.Rows[65_532]["A"]); // the cell keeps its text
    }

    [Fact]
    public void ALinksAddress_ShouldBeKeptAsItIs_WhateverItsCharacters()
    {
        const string address = "https://example.test/a?b=1&c=\"2\"";

        var book = XlsxPictures.Read(XlsxWriter.Write("Links", ["Address"], [[new XlsxLink("Open <it>", address)]]));

        Assert.Equal("Open <it>", book.Rows[2]["A"]);
        Assert.Equal(address, book.Links["A2"]);
    }
}
