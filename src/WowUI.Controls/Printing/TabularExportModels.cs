using System.Globalization;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.Controls;

/// <summary>Row scope applied when exporting or printing a data grid or list.</summary>
public enum ExportRowScope : byte
{
    All = 0,
    Filtered = 1,
    Selected = 2
}

/// <summary>Typed cell value classification preserved in OpenXML <c>.xlsx</c> and formatted exports.</summary>
public enum TabularCellKind : byte
{
    Text = 0,
    Number = 1,
    Boolean = 2,
    DateTime = 3
}

/// <summary>Column metadata for tabular export and pagination.</summary>
public sealed record TabularExportColumn(
    string Key,
    string Title,
    float WidthPx = 120f,
    PrintableTextAlign Align = PrintableTextAlign.Left,
    bool IsNumeric = false);

/// <summary>Typed cell value for tabular export and pagination.</summary>
public readonly record struct TabularExportCell(
    TabularCellKind Kind,
    string DisplayText,
    double NumericValue = 0d,
    bool BooleanValue = false,
    DateTime DateTimeValue = default)
{
    public static TabularExportCell Text(string? text) => new(TabularCellKind.Text, text ?? string.Empty);

    public static TabularExportCell Number(double value, string? formatted = null)
        => new(
            TabularCellKind.Number,
            formatted ?? value.ToString("G", CultureInfo.InvariantCulture),
            NumericValue: double.IsFinite(value) ? value : 0d);

    public static TabularExportCell Boolean(bool value, string? formatted = null)
        => new(TabularCellKind.Boolean, formatted ?? (value ? "True" : "False"), BooleanValue: value);

    public static TabularExportCell Date(DateTime value, string? formatted = null)
        => new(
            TabularCellKind.DateTime,
            formatted ?? value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateTimeValue: value);
}

/// <summary>Worksheet / tabular dataset ready for XLSX, PDF, HTML, CSV, PNG, or native printer pagination.</summary>
public sealed record TabularExportSheet(
    string SheetName,
    IReadOnlyList<TabularExportColumn> Columns,
    IReadOnlyList<IReadOnlyList<TabularExportCell>> Rows,
    string? Title = null,
    IReadOnlyList<TabularExportCell>? SummaryRow = null);

/// <summary>
/// Paginates <see cref="TabularExportSheet"/> datasets and mounted <see cref="NodeArena"/> component subtrees
/// into platform-neutral <see cref="PrintablePage"/> documents with repeating headers, footers, and page numbers.
/// </summary>
public static class WowUiPrintPaginator
{
    private const float PxToMm = 25.4f / 96f;

    /// <summary>Paginates <paramref name="sheet"/> into one or more <see cref="PrintablePage"/> instances.</summary>
    public static IReadOnlyList<PrintablePage> PaginateTable(TabularExportSheet sheet, PrintOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var opts = options ?? new PrintOptions { DocumentTitle = sheet.Title ?? sheet.SheetName };
        var (pageW, pageH) = opts.PaperSize.GetEffectiveSizeMm(opts.Orientation);
        var margins = opts.Margins;

        var contentX = margins.LeftMm;
        var contentW = MathF.Max(40f, pageW - margins.LeftMm - margins.RightMm);
        var headerAreaH = (!string.IsNullOrWhiteSpace(opts.HeaderText) || !string.IsNullOrWhiteSpace(sheet.Title)) ? 10f : 0f;
        var footerAreaH = (!string.IsNullOrWhiteSpace(opts.FooterText) || opts.ShowPageNumbers) ? 8f : 0f;

        var bodyTop = margins.TopMm + headerAreaH;
        var bodyBottom = pageH - margins.BottomMm - footerAreaH;
        var usableBodyH = MathF.Max(24f, bodyBottom - bodyTop);

        const float tableHeaderH = 7.5f;
        const float rowH = 6.5f;
        var maxRowsPerPage = Math.Max(1, (int)MathF.Floor((usableBodyH - tableHeaderH) / rowH));

        var cols = sheet.Columns;
        var colWidthsMm = ComputeProportionalWidthsMm(cols, contentW);
        var totalRows = sheet.Rows.Count;
        var includeSummary = sheet.SummaryRow is { Count: > 0 };
        var effectiveTotalItems = totalRows + (includeSummary ? 1 : 0);
        var pageCount = Math.Max(1, (effectiveTotalItems + maxRowsPerPage - 1) / maxRowsPerPage);

        var pages = new List<PrintablePage>(pageCount);
        var rowCursor = 0;
        var summaryEmitted = !includeSummary;

        for (var pageIdx = 0; pageIdx < pageCount; pageIdx++)
        {
            var pageNum = pageIdx + 1;
            var elements = new List<PrintablePageElement>(64);

            // Optional document / page header
            var topTitle = !string.IsNullOrWhiteSpace(opts.HeaderText) ? opts.HeaderText! : (sheet.Title ?? string.Empty);
            if (!string.IsNullOrWhiteSpace(topTitle))
            {
                elements.Add(new PrintablePageElement(
                    PrintableElementKind.Text,
                    contentX,
                    margins.TopMm,
                    contentW,
                    6f,
                    topTitle,
                    FontSizePt: 11.5f,
                    Bold: true,
                    ForegroundRgba: 0x0F172AFFu));
            }

            // Repeating table header row
            if (cols.Count > 0)
            {
                elements.Add(new PrintablePageElement(
                    PrintableElementKind.Rectangle,
                    contentX,
                    bodyTop,
                    contentW,
                    tableHeaderH,
                    FillRgba: 0xF1F5F9FFu,
                    StrokeRgba: 0xCBD5E1FFu,
                    StrokeWidthMm: 0.2f));

                var cx = contentX;
                for (var c = 0; c < cols.Count; c++)
                {
                    var cw = colWidthsMm[c];
                    elements.Add(new PrintablePageElement(
                        PrintableElementKind.Text,
                        cx + 1.5f,
                        bodyTop + 1.4f,
                        MathF.Max(2f, cw - 3f),
                        tableHeaderH - 2f,
                        cols[c].Title,
                        FontSizePt: 8.5f,
                        Bold: true,
                        TextAlign: cols[c].Align,
                        ForegroundRgba: 0x1E293BFFu));
                    cx += cw;
                }
            }

            // Data rows on this page
            var y = bodyTop + tableHeaderH;
            var rowsOnThisPage = 0;
            while (rowCursor < totalRows && rowsOnThisPage < maxRowsPerPage)
            {
                var rowCells = sheet.Rows[rowCursor++];
                rowsOnThisPage++;
                var zebraFill = (rowCursor % 2 == 0) ? 0xF8FAFCFFu : 0u;
                elements.Add(new PrintablePageElement(
                    PrintableElementKind.Rectangle,
                    contentX,
                    y,
                    contentW,
                    rowH,
                    FillRgba: zebraFill,
                    StrokeRgba: 0xE2E8F0FFu,
                    StrokeWidthMm: 0.15f));

                var cx = contentX;
                for (var c = 0; c < cols.Count; c++)
                {
                    var cw = colWidthsMm[c];
                    var txt = c < rowCells.Count ? rowCells[c].DisplayText : string.Empty;
                    elements.Add(new PrintablePageElement(
                        PrintableElementKind.Text,
                        cx + 1.5f,
                        y + 1.2f,
                        MathF.Max(2f, cw - 3f),
                        rowH - 1.8f,
                        txt,
                        FontSizePt: 8.5f,
                        Bold: false,
                        TextAlign: cols[c].Align,
                        ForegroundRgba: 0x334155FFu));
                    cx += cw;
                }
                y += rowH;
            }

            // Summary row at end of data
            if (!summaryEmitted && rowCursor >= totalRows && rowsOnThisPage < maxRowsPerPage)
            {
                summaryEmitted = true;
                var sumCells = sheet.SummaryRow!;
                elements.Add(new PrintablePageElement(
                    PrintableElementKind.Rectangle,
                    contentX,
                    y,
                    contentW,
                    rowH,
                    FillRgba: 0xEEF2FFFFu,
                    StrokeRgba: 0xCBD5E1FFu,
                    StrokeWidthMm: 0.2f));

                var cx = contentX;
                for (var c = 0; c < cols.Count; c++)
                {
                    var cw = colWidthsMm[c];
                    var txt = c < sumCells.Count ? sumCells[c].DisplayText : string.Empty;
                    elements.Add(new PrintablePageElement(
                        PrintableElementKind.Text,
                        cx + 1.5f,
                        y + 1.2f,
                        MathF.Max(2f, cw - 3f),
                        rowH - 1.8f,
                        txt,
                        FontSizePt: 8.5f,
                        Bold: true,
                        TextAlign: cols[c].Align,
                        ForegroundRgba: 0x1E293BFFu));
                    cx += cw;
                }
            }

            AppendPageFooter(elements, opts, pageNum, pageCount, contentX, contentW, pageH - margins.BottomMm - 4.5f);
            pages.Add(new PrintablePage(pageNum, pageW, pageH, elements, opts.DocumentTitle));
        }

        return pages;
    }

    /// <summary>Paginates a laid-out <see cref="NodeArena"/> component subtree into one or more <see cref="PrintablePage"/> sheets.</summary>
    public static IReadOnlyList<PrintablePage> PaginateArenaSubtree(
        NodeArena arena,
        NodeId subtreeRoot,
        PrintOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        var opts = options ?? new PrintOptions();
        var (pageW, pageH) = opts.PaperSize.GetEffectiveSizeMm(opts.Orientation);
        if (subtreeRoot.IsNone || !arena.IsAlive(subtreeRoot))
        {
            return [new PrintablePage(1, pageW, pageH, [], opts.DocumentTitle)];
        }

        var margins = opts.Margins;
        var contentX = margins.LeftMm;
        var contentW = MathF.Max(40f, pageW - margins.LeftMm - margins.RightMm);
        var headerH = !string.IsNullOrWhiteSpace(opts.HeaderText) ? 8f : 0f;
        var footerH = (!string.IsNullOrWhiteSpace(opts.FooterText) || opts.ShowPageNumbers) ? 8f : 0f;
        var sliceTop = margins.TopMm + headerH;
        var sliceH = MathF.Max(30f, pageH - margins.BottomMm - footerH - sliceTop);

        var rootBox = OverlayPositioner.ComputeNodeViewportRect(arena, subtreeRoot);
        var scaleToFitW = rootBox.Width > 1f
            ? MathF.Min(1f, contentW / (rootBox.Width * PxToMm))
            : 1f;
        var mmPerPx = PxToMm * scaleToFitW;

        var rawItems = new List<PrintablePageElement>(64);
        CollectArenaElements(arena, subtreeRoot, rootBox.X, rootBox.Y, mmPerPx, rawItems);

        var maxBottomMm = 0f;
        for (var i = 0; i < rawItems.Count; i++)
        {
            var bottom = rawItems[i].YMm + rawItems[i].HeightMm;
            if (bottom > maxBottomMm) maxBottomMm = bottom;
        }

        var pageCount = Math.Max(1, (int)MathF.Ceiling(MathF.Max(1f, maxBottomMm) / sliceH));
        var pages = new List<PrintablePage>(pageCount);

        for (var p = 0; p < pageCount; p++)
        {
            var pageNum = p + 1;
            var bandStart = p * sliceH;
            var bandEnd = bandStart + sliceH;
            var pageElems = new List<PrintablePageElement>();

            if (!string.IsNullOrWhiteSpace(opts.HeaderText))
            {
                pageElems.Add(new PrintablePageElement(
                    PrintableElementKind.Text,
                    contentX,
                    margins.TopMm,
                    contentW,
                    6f,
                    opts.HeaderText,
                    FontSizePt: 10.5f,
                    Bold: true));
            }

            for (var i = 0; i < rawItems.Count; i++)
            {
                var item = rawItems[i];
                var itemMid = item.YMm + (item.HeightMm * 0.5f);
                if (itemMid < bandStart || itemMid >= bandEnd) continue;

                pageElems.Add(item with
                {
                    XMm = contentX + item.XMm,
                    YMm = sliceTop + (item.YMm - bandStart)
                });
            }

            AppendPageFooter(pageElems, opts, pageNum, pageCount, contentX, contentW, pageH - margins.BottomMm - 4.5f);
            pages.Add(new PrintablePage(pageNum, pageW, pageH, pageElems, opts.DocumentTitle));
        }

        return pages;
    }

    private static void CollectArenaElements(
        NodeArena arena,
        NodeId node,
        float originXPx,
        float originYPx,
        float mmPerPx,
        List<PrintablePageElement> output)
    {
        if (!arena.IsAlive(node)) return;
        var computed = StyleResolver.GetComputedStyle(arena, node);
        if (computed.Opacity <= 0.001f && computed.ThemeHash != 0) return;

        var vp = OverlayPositioner.ComputeNodeViewportRect(arena, node);
        var xMm = (vp.X - originXPx) * mmPerPx;
        var yMm = (vp.Y - originYPx) * mmPerPx;
        var wMm = vp.Width * mmPerPx;
        var hMm = vp.Height * mmPerPx;

        var hasBg = (computed.BackgroundRgba & 0xFFu) > 0;
        var hasBorder = computed.Border.Top > 0f && (computed.BorderColorRgba & 0xFFu) > 0;
        if (wMm > 0.1f && hMm > 0.1f && (hasBg || hasBorder))
        {
            output.Add(new PrintablePageElement(
                PrintableElementKind.Rectangle,
                xMm,
                yMm,
                wMm,
                hMm,
                FillRgba: hasBg ? computed.BackgroundRgba : 0u,
                StrokeRgba: hasBorder ? computed.BorderColorRgba : 0u,
                StrokeWidthMm: MathF.Max(0.15f, computed.Border.Top * mmPerPx)));
        }

        var text = arena.GetText(node);
        if (!string.IsNullOrWhiteSpace(text))
        {
            output.Add(new PrintablePageElement(
                PrintableElementKind.Text,
                xMm,
                yMm,
                MathF.Max(4f, wMm),
                MathF.Max(3.5f, hMm),
                text,
                FontSizePt: Math.Clamp((computed.FontSize > 0f ? computed.FontSize : 14f) * 0.75f, 7f, 24f),
                Bold: computed.FontWeight >= 600,
                ForegroundRgba: (computed.TextColorRgba & 0xFFu) > 0 ? computed.TextColorRgba : 0x1E293BFFu));
        }

        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            CollectArenaElements(arena, child, originXPx, originYPx, mmPerPx, output);
            child = arena.GetTopology(child).NextSibling;
        }
    }

    private static float[] ComputeProportionalWidthsMm(IReadOnlyList<TabularExportColumn> cols, float totalWidthMm)
    {
        if (cols.Count == 0) return [];
        var sumPx = 0f;
        for (var i = 0; i < cols.Count; i++)
        {
            sumPx += cols[i].WidthPx > 10f ? cols[i].WidthPx : 120f;
        }

        var widths = new float[cols.Count];
        for (var i = 0; i < cols.Count; i++)
        {
            var w = cols[i].WidthPx > 10f ? cols[i].WidthPx : 120f;
            widths[i] = totalWidthMm * (w / sumPx);
        }
        return widths;
    }

    private static void AppendPageFooter(
        List<PrintablePageElement> elements,
        PrintOptions options,
        int pageNumber,
        int totalPages,
        float contentX,
        float contentW,
        float footerY)
    {
        if (!string.IsNullOrWhiteSpace(options.FooterText))
        {
            elements.Add(new PrintablePageElement(
                PrintableElementKind.Text,
                contentX,
                footerY,
                contentW * 0.65f,
                4.5f,
                options.FooterText,
                FontSizePt: 8f,
                ForegroundRgba: 0x64748BFFu));
        }

        if (options.ShowPageNumbers)
        {
            var pageLabel = string.Create(CultureInfo.InvariantCulture, $"Page {pageNumber} / {totalPages}");
            elements.Add(new PrintablePageElement(
                PrintableElementKind.Text,
                contentX,
                footerY,
                contentW,
                4.5f,
                pageLabel,
                FontSizePt: 8f,
                TextAlign: PrintableTextAlign.Right,
                ForegroundRgba: 0x64748BFFu));
        }
    }
}
