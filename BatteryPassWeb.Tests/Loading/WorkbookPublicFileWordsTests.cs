using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Loading;

namespace BatteryPassWeb.Tests.Loading;

/// <summary>
/// Decision 101 (package D5, item 3): the empty workbook tells the owner that a public document may be a web link or a
/// file sent with the Excel, on each public line of "Documents and links" and in the Read me.
/// </summary>
public sealed class WorkbookPublicFileWordsTests
{
    public const string PublicWay = "A public web link, or a file you send with this Excel";

    private static XlsxBook Book()
    {
        var (book, problem) = XlsxReader.Read(LoadTemplate.Bytes());
        Assert.Null(problem);
        return book!;
    }

    [Fact]
    public void EveryPublicLine_ShouldSayItIsALinkOrAFile_AndEveryRestrictedLineAFile()
    {
        var sheet = Book().Sheet(LoadFields.DocumentSheet)!;
        var how = Enumerable.Range(1, 20).Single(column => sheet.Text(1, column) == "How it is sent");
        var lines = Enumerable.Range(2, sheet.LastRow - 1)
            .Select(row => (Key: sheet.Text(row, 1), How: sheet.Text(row, how)))
            .Where(line => line.Key.StartsWith("doc|", StringComparison.Ordinal))
            .Select(line => (Property: line.Key.Split('|')[3], line.How))
            .ToArray();

        Assert.Equal(39, lines.Length);
        Assert.All(lines.Where(line => DppLinks.PublicDocumentProperties.Contains(line.Property)), line => Assert.Equal(PublicWay, line.How));
        Assert.All(lines.Where(line => DppLinks.RestrictedDocumentProperties.Contains(line.Property)), line => Assert.Equal("A file you send with this Excel (PDF, PNG or JPEG, up to 10 MB)", line.How));
        Assert.Equal(24, lines.Count(line => line.How == PublicWay));
    }

    [Fact]
    public void TheReadMesDocumentsLine_ShouldSayAPublicDocumentMayBeAFile()
    {
        var sheet = Book().Sheet("Read me")!;
        var row = Enumerable.Range(1, sheet.LastRow).Single(row => sheet.Text(row, 2) == "Documents");
        var text = sheet.Text(row, 3);

        Assert.Contains("a web link (https://...), or the name of a file you send with this Excel", text, StringComparison.Ordinal);
        Assert.DoesNotContain("no link yet", text, StringComparison.Ordinal);
        Assert.DoesNotContain("stores only the address", text, StringComparison.Ordinal);
    }
}
