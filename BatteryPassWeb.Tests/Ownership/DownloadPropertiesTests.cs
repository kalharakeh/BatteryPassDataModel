using System.IO.Compression;
using BatteryPassWeb.Dpp.Identifiers;
using BatteryPassWeb.Dpp.Loading;

namespace BatteryPassWeb.Tests.Ownership;

/// <summary>
/// The workbooks the app writes for download name the owner in their file properties (decision 142c, point 4): Author,
/// Company and the program. No cell changes. The empty product-data workbook is the file that was sent and stays byte for byte.
/// </summary>
public sealed class DownloadPropertiesTests
{
    private static Dictionary<string, string> Parts(byte[] workbook)
    {
        using var zip = new ZipArchive(new MemoryStream(workbook), ZipArchiveMode.Read);
        return zip.Entries.ToDictionary(entry => entry.FullName, entry => new StreamReader(entry.Open()).ReadToEnd());
    }

    private static byte[] Sample() => XlsxWriter.Write("Battery IDs", ["Battery ID", "Status"], [["UN778474481-VBC-1", "Released"], ["UN778474481-VBC-2", null]]);

    [Fact]
    public void WrittenWorkbook_ShouldNameTheOwnerAsAuthorCompanyAndProgram()
    {
        var parts = Parts(Sample());

        Assert.Contains("<dc:creator>Kassem Al-Harakeh</dc:creator>", parts["docProps/core.xml"], StringComparison.Ordinal);
        Assert.Contains("<Company>Kassem Al-Harakeh</Company>", parts["docProps/app.xml"], StringComparison.Ordinal);
        Assert.Contains("<Application>Battery Pass</Application>", parts["docProps/app.xml"], StringComparison.Ordinal);
        Assert.Contains("PartName=\"/docProps/core.xml\"", parts["[Content_Types].xml"], StringComparison.Ordinal);
        Assert.Contains("PartName=\"/docProps/app.xml\"", parts["[Content_Types].xml"], StringComparison.Ordinal);
        Assert.Contains("Target=\"docProps/core.xml\"", parts["_rels/.rels"], StringComparison.Ordinal);
        Assert.Contains("Target=\"docProps/app.xml\"", parts["_rels/.rels"], StringComparison.Ordinal);
    }

    [Fact]
    public void WrittenWorkbook_ShouldKeepItsCells_AndStayTheSameForTheSameRows()
    {
        var (book, problem) = XlsxReader.Read(Sample());

        Assert.Null(problem);
        Assert.Equal(Parts(Sample())["xl/worksheets/sheet1.xml"], Parts(Sample())["xl/worksheets/sheet1.xml"]);
        Assert.Contains("UN778474481-VBC-1", Parts(Sample())["xl/worksheets/sheet1.xml"], StringComparison.Ordinal);
        Assert.NotNull(book);
    }
}
