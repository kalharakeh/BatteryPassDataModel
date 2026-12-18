// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace BatteryPassWeb.Dpp.Identifiers;

/// <summary>
/// A square PNG picture in a cell of its own (<see cref="XlsxWriter.PictureSize"/> pixels wide and high); Excel reads
/// <paramref name="Description"/> out in its place.
/// </summary>
public sealed record XlsxPicture(byte[] Png, string Description);

/// <summary>A text cell that is a link: <paramref name="Text"/> is shown, and a click opens <paramref name="Address"/>.</summary>
public sealed record XlsxLink(string Text, string Address);

/// <summary>
/// A one-sheet Excel workbook (.xlsx, Office Open XML) written with .NET's own zip support, so no package is needed (step
/// 6d). It opens the same on every PC, whatever its list separator, unlike a CSV:
/// <list type="bullet">
/// <item>a bold header row and columns wide enough for what they hold;</item>
/// <item>every text as a text cell, never a formula or a number: the serial number 000123 and 2026-11 stay as written,
/// and "=…" stays text;</item>
/// <item>a <see cref="DateTime"/> as a real date cell, shown as yyyy-mm-dd hh:mm;</item>
/// <item>an <see cref="XlsxPicture"/> as a picture lying inside its cell, whose row and column are made large enough for
/// it; it moves and sorts with the cell. A sheet with pictures centres its cells from top to bottom;</item>
/// <item>an <see cref="XlsxLink"/> as a text cell, blue and underlined, that opens its address.</item>
/// </list>
/// </summary>
public static class XlsxWriter
{
    /* Battery Pass - Kassem Al-Harakeh */
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>The date cells' format and the style index that uses it.</summary>
    public const string DateFormat = "yyyy-mm-dd hh:mm";

    private const int HeaderStyle = 1;
    private const int DateStyle = 2;
    private const int LinkStyle = 3;

    /// <summary>The most links Excel takes on one sheet; further <see cref="XlsxLink"/> cells keep their text only.</summary>
    public const int MaxLinks = 65_530;
    private const int DateWidth = 18;

    /// <summary>A picture's side on screen, in pixels (about 29 mm on paper at 100 %).</summary>
    public const int PictureSize = 110;

    /// <summary>The height of a row with a picture, in points (about 115 pixels).</summary>
    private const int PictureRowHeight = 86;

    /// <summary>The width of a picture's column, in characters (about 124 pixels).</summary>
    private const int PictureColumnWidth = 17;

    /// <summary>A drawing's units to a pixel. A picture starts a little inside its cell.</summary>
    private const int Emu = 9525;

    private const int PictureLeft = 5 * Emu;
    private const int PictureTop = 2 * Emu;

    private const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <param name="rows">
    /// Each cell a <see cref="string"/> (a text cell), a <see cref="DateTime"/> (a date cell), an <see cref="XlsxLink"/> or
    /// an <see cref="XlsxPicture"/>; null is empty.
    /// </param>
    public static byte[] Write(string sheetName, IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<object?>> rows)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(rows);
        // Where each picture lies, counted from 0 as a drawing counts; row 0 is the header.
        var pictures = rows.SelectMany((row, index) => row.Select((cell, column) => (Row: index + 1, Column: column, Picture: cell as XlsxPicture)))
            .Where(place => place.Picture is not null)
            .Select(place => (place.Row, place.Column, Picture: place.Picture!))
            .ToArray();
        var drawn = pictures.Length > 0; // without a picture the workbook has no drawing parts at all
        var links = rows.SelectMany((row, index) => row.Select((cell, column) => (Cell: $"{Column(column)}{(index + 2).ToString(CultureInfo.InvariantCulture)}", Link: cell as XlsxLink)))
            .Where(place => place.Link is not null)
            .Select(place => (place.Cell, place.Link!.Address))
            .Take(MaxLinks)
            .ToArray();
        var linked = links.Length > 0; // and without a link no link style and no link parts
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            var drawingTypes = drawn ? """<Default Extension="png" ContentType="image/png"/><Override PartName="/xl/drawings/drawing1.xml" ContentType="application/vnd.openxmlformats-officedocument.drawing+xml"/>""" : string.Empty;
            Add(zip, "[Content_Types].xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/><Override PartName="/docProps/core.xml" ContentType="application/vnd.openxmlformats-package.core-properties+xml"/><Override PartName="/docProps/app.xml" ContentType="application/vnd.openxmlformats-officedocument.extended-properties+xml"/>{drawingTypes}</Types>
                """);
            Add(zip, "_rels/.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties" Target="docProps/core.xml"/><Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties" Target="docProps/app.xml"/></Relationships>
                """);
            // The file's properties name who made the program (decision 142c, point 4); the cells don't change.
            Add(zip, "docProps/core.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties" xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:creator>Kassem Al-Harakeh</dc:creator></cp:coreProperties>
                """);
            Add(zip, "docProps/app.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Properties xmlns="http://schemas.openxmlformats.org/officeDocument/2006/extended-properties"><Application>Battery Pass</Application><Company>Kassem Al-Harakeh</Company></Properties>
                """);
            Add(zip, "xl/workbook.xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="{Escape(sheetName)}" sheetId="1" r:id="rId1"/></sheets></workbook>
                """);
            Add(zip, "xl/_rels/workbook.xml.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>
                """);
            var linkFont = linked ? """<font><u/><sz val="11"/><color rgb="FF0563C1"/><name val="Calibri"/></font>""" : string.Empty;
            var linkFormat = linked ? Format("""fontId="2" applyFont="1" """, drawn) : string.Empty; // LinkStyle
            Add(zip, "xl/styles.xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><numFmts count="1"><numFmt numFmtId="164" formatCode="{DateFormat}"/></numFmts><fonts count="{(linked ? 3 : 2)}"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font>{linkFont}</fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border/></borders><cellStyleXfs count="1"><xf/></cellStyleXfs><cellXfs count="{(linked ? 4 : 3)}">{Format("""fontId="0" """, drawn)}{Format("""fontId="1" applyFont="1" """, drawn)}{Format("""fontId="0" numFmtId="164" applyNumberFormat="1" """, drawn)}{linkFormat}</cellXfs></styleSheet>
                """);
            Add(zip, "xl/worksheets/sheet1.xml", Sheet(headers, rows, drawn, links.Select(link => link.Cell).ToArray()));
            if (drawn || linked)
            {
                AddSheetRelationships(zip, drawn, links.Select(link => link.Address).ToArray());
            }

            if (drawn)
            {
                AddPictures(zip, pictures);
            }
        }

        return buffer.ToArray();
    }

    /// <summary>A cell format; beside pictures every cell is centred from top to bottom.</summary>
    private static string Format(string attributes, bool centred) =>
        centred ? $"""<xf {attributes}applyAlignment="1"><alignment vertical="center"/></xf>""" : $"<xf {attributes.TrimEnd()}/>";

    /// <summary>The relationship of a sheet's link, numbered after the drawing's (rId1).</summary>
    private static string LinkId(int index) => string.Create(CultureInfo.InvariantCulture, $"rId{index + 2}");

    /// <summary>What the sheet points at: its drawing, and the addresses its links open.</summary>
    private static void AddSheetRelationships(ZipArchive zip, bool drawn, IReadOnlyList<string> addresses)
    {
        var part = new StringBuilder("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""");
        if (drawn)
        {
            part.Append(CultureInfo.InvariantCulture, $"""<Relationship Id="rId1" Type="{Relationships}/drawing" Target="../drawings/drawing1.xml"/>""");
        }

        for (var index = 0; index < addresses.Count; index++)
        {
            part.Append(CultureInfo.InvariantCulture, $"""<Relationship Id="{LinkId(index)}" Type="{Relationships}/hyperlink" Target="{Escape(addresses[index])}" TargetMode="External"/>""");
        }

        Add(zip, "xl/worksheets/_rels/sheet1.xml.rels", part.Append("</Relationships>").ToString());
    }

    /// <summary>The sheet's drawing: an anchor and an image part for each picture.</summary>
    private static void AddPictures(ZipArchive zip, IReadOnlyList<(int Row, int Column, XlsxPicture Picture)> pictures)
    {
        var drawing = new StringBuilder($"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:r="{Relationships}">""");
        var links = new StringBuilder("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""");
        var side = PictureSize * Emu;
        for (var index = 0; index < pictures.Count; index++)
        {
            var (row, column, picture) = pictures[index];
            var number = index + 1;
            drawing.Append(CultureInfo.InvariantCulture, $"""<xdr:oneCellAnchor><xdr:from><xdr:col>{column}</xdr:col><xdr:colOff>{PictureLeft}</xdr:colOff><xdr:row>{row}</xdr:row><xdr:rowOff>{PictureTop}</xdr:rowOff></xdr:from><xdr:ext cx="{side}" cy="{side}"/>""");
            drawing.Append(CultureInfo.InvariantCulture, $"""<xdr:pic><xdr:nvPicPr><xdr:cNvPr id="{number}" name="Picture {number}" descr="{Escape(picture.Description)}"/><xdr:cNvPicPr><a:picLocks noChangeAspect="1"/></xdr:cNvPicPr></xdr:nvPicPr>""");
            drawing.Append(CultureInfo.InvariantCulture, $"""<xdr:blipFill><a:blip r:embed="rId{number}"/><a:stretch><a:fillRect/></a:stretch></xdr:blipFill><xdr:spPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="{side}" cy="{side}"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr></xdr:pic><xdr:clientData/></xdr:oneCellAnchor>""");
            links.Append(CultureInfo.InvariantCulture, $"""<Relationship Id="rId{number}" Type="{Relationships}/image" Target="../media/image{number}.png"/>""");

            // A PNG is compressed already.
            using var image = zip.CreateEntry(string.Create(CultureInfo.InvariantCulture, $"xl/media/image{number}.png"), CompressionLevel.NoCompression).Open();
            image.Write(picture.Png);
        }

        Add(zip, "xl/drawings/drawing1.xml", drawing.Append("</xdr:wsDr>").ToString());
        Add(zip, "xl/drawings/_rels/drawing1.xml.rels", links.Append("</Relationships>").ToString());
    }

    private static string Sheet(IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<object?>> rows, bool drawn, IReadOnlyList<string> linkedCells)
    {
        var sheet = new StringBuilder("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""");
        if (drawn)
        {
            // Without a view of the sheet, Excel on a screen scaled to 150 % draws a set row height at two thirds, and a
            // picture then runs over the next row.
            sheet.Append("""<sheetViews><sheetView workbookViewId="0"/></sheetViews>""");
        }

        sheet.Append("<cols>");
        for (var column = 0; column < headers.Count; column++)
        {
            sheet.Append(CultureInfo.InvariantCulture, $"<col min=\"{column + 1}\" max=\"{column + 1}\" width=\"{Width(column, headers, rows)}\" customWidth=\"1\"/>");
        }

        sheet.Append("</cols><sheetData>");
        Row(sheet, 1, headers, header: true);
        for (var index = 0; index < rows.Count; index++)
        {
            Row(sheet, index + 2, rows[index], header: false);
        }

        sheet.Append("</sheetData>");

        // Excel wants the links after the cells and before the drawing.
        if (linkedCells.Count > 0)
        {
            sheet.Append(CultureInfo.InvariantCulture, $"""<hyperlinks xmlns:r="{Relationships}">""");
            for (var index = 0; index < linkedCells.Count; index++)
            {
                sheet.Append(CultureInfo.InvariantCulture, $"""<hyperlink ref="{linkedCells[index]}" r:id="{LinkId(index)}"/>""");
            }

            sheet.Append("</hyperlinks>");
        }

        if (drawn)
        {
            sheet.Append(CultureInfo.InvariantCulture, $"""<drawing xmlns:r="{Relationships}" r:id="rId1"/>""");
        }

        return sheet.Append("</worksheet>").ToString();
    }

    /// <summary>A column wide enough for its longest text (within 10 and 60 characters), for a date, or for a picture.</summary>
    private static int Width(int column, IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<object?>> rows)
    {
        var longest = Math.Max(headers[column].Length, rows.Select(row => column < row.Count ? row[column] switch
        {
            DateTime => DateWidth,
            XlsxPicture => PictureColumnWidth - 2,
            XlsxLink link => link.Text.Length,
            string text => text.Length,
            _ => 0,
        } : 0).DefaultIfEmpty(0).Max());
        return Math.Clamp(longest + 2, 10, 60);
    }

    private static void Row(StringBuilder sheet, int number, IEnumerable<object?> cells, bool header)
    {
        var height = cells.Any(cell => cell is XlsxPicture) ? string.Create(CultureInfo.InvariantCulture, $" ht=\"{PictureRowHeight}\" customHeight=\"1\"") : string.Empty;
        sheet.Append(CultureInfo.InvariantCulture, $"<row r=\"{number}\"{height}>");
        var column = 0;
        foreach (var cell in cells)
        {
            var reference = $"{Column(column++)}{number.ToString(CultureInfo.InvariantCulture)}";
            switch (cell)
            {
                case DateTime date:
                    sheet.Append(CultureInfo.InvariantCulture, $"<c r=\"{reference}\" s=\"{DateStyle}\"><v>{date.ToOADate().ToString("R", CultureInfo.InvariantCulture)}</v></c>");
                    break;
                case string text:
                    TextCell(sheet, reference, text, header ? HeaderStyle : null);
                    break;
                case XlsxLink link:
                    TextCell(sheet, reference, link.Text, LinkStyle);
                    break;
            }
        }

        sheet.Append("</row>");
    }

    private static void TextCell(StringBuilder sheet, string reference, string text, int? style) =>
        sheet.Append(CultureInfo.InvariantCulture, $"<c r=\"{reference}\" t=\"inlineStr\"{(style is { } number ? string.Create(CultureInfo.InvariantCulture, $" s=\"{number}\"") : string.Empty)}><is><t xml:space=\"preserve\">{Escape(text)}</t></is></c>");

    /// <summary>A, B, …, Z, AA, AB, … for a zero-based column.</summary>
    public static string Column(int index)
    {
        var name = string.Empty;
        for (var number = index + 1; number > 0; number = (number - 1) / 26)
        {
            name = (char)('A' + ((number - 1) % 26)) + name;
        }

        return name;
    }

    private static void Add(ZipArchive zip, string path, string text)
    {
        using var writer = new StreamWriter(zip.CreateEntry(path, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
        writer.Write(text.Trim());
    }

    private static string Escape(string? text) => SecurityElement.Escape(text ?? string.Empty);
}
