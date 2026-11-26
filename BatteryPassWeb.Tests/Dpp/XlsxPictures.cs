using System.IO.Compression;
using System.Xml.Linq;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// A workbook's first sheet read the way Excel finds its pictures: each picture's anchor names its row and column, its
/// relationship names its image part. Reading a part parses its XML, so a broken part fails the test.
/// </summary>
internal sealed class XlsxPictures
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Drawing = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace Art = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Link = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Package = "http://schemas.openxmlformats.org/package/2006/relationships";

    private XlsxPictures(IReadOnlyDictionary<string, byte[]> parts) => Parts = parts;

    public IReadOnlyDictionary<string, byte[]> Parts { get; }

    /// <summary>Every row's cell texts by row number (1 is the header), then by column letter.</summary>
    public Dictionary<int, Dictionary<string, string>> Rows { get; } = [];

    /// <summary>Each row's height in points, where the row says one.</summary>
    public Dictionary<int, double> Heights { get; } = [];

    public List<Picture> Pictures { get; } = [];

    /// <summary>The address each linked cell opens, by the cell's reference; only links to outside the workbook.</summary>
    public Dictionary<string, string> Links { get; } = [];

    /// <summary>The cells' format numbers, by the cell's reference.</summary>
    private Dictionary<string, int> Formats { get; } = [];

    /// <summary>Whether a cell's format is in an underlined font.</summary>
    public bool Underlined(string reference)
    {
        var styles = Xml("xl/styles.xml").Root!;
        var format = styles.Element(Main + "cellXfs")!.Elements(Main + "xf").ElementAt(Formats.GetValueOrDefault(reference));
        return styles.Element(Main + "fonts")!.Elements(Main + "font").ElementAt((int)format.Attribute("fontId")!).Element(Main + "u") is not null;
    }

    /// <summary>Whether the sheet names a view of itself.</summary>
    public bool HasView { get; private set; }

    public sealed record Picture(int Row, int Column, long Width, long Height, string Description, byte[] Image);

    public static XlsxPictures Read(byte[] workbook)
    {
        using var zip = new ZipArchive(new MemoryStream(workbook));
        var parts = zip.Entries.ToDictionary(entry => entry.FullName, Bytes, StringComparer.Ordinal);
        var read = new XlsxPictures(parts);
        foreach (var name in parts.Keys.Where(name => name.EndsWith(".xml", StringComparison.Ordinal) || name.EndsWith(".rels", StringComparison.Ordinal)))
        {
            read.Xml(name); // every XML part parses
        }

        var sheet = read.Xml("xl/worksheets/sheet1.xml");
        read.HasView = sheet.Root!.Element(Main + "sheetViews")?.Element(Main + "sheetView") is not null;
        foreach (var row in sheet.Descendants(Main + "row"))
        {
            var number = (int)row.Attribute("r")!;
            read.Rows[number] = row.Elements(Main + "c").ToDictionary(
                cell => new string(((string)cell.Attribute("r")!).TakeWhile(char.IsLetter).ToArray()),
                cell => cell.Element(Main + "is")?.Value ?? cell.Element(Main + "v")?.Value ?? string.Empty);
            foreach (var cell in row.Elements(Main + "c").Where(cell => cell.Attribute("s") is not null))
            {
                read.Formats[(string)cell.Attribute("r")!] = (int)cell.Attribute("s")!;
            }

            if (row.Attribute("ht") is { } height && (string?)row.Attribute("customHeight") == "1")
            {
                read.Heights[number] = (double)height;
            }
        }

        if (sheet.Root!.Element(Main + "hyperlinks") is { } hyperlinks)
        {
            var relationships = read.Relationships("xl/worksheets/sheet1.xml"); // read once: a sheet may hold 65,530 links
            foreach (var link in hyperlinks.Elements(Main + "hyperlink"))
            {
                var relationship = relationships[(string)link.Attribute(Link + "id")!];
                Assert.Equal("External", (string?)relationship.Attribute("TargetMode"));
                read.Links.Add((string)link.Attribute("ref")!, (string)relationship.Attribute("Target")!);
            }
        }

        if (sheet.Root!.Element(Main + "drawing") is not { } drawingReference)
        {
            return read;
        }

        var drawingPath = read.Target("xl/worksheets/sheet1.xml", (string)drawingReference.Attribute(Link + "id")!);
        foreach (var anchor in read.Xml(drawingPath).Root!.Elements(Drawing + "oneCellAnchor"))
        {
            var from = anchor.Element(Drawing + "from")!;
            var size = anchor.Element(Drawing + "ext")!;
            var embed = (string)anchor.Descendants(Art + "blip").Single().Attribute(Link + "embed")!;
            read.Pictures.Add(new Picture(
                (int)from.Element(Drawing + "row")! + 1,
                (int)from.Element(Drawing + "col")!,
                (long)size.Attribute("cx")!,
                (long)size.Attribute("cy")!,
                (string?)anchor.Descendants(Drawing + "cNvPr").Single().Attribute("descr") ?? string.Empty,
                parts[read.Target(drawingPath, embed)]));
        }

        return read;
    }

    private XDocument Xml(string path) => XDocument.Load(new MemoryStream(Parts[path]));

    /// <summary>The part a relationship of <paramref name="source"/> points at.</summary>
    private string Target(string source, string id)
    {
        var target = (string)Relationships(source)[id].Attribute("Target")!;
        return new Uri(new Uri("zip:///" + source), target).AbsolutePath.TrimStart('/');
    }

    private Dictionary<string, XElement> Relationships(string source)
    {
        var folder = source[..(source.LastIndexOf('/') + 1)];
        return Xml($"{folder}_rels/{source[folder.Length..]}.rels").Root!.Elements(Package + "Relationship").ToDictionary(one => (string)one.Attribute("Id")!);
    }

    private static byte[] Bytes(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
