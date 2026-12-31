using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using WowUI.Platform.Abstractions;

namespace WowUI.Controls;

/// <summary>
/// Pure-managed, zero-dependency ECMA-376 OpenXML (<c>.xlsx</c>) workbook exporter built on BCL <see cref="ZipArchive"/>.
/// Native AOT &amp; trimming safe (zero reflection).
/// </summary>
public static class XlsxExporter
{
    /// <summary>Exports a single <see cref="TabularExportSheet"/> into a valid <c>.xlsx</c> byte array.</summary>
    public static byte[] ExportSheet(TabularExportSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        return ExportWorkbook([sheet]);
    }

    /// <summary>Exports one or more <see cref="TabularExportSheet"/> tabs into a multi-sheet <c>.xlsx</c> workbook.</summary>
    public static byte[] ExportWorkbook(IReadOnlyList<TabularExportSheet> sheets)
    {
        ArgumentNullException.ThrowIfNull(sheets);
        var effectiveSheets = sheets.Count > 0
            ? sheets
            : [new TabularExportSheet("Sheet1", [], [])];

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteUtf8Entry(zip, "[Content_Types].xml", BuildContentTypesXml(effectiveSheets.Count));
            WriteUtf8Entry(zip, "_rels/.rels", BuildRootRelsXml());
            WriteUtf8Entry(zip, "xl/workbook.xml", BuildWorkbookXml(effectiveSheets));
            WriteUtf8Entry(zip, "xl/_rels/workbook.xml.rels", BuildWorkbookRelsXml(effectiveSheets.Count));
            WriteUtf8Entry(zip, "xl/styles.xml", BuildStylesXml());

            for (var i = 0; i < effectiveSheets.Count; i++)
            {
                WriteUtf8Entry(zip, $"xl/worksheets/sheet{i + 1}.xml", BuildWorksheetXml(effectiveSheets[i]));
            }
        }

        return ms.ToArray();
    }

    private static void WriteUtf8Entry(ZipArchive zip, string path, string xml)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Fastest);
        using var stream = entry.Open();
        var bytes = Encoding.UTF8.GetBytes(xml);
        stream.Write(bytes, 0, bytes.Length);
    }

    private static string BuildContentTypesXml(int sheetCount)
    {
        var sb = new StringBuilder(512);
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">""");
        sb.Append("""<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>""");
        sb.Append("""<Default Extension="xml" ContentType="application/xml"/>""");
        sb.Append("""<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>""");
        sb.Append("""<Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>""");
        for (var i = 1; i <= sheetCount; i++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"""<Override PartName="/xl/worksheets/sheet{i}.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>""");
        }
        sb.Append("</Types>");
        return sb.ToString();
    }

    private static string BuildRootRelsXml() =>
        """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""" +
        """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""" +
        """<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>""" +
        """</Relationships>""";

    private static string BuildWorkbookXml(IReadOnlyList<TabularExportSheet> sheets)
    {
        var sb = new StringBuilder(384);
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets>""");
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < sheets.Count; i++)
        {
            var safeName = SanitizeSheetName(sheets[i].SheetName, i + 1, usedNames);
            sb.Append(CultureInfo.InvariantCulture, $"""<sheet name="{EscapeXml(safeName)}" sheetId="{i + 1}" r:id="rId{i + 1}"/>""");
        }
        sb.Append("</sheets></workbook>");
        return sb.ToString();
    }

    private static string BuildWorkbookRelsXml(int sheetCount)
    {
        var sb = new StringBuilder(512);
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""");
        for (var i = 1; i <= sheetCount; i++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"""<Relationship Id="rId{i}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet{i}.xml"/>""");
        }
        sb.Append(CultureInfo.InvariantCulture, $"""<Relationship Id="rId{sheetCount + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>""");
        sb.Append("</Relationships>");
        return sb.ToString();
    }

    private static string BuildStylesXml() =>
        // Style indices: 0 = default cell, 1 = bold shaded header, 2 = numeric cell, 3 = bold summary cell
        """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""" +
        """<styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""" +
        """<fonts count="2">""" +
        """<font><sz val="11"/><name val="Segoe UI"/></font>""" +
        """<font><b/><sz val="11"/><name val="Segoe UI"/></font>""" +
        """</fonts>""" +
        """<fills count="3">""" +
        """<fill><patternFill patternType="none"/></fill>""" +
        """<fill><patternFill patternType="gray125"/></fill>""" +
        """<fill><patternFill patternType="solid"><fgColor rgb="FFF1F5F9"/></patternFill></fill>""" +
        """</fills>""" +
        """<borders count="2">""" +
        """<border><left/><right/><top/><bottom/><diagonal/></border>""" +
        """<border><left style="thin"><color rgb="FFCBD5E1"/></left><right style="thin"><color rgb="FFCBD5E1"/></right><top style="thin"><color rgb="FFCBD5E1"/></top><bottom style="thin"><color rgb="FFCBD5E1"/></bottom><diagonal/></border>""" +
        """</borders>""" +
        """<cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>""" +
        """<cellXfs count="4">""" +
        """<xf numFmtId="0" fontId="0" fillId="0" borderId="1" xfId="0" applyBorder="1"/>""" +
        """<xf numFmtId="0" fontId="1" fillId="2" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1"/>""" +
        """<xf numFmtId="0" fontId="0" fillId="0" borderId="1" xfId="0" applyBorder="1" applyAlignment="1"><alignment horizontal="right"/></xf>""" +
        """<xf numFmtId="0" fontId="1" fillId="2" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1"/>""" +
        """</cellXfs>""" +
        """</styleSheet>""";

    private static string BuildWorksheetXml(TabularExportSheet sheet)
    {
        var cols = sheet.Columns;
        var sb = new StringBuilder(Math.Max(1024, (sheet.Rows.Count + 4) * Math.Max(1, cols.Count) * 48));
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""");
        sb.Append("""<sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>""");

        if (cols.Count > 0)
        {
            sb.Append("<cols>");
            for (var c = 0; c < cols.Count; c++)
            {
                var charWidth = Math.Clamp(cols[c].WidthPx / 7.2f, 8f, 64f);
                sb.Append(CultureInfo.InvariantCulture, $"""<col min="{c + 1}" max="{c + 1}" width="{charWidth:0.##}" customWidth="1"/>""");
            }
            sb.Append("</cols>");
        }

        sb.Append("<sheetData>");
        var excelRow = 1;

        // Header row
        if (cols.Count > 0)
        {
            sb.Append(CultureInfo.InvariantCulture, $"""<row r="{excelRow}">""");
            for (var c = 0; c < cols.Count; c++)
            {
                var cellRef = FormatCellReference(c, excelRow);
                AppendInlineStringCell(sb, cellRef, cols[c].Title, styleIdx: 1);
            }
            sb.Append("</row>");
            excelRow++;
        }

        // Data rows
        for (var r = 0; r < sheet.Rows.Count; r++)
        {
            var rowCells = sheet.Rows[r];
            sb.Append(CultureInfo.InvariantCulture, $"""<row r="{excelRow}">""");
            for (var c = 0; c < cols.Count; c++)
            {
                var cellRef = FormatCellReference(c, excelRow);
                var cell = c < rowCells.Count ? rowCells[c] : TabularExportCell.Text(string.Empty);
                AppendTypedCell(sb, cellRef, in cell, isSummary: false);
            }
            sb.Append("</row>");
            excelRow++;
        }

        // Summary row
        if (sheet.SummaryRow is { Count: > 0 } summary)
        {
            sb.Append(CultureInfo.InvariantCulture, $"""<row r="{excelRow}">""");
            for (var c = 0; c < cols.Count; c++)
            {
                var cellRef = FormatCellReference(c, excelRow);
                var cell = c < summary.Count ? summary[c] : TabularExportCell.Text(string.Empty);
                AppendTypedCell(sb, cellRef, in cell, isSummary: true);
            }
            sb.Append("</row>");
        }

        sb.Append("</sheetData></worksheet>");
        return sb.ToString();
    }

    private static void AppendTypedCell(StringBuilder sb, string cellRef, in TabularExportCell cell, bool isSummary)
    {
        var style = isSummary ? 3 : (cell.Kind == TabularCellKind.Number ? 2 : 0);
        switch (cell.Kind)
        {
            case TabularCellKind.Number when double.IsFinite(cell.NumericValue):
                sb.Append(CultureInfo.InvariantCulture, $"""<c r="{cellRef}" s="{style}" t="n"><v>{cell.NumericValue}</v></c>""");
                break;
            case TabularCellKind.Boolean:
                sb.Append(CultureInfo.InvariantCulture, $"""<c r="{cellRef}" s="{style}" t="b"><v>{(cell.BooleanValue ? 1 : 0)}</v></c>""");
                break;
            default:
                AppendInlineStringCell(sb, cellRef, cell.DisplayText, style);
                break;
        }
    }

    private static void AppendInlineStringCell(StringBuilder sb, string cellRef, string? value, int styleIdx)
    {
        var escaped = EscapeXml(value);
        sb.Append(CultureInfo.InvariantCulture, $"""<c r="{cellRef}" s="{styleIdx}" t="inlineStr"><is><t xml:space="preserve">{escaped}</t></is></c>""");
    }

    internal static string FormatCellReference(int zeroBasedCol, int oneBasedRow)
    {
        Span<char> letters = stackalloc char[8];
        var pos = letters.Length;
        var col = zeroBasedCol + 1;
        while (col > 0)
        {
            var rem = (col - 1) % 26;
            letters[--pos] = (char)('A' + rem);
            col = (col - 1) / 26;
        }
        return string.Create(CultureInfo.InvariantCulture, $"{letters[pos..]}{oneBasedRow}");
    }

    private static string SanitizeSheetName(string? raw, int index, HashSet<string> used)
    {
        var name = string.IsNullOrWhiteSpace(raw) ? $"Sheet{index}" : raw.Trim();
        ReadOnlySpan<char> forbidden = ['\\', '/', '?', '*', '[', ']', ':'];
        var sb = new StringBuilder(Math.Min(31, name.Length));
        for (var i = 0; i < name.Length && sb.Length < 28; i++)
        {
            var ch = name[i];
            sb.Append(forbidden.IndexOf(ch) >= 0 ? '_' : ch);
        }
        var candidate = sb.Length == 0 ? $"Sheet{index}" : sb.ToString();
        if (used.Add(candidate)) return candidate;
        var dedup = $"{candidate}_{index}";
        used.Add(dedup);
        return dedup;
    }

    internal static string EscapeXml(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var sb = new StringBuilder(text.Length + 8);
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            switch (ch)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                case '\'': sb.Append("&apos;"); break;
                default:
                    if (ch is '\t' or '\n' or '\r' || ch >= 0x20)
                    {
                        sb.Append(ch);
                    }
                    break;
            }
        }
        return sb.ToString();
    }
}

/// <summary>
/// Pure-managed ISO 32000-1 (<c>%PDF-1.4</c>) multi-page vector &amp; text document generator.
/// Supports A4/Letter/Legal/A3/A5/Custom paper sizes, Portrait/Landscape orientation, margins, repeating headers/footers,
/// pre-printed form <see cref="PrintOverlayCalibration"/> (X/Y mm offset &amp; scale), and CJK/Latin fonts.
/// </summary>
public static class PdfExporter
{
    private const float MmToPt = 72f / 25.4f;

    /// <summary>Paginates <paramref name="sheet"/> and exports it as a multi-page PDF 1.4 byte array.</summary>
    public static byte[] ExportTable(TabularExportSheet sheet, PrintOptions? options = null)
    {
        var pages = WowUiPrintPaginator.PaginateTable(sheet, options);
        return ExportPages(pages, options);
    }

    /// <summary>Exports pre-paginated <paramref name="pages"/> as a valid multi-page PDF 1.4 byte array.</summary>
    public static byte[] ExportPages(IReadOnlyList<PrintablePage> pages, PrintOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pages);
        var opts = options ?? new PrintOptions();
        var effectivePages = pages.Count > 0
            ? pages
            : [new PrintablePage(1, 210f, 297f, [], opts.DocumentTitle)];

        var calibration = opts.OverlayCalibration ?? PrintOverlayCalibration.Identity;

        // Object layout:
        // 1: Catalog
        // 2: Pages root
        // 3: Font F1 (Helvetica)
        // 4: Font F2 (Helvetica-Bold)
        // 5: Font F3 (Courier)
        // 6: Font F4 (Type0 Identity-H CIDFont for Unicode/CJK text)
        // 7: CIDFontDescendant
        // Then for each page i (0..N-1):
        //   8 + i*2     : Page object
        //   8 + i*2 + 1 : Content stream
        var pageCount = effectivePages.Count;
        var totalObjects = 7 + (pageCount * 2);
        var offsets = new int[totalObjects + 1];

        using var ms = new MemoryStream(4096 * pageCount);
        WriteAscii(ms, "%PDF-1.4\n%\xE2\xE3\xCF\xD3\n");

        // 1: Catalog
        offsets[1] = (int)ms.Position;
        WriteAscii(ms, "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        // 2: Pages tree
        offsets[2] = (int)ms.Position;
        var kidsSb = new StringBuilder(pageCount * 10);
        for (var i = 0; i < pageCount; i++)
        {
            if (i > 0) kidsSb.Append(' ');
            kidsSb.Append(CultureInfo.InvariantCulture, $"{8 + (i * 2)} 0 R");
        }
        WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"2 0 obj\n<< /Type /Pages /Kids [{kidsSb}] /Count {pageCount} >>\nendobj\n"));

        // 3..7: Standard Type1 & Unicode Type0 CID font resources
        offsets[3] = (int)ms.Position;
        WriteAscii(ms, "3 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>\nendobj\n");

        offsets[4] = (int)ms.Position;
        WriteAscii(ms, "4 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>\nendobj\n");

        offsets[5] = (int)ms.Position;
        WriteAscii(ms, "5 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>\nendobj\n");

        offsets[6] = (int)ms.Position;
        WriteAscii(ms, "6 0 obj\n<< /Type /Font /Subtype /Type0 /BaseFont /STSong-Light /Encoding /UniGB-UCS2-H /DescendantFonts [7 0 R] >>\nendobj\n");

        offsets[7] = (int)ms.Position;
        WriteAscii(ms, "7 0 obj\n<< /Type /Font /Subtype /CIDFontType0 /BaseFont /STSong-Light /CIDSystemInfo << /Registry (Adobe) /Ordering (GB1) /Supplement 4 >> /DW 1000 >>\nendobj\n");

        for (var i = 0; i < pageCount; i++)
        {
            var page = effectivePages[i];
            var pageObjId = 8 + (i * 2);
            var streamObjId = pageObjId + 1;
            var wPt = MathF.Max(72f, page.WidthMm * MmToPt);
            var hPt = MathF.Max(72f, page.HeightMm * MmToPt);

            var streamContent = BuildPageStream(page, hPt, calibration, opts.ColorMode);
            var streamBytes = Encoding.ASCII.GetBytes(streamContent);

            offsets[pageObjId] = (int)ms.Position;
            WriteAscii(ms, string.Create(
                CultureInfo.InvariantCulture,
                $"{pageObjId} 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {wPt:0.##} {hPt:0.##}] /Resources << /Font << /F1 3 0 R /F2 4 0 R /F3 5 0 R /F4 6 0 R >> >> /Contents {streamObjId} 0 R >>\nendobj\n"));

            offsets[streamObjId] = (int)ms.Position;
            WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"{streamObjId} 0 obj\n<< /Length {streamBytes.Length} >>\nstream\n"));
            ms.Write(streamBytes, 0, streamBytes.Length);
            WriteAscii(ms, "\nendstream\nendobj\n");
        }

        var xrefOffset = (int)ms.Position;
        WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"xref\n0 {totalObjects + 1}\n"));
        WriteAscii(ms, "0000000000 65535 f \n");
        for (var id = 1; id <= totalObjects; id++)
        {
            WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"{offsets[id]:D10} 00000 n \n"));
        }

        WriteAscii(ms, string.Create(
            CultureInfo.InvariantCulture,
            $"trailer\n<< /Size {totalObjects + 1} /Root 1 0 R >>\nstartxref\n{xrefOffset}\n%%EOF\n"));

        return ms.ToArray();
    }

    private static string BuildPageStream(
        PrintablePage page,
        float pageHeightPt,
        PrintOverlayCalibration calibration,
        PrintColorMode colorMode)
    {
        var sb = new StringBuilder(Math.Max(256, page.Elements.Count * 80));
        var inv = CultureInfo.InvariantCulture;

        for (var i = 0; i < page.Elements.Count; i++)
        {
            var el = page.Elements[i];
            var (calXMm, calYMm) = calibration.TransformPoint(el.XMm, el.YMm);
            var calWMm = el.WidthMm * calibration.SafeScaleX;
            var calHMm = el.HeightMm * calibration.SafeScaleY;

            var xPt = calXMm * MmToPt;
            var wPt = calWMm * MmToPt;
            var hPt = calHMm * MmToPt;
            // PDF origin is bottom-left
            var yBottomPt = pageHeightPt - ((calYMm + calHMm) * MmToPt);
            var yTopPt = pageHeightPt - (calYMm * MmToPt);

            switch (el.Kind)
            {
                case PrintableElementKind.Rectangle:
                {
                    var hasFill = (el.FillRgba & 0xFFu) > 0;
                    var hasStroke = (el.StrokeRgba & 0xFFu) > 0 && el.StrokeWidthMm > 0f;
                    if (!hasFill && !hasStroke) break;

                    sb.Append("q ");
                    if (hasFill)
                    {
                        var (fr, fg, fb) = UnpackRgbNormalized(el.FillRgba, colorMode);
                        sb.Append(inv, $"{fr:0.###} {fg:0.###} {fb:0.###} rg ");
                    }
                    if (hasStroke)
                    {
                        var (sr, sg, sbCol) = UnpackRgbNormalized(el.StrokeRgba, colorMode);
                        var lw = MathF.Max(0.25f, el.StrokeWidthMm * MmToPt);
                        sb.Append(inv, $"{sr:0.###} {sg:0.###} {sbCol:0.###} RG {lw:0.##} w ");
                    }

                    var op = hasFill && hasStroke ? "B" : (hasFill ? "f" : "S");
                    sb.Append(inv, $"{xPt:0.##} {yBottomPt:0.##} {wPt:0.##} {hPt:0.##} re {op} Q\n");
                    break;
                }

                case PrintableElementKind.Line:
                {
                    var (sr, sg, sbCol) = UnpackRgbNormalized(el.StrokeRgba != 0 ? el.StrokeRgba : 0x64748BFFu, colorMode);
                    var lw = MathF.Max(0.25f, el.StrokeWidthMm * MmToPt);
                    var x2Pt = xPt + wPt;
                    var y2Pt = yTopPt - hPt;
                    sb.Append(inv, $"q {sr:0.###} {sg:0.###} {sbCol:0.###} RG {lw:0.##} w {xPt:0.##} {yTopPt:0.##} m {x2Pt:0.##} {y2Pt:0.##} l S Q\n");
                    break;
                }

                case PrintableElementKind.Text when !string.IsNullOrEmpty(el.Text):
                {
                    var fontSize = Math.Clamp(el.FontSizePt * calibration.SafeScaleY, 5f, 72f);
                    var (tr, tg, tb) = UnpackRgbNormalized(el.ForegroundRgba, colorMode);
                    var hasNonAscii = ContainsNonAscii(el.Text);
                    var fontKey = hasNonAscii ? "/F4" : (el.Monospace ? "/F3" : (el.Bold ? "/F2" : "/F1"));

                    var approxTextW = EstimateTextWidthPt(el.Text, fontSize);
                    var tx = el.TextAlign switch
                    {
                        PrintableTextAlign.Center => xPt + MathF.Max(0f, (wPt - approxTextW) * 0.5f),
                        PrintableTextAlign.Right => xPt + MathF.Max(0f, wPt - approxTextW),
                        _ => xPt
                    };
                    var ty = yTopPt - (fontSize * 0.88f);

                    sb.Append(inv, $"BT {fontKey} {fontSize:0.##} Tf {tr:0.###} {tg:0.###} {tb:0.###} rg {tx:0.##} {ty:0.##} Td ");
                    if (hasNonAscii)
                    {
                        AppendUtf16HexPdfString(sb, el.Text);
                    }
                    else
                    {
                        AppendAsciiPdfString(sb, el.Text);
                    }
                    sb.Append(" Tj ET\n");
                    break;
                }
            }
        }

        return sb.ToString();
    }

    private static bool ContainsNonAscii(string s)
    {
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] > 0x7E) return true;
        }
        return false;
    }

    private static float EstimateTextWidthPt(string text, float fontSizePt)
    {
        var units = 0f;
        for (var i = 0; i < text.Length; i++)
        {
            units += text[i] > 0xFF ? 1.0f : 0.54f;
        }
        return units * fontSizePt;
    }

    private static void AppendAsciiPdfString(StringBuilder sb, string text)
    {
        sb.Append('(');
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch is '(' or ')' or '\\') sb.Append('\\').Append(ch);
            else if (ch >= 0x20 && ch <= 0x7E) sb.Append(ch);
            else if (ch is '\t') sb.Append("  ");
        }
        sb.Append(')');
    }

    private static void AppendUtf16HexPdfString(StringBuilder sb, string text)
    {
        sb.Append('<');
        for (var i = 0; i < text.Length; i++)
        {
            ushort code = text[i];
            if (code >= 0x20)
            {
                sb.Append(CultureInfo.InvariantCulture, $"{code:X4}");
            }
        }
        sb.Append('>');
    }

    private static (float R, float G, float B) UnpackRgbNormalized(uint rgba, PrintColorMode mode)
    {
        var r = ((rgba >> 24) & 0xFFu) / 255f;
        var g = ((rgba >> 16) & 0xFFu) / 255f;
        var b = ((rgba >> 8) & 0xFFu) / 255f;
        if (mode == PrintColorMode.Monochrome)
        {
            var lum = Math.Clamp((0.299f * r) + (0.587f * g) + (0.114f * b), 0f, 1f);
            return (lum, lum, lum);
        }
        return (r, g, b);
    }

    private static void WriteAscii(Stream stream, string text)
    {
        var bytes = Encoding.ASCII.GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }
}

/// <summary>Standalone UTF-8 HTML5 print/export generator with <c>@page</c> media styles.</summary>
public static class HtmlExporter
{
    public static string ExportTable(TabularExportSheet sheet, PrintOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var opts = options ?? new PrintOptions { DocumentTitle = sheet.Title ?? sheet.SheetName };
        var (wMm, hMm) = opts.PaperSize.GetEffectiveSizeMm(opts.Orientation);
        var m = opts.Margins;

        var sb = new StringBuilder(Math.Max(1024, (sheet.Rows.Count + 4) * Math.Max(1, sheet.Columns.Count) * 40));
        sb.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\" />\n");
        sb.Append(CultureInfo.InvariantCulture, $"<title>{XlsxExporter.EscapeXml(opts.DocumentTitle)}</title>\n<style>\n");
        sb.Append(CultureInfo.InvariantCulture, $"@page {{ size: {wMm:0.#}mm {hMm:0.#}mm; margin: {m.TopMm:0.#}mm {m.RightMm:0.#}mm {m.BottomMm:0.#}mm {m.LeftMm:0.#}mm; }}\n");
        sb.Append("body { font-family: 'Segoe UI', system-ui, sans-serif; color: #0f172a; margin: 0; padding: 16px; }\n");
        sb.Append("h1 { font-size: 16px; margin: 0 0 12px 0; }\n");
        sb.Append("table { width: 100%; border-collapse: collapse; font-size: 12px; }\n");
        sb.Append("thead { display: table-header-group; }\n");
        sb.Append("tfoot { display: table-footer-group; font-weight: 600; background: #eef2ff; }\n");
        sb.Append("th, td { border: 1px solid #cbd5e1; padding: 6px 8px; }\n");
        sb.Append("th { background: #f1f5f9; font-weight: 600; }\n");
        sb.Append("tr:nth-child(even) td { background: #f8fafc; }\n");
        sb.Append("</style>\n</head>\n<body>\n");

        var heading = !string.IsNullOrWhiteSpace(opts.HeaderText) ? opts.HeaderText : sheet.Title;
        if (!string.IsNullOrWhiteSpace(heading))
        {
            sb.Append(CultureInfo.InvariantCulture, $"<h1>{XlsxExporter.EscapeXml(heading)}</h1>\n");
        }

        sb.Append("<table>\n<thead><tr>");
        for (var c = 0; c < sheet.Columns.Count; c++)
        {
            var align = AlignCss(sheet.Columns[c].Align);
            sb.Append(CultureInfo.InvariantCulture, $"<th style=\"text-align:{align}\">{XlsxExporter.EscapeXml(sheet.Columns[c].Title)}</th>");
        }
        sb.Append("</tr></thead>\n<tbody>\n");

        for (var r = 0; r < sheet.Rows.Count; r++)
        {
            var row = sheet.Rows[r];
            sb.Append("<tr>");
            for (var c = 0; c < sheet.Columns.Count; c++)
            {
                var align = AlignCss(sheet.Columns[c].Align);
                var val = c < row.Count ? row[c].DisplayText : string.Empty;
                sb.Append(CultureInfo.InvariantCulture, $"<td style=\"text-align:{align}\">{XlsxExporter.EscapeXml(val)}</td>");
            }
            sb.Append("</tr>\n");
        }
        sb.Append("</tbody>\n");

        if (sheet.SummaryRow is { Count: > 0 } sum)
        {
            sb.Append("<tfoot><tr>");
            for (var c = 0; c < sheet.Columns.Count; c++)
            {
                var align = AlignCss(sheet.Columns[c].Align);
                var val = c < sum.Count ? sum[c].DisplayText : string.Empty;
                sb.Append(CultureInfo.InvariantCulture, $"<td style=\"text-align:{align}\">{XlsxExporter.EscapeXml(val)}</td>");
            }
            sb.Append("</tr></tfoot>\n");
        }

        sb.Append("</table>\n</body>\n</html>");
        return sb.ToString();
    }

    public static string ExportPages(IReadOnlyList<PrintablePage> pages, PrintOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pages);
        var opts = options ?? new PrintOptions();
        var cal = opts.OverlayCalibration ?? PrintOverlayCalibration.Identity;
        var sb = new StringBuilder(2048);
        sb.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\" />\n");
        sb.Append(CultureInfo.InvariantCulture, $"<title>{XlsxExporter.EscapeXml(opts.DocumentTitle)}</title>\n<style>\n");
        sb.Append(".wow-print-page { position: relative; background: #fff; margin: 0 auto 16px auto; box-shadow: 0 1px 4px rgba(0,0,0,.15); overflow: hidden; page-break-after: always; }\n");
        sb.Append(".wow-print-el { position: absolute; box-sizing: border-box; font-family: 'Segoe UI', system-ui, sans-serif; white-space: nowrap; overflow: hidden; }\n");
        sb.Append("</style>\n</head>\n<body>\n");

        for (var p = 0; p < pages.Count; p++)
        {
            var page = pages[p];
            sb.Append(CultureInfo.InvariantCulture, $"<section class=\"wow-print-page\" style=\"width:{page.WidthMm:0.##}mm;height:{page.HeightMm:0.##}mm\">\n");
            for (var i = 0; i < page.Elements.Count; i++)
            {
                var el = page.Elements[i];
                var (cx, cy) = cal.TransformPoint(el.XMm, el.YMm);
                var cw = el.WidthMm * cal.SafeScaleX;
                var ch = el.HeightMm * cal.SafeScaleY;

                if (el.Kind == PrintableElementKind.Rectangle)
                {
                    var bg = (el.FillRgba & 0xFFu) > 0 ? FormatCssRgba(el.FillRgba) : "transparent";
                    var bd = (el.StrokeRgba & 0xFFu) > 0 ? $"{el.StrokeWidthMm:0.##}mm solid {FormatCssRgba(el.StrokeRgba)}" : "none";
                    sb.Append(CultureInfo.InvariantCulture, $"<div class=\"wow-print-el\" style=\"left:{cx:0.##}mm;top:{cy:0.##}mm;width:{cw:0.##}mm;height:{ch:0.##}mm;background:{bg};border:{bd}\"></div>\n");
                }
                else if (el.Kind == PrintableElementKind.Line)
                {
                    var col = FormatCssRgba(el.StrokeRgba != 0 ? el.StrokeRgba : 0x64748BFFu);
                    sb.Append(CultureInfo.InvariantCulture, $"<div class=\"wow-print-el\" style=\"left:{cx:0.##}mm;top:{cy:0.##}mm;width:{MathF.Max(0.3f, cw):0.##}mm;height:{MathF.Max(0.3f, ch):0.##}mm;background:{col}\"></div>\n");
                }
                else if (el.Kind == PrintableElementKind.Text && !string.IsNullOrEmpty(el.Text))
                {
                    var fg = FormatCssRgba(el.ForegroundRgba);
                    var fw = el.Bold ? "600" : "400";
                    var ta = AlignCss(el.TextAlign);
                    sb.Append(CultureInfo.InvariantCulture, $"<div class=\"wow-print-el\" style=\"left:{cx:0.##}mm;top:{cy:0.##}mm;width:{cw:0.##}mm;height:{ch:0.##}mm;color:{fg};font-size:{el.FontSizePt * cal.SafeScaleY:0.##}pt;font-weight:{fw};text-align:{ta}\">{XlsxExporter.EscapeXml(el.Text)}</div>\n");
                }
            }
            sb.Append("</section>\n");
        }

        sb.Append("</body>\n</html>");
        return sb.ToString();
    }

    private static string AlignCss(PrintableTextAlign align) => align switch
    {
        PrintableTextAlign.Center => "center",
        PrintableTextAlign.Right => "right",
        _ => "left"
    };

    private static string FormatCssRgba(uint rgba)
    {
        var r = (rgba >> 24) & 0xFFu;
        var g = (rgba >> 16) & 0xFFu;
        var b = (rgba >> 8) & 0xFFu;
        return string.Create(CultureInfo.InvariantCulture, $"#{r:X2}{g:X2}{b:X2}");
    }
}

/// <summary>RFC 4180 CSV exporter for <see cref="TabularExportSheet"/>.</summary>
public static class CsvExporter
{
    public static string ExportTable(TabularExportSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        if (sheet.Columns.Count == 0) return string.Empty;

        var sb = new StringBuilder(Math.Max(64, (sheet.Rows.Count + 2) * sheet.Columns.Count * 16));
        for (var c = 0; c < sheet.Columns.Count; c++)
        {
            if (c > 0) sb.Append(',');
            AppendField(sb, sheet.Columns[c].Title);
        }

        for (var r = 0; r < sheet.Rows.Count; r++)
        {
            sb.Append('\n');
            var row = sheet.Rows[r];
            for (var c = 0; c < sheet.Columns.Count; c++)
            {
                if (c > 0) sb.Append(',');
                AppendField(sb, c < row.Count ? row[c].DisplayText : string.Empty);
            }
        }

        if (sheet.SummaryRow is { Count: > 0 } sum)
        {
            sb.Append('\n');
            for (var c = 0; c < sheet.Columns.Count; c++)
            {
                if (c > 0) sb.Append(',');
                AppendField(sb, c < sum.Count ? sum[c].DisplayText : string.Empty);
            }
        }

        return sb.ToString();
    }

    private static void AppendField(StringBuilder sb, string? value)
    {
        if (string.IsNullOrEmpty(value)) return;
        if (value.IndexOfAny([',', '"', '\r', '\n']) < 0)
        {
            sb.Append(value);
            return;
        }
        sb.Append('"');
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '"') sb.Append("\"\"");
            else sb.Append(value[i]);
        }
        sb.Append('"');
    }
}

/// <summary>
/// Pure-managed RFC 2083 PNG encoder &amp; software <see cref="PrintablePage"/> rasterizer built on BCL <see cref="ZLibStream"/>.
/// Used by print/report image export and barcode PNG export without native dependencies.
/// </summary>
public static class PngPageExporter
{
    private static readonly uint[] CrcTable = CreateCrc32Table();

    /// <summary>Rasterizes <paramref name="page"/> at <paramref name="dpi"/> into an RGBA8888 PNG byte array.</summary>
    public static byte[] ExportPageToPng(PrintablePage page, float dpi = 96f, PrintOverlayCalibration? calibration = null)
    {
        ArgumentNullException.ThrowIfNull(page);
        var cal = calibration ?? PrintOverlayCalibration.Identity;
        var safeDpi = float.IsFinite(dpi) ? Math.Clamp(dpi, 36f, 300f) : 96f;
        var pxPerMm = safeDpi / 25.4f;

        var width = Math.Clamp((int)MathF.Round(page.WidthMm * pxPerMm), 16, 4096);
        var height = Math.Clamp((int)MathF.Round(page.HeightMm * pxPerMm), 16, 4096);
        var rgba = new byte[width * height * 4];

        // Fill white paper sheet
        Array.Fill(rgba, (byte)255);

        for (var i = 0; i < page.Elements.Count; i++)
        {
            var el = page.Elements[i];
            var (cx, cy) = cal.TransformPoint(el.XMm, el.YMm);
            var x0 = (int)MathF.Round(cx * pxPerMm);
            var y0 = (int)MathF.Round(cy * pxPerMm);
            var w = Math.Max(1, (int)MathF.Round(el.WidthMm * cal.SafeScaleX * pxPerMm));
            var h = Math.Max(1, (int)MathF.Round(el.HeightMm * cal.SafeScaleY * pxPerMm));

            switch (el.Kind)
            {
                case PrintableElementKind.Rectangle:
                    if ((el.FillRgba & 0xFFu) > 0) FillRect(rgba, width, height, x0, y0, w, h, el.FillRgba);
                    if ((el.StrokeRgba & 0xFFu) > 0) StrokeRect(rgba, width, height, x0, y0, w, h, el.StrokeRgba);
                    break;

                case PrintableElementKind.Line:
                    FillRect(rgba, width, height, x0, y0, Math.Max(1, w), Math.Max(1, h), el.StrokeRgba != 0 ? el.StrokeRgba : 0x64748BFFu);
                    break;

                case PrintableElementKind.Text when !string.IsNullOrEmpty(el.Text):
                {
                    var barH = Math.Clamp((int)MathF.Round((el.FontSizePt / 72f) * safeDpi * 0.55f), 2, Math.Max(2, h));
                    var barW = Math.Min(w, Math.Max(4, el.Text.Length * Math.Max(3, barH / 2)));
                    var tx = el.TextAlign switch
                    {
                        PrintableTextAlign.Center => x0 + Math.Max(0, (w - barW) / 2),
                        PrintableTextAlign.Right => x0 + Math.Max(0, w - barW),
                        _ => x0
                    };
                    FillRect(rgba, width, height, tx, y0 + Math.Max(0, (h - barH) / 2), barW, barH, el.ForegroundRgba);
                    break;
                }

                case PrintableElementKind.Image when el.ImageRgba is not null && el.ImagePixelWidth > 0 && el.ImagePixelHeight > 0:
                    BlitNearestRgba(rgba, width, height, x0, y0, w, h, el.ImageRgba, el.ImagePixelWidth, el.ImagePixelHeight);
                    break;
            }
        }

        return EncodeRgbaToPng(rgba, width, height);
    }

    /// <summary>Encodes a tightly packed 8-bit RGBA buffer into a standard RFC 2083 PNG byte array.</summary>
    public static byte[] EncodeRgbaToPng(ReadOnlySpan<byte> rgba, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (rgba.Length < width * height * 4)
        {
            throw new ArgumentException("RGBA buffer is smaller than width * height * 4.", nameof(rgba));
        }

        using var idatRaw = new MemoryStream();
        using (var zlib = new ZLibStream(idatRaw, CompressionLevel.Fastest, leaveOpen: true))
        {
            var stride = width * 4;
            for (var y = 0; y < height; y++)
            {
                zlib.WriteByte(0); // Filter type 0 (None)
                zlib.Write(rgba.Slice(y * stride, stride));
            }
        }

        var compressed = idatRaw.ToArray();
        using var png = new MemoryStream(64 + compressed.Length);
        ReadOnlySpan<byte> sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        png.Write(sig);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr[..4], (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr[4..8], (uint)height);
        ihdr[8] = 8;  // 8-bit depth
        ihdr[9] = 6;  // RGBA truecolor with alpha
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(png, "IHDR"u8, ihdr);
        WriteChunk(png, "IDAT"u8, compressed);
        WriteChunk(png, "IEND"u8, []);
        return png.ToArray();
    }

    private static void FillRect(byte[] dst, int imgW, int imgH, int x, int y, int w, int h, uint rgba)
    {
        var x1 = Math.Clamp(x, 0, imgW);
        var y1 = Math.Clamp(y, 0, imgH);
        var x2 = Math.Clamp(x + w, 0, imgW);
        var y2 = Math.Clamp(y + h, 0, imgH);
        var r = (byte)((rgba >> 24) & 0xFFu);
        var g = (byte)((rgba >> 16) & 0xFFu);
        var b = (byte)((rgba >> 8) & 0xFFu);
        var a = (byte)(rgba & 0xFFu);

        for (var py = y1; py < y2; py++)
        {
            var rowOff = py * imgW * 4;
            for (var px = x1; px < x2; px++)
            {
                var idx = rowOff + (px * 4);
                dst[idx] = r;
                dst[idx + 1] = g;
                dst[idx + 2] = b;
                dst[idx + 3] = a;
            }
        }
    }

    private static void StrokeRect(byte[] dst, int imgW, int imgH, int x, int y, int w, int h, uint rgba)
    {
        FillRect(dst, imgW, imgH, x, y, w, 1, rgba);
        FillRect(dst, imgW, imgH, x, y + h - 1, w, 1, rgba);
        FillRect(dst, imgW, imgH, x, y, 1, h, rgba);
        FillRect(dst, imgW, imgH, x + w - 1, y, 1, h, rgba);
    }

    private static void BlitNearestRgba(
        byte[] dst,
        int imgW,
        int imgH,
        int x,
        int y,
        int w,
        int h,
        byte[] src,
        int srcW,
        int srcH)
    {
        var x1 = Math.Clamp(x, 0, imgW);
        var y1 = Math.Clamp(y, 0, imgH);
        var x2 = Math.Clamp(x + w, 0, imgW);
        var y2 = Math.Clamp(y + h, 0, imgH);
        if (x2 <= x1 || y2 <= y1 || w <= 0 || h <= 0) return;

        for (var py = y1; py < y2; py++)
        {
            var sy = Math.Clamp(((py - y) * srcH) / h, 0, srcH - 1);
            for (var px = x1; px < x2; px++)
            {
                var sx = Math.Clamp(((px - x) * srcW) / w, 0, srcW - 1);
                var sIdx = ((sy * srcW) + sx) * 4;
                var dIdx = ((py * imgW) + px) * 4;
                if (sIdx + 3 < src.Length)
                {
                    dst[dIdx] = src[sIdx];
                    dst[dIdx + 1] = src[sIdx + 1];
                    dst[dIdx + 2] = src[sIdx + 2];
                    dst[dIdx + 3] = src[sIdx + 3];
                }
            }
        }
    }

    private static void WriteChunk(Stream stream, ReadOnlySpan<byte> chunkType, ReadOnlySpan<byte> data)
    {
        Span<byte> u32 = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(u32, (uint)data.Length);
        stream.Write(u32);
        stream.Write(chunkType);
        if (!data.IsEmpty) stream.Write(data);

        var crc = 0xFFFFFFFFu;
        crc = UpdateCrc32(crc, chunkType);
        crc = UpdateCrc32(crc, data);
        BinaryPrimitives.WriteUInt32BigEndian(u32, crc ^ 0xFFFFFFFFu);
        stream.Write(u32);
    }

    private static uint UpdateCrc32(uint crc, ReadOnlySpan<byte> buf)
    {
        for (var i = 0; i < buf.Length; i++)
        {
            crc = CrcTable[(crc ^ buf[i]) & 0xFFu] ^ (crc >> 8);
        }
        return crc;
    }

    private static uint[] CreateCrc32Table()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1u) != 0 ? 0xEDB88320u ^ (c >> 1) : (c >> 1);
            }
            table[n] = c;
        }
        return table;
    }
}
