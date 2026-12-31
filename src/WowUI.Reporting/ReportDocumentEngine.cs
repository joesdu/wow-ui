using System.Globalization;
using System.Text;
using WowUI.Controls;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.Reporting;

/// <summary>
/// Immutable paginated &amp; evaluated report output produced by <see cref="ReportDocumentEngine"/>.
/// Supports direct preview in <c>ReportViewer</c>, OS printing via <see cref="IPrintService"/>,
/// and 1:1 multi-format export (<c>PDF</c>, <c>XLSX</c>, <c>HTML</c>, <c>CSV</c>, <c>PNG</c>).
/// </summary>
public sealed class ReportRenderedDocument(
    ReportDefinition definition,
    IReadOnlyList<PrintablePage> pages,
    TabularExportSheet tabularSheet,
    PrintOptions printOptions)
{
    public ReportDefinition Definition { get; } = definition;
    public IReadOnlyList<PrintablePage> Pages { get; } = pages;
    public TabularExportSheet TabularSheet { get; } = tabularSheet;
    public PrintOptions PrintOptions { get; } = printOptions;
    public int PageCount => Pages.Count;

    public byte[] ExportPdf(PrintOptions? overrideOptions = null)
        => PdfExporter.ExportPages(Pages, overrideOptions ?? PrintOptions);

    public byte[] ExportXlsx()
        => XlsxExporter.ExportSheet(TabularSheet);

    public string ExportHtml(PrintOptions? overrideOptions = null)
        => HtmlExporter.ExportPages(Pages, overrideOptions ?? PrintOptions);

    public string ExportCsv()
        => CsvExporter.ExportTable(TabularSheet);

    public byte[] ExportPagePng(int oneBasedPage = 1, float dpi = 96f)
    {
        if (Pages.Count == 0) return [];
        var page = Pages[Math.Clamp(oneBasedPage - 1, 0, Pages.Count - 1)];
        return PngPageExporter.ExportPageToPng(page, dpi, PrintOptions.OverlayCalibration);
    }

    public PrintDocumentPayload CreatePrintPayload()
        => PrintDocumentPayload.FromPages(Definition.Title, Pages);
}

/// <summary>
/// Runtime banded report pagination, multi-level grouping, aggregation, subreport, and expression engine.
/// Has zero dependency on <c>ReportDesigner</c> so runtime-only applications deploy with minimal Native AOT footprint.
/// </summary>
public sealed class ReportDocumentEngine
{
    private const string DeferredPageExprPrefix = "\u0002EXPR:";

    private readonly Dictionary<string, Func<IReadOnlyList<ReportValue>, ReportValue>> _customAggregators
        = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Registers a zero-reflection custom aggregation function addressable via <c>Custom('name', [Field])</c> or <see cref="ReportAggregateKind.Custom"/>.</summary>
    public ReportDocumentEngine RegisterCustomAggregator(
        string name,
        Func<IReadOnlyList<ReportValue>, ReportValue> aggregator)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(aggregator);
        _customAggregators[name] = aggregator;
        return this;
    }

    /// <summary>Evaluates and paginates <paramref name="definition"/> against <paramref name="dataSource"/> and optional <paramref name="parameters"/>.</summary>
    public ReportRenderedDocument Render(
        ReportDefinition definition,
        IReportDataSource? dataSource = null,
        IReadOnlyDictionary<string, ReportValue>? parameters = null,
        PrintOptions? printOptionsOverride = null)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var mergedParams = BuildMergedParameters(definition.Parameters, parameters);
        var rawRecords = dataSource is not null ? dataSource.GetRecords() : [];
        var filtered = FilterRecords(rawRecords, definition.FilterExpression, mergedParams);
        var sorted = SortRecords(filtered, definition.Groups, definition.Sorts);

        var paper = definition.ResolvePaperSize();
        var basePrintOpts = (printOptionsOverride ?? new PrintOptions()) with
        {
            DocumentTitle = string.IsNullOrWhiteSpace(definition.Title) ? definition.Name : definition.Title,
            PaperSize = paper,
            Orientation = definition.Orientation,
            Margins = definition.Margins
        };

        var (pageWidthMm, pageHeightMm) = paper.GetEffectiveSizeMm(definition.Orientation);
        var margins = definition.Margins;
        var contentLeftMm = margins.LeftMm;
        var contentWidthMm = MathF.Max(40f, pageWidthMm - margins.LeftMm - margins.RightMm);

        var pageHeaderBand = definition.FindBand(ReportBandKind.PageHeader);
        var pageFooterBand = definition.FindBand(ReportBandKind.PageFooter);
        var reportHeaderBand = definition.FindBand(ReportBandKind.ReportHeader);
        var detailBand = definition.FindBand(ReportBandKind.Detail);
        var reportFooterBand = definition.FindBand(ReportBandKind.ReportFooter);

        var pageFooterReserveMm = pageFooterBand is not null ? MathF.Max(0f, pageFooterBand.HeightMm) : 0f;
        var usableBottomMm = MathF.Max(margins.TopMm + 25f, pageHeightMm - margins.BottomMm - pageFooterReserveMm);

        var draftPages = new List<DraftPage>();
        var tabularColumns = BuildTabularExportColumns(detailBand, dataSource);
        var tabularRows = new List<IReadOnlyList<TabularExportCell>>(sorted.Count + 8);
        TabularExportCell[]? tabularSummaryRow = null;

        DraftPage StartNewPage()
        {
            var pNum = draftPages.Count + 1;
            var dp = new DraftPage(pNum, pageWidthMm, pageHeightMm);
            draftPages.Add(dp);
            dp.CursorYMm = margins.TopMm;

            if (pageHeaderBand is not null)
            {
                var phCtx = MakeContext(null, sorted, mergedParams, pNum, pNum, 0, ReportValue.Null);
                if (ReportExpressionEvaluator.EvaluateCondition(pageHeaderBand.VisibleExpression, phCtx))
                {
                    EmitBandIntoPage(dp, pageHeaderBand, phCtx, contentLeftMm, contentWidthMm, deferTotalPages: true);
                }
            }
            return dp;
        }

        var currentPage = StartNewPage();

        void EnsureSpaceAndEmitBand(ReportBandDefinition band, ReportEvaluationContext ctx)
        {
            if (!ReportExpressionEvaluator.EvaluateCondition(band.VisibleExpression, ctx))
            {
                return;
            }

            var neededH = EstimateBandHeightMm(band, ctx);
            if (currentPage.CursorYMm + neededH > usableBottomMm && currentPage.Elements.Count > 0 && currentPage.CursorYMm > margins.TopMm + (pageHeaderBand?.HeightMm ?? 0f) + 0.5f)
            {
                currentPage = StartNewPage();
            }

            var updatedCtx = new ReportEvaluationContext
            {
                CurrentRecord = ctx.CurrentRecord,
                ScopeRecords = ctx.ScopeRecords,
                Parameters = ctx.Parameters,
                CustomAggregators = _customAggregators,
                PageNumber = currentPage.PageNumber,
                TotalPages = currentPage.PageNumber,
                RowIndex = ctx.RowIndex,
                GroupKey = ctx.GroupKey
            };
            EmitBandIntoPage(currentPage, band, updatedCtx, contentLeftMm, contentWidthMm, deferTotalPages: true);
        }

        // 1. ReportHeader (once at top of page 1)
        if (reportHeaderBand is not null)
        {
            var rhCtx = MakeContext(sorted.Count > 0 ? sorted[0] : null, sorted, mergedParams, currentPage.PageNumber, 1, 0, ReportValue.Null);
            EnsureSpaceAndEmitBand(reportHeaderBand, rhCtx);
        }

        // 2. Grouped or flat Detail rows
        var rowCounter = 0;
        if (definition.Groups.Count > 0)
        {
            EmitGroupedRecordsRecursive(
                sorted,
                definition.Groups,
                groupDepth: 0,
                detailBand,
                mergedParams,
                tabularColumns,
                tabularRows,
                ref rowCounter,
                EnsureSpaceAndEmitBand);
        }
        else if (detailBand is not null)
        {
            for (var i = 0; i < sorted.Count; i++)
            {
                rowCounter++;
                var rec = sorted[i];
                var dCtx = MakeContext(rec, sorted, mergedParams, currentPage.PageNumber, 1, rowCounter, ReportValue.Null);
                EnsureSpaceAndEmitBand(detailBand, dCtx);
                AppendTabularRow(tabularColumns, tabularRows, detailBand, dCtx);
            }
        }

        // 3. ReportFooter (once after all records)
        if (reportFooterBand is not null)
        {
            var rfCtx = MakeContext(null, sorted, mergedParams, currentPage.PageNumber, draftPages.Count, rowCounter, ReportValue.Null);
            EnsureSpaceAndEmitBand(reportFooterBand, rfCtx);
            tabularSummaryRow = TryBuildTabularSummaryRow(tabularColumns, reportFooterBand, rfCtx);
        }

        // 4. PageFooter on EVERY page + second-pass [TotalPages] resolution
        var totalPages = draftPages.Count;
        var finalPages = new List<PrintablePage>(totalPages);
        for (var pIdx = 0; pIdx < totalPages; pIdx++)
        {
            var dp = draftPages[pIdx];
            if (pageFooterBand is not null)
            {
                dp.CursorYMm = pageHeightMm - margins.BottomMm - pageFooterReserveMm;
                var pfCtx = MakeContext(null, sorted, mergedParams, dp.PageNumber, totalPages, rowCounter, ReportValue.Null);
                if (ReportExpressionEvaluator.EvaluateCondition(pageFooterBand.VisibleExpression, pfCtx))
                {
                    EmitBandIntoPage(dp, pageFooterBand, pfCtx, contentLeftMm, contentWidthMm, deferTotalPages: false);
                }
            }

            // Second-pass resolution of any deferred [TotalPages] / [PageNumber] expressions
            for (var eIdx = 0; eIdx < dp.Elements.Count; eIdx++)
            {
                var el = dp.Elements[eIdx];
                if (el.Text is not null && el.Text.StartsWith(DeferredPageExprPrefix, StringComparison.Ordinal))
                {
                    var rawExpr = el.Text[DeferredPageExprPrefix.Length..];
                    var resolveCtx = MakeContext(null, sorted, mergedParams, dp.PageNumber, totalPages, rowCounter, ReportValue.Null);
                    var resolvedText = ReportExpressionEvaluator.Evaluate(rawExpr, resolveCtx).ToFormattedString();
                    dp.Elements[eIdx] = el with { Text = resolvedText };
                }
            }

            finalPages.Add(new PrintablePage(dp.PageNumber, dp.WidthMm, dp.HeightMm, dp.Elements, definition.Title));
        }

        var sheet = new TabularExportSheet(
            string.IsNullOrWhiteSpace(definition.Name) ? "Report" : definition.Name,
            tabularColumns,
            tabularRows,
            definition.Title,
            tabularSummaryRow);

        return new ReportRenderedDocument(definition, finalPages, sheet, basePrintOpts);
    }

    private void EmitGroupedRecordsRecursive(
        List<ReportRecord> scopeRecords,
        List<ReportGroupDefinition> groups,
        int groupDepth,
        ReportBandDefinition? detailBand,
        Dictionary<string, ReportValue> parameters,
        List<TabularExportColumn> tabularColumns,
        List<IReadOnlyList<TabularExportCell>> tabularRows,
        ref int rowCounter,
        Action<ReportBandDefinition, ReportEvaluationContext> emitBand)
    {
        if (groupDepth >= groups.Count)
        {
            if (detailBand is null) return;
            for (var i = 0; i < scopeRecords.Count; i++)
            {
                rowCounter++;
                var rec = scopeRecords[i];
                var dCtx = MakeContext(rec, scopeRecords, parameters, 1, 1, rowCounter, ReportValue.Null);
                emitBand(detailBand, dCtx);
                AppendTabularRow(tabularColumns, tabularRows, detailBand, dCtx);
            }
            return;
        }

        var grpDef = groups[groupDepth];
        var buckets = new List<(ReportValue Key, List<ReportRecord> Rows)>();
        for (var i = 0; i < scopeRecords.Count; i++)
        {
            var rec = scopeRecords[i];
            rec.TryGetField(grpDef.GroupField, out var key);
            if (buckets.Count == 0 || buckets[^1].Key != key)
            {
                buckets.Add((key, [rec]));
            }
            else
            {
                buckets[^1].Rows.Add(rec);
            }
        }

        for (var b = 0; b < buckets.Count; b++)
        {
            var (gKey, gRows) = buckets[b];
            var gFirst = gRows.Count > 0 ? gRows[0] : null;
            var gCtx = MakeContext(gFirst, gRows, parameters, 1, 1, rowCounter, gKey);

            if (grpDef.HeaderBand is not null)
            {
                emitBand(grpDef.HeaderBand, gCtx);
            }

            EmitGroupedRecordsRecursive(
                gRows,
                groups,
                groupDepth + 1,
                detailBand,
                parameters,
                tabularColumns,
                tabularRows,
                ref rowCounter,
                emitBand);

            if (grpDef.FooterBand is not null)
            {
                var gfCtx = MakeContext(gFirst, gRows, parameters, 1, 1, rowCounter, gKey);
                emitBand(grpDef.FooterBand, gfCtx);
            }
        }
    }

    private float EstimateBandHeightMm(ReportBandDefinition band, ReportEvaluationContext ctx)
    {
        var maxH = MathF.Max(2f, band.HeightMm);
        for (var i = 0; i < band.Elements.Count; i++)
        {
            var el = band.Elements[i];
            if (!ReportExpressionEvaluator.EvaluateCondition(el.VisibleExpression, ctx)) continue;

            var bottom = el.YMm + el.HeightMm;
            if (el.Kind == ReportElementKind.Subreport && el.Subreport is not null)
            {
                var childRows = ctx.CurrentRecord?.GetRelationRows(el.SubreportRelationKey) ?? [];
                var childDoc = Render(el.Subreport, new DictionaryReportDataSource(childRows), ctx.Parameters);
                if (childDoc.Pages.Count > 0)
                {
                    var subMaxBottom = 0f;
                    foreach (var pe in childDoc.Pages[0].Elements)
                    {
                        subMaxBottom = MathF.Max(subMaxBottom, pe.YMm + pe.HeightMm);
                    }
                    bottom = MathF.Max(bottom, el.YMm + subMaxBottom);
                }
            }
            else if (el.Kind == ReportElementKind.Table && el.TableColumns is { Count: > 0 })
            {
                var rowsCount = ctx.ScopeRecords.Count;
                bottom = MathF.Max(bottom, el.YMm + 6f + (rowsCount * 5.5f));
            }

            if (bottom > maxH) maxH = bottom;
        }
        return maxH;
    }

    private void EmitBandIntoPage(
        DraftPage page,
        ReportBandDefinition band,
        ReportEvaluationContext ctx,
        float bandOriginXMm,
        float contentWidthMm,
        bool deferTotalPages)
    {
        var bandTopMm = page.CursorYMm;
        var maxAdvanceMm = MathF.Max(1f, band.HeightMm);
        _ = contentWidthMm;

        for (var i = 0; i < band.Elements.Count; i++)
        {
            var el = band.Elements[i];
            if (!ReportExpressionEvaluator.EvaluateCondition(el.VisibleExpression, ctx))
            {
                continue;
            }

            var absX = bandOriginXMm + el.XMm;
            var absY = bandTopMm + el.YMm;
            var fg = ParseHexColor(el.Style.ForegroundHex, 0x1E293BFFu);
            var bg = ParseHexColor(el.Style.BackgroundHex, 0u);
            var border = ParseHexColor(el.Style.BorderHex, 0u);

            switch (el.Kind)
            {
                case ReportElementKind.Rectangle:
                    page.Elements.Add(new PrintablePageElement(
                        PrintableElementKind.Rectangle,
                        absX,
                        absY,
                        el.WidthMm,
                        el.HeightMm,
                        FillRgba: bg,
                        StrokeRgba: border != 0 ? border : 0xCBD5E1FFu,
                        StrokeWidthMm: MathF.Max(0.15f, el.Style.BorderWidthMm)));
                    break;

                case ReportElementKind.Line:
                    page.Elements.Add(new PrintablePageElement(
                        PrintableElementKind.Line,
                        absX,
                        absY,
                        el.WidthMm,
                        el.HeightMm,
                        StrokeRgba: border != 0 ? border : fg,
                        StrokeWidthMm: MathF.Max(0.2f, el.Style.BorderWidthMm)));
                    break;

                case ReportElementKind.Image when el.ImageRgba is not null && el.ImagePixelWidth > 0 && el.ImagePixelHeight > 0:
                    page.Elements.Add(new PrintablePageElement(
                        PrintableElementKind.Image,
                        absX,
                        absY,
                        el.WidthMm,
                        el.HeightMm,
                        ImageRgba: el.ImageRgba,
                        ImagePixelWidth: el.ImagePixelWidth,
                        ImagePixelHeight: el.ImagePixelHeight));
                    break;

                case ReportElementKind.CheckBox:
                {
                    var isChecked = !string.IsNullOrWhiteSpace(el.Expression) && ReportExpressionEvaluator.Evaluate(el.Expression, ctx).AsBoolean();
                    var label = string.IsNullOrWhiteSpace(el.Text)
                        ? (isChecked ? "[x]" : "[ ]")
                        : $"{(isChecked ? "[x] " : "[ ] ")}{el.Text}";
                    EmitOptionalBox(page, absX, absY, el.WidthMm, el.HeightMm, bg, border, el.Style.BorderWidthMm);
                    page.Elements.Add(new PrintablePageElement(
                        PrintableElementKind.Text,
                        absX,
                        absY,
                        el.WidthMm,
                        el.HeightMm,
                        label,
                        FontSizePt: el.Style.FontSizePt,
                        Bold: el.Style.Bold,
                        Monospace: true,
                        TextAlign: el.Style.Align,
                        ForegroundRgba: fg));
                    break;
                }

                case ReportElementKind.Barcode:
                {
                    var payload = ResolveElementText(el, ctx, deferTotalPages: false);
                    EmitDeterministicBarcodeBars(page, absX, absY, el.WidthMm, el.HeightMm, payload, fg);
                    break;
                }

                case ReportElementKind.Table when el.TableColumns is { Count: > 0 } tCols:
                {
                    var ty = absY;
                    var tx = absX;
                    const float th = 6f;
                    for (var c = 0; c < tCols.Count; c++)
                    {
                        var tc = tCols[c];
                        page.Elements.Add(new PrintablePageElement(
                            PrintableElementKind.Rectangle, tx, ty, tc.WidthMm, th, FillRgba: 0xF1F5F9FFu, StrokeRgba: 0xCBD5E1FFu, StrokeWidthMm: 0.15f));
                        page.Elements.Add(new PrintablePageElement(
                            PrintableElementKind.Text, tx + 1f, ty + 1f, MathF.Max(2f, tc.WidthMm - 2f), th - 1.5f, tc.Header, FontSizePt: 8.5f, Bold: true, TextAlign: tc.Align, ForegroundRgba: fg));
                        tx += tc.WidthMm;
                    }
                    ty += th;

                    for (var r = 0; r < ctx.ScopeRecords.Count; r++)
                    {
                        var rowCtx = MakeContext(ctx.ScopeRecords[r], ctx.ScopeRecords, ctx.Parameters, ctx.PageNumber, ctx.TotalPages, r + 1, ctx.GroupKey);
                        tx = absX;
                        for (var c = 0; c < tCols.Count; c++)
                        {
                            var tc = tCols[c];
                            var cellTxt = ReportExpressionEvaluator.Evaluate(tc.Expression, rowCtx).ToFormattedString(tc.FormatString);
                            page.Elements.Add(new PrintablePageElement(
                                PrintableElementKind.Rectangle, tx, ty, tc.WidthMm, 5.5f, StrokeRgba: 0xE2E8F0FFu, StrokeWidthMm: 0.15f));
                            page.Elements.Add(new PrintablePageElement(
                                PrintableElementKind.Text, tx + 1f, ty + 0.8f, MathF.Max(2f, tc.WidthMm - 2f), 4.5f, cellTxt, FontSizePt: 8.5f, TextAlign: tc.Align, ForegroundRgba: fg));
                            tx += tc.WidthMm;
                        }
                        ty += 5.5f;
                    }
                    maxAdvanceMm = MathF.Max(maxAdvanceMm, (ty - bandTopMm) + 1f);
                    break;
                }

                case ReportElementKind.Subreport when el.Subreport is not null:
                {
                    var childRows = ctx.CurrentRecord?.GetRelationRows(el.SubreportRelationKey) ?? [];
                    var subOverrides = el.Subreport.DeepClone();
                    subOverrides.Margins = PrintPageMargins.Zero;
                    var childDoc = Render(subOverrides, new DictionaryReportDataSource(childRows), ctx.Parameters);
                    if (childDoc.Pages.Count > 0)
                    {
                        var subBottom = 0f;
                        foreach (var subEl in childDoc.Pages[0].Elements)
                        {
                            page.Elements.Add(subEl with
                            {
                                XMm = absX + subEl.XMm,
                                YMm = absY + subEl.YMm
                            });
                            subBottom = MathF.Max(subBottom, subEl.YMm + subEl.HeightMm);
                        }
                        maxAdvanceMm = MathF.Max(maxAdvanceMm, el.YMm + subBottom + 1f);
                    }
                    break;
                }

                default:
                {
                    EmitOptionalBox(page, absX, absY, el.WidthMm, el.HeightMm, bg, border, el.Style.BorderWidthMm);
                    var text = ResolveElementText(el, ctx, deferTotalPages);
                    page.Elements.Add(new PrintablePageElement(
                        PrintableElementKind.Text,
                        absX,
                        absY,
                        el.WidthMm,
                        el.HeightMm,
                        text,
                        FontSizePt: el.Style.FontSizePt,
                        Bold: el.Style.Bold,
                        Monospace: el.Style.Monospace,
                        TextAlign: el.Style.Align,
                        ForegroundRgba: fg));
                    break;
                }
            }

            maxAdvanceMm = MathF.Max(maxAdvanceMm, el.YMm + el.HeightMm);
        }

        page.CursorYMm += maxAdvanceMm;
    }

    private static string ResolveElementText(ReportElementDefinition el, ReportEvaluationContext ctx, bool deferTotalPages)
    {
        if (el.Aggregate != ReportAggregateKind.None)
        {
            var aggVal = ReportExpressionEvaluator.ComputeAggregate(el.Aggregate, el.Expression, ctx, el.CustomAggregateName);
            return aggVal.ToFormattedString(el.Style.FormatString);
        }

        if (!string.IsNullOrWhiteSpace(el.Expression))
        {
            if (deferTotalPages && el.Expression.Contains("TotalPages", StringComparison.OrdinalIgnoreCase))
            {
                return DeferredPageExprPrefix + el.Expression;
            }
            return ReportExpressionEvaluator.Evaluate(el.Expression, ctx).ToFormattedString(el.Style.FormatString);
        }

        return el.Text ?? string.Empty;
    }

    private static void EmitOptionalBox(DraftPage page, float x, float y, float w, float h, uint bg, uint border, float bw)
    {
        if (bg == 0u && border == 0u) return;
        page.Elements.Add(new PrintablePageElement(
            PrintableElementKind.Rectangle,
            x,
            y,
            w,
            h,
            FillRgba: bg,
            StrokeRgba: border,
            StrokeWidthMm: MathF.Max(0.15f, bw)));
    }

    private static void EmitDeterministicBarcodeBars(DraftPage page, float x, float y, float w, float h, string payload, uint fg)
    {
        var text = string.IsNullOrEmpty(payload) ? "0000" : payload;
        var barAreaH = MathF.Max(2f, h - 3.2f);
        var moduleCount = Math.Max(16, (text.Length * 7) + 10);
        var modW = MathF.Max(0.25f, w / moduleCount);

        var curX = x;
        for (var m = 0; m < moduleCount && curX + modW <= x + w + 0.05f; m++)
        {
            var ch = text[m % text.Length];
            var bit = ((ch * 31 + m * 17) & 3) != 0 && (m % 2 == 0 || ((ch >> (m % 5)) & 1) == 1);
            if (m is 0 or 2 || m == moduleCount - 1 || bit)
            {
                page.Elements.Add(new PrintablePageElement(
                    PrintableElementKind.Rectangle,
                    curX,
                    y,
                    modW * 0.85f,
                    barAreaH,
                    FillRgba: fg));
            }
            curX += modW;
        }

        page.Elements.Add(new PrintablePageElement(
            PrintableElementKind.Text,
            x,
            y + barAreaH + 0.3f,
            w,
            3f,
            text,
            FontSizePt: 7f,
            Monospace: true,
            TextAlign: PrintableTextAlign.Center,
            ForegroundRgba: fg));
    }

    private ReportEvaluationContext MakeContext(
        ReportRecord? current,
        IReadOnlyList<ReportRecord> scope,
        IReadOnlyDictionary<string, ReportValue> parameters,
        int pageNum,
        int totalPages,
        int rowIndex,
        ReportValue groupKey) => new()
        {
            CurrentRecord = current,
            ScopeRecords = scope,
            Parameters = parameters,
            CustomAggregators = _customAggregators,
            PageNumber = pageNum,
            TotalPages = totalPages,
            RowIndex = rowIndex,
            GroupKey = groupKey
        };

    private static Dictionary<string, ReportValue> BuildMergedParameters(
        Dictionary<string, string> defaults,
        IReadOnlyDictionary<string, ReportValue>? runtime)
    {
        var map = new Dictionary<string, ReportValue>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in defaults)
        {
            map[kv.Key] = ReportValue.ParseLiteralOrText(kv.Value);
        }
        if (runtime is not null)
        {
            foreach (var kv in runtime)
            {
                map[kv.Key] = kv.Value;
            }
        }
        return map;
    }

    private List<ReportRecord> FilterRecords(
        IReadOnlyList<ReportRecord> records,
        string? filterExpression,
        Dictionary<string, ReportValue> parameters)
    {
        if (string.IsNullOrWhiteSpace(filterExpression))
        {
            return [.. records];
        }

        var result = new List<ReportRecord>(records.Count);
        for (var i = 0; i < records.Count; i++)
        {
            var ctx = MakeContext(records[i], records, parameters, 1, 1, i + 1, ReportValue.Null);
            if (ReportExpressionEvaluator.EvaluateCondition(filterExpression, ctx))
            {
                result.Add(records[i]);
            }
        }
        return result;
    }

    private static List<ReportRecord> SortRecords(
        List<ReportRecord> records,
        List<ReportGroupDefinition> groups,
        List<ReportSortRule> sorts)
    {
        if (records.Count <= 1 || (groups.Count == 0 && sorts.Count == 0))
        {
            return records;
        }

        var copy = new List<ReportRecord>(records);
        copy.Sort((a, b) =>
        {
            for (var g = 0; g < groups.Count; g++)
            {
                a.TryGetField(groups[g].GroupField, out var av);
                b.TryGetField(groups[g].GroupField, out var bv);
                var cmp = av.CompareTo(bv);
                if (cmp != 0) return groups[g].SortDirection == ReportSortDirection.Descending ? -cmp : cmp;
            }

            for (var s = 0; s < sorts.Count; s++)
            {
                a.TryGetField(sorts[s].FieldName, out var av);
                b.TryGetField(sorts[s].FieldName, out var bv);
                var cmp = av.CompareTo(bv);
                if (cmp != 0) return sorts[s].Direction == ReportSortDirection.Descending ? -cmp : cmp;
            }

            return 0;
        });
        return copy;
    }

    private static List<TabularExportColumn> BuildTabularExportColumns(
        ReportBandDefinition? detailBand,
        IReportDataSource? dataSource)
    {
        var cols = new List<TabularExportColumn>();
        if (detailBand is not null)
        {
            var orderedEls = new List<ReportElementDefinition>(detailBand.Elements);
            orderedEls.Sort(static (a, b) => a.XMm.CompareTo(b.XMm));
            for (var i = 0; i < orderedEls.Count; i++)
            {
                var el = orderedEls[i];
                if (el.Kind is ReportElementKind.Field or ReportElementKind.Text or ReportElementKind.CheckBox)
                {
                    var title = !string.IsNullOrWhiteSpace(el.Name)
                        ? el.Name
                        : (!string.IsNullOrWhiteSpace(el.Text) ? el.Text! : (el.Expression?.Trim('[', ']') ?? $"Col{i + 1}"));
                    cols.Add(new TabularExportColumn(
                        el.Id,
                        title,
                        MathF.Max(60f, el.WidthMm * 3.6f),
                        el.Style.Align,
                        el.Style.Align == PrintableTextAlign.Right));
                }
            }
        }

        if (cols.Count == 0 && dataSource is not null)
        {
            foreach (var f in dataSource.SchemaFields)
            {
                cols.Add(new TabularExportColumn(f, f, 120f));
            }
        }
        return cols;
    }

    private static void AppendTabularRow(
        List<TabularExportColumn> cols,
        List<IReadOnlyList<TabularExportCell>> rows,
        ReportBandDefinition detailBand,
        ReportEvaluationContext ctx)
    {
        if (cols.Count == 0) return;
        var row = new TabularExportCell[cols.Count];
        for (var c = 0; c < cols.Count; c++)
        {
            var col = cols[c];
            ReportElementDefinition? match = null;
            for (var i = 0; i < detailBand.Elements.Count; i++)
            {
                if (detailBand.Elements[i].Id == col.Key) { match = detailBand.Elements[i]; break; }
            }

            if (match is not null && !string.IsNullOrWhiteSpace(match.Expression))
            {
                var rv = ReportExpressionEvaluator.Evaluate(match.Expression, ctx);
                var formatted = rv.ToFormattedString(match.Style.FormatString);
                row[c] = rv.Kind switch
                {
                    ReportValueKind.Number when rv.TryGetNumber(out var n) => TabularExportCell.Number(n, formatted),
                    ReportValueKind.Boolean => TabularExportCell.Boolean(rv.AsBoolean(), formatted),
                    _ => TabularExportCell.Text(formatted)
                };
            }
            else if (match is not null)
            {
                row[c] = TabularExportCell.Text(match.Text);
            }
            else if (ctx.CurrentRecord is not null && ctx.CurrentRecord.TryGetField(col.Key, out var fv))
            {
                row[c] = fv.Kind == ReportValueKind.Number && fv.TryGetNumber(out var n)
                    ? TabularExportCell.Number(n, fv.ToFormattedString())
                    : TabularExportCell.Text(fv.ToFormattedString());
            }
            else
            {
                row[c] = TabularExportCell.Text(string.Empty);
            }
        }
        rows.Add(row);
    }

    private static TabularExportCell[]? TryBuildTabularSummaryRow(
        List<TabularExportColumn> cols,
        ReportBandDefinition reportFooter,
        ReportEvaluationContext ctx)
    {
        if (cols.Count == 0 || reportFooter.Elements.Count == 0) return null;
        var cells = new TabularExportCell[cols.Count];
        var sb = new StringBuilder();
        for (var i = 0; i < reportFooter.Elements.Count; i++)
        {
            var txt = ResolveElementText(reportFooter.Elements[i], ctx, deferTotalPages: false);
            if (!string.IsNullOrWhiteSpace(txt))
            {
                if (sb.Length > 0) sb.Append(" | ");
                sb.Append(txt);
            }
        }
        if (sb.Length == 0) return null;
        cells[0] = TabularExportCell.Text(sb.ToString());
        for (var c = 1; c < cols.Count; c++) cells[c] = TabularExportCell.Text(string.Empty);
        return cells;
    }

    private static uint ParseHexColor(string? hex, uint fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        var s = hex.AsSpan().Trim();
        if (s.StartsWith("#", StringComparison.Ordinal)) s = s[1..];
        if (s.Length == 6 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            return (rgb << 8) | 0xFFu;
        }
        if (s.Length == 8 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgba))
        {
            return rgba;
        }
        return fallback;
    }

    private sealed class DraftPage(int pageNumber, float widthMm, float heightMm)
    {
        public int PageNumber { get; } = pageNumber;
        public float WidthMm { get; } = widthMm;
        public float HeightMm { get; } = heightMm;
        public float CursorYMm { get; set; }
        public List<PrintablePageElement> Elements { get; } = [];
    }
}
