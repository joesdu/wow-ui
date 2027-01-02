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
    PrintOptions printOptions,
    int subreportRenderCount = 0,
    int aggregateEvaluationCount = 0,
    long expressionEvaluationCount = 0)
{
    public ReportDefinition Definition { get; } = definition;
    public IReadOnlyList<PrintablePage> Pages { get; } = pages;
    public TabularExportSheet TabularSheet { get; } = tabularSheet;
    public PrintOptions PrintOptions { get; } = printOptions;
    public int PageCount => Pages.Count;

    /// <summary>Total embedded subreport layout executions performed during this render pass.</summary>
    public int SubreportRenderCount { get; } = subreportRenderCount;

    /// <summary>Total distinct scoped aggregate sweeps executed during this render pass (excluding cache hits).</summary>
    public int AggregateEvaluationCount { get; } = aggregateEvaluationCount;

    /// <summary>Total top-level formula/visibility evaluations executed during this render pass.</summary>
    public long ExpressionEvaluationCount { get; } = expressionEvaluationCount;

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
    private const int MaxSubreportDepth = 8;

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
        var sorted = SortRecords(filtered, definition.Groups ?? [], definition.Sorts ?? []);

        // If any VisibleExpression depends on [TotalPages], run a lightweight dry-run first so Pass 1
        // visibility conditions know the exact page count instead of comparing PageNumber against itself.
        int? knownTotalPages = null;
        if (HasTotalPagesInVisibleExpressions(definition))
        {
            var drySession = new ReportRenderSession();
            var dryRun = RenderCore(
                definition,
                dataSource,
                sorted,
                mergedParams,
                printOptionsOverride,
                subreportDepth: 0,
                embeddedSubreport: false,
                knownTotalPages: null,
                buildTabularSheet: false,
                session: drySession,
                embeddedPageCapacityMm: null);
            knownTotalPages = dryRun.PageCount;
        }

        var renderSession = new ReportRenderSession();
        return RenderCore(
            definition,
            dataSource,
            sorted,
            mergedParams,
            printOptionsOverride,
            subreportDepth: 0,
            embeddedSubreport: false,
            knownTotalPages: knownTotalPages,
            buildTabularSheet: true,
            session: renderSession,
            embeddedPageCapacityMm: null);
    }

    private ReportRenderedDocument RenderCore(
        ReportDefinition definition,
        IReportDataSource? dataSource,
        List<ReportRecord> sorted,
        Dictionary<string, ReportValue> mergedParams,
        PrintOptions? printOptionsOverride,
        int subreportDepth,
        bool embeddedSubreport,
        int? knownTotalPages,
        bool buildTabularSheet,
        ReportRenderSession session,
        float? embeddedPageCapacityMm)
    {
        var paper = definition.ResolvePaperSize();
        var rawMargins = embeddedSubreport ? PrintPageMargins.Zero : definition.Margins;
        var basePrintOpts = (printOptionsOverride ?? new PrintOptions()) with
        {
            DocumentTitle = string.IsNullOrWhiteSpace(definition.Title) ? definition.Name : definition.Title,
            PaperSize = paper,
            Orientation = definition.Orientation,
            Margins = rawMargins
        };

        var (rawPageW, rawPageH) = paper.GetEffectiveSizeMm(definition.Orientation);
        var pageWidthMm = SanitizePositiveFloat(rawPageW, 210f, 30f);
        var pageHeightMm = SanitizePositiveFloat(rawPageH, 297f, 30f);

        var topMarginMm = Math.Clamp(SanitizeNonNegativeFloat(rawMargins.TopMm, 0f), 0f, pageHeightMm * 0.45f);
        var bottomMarginMm = Math.Clamp(SanitizeNonNegativeFloat(rawMargins.BottomMm, 0f), 0f, pageHeightMm * 0.45f);
        var leftMarginMm = Math.Clamp(SanitizeNonNegativeFloat(rawMargins.LeftMm, 0f), 0f, pageWidthMm * 0.4f);
        var rightMarginMm = Math.Clamp(SanitizeNonNegativeFloat(rawMargins.RightMm, 0f), 0f, pageWidthMm * 0.4f);

        var contentLeftMm = leftMarginMm;
        var contentWidthMm = MathF.Max(20f, pageWidthMm - leftMarginMm - rightMarginMm);

        var pageHeaderBand = definition.FindBand(ReportBandKind.PageHeader);
        var pageFooterBand = embeddedSubreport ? null : definition.FindBand(ReportBandKind.PageFooter);
        var reportHeaderBand = definition.FindBand(ReportBandKind.ReportHeader);
        var detailBand = definition.FindBand(ReportBandKind.Detail);
        var reportFooterBand = definition.FindBand(ReportBandKind.ReportFooter);

        var pageFooterReserveMm = pageFooterBand is not null
            ? Math.Clamp(SanitizeNonNegativeFloat(pageFooterBand.HeightMm, 0f), 0f, pageHeightMm * 0.35f)
            : 0f;
        var footerTopMm = MathF.Max(topMarginMm + 12f, pageHeightMm - bottomMarginMm - pageFooterReserveMm);
        var usableBottomMm = embeddedSubreport && embeddedPageCapacityMm.HasValue
            ? embeddedPageCapacityMm.Value
            : footerTopMm;
        var pageHeaderEstimateMm = pageHeaderBand is not null
            ? MathF.Max(0f, SanitizeNonNegativeFloat(pageHeaderBand.HeightMm, 0f))
            : 0f;
        var freshPageBodyTopMm = topMarginMm + pageHeaderEstimateMm;
        var singlePageBodyCapacityMm = float.IsFinite(usableBottomMm)
            ? MathF.Max(24f, usableBottomMm - freshPageBodyTopMm)
            : 250f;

        var draftPages = new List<DraftPage>();
        var tabularColumns = buildTabularSheet ? BuildTabularExportColumns(definition, detailBand, dataSource) : [];
        var tabularColumnElementIndices = buildTabularSheet && detailBand is not null
            ? BuildTabularColumnElementIndexMap(tabularColumns, detailBand)
            : [];
        var detailEvalScratch = buildTabularSheet && detailBand is not null && detailBand.Elements.Count > 0
            ? new CapturedBandElementValue[detailBand.Elements.Count]
            : [];
        var tabularRows = new List<IReadOnlyList<TabularExportCell>>(buildTabularSheet ? sorted.Count + 8 : 0);
        TabularExportCell[]? tabularSummaryRow = null;

        int Pass1TotalPages(int currentPageNumber) => knownTotalPages ?? currentPageNumber;

        DraftPage StartNewPage()
        {
            var pNum = draftPages.Count + 1;
            var dp = new DraftPage(pNum, pageWidthMm, pageHeightMm)
            {
                CursorYMm = topMarginMm
            };
            draftPages.Add(dp);

            if (pageHeaderBand is not null)
            {
                var phCtx = MakeContext(null, sorted, mergedParams, pNum, Pass1TotalPages(pNum), 0, ReportValue.Null, session);
                if (ReportExpressionEvaluator.EvaluateCondition(pageHeaderBand.VisibleExpression, phCtx))
                {
                    EmitBandIntoPage(dp, StartNewPage, usableBottomMm, freshPageBodyTopMm, singlePageBodyCapacityMm, pageHeaderBand, phCtx, contentLeftMm, contentWidthMm, deferTotalPages: true, subreportDepth, isBodyBand: false, capturedValues: default);
                }
            }
            return dp;
        }

        var currentPage = StartNewPage();

        bool EnsureSpaceAndEmitBand(
            ReportBandDefinition band,
            ReportEvaluationContext ctx,
            float extraKeepWithNextMm,
            Span<CapturedBandElementValue> capturedValues = default)
        {
            var checkCtx = WithPageNumbers(ctx, currentPage.PageNumber, Pass1TotalPages(currentPage.PageNumber));
            if (!ReportExpressionEvaluator.EvaluateCondition(band.VisibleExpression, checkCtx))
            {
                return false;
            }

            var neededH = EstimateBandHeightMm(band, checkCtx, subreportDepth, singlePageBodyCapacityMm);
            var keepThreshold = neededH + MathF.Max(0f, extraKeepWithNextMm);
            if (currentPage.HasBodyContent && currentPage.CursorYMm + keepThreshold > usableBottomMm)
            {
                currentPage = StartNewPage();
            }

            var emitCtx = currentPage.PageNumber == checkCtx.PageNumber
                ? checkCtx
                : WithPageNumbers(ctx, currentPage.PageNumber, Pass1TotalPages(currentPage.PageNumber));
            if (!capturedValues.IsEmpty)
            {
                capturedValues.Clear();
            }
            currentPage = EmitBandIntoPage(
                currentPage,
                StartNewPage,
                usableBottomMm,
                freshPageBodyTopMm,
                singlePageBodyCapacityMm,
                band,
                emitCtx,
                contentLeftMm,
                contentWidthMm,
                deferTotalPages: true,
                subreportDepth,
                isBodyBand: true,
                capturedValues: capturedValues);
            return true;
        }

        // 1. ReportHeader (once at top of page 1)
        if (reportHeaderBand is not null)
        {
            var rhCtx = MakeContext(sorted.Count > 0 ? sorted[0] : null, sorted, mergedParams, currentPage.PageNumber, Pass1TotalPages(currentPage.PageNumber), 0, ReportValue.Null, session);
            _ = EnsureSpaceAndEmitBand(reportHeaderBand, rhCtx, 0f);
        }

        // 2. Grouped or flat Detail rows
        var rowCounter = 0;
        var groups = definition.Groups ?? [];
        if (groups.Count > 0)
        {
            EmitGroupedRecordsRecursive(
                sorted,
                groups,
                groupDepth: 0,
                activeGroupKey: ReportValue.Null,
                detailBand,
                mergedParams,
                tabularColumns,
                tabularColumnElementIndices,
                detailEvalScratch,
                tabularRows,
                buildTabularSheet,
                subreportDepth,
                singlePageBodyCapacityMm,
                session,
                ref rowCounter,
                (band, ctx, keepMm) =>
                {
                    var capture = buildTabularSheet && ReferenceEquals(band, detailBand)
                        ? detailEvalScratch.AsSpan()
                        : Span<CapturedBandElementValue>.Empty;
                    return EnsureSpaceAndEmitBand(band, ctx, keepMm, capture);
                });
        }
        else if (detailBand is not null)
        {
            for (var i = 0; i < sorted.Count; i++)
            {
                rowCounter++;
                var rec = sorted[i];
                var dCtx = MakeContext(rec, sorted, mergedParams, currentPage.PageNumber, Pass1TotalPages(currentPage.PageNumber), rowCounter, ReportValue.Null, session);
                var capture = buildTabularSheet ? detailEvalScratch.AsSpan() : Span<CapturedBandElementValue>.Empty;
                var emitted = EnsureSpaceAndEmitBand(detailBand, dCtx, 0f, capture);
                if (emitted && buildTabularSheet)
                {
                    AppendTabularRow(tabularColumns, tabularColumnElementIndices, capture, tabularRows, detailBand, dCtx);
                }
            }
        }

        // Ensure Table elements placed in ReportHeader/ReportFooter or single-table layouts also populate TabularSheet
        if (buildTabularSheet && tabularRows.Count == 0 && sorted.Count > 0 && detailBand is null)
        {
            PopulateFallbackTabularRows(tabularColumns, tabularRows, sorted, mergedParams, session);
        }

        // 3. ReportFooter (once after all records)
        if (reportFooterBand is not null)
        {
            var rfCtx = MakeContext(null, sorted, mergedParams, currentPage.PageNumber, Pass1TotalPages(draftPages.Count), rowCounter, ReportValue.Null, session);
            _ = EnsureSpaceAndEmitBand(reportFooterBand, rfCtx, 0f);
            if (buildTabularSheet)
            {
                var finalRfCtx = MakeContext(null, sorted, mergedParams, currentPage.PageNumber, draftPages.Count, rowCounter, ReportValue.Null, session);
                tabularSummaryRow = TryBuildTabularSummaryRow(tabularColumns, reportFooterBand, finalRfCtx);
            }
        }

        // 4. PageFooter on EVERY page + second-pass [TotalPages] resolution with full preserved row/group context
        var totalPages = draftPages.Count;
        var finalPages = new List<PrintablePage>(totalPages);
        for (var pIdx = 0; pIdx < totalPages; pIdx++)
        {
            var dp = draftPages[pIdx];
            if (pageFooterBand is not null)
            {
                dp.CursorYMm = footerTopMm;
                var pfCtx = MakeContext(null, sorted, mergedParams, dp.PageNumber, totalPages, rowCounter, ReportValue.Null, session);
                if (ReportExpressionEvaluator.EvaluateCondition(pageFooterBand.VisibleExpression, pfCtx))
                {
                    _ = EmitBandIntoPage(dp, StartNewPage, pageHeightMm, freshPageBodyTopMm, singlePageBodyCapacityMm, pageFooterBand, pfCtx, contentLeftMm, contentWidthMm, deferTotalPages: false, subreportDepth, isBodyBand: false, capturedValues: default);
                }
            }

            // Second-pass resolution of deferred [TotalPages] expressions preserving captured record, group scope, and FormatString
            for (var bIdx = 0; bIdx < dp.DeferredBindings.Count; bIdx++)
            {
                var binding = dp.DeferredBindings[bIdx];
                var resolvedCtx = WithPageNumbers(binding.Context, dp.PageNumber, totalPages);
                var resolvedText = ReportExpressionEvaluator.Evaluate(binding.Expression, resolvedCtx).ToFormattedString(binding.FormatString);
                if (binding.IsBarcode)
                {
                    EmitRealBarcodeElements(dp, binding.XMm, binding.YMm, binding.WidthMm, binding.HeightMm, resolvedText, binding.BarcodeSymbology, binding.ForegroundRgba);
                }
                else if ((uint)binding.ElementIndex < (uint)dp.Elements.Count)
                {
                    dp.Elements[binding.ElementIndex] = dp.Elements[binding.ElementIndex] with { Text = resolvedText };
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

        return new ReportRenderedDocument(
            definition,
            finalPages,
            sheet,
            basePrintOpts,
            subreportRenderCount: session.SubreportRenderCount,
            aggregateEvaluationCount: session.AggregateEvaluationCount,
            expressionEvaluationCount: session.ExpressionEvaluationCount);
    }

    private void EmitGroupedRecordsRecursive(
        List<ReportRecord> scopeRecords,
        List<ReportGroupDefinition> groups,
        int groupDepth,
        ReportValue activeGroupKey,
        ReportBandDefinition? detailBand,
        Dictionary<string, ReportValue> parameters,
        List<TabularExportColumn> tabularColumns,
        int[] tabularColumnElementIndices,
        CapturedBandElementValue[] detailEvalScratch,
        List<IReadOnlyList<TabularExportCell>> tabularRows,
        bool buildTabularSheet,
        int subreportDepth,
        float singlePageBodyCapacityMm,
        ReportRenderSession session,
        ref int rowCounter,
        Func<ReportBandDefinition, ReportEvaluationContext, float, bool> emitBand)
    {
        if (groupDepth >= groups.Count)
        {
            if (detailBand is null) return;
            for (var i = 0; i < scopeRecords.Count; i++)
            {
                rowCounter++;
                var rec = scopeRecords[i];
                var dCtx = MakeContext(rec, scopeRecords, parameters, 1, 1, rowCounter, activeGroupKey, session);
                var emitted = emitBand(detailBand, dCtx, 0f);
                if (emitted && buildTabularSheet)
                {
                    AppendTabularRow(tabularColumns, tabularColumnElementIndices, detailEvalScratch, tabularRows, detailBand, dCtx);
                }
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
            var gCtx = MakeContext(gFirst, gRows, parameters, 1, 1, rowCounter, gKey, session);

            if (grpDef.HeaderBand is not null)
            {
                // Keep GroupHeader together with the first Detail row when possible to prevent orphan group headers at page bottom.
                var keepNextMm = 0f;
                if (groupDepth + 1 == groups.Count && detailBand is not null && gFirst is not null)
                {
                    var firstDetailCtx = MakeContext(gFirst, gRows, parameters, 1, 1, rowCounter + 1, gKey, session);
                    if (ReportExpressionEvaluator.EvaluateCondition(detailBand.VisibleExpression, firstDetailCtx))
                    {
                        keepNextMm = MathF.Min(40f, EstimateBandHeightMm(detailBand, firstDetailCtx, subreportDepth, singlePageBodyCapacityMm));
                    }
                }
                _ = emitBand(grpDef.HeaderBand, gCtx, keepNextMm);
            }

            EmitGroupedRecordsRecursive(
                gRows,
                groups,
                groupDepth + 1,
                gKey,
                detailBand,
                parameters,
                tabularColumns,
                tabularColumnElementIndices,
                detailEvalScratch,
                tabularRows,
                buildTabularSheet,
                subreportDepth,
                singlePageBodyCapacityMm,
                session,
                ref rowCounter,
                emitBand);

            if (grpDef.FooterBand is not null)
            {
                var gfCtx = MakeContext(gFirst, gRows, parameters, 1, 1, rowCounter, gKey, session);
                _ = emitBand(grpDef.FooterBand, gfCtx, 0f);
            }
        }
    }

    private float EstimateBandHeightMm(
        ReportBandDefinition band,
        ReportEvaluationContext ctx,
        int subreportDepth,
        float singlePageBodyCapacityMm)
    {
        var maxH = MathF.Max(2f, SanitizePositiveFloat(band.HeightMm, 8f, 1f));
        for (var i = 0; i < band.Elements.Count; i++)
        {
            var el = band.Elements[i];
            if (!ReportExpressionEvaluator.EvaluateCondition(el.VisibleExpression, ctx)) continue;

            var elY = SanitizeNonNegativeFloat(el.YMm, 0f);
            var elH = el.Kind == ReportElementKind.Line
                ? SanitizeNonNegativeFloat(el.HeightMm, 0.4f)
                : SanitizePositiveFloat(el.HeightMm, 5f, 0.5f);
            var bottom = elY + elH;

            if (el.Kind == ReportElementKind.Subreport && el.Subreport is not null && subreportDepth < MaxSubreportDepth)
            {
                var childDoc = GetOrRenderEmbeddedSubreport(el, ctx, subreportDepth + 1, singlePageBodyCapacityMm);
                if (childDoc.Pages.Count == 0 || childDoc.Pages[0].Elements.Count == 0)
                {
                    bottom = MathF.Max(bottom, elY);
                }
                else
                {
                    var firstPageEls = childDoc.Pages[0].Elements;
                    var subMaxBottom = 0f;
                    var firstClusterMinY = float.MaxValue;
                    for (var s = 0; s < firstPageEls.Count; s++)
                    {
                        var sy = firstPageEls[s].YMm;
                        var sb = sy + MathF.Max(0f, firstPageEls[s].HeightMm);
                        if (sb > subMaxBottom) subMaxBottom = sb;
                        if (sy < firstClusterMinY) firstClusterMinY = sy;
                    }

                    var firstClusterMaxBottom = firstClusterMinY;
                    for (var s = 0; s < firstPageEls.Count; s++)
                    {
                        var sy = firstPageEls[s].YMm;
                        if (sy <= firstClusterMinY + 2f)
                        {
                            var sb = sy + MathF.Max(0f, firstPageEls[s].HeightMm);
                            if (sb > firstClusterMaxBottom) firstClusterMaxBottom = sb;
                        }
                    }

                    var compactLimit = MathF.Max(25f, singlePageBodyCapacityMm * 0.35f);
                    if (childDoc.Pages.Count == 1 && subMaxBottom <= compactLimit)
                    {
                        bottom = MathF.Max(bottom, elY + subMaxBottom);
                    }
                    else
                    {
                        // Large/multi-page subreports flow across parent pages inside EmitBandIntoPage;
                        // reserve enough room for the parent row + at least the first subreport row cluster.
                        var minReserve = MathF.Max(firstClusterMaxBottom, MathF.Min(25f, elH));
                        bottom = MathF.Max(bottom, elY + MathF.Min(subMaxBottom, minReserve));
                    }
                }
            }
            else if (el.Kind == ReportElementKind.Table && el.TableColumns is { Count: > 0 })
            {
                var tableRows = ResolveTableRows(band.Kind, ctx);
                var estimatedTableH = 6f + (tableRows.Count * 5.5f);
                // Multi-page tables paginate inside EmitBandIntoPage, so only reserve header + 1 row before breaking.
                bottom = MathF.Max(bottom, elY + MathF.Min(estimatedTableH, 12f));
            }

            if (bottom > maxH) maxH = bottom;
        }
        return maxH;
    }

    private ReportRenderedDocument GetOrRenderEmbeddedSubreport(
        ReportElementDefinition el,
        ReportEvaluationContext ctx,
        int nextSubreportDepth,
        float singlePageBodyCapacityMm)
    {
        var subDef = el.Subreport!;
        var usesOwnPages = SubreportUsesOwnPagination(subDef);
        var effectiveCapMm = usesOwnPages ? singlePageBodyCapacityMm : float.PositiveInfinity;
        var capBucket = usesOwnPages ? Math.Max(1, (int)MathF.Round(singlePageBodyCapacityMm * 10f)) : -1;

        if (ctx.RenderSession is { } session)
        {
            var cacheKey = new SubreportCacheKey(el, ctx.EffectiveRecord, nextSubreportDepth, capBucket);
            if (session.SubreportCache.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }

            session.SubreportRenderCount++;
            var rendered = RenderEmbeddedSubreportCore(el, ctx, nextSubreportDepth, session, effectiveCapMm);
            session.SubreportCache[cacheKey] = rendered;
            return rendered;
        }

        return RenderEmbeddedSubreportCore(el, ctx, nextSubreportDepth, new ReportRenderSession(), effectiveCapMm);
    }

    private ReportRenderedDocument RenderEmbeddedSubreportCore(
        ReportElementDefinition el,
        ReportEvaluationContext ctx,
        int nextSubreportDepth,
        ReportRenderSession session,
        float embeddedPageCapacityMm)
    {
        var subDef = el.Subreport!;
        var childRows = ctx.EffectiveRecord?.GetRelationRows(el.SubreportRelationKey) ?? [];
        var mergedSubParams = BuildMergedParameters(subDef.Parameters, ctx.Parameters);
        var filtered = FilterRecords(childRows, subDef.FilterExpression, mergedSubParams, session);
        var sorted = SortRecords(filtered, subDef.Groups ?? [], subDef.Sorts ?? []);

        return RenderCore(
            subDef,
            dataSource: null,
            sorted,
            mergedSubParams,
            printOptionsOverride: null,
            subreportDepth: nextSubreportDepth,
            embeddedSubreport: true,
            knownTotalPages: null,
            buildTabularSheet: false,
            session: session,
            embeddedPageCapacityMm: embeddedPageCapacityMm);
    }

    private static bool SubreportUsesOwnPagination(ReportDefinition subDef)
    {
        if (subDef.FindBand(ReportBandKind.PageHeader) is not null)
        {
            return true;
        }

        static bool BandMentionsPageVar(ReportBandDefinition? b)
        {
            if (b is null) return false;
            if (!string.IsNullOrWhiteSpace(b.VisibleExpression)
                && (b.VisibleExpression.Contains("PageNumber", StringComparison.OrdinalIgnoreCase)
                    || b.VisibleExpression.Contains("TotalPages", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
            for (var i = 0; i < b.Elements.Count; i++)
            {
                var ex = b.Elements[i].Expression;
                var ve = b.Elements[i].VisibleExpression;
                if ((!string.IsNullOrWhiteSpace(ex) && (ex.Contains("PageNumber", StringComparison.OrdinalIgnoreCase) || ex.Contains("TotalPages", StringComparison.OrdinalIgnoreCase)))
                    || (!string.IsNullOrWhiteSpace(ve) && (ve.Contains("PageNumber", StringComparison.OrdinalIgnoreCase) || ve.Contains("TotalPages", StringComparison.OrdinalIgnoreCase))))
                {
                    return true;
                }
            }
            return false;
        }

        if (subDef.Bands is not null)
        {
            for (var i = 0; i < subDef.Bands.Count; i++)
            {
                if (BandMentionsPageVar(subDef.Bands[i])) return true;
            }
        }
        if (subDef.Groups is not null)
        {
            for (var g = 0; g < subDef.Groups.Count; g++)
            {
                if (BandMentionsPageVar(subDef.Groups[g].HeaderBand) || BandMentionsPageVar(subDef.Groups[g].FooterBand))
                    return true;
            }
        }
        return false;
    }

    private DraftPage EmitBandIntoPage(
        DraftPage page,
        Func<DraftPage> startNewPage,
        float usableBottomMm,
        float freshPageBodyTopMm,
        float singlePageBodyCapacityMm,
        ReportBandDefinition band,
        ReportEvaluationContext ctx,
        float bandOriginXMm,
        float contentWidthMm,
        bool deferTotalPages,
        int subreportDepth,
        bool isBodyBand,
        Span<CapturedBandElementValue> capturedValues)
    {
        if (isBodyBand)
        {
            page.HasBodyContent = true;
        }

        var bandTopMm = page.CursorYMm;
        var maxAdvanceMm = MathF.Max(1f, SanitizePositiveFloat(band.HeightMm, 8f, 1f));
        var didSplitAcrossPages = false;
        var splitSourceRawBottomMm = 0f;
        _ = contentWidthMm;

        for (var i = 0; i < band.Elements.Count; i++)
        {
            var el = band.Elements[i];
            if (!ReportExpressionEvaluator.EvaluateCondition(el.VisibleExpression, ctx))
            {
                if ((uint)i < (uint)capturedValues.Length)
                {
                    capturedValues[i] = CapturedBandElementValue.Hidden;
                }
                continue;
            }

            var elX = SanitizeNonNegativeFloat(el.XMm, 0f);
            var rawElY = SanitizeNonNegativeFloat(el.YMm, 0f);
            var elY = didSplitAcrossPages && rawElY >= splitSourceRawBottomMm - 0.1f
                ? maxAdvanceMm + MathF.Max(0f, rawElY - splitSourceRawBottomMm)
                : rawElY;
            var elW = SanitizePositiveFloat(el.WidthMm, 40f, 0.5f);
            var elH = el.Kind == ReportElementKind.Line
                ? SanitizeNonNegativeFloat(el.HeightMm, 0f)
                : SanitizePositiveFloat(el.HeightMm, 5f, 0.5f);

            var absX = bandOriginXMm + elX;
            var absY = bandTopMm + elY;
            var style = el.Style ?? new ReportElementStyle();
            var fg = ParseHexColor(style.ForegroundHex, 0x1E293BFFu);
            var bg = ParseHexColor(style.BackgroundHex, 0u);
            var border = ParseHexColor(style.BorderHex, 0u);

            switch (el.Kind)
            {
                case ReportElementKind.Rectangle:
                    page.Elements.Add(new PrintablePageElement(
                        PrintableElementKind.Rectangle,
                        absX,
                        absY,
                        elW,
                        elH,
                        FillRgba: bg,
                        StrokeRgba: border != 0 ? border : 0xCBD5E1FFu,
                        StrokeWidthMm: MathF.Max(0.15f, SanitizeNonNegativeFloat(style.BorderWidthMm, 0.2f))));
                    maxAdvanceMm = MathF.Max(maxAdvanceMm, elY + elH);
                    break;

                case ReportElementKind.Line:
                    page.Elements.Add(new PrintablePageElement(
                        PrintableElementKind.Line,
                        absX,
                        absY,
                        elW,
                        elH,
                        StrokeRgba: border != 0 ? border : fg,
                        StrokeWidthMm: MathF.Max(0.2f, SanitizeNonNegativeFloat(style.BorderWidthMm, 0.2f))));
                    maxAdvanceMm = MathF.Max(maxAdvanceMm, elY + MathF.Max(0.5f, elH));
                    break;

                case ReportElementKind.Image when el.ImageRgba is not null && el.ImagePixelWidth > 0 && el.ImagePixelHeight > 0:
                    page.Elements.Add(new PrintablePageElement(
                        PrintableElementKind.Image,
                        absX,
                        absY,
                        elW,
                        elH,
                        ImageRgba: el.ImageRgba,
                        ImagePixelWidth: el.ImagePixelWidth,
                        ImagePixelHeight: el.ImagePixelHeight));
                    maxAdvanceMm = MathF.Max(maxAdvanceMm, elY + elH);
                    break;

                case ReportElementKind.CheckBox:
                {
                    EmitOptionalBox(page, absX, absY, elW, elH, bg, border, style.BorderWidthMm);
                    var isChecked = !string.IsNullOrWhiteSpace(el.Expression) && ReportExpressionEvaluator.Evaluate(el.Expression, ctx).AsBoolean();
                    if ((uint)i < (uint)capturedValues.Length)
                    {
                        capturedValues[i] = new CapturedBandElementValue(
                            Evaluated: true,
                            IsVisible: true,
                            RawValue: ReportValue.FromBoolean(isChecked),
                            FormattedText: isChecked ? "True" : "False");
                    }
                    var label = string.IsNullOrWhiteSpace(el.Text)
                        ? (isChecked ? "[x]" : "[ ]")
                        : $"{(isChecked ? "[x] " : "[ ] ")}{el.Text}";
                    page.Elements.Add(new PrintablePageElement(
                        PrintableElementKind.Text,
                        absX,
                        absY,
                        elW,
                        elH,
                        label,
                        FontSizePt: SanitizePositiveFloat(style.FontSizePt, 9.5f, 4f),
                        Bold: style.Bold,
                        Monospace: true,
                        TextAlign: style.Align,
                        ForegroundRgba: fg));
                    maxAdvanceMm = MathF.Max(maxAdvanceMm, elY + elH);
                    break;
                }

                case ReportElementKind.Barcode:
                {
                    EmitOptionalBox(page, absX, absY, elW, elH, bg, border, style.BorderWidthMm);
                    if (deferTotalPages && ReferencesTotalPages(el))
                    {
                        page.DeferredBindings.Add(new DeferredPageBinding(
                            ElementIndex: -1,
                            Expression: el.Expression!,
                            FormatString: style.FormatString,
                            Context: ctx,
                            IsBarcode: true,
                            XMm: absX,
                            YMm: absY,
                            WidthMm: elW,
                            HeightMm: elH,
                            ForegroundRgba: fg,
                            BarcodeSymbology: el.BarcodeSymbology));
                    }
                    else
                    {
                        EvaluateElementValueNow(el, ctx, out _, out var payload);
                        EmitRealBarcodeElements(page, absX, absY, elW, elH, payload, el.BarcodeSymbology, fg);
                    }
                    maxAdvanceMm = MathF.Max(maxAdvanceMm, elY + elH);
                    break;
                }

                case ReportElementKind.Table when el.TableColumns is { Count: > 0 } tCols:
                {
                    const float th = 6f;
                    const float rowH = 5.5f;
                    var tableRows = ResolveTableRows(band.Kind, ctx);
                    var ty = absY;

                    void EmitTableHeader(DraftPage targetPage, float headerY)
                    {
                        var hx = absX;
                        for (var c = 0; c < tCols.Count; c++)
                        {
                            var tc = tCols[c];
                            var cw = SanitizePositiveFloat(tc.WidthMm, 30f, 4f);
                            targetPage.Elements.Add(new PrintablePageElement(
                                PrintableElementKind.Rectangle, hx, headerY, cw, th, FillRgba: 0xF1F5F9FFu, StrokeRgba: 0xCBD5E1FFu, StrokeWidthMm: 0.15f));
                            targetPage.Elements.Add(new PrintablePageElement(
                                PrintableElementKind.Text, hx + 1f, headerY + 1f, MathF.Max(2f, cw - 2f), th - 1.5f, tc.Header, FontSizePt: 8.5f, Bold: true, TextAlign: tc.Align, ForegroundRgba: fg));
                            hx += cw;
                        }
                    }

                    EmitTableHeader(page, ty);
                    ty += th;

                    for (var r = 0; r < tableRows.Count; r++)
                    {
                        if (isBodyBand && ty + rowH > usableBottomMm && r > 0)
                        {
                            page.CursorYMm = MathF.Min(usableBottomMm, ty);
                            page = startNewPage();
                            page.HasBodyContent = true;
                            bandTopMm = page.CursorYMm;
                            maxAdvanceMm = 0f;
                            ty = bandTopMm;
                            didSplitAcrossPages = true;
                            splitSourceRawBottomMm = MathF.Max(splitSourceRawBottomMm, rawElY + elH);
                            EmitTableHeader(page, ty);
                            ty += th;
                        }

                        var rowCtx = MakeContext(tableRows[r], tableRows, ctx.Parameters, page.PageNumber, ctx.TotalPages, r + 1, ctx.GroupKey, ctx.RenderSession);
                        var tx = absX;
                        for (var c = 0; c < tCols.Count; c++)
                        {
                            var tc = tCols[c];
                            var cw = SanitizePositiveFloat(tc.WidthMm, 30f, 4f);
                            page.Elements.Add(new PrintablePageElement(
                                PrintableElementKind.Rectangle, tx, ty, cw, rowH, StrokeRgba: 0xE2E8F0FFu, StrokeWidthMm: 0.15f));

                            var cellDeferred = deferTotalPages
                                && !string.IsNullOrWhiteSpace(tc.Expression)
                                && tc.Expression.Contains("TotalPages", StringComparison.OrdinalIgnoreCase);
                            var cellTxt = cellDeferred
                                ? string.Empty
                                : ReportExpressionEvaluator.Evaluate(tc.Expression, rowCtx).ToFormattedString(tc.FormatString);
                            var cellIdx = page.Elements.Count;
                            page.Elements.Add(new PrintablePageElement(
                                PrintableElementKind.Text, tx + 1f, ty + 0.8f, MathF.Max(2f, cw - 2f), 4.5f, cellTxt, FontSizePt: 8.5f, TextAlign: tc.Align, ForegroundRgba: fg));
                            if (cellDeferred)
                            {
                                page.DeferredBindings.Add(new DeferredPageBinding(cellIdx, tc.Expression, tc.FormatString, rowCtx));
                            }
                            tx += cw;
                        }
                        ty += rowH;
                    }
                    maxAdvanceMm = MathF.Max(maxAdvanceMm, (ty - bandTopMm) + 1f);
                    break;
                }

                case ReportElementKind.Subreport when el.Subreport is not null && subreportDepth < MaxSubreportDepth:
                {
                    var childDoc = GetOrRenderEmbeddedSubreport(el, ctx, subreportDepth + 1, singlePageBodyCapacityMm);
                    page = EmitSubreportPagesConstrained(
                        page,
                        startNewPage,
                        usableBottomMm,
                        freshPageBodyTopMm,
                        singlePageBodyCapacityMm,
                        childDoc,
                        absX,
                        rawElY,
                        elH,
                        isBodyBand,
                        ref bandTopMm,
                        ref maxAdvanceMm,
                        ref didSplitAcrossPages,
                        ref splitSourceRawBottomMm);
                    break;
                }

                default:
                {
                    EmitOptionalBox(page, absX, absY, elW, elH, bg, border, style.BorderWidthMm);
                    var shouldDefer = deferTotalPages && ReferencesTotalPages(el);
                    string text;
                    if (shouldDefer)
                    {
                        text = string.Empty;
                        if ((uint)i < (uint)capturedValues.Length)
                        {
                            capturedValues[i] = default; // deferred to final tabular fallback
                        }
                    }
                    else
                    {
                        EvaluateElementValueNow(el, ctx, out var rawVal, out text);
                        if ((uint)i < (uint)capturedValues.Length)
                        {
                            capturedValues[i] = new CapturedBandElementValue(
                                Evaluated: true,
                                IsVisible: true,
                                RawValue: rawVal,
                                FormattedText: text);
                        }
                    }

                    var elIdx = page.Elements.Count;
                    page.Elements.Add(new PrintablePageElement(
                        PrintableElementKind.Text,
                        absX,
                        absY,
                        elW,
                        elH,
                        text,
                        FontSizePt: SanitizePositiveFloat(style.FontSizePt, 9.5f, 4f),
                        Bold: style.Bold,
                        Monospace: style.Monospace,
                        TextAlign: style.Align,
                        ForegroundRgba: fg));
                    if (shouldDefer)
                    {
                        page.DeferredBindings.Add(new DeferredPageBinding(elIdx, el.Expression!, style.FormatString, ctx));
                    }
                    maxAdvanceMm = MathF.Max(maxAdvanceMm, elY + elH);
                    break;
                }
            }
        }

        page.CursorYMm = bandTopMm + maxAdvanceMm;
        return page;
    }

    private static DraftPage EmitSubreportPagesConstrained(
        DraftPage page,
        Func<DraftPage> startNewPage,
        float usableBottomMm,
        float freshPageBodyTopMm,
        float singlePageBodyCapacityMm,
        ReportRenderedDocument childDoc,
        float absX,
        float rawElY,
        float elH,
        bool isBodyBand,
        ref float bandTopMm,
        ref float maxAdvanceMm,
        ref bool didSplitAcrossPages,
        ref float splitSourceRawBottomMm)
    {
        if (childDoc.Pages.Count == 0)
        {
            return page;
        }

        var currentOriginY = bandTopMm + (didSplitAcrossPages && rawElY >= splitSourceRawBottomMm - 0.1f
            ? maxAdvanceMm + MathF.Max(0f, rawElY - splitSourceRawBottomMm)
            : rawElY);
        var hasFiniteBottom = float.IsFinite(usableBottomMm) && usableBottomMm > 0f;
        var maxAtomicClusterHeight = MathF.Max(18f, singlePageBodyCapacityMm * 0.5f);
        var maxBottomRelativeToBand = 0f;
        var emittedAnyElement = false;

        for (var sp = 0; sp < childDoc.Pages.Count; sp++)
        {
            var subEls = childDoc.Pages[sp].Elements;
            if (subEls.Count == 0) continue;

            if (sp > 0 && isBodyBand && hasFiniteBottom)
            {
                page.CursorYMm = MathF.Min(usableBottomMm, bandTopMm + MathF.Max(maxAdvanceMm, maxBottomRelativeToBand));
                page = startNewPage();
                page.HasBodyContent = true;
                bandTopMm = page.CursorYMm;
                maxAdvanceMm = 0f;
                maxBottomRelativeToBand = 0f;
                currentOriginY = bandTopMm;
                didSplitAcrossPages = true;
                splitSourceRawBottomMm = MathF.Max(splitSourceRawBottomMm, rawElY + elH);
            }

            // Build stable Y-ordered index list so horizontal sibling elements in the same visual row stay grouped together.
            var order = new int[subEls.Count];
            var isSorted = true;
            for (var k = 0; k < subEls.Count; k++)
            {
                order[k] = k;
                if (k > 0 && subEls[k].YMm < subEls[k - 1].YMm)
                {
                    isSorted = false;
                }
            }
            if (!isSorted)
            {
                Array.Sort(order, (a, b) =>
                {
                    var cmp = subEls[a].YMm.CompareTo(subEls[b].YMm);
                    return cmp != 0 ? cmp : a.CompareTo(b);
                });
            }

            var childSliceBaseY = 0f;
            var emittedOnCurrentParentPage = false;
            var idx = 0;
            while (idx < order.Length)
            {
                var firstEl = subEls[order[idx]];
                var clusterStart = idx;
                var clusterMinY = SanitizeNonNegativeFloat(firstEl.YMm, 0f);
                var clusterMaxBottom = clusterMinY + MathF.Max(0f, SanitizeNonNegativeFloat(firstEl.HeightMm, 0f));
                idx++;

                while (idx < order.Length)
                {
                    var nextEl = subEls[order[idx]];
                    var ny = SanitizeNonNegativeFloat(nextEl.YMm, 0f);
                    var nb = ny + MathF.Max(0f, SanitizeNonNegativeFloat(nextEl.HeightMm, 0f));
                    if (ny <= clusterMaxBottom - 0.05f && (MathF.Max(clusterMaxBottom, nb) - clusterMinY) <= maxAtomicClusterHeight)
                    {
                        if (nb > clusterMaxBottom) clusterMaxBottom = nb;
                        idx++;
                    }
                    else
                    {
                        break;
                    }
                }

                var projectedBottom = currentOriginY + (clusterMaxBottom - childSliceBaseY);
                var canBreakToFreshPage = isBodyBand
                    && hasFiniteBottom
                    && projectedBottom > usableBottomMm + 0.01f
                    && (emittedOnCurrentParentPage || currentOriginY > freshPageBodyTopMm + 0.5f);

                if (canBreakToFreshPage)
                {
                    page.CursorYMm = MathF.Min(usableBottomMm, bandTopMm + MathF.Max(maxAdvanceMm, maxBottomRelativeToBand));
                    page = startNewPage();
                    page.HasBodyContent = true;
                    bandTopMm = page.CursorYMm;
                    maxAdvanceMm = 0f;
                    maxBottomRelativeToBand = 0f;
                    currentOriginY = bandTopMm;
                    childSliceBaseY = clusterMinY;
                    emittedOnCurrentParentPage = false;
                    didSplitAcrossPages = true;
                    splitSourceRawBottomMm = MathF.Max(splitSourceRawBottomMm, rawElY + elH);
                }

                for (var m = clusterStart; m < idx; m++)
                {
                    var subEl = subEls[order[m]];
                    var targetY = currentOriginY + MathF.Max(0f, subEl.YMm - childSliceBaseY);
                    var targetH = subEl.HeightMm;
                    if (hasFiniteBottom && isBodyBand && targetY + targetH > usableBottomMm)
                    {
                        targetH = MathF.Max(0.2f, usableBottomMm - targetY);
                    }
                    page.Elements.Add(subEl with
                    {
                        XMm = absX + subEl.XMm,
                        YMm = targetY,
                        HeightMm = targetH
                    });
                    var relBottom = (targetY - bandTopMm) + targetH;
                    if (relBottom > maxBottomRelativeToBand)
                    {
                        maxBottomRelativeToBand = relBottom;
                    }
                    emittedAnyElement = true;
                }

                emittedOnCurrentParentPage = true;
            }
        }

        if (emittedAnyElement)
        {
            maxAdvanceMm = MathF.Max(maxAdvanceMm, maxBottomRelativeToBand + 1f);
        }
        return page;
    }

    private static IReadOnlyList<ReportRecord> ResolveTableRows(ReportBandKind bandKind, ReportEvaluationContext ctx)
    {
        if (bandKind == ReportBandKind.Detail && ctx.CurrentRecord is not null)
        {
            return [ctx.CurrentRecord];
        }
        return ctx.ScopeRecords;
    }

    private static bool ReferencesTotalPages(ReportElementDefinition el)
        => el.Aggregate == ReportAggregateKind.None
           && !string.IsNullOrWhiteSpace(el.Expression)
           && el.Expression.Contains("TotalPages", StringComparison.OrdinalIgnoreCase);

    private static string EvaluateElementTextNow(ReportElementDefinition el, ReportEvaluationContext ctx)
    {
        EvaluateElementValueNow(el, ctx, out _, out var text);
        return text;
    }

    private static void EvaluateElementValueNow(
        ReportElementDefinition el,
        ReportEvaluationContext ctx,
        out ReportValue rawValue,
        out string formattedText)
    {
        var format = el.Style?.FormatString;
        if (el.Aggregate != ReportAggregateKind.None)
        {
            rawValue = ReportExpressionEvaluator.ComputeAggregate(el.Aggregate, el.Expression, ctx, el.CustomAggregateName);
            formattedText = rawValue.ToFormattedString(format);
            return;
        }

        if (!string.IsNullOrWhiteSpace(el.Expression))
        {
            rawValue = ReportExpressionEvaluator.Evaluate(el.Expression, ctx);
            formattedText = rawValue.ToFormattedString(format);
            return;
        }

        var literal = el.Text ?? string.Empty;
        rawValue = ReportValue.FromText(literal);
        formattedText = literal;
    }

    private static void EmitOptionalBox(DraftPage page, float x, float y, float w, float h, uint bg, uint border, float bw)
    {
        if ((bg & 0xFFu) == 0u && (border & 0xFFu) == 0u) return;
        page.Elements.Add(new PrintablePageElement(
            PrintableElementKind.Rectangle,
            x,
            y,
            w,
            h,
            FillRgba: bg,
            StrokeRgba: border,
            StrokeWidthMm: MathF.Max(0.15f, SanitizeNonNegativeFloat(bw, 0.2f))));
    }

    private static void EmitRealBarcodeElements(
        DraftPage page,
        float x,
        float y,
        float w,
        float h,
        string payload,
        string? symbologyName,
        uint fg)
    {
        var text = string.IsNullOrWhiteSpace(payload) ? "0000" : payload.Trim();
        var symbology = ParseBarcodeSymbology(symbologyName);
        var encoded = BarcodeEncoder.Encode(text, new BarcodeEncodeOptions(symbology));
        if (!encoded.IsValid && symbology != BarcodeSymbology.Code128)
        {
            // Graceful fallback to Code 128 Auto when draft text does not yet match strict EAN/UPC/ITF length rules.
            encoded = BarcodeEncoder.Encode(text, new BarcodeEncodeOptions(BarcodeSymbology.Code128));
        }

        if (!encoded.IsValid || encoded.ModuleWidth <= 0 || encoded.ModuleHeight <= 0)
        {
            page.Elements.Add(new PrintablePageElement(
                PrintableElementKind.Text, x, y, w, h, text, FontSizePt: 7f, Monospace: true, TextAlign: PrintableTextAlign.Center, ForegroundRgba: fg));
            return;
        }

        if (encoded.Is2D)
        {
            var sideMm = MathF.Min(w, h);
            var cellW = sideMm / encoded.ModuleWidth;
            var cellH = sideMm / encoded.ModuleHeight;
            var startX = x + ((w - sideMm) * 0.5f);
            var startY = y + ((h - sideMm) * 0.5f);

            for (var my = 0; my < encoded.ModuleHeight; my++)
            {
                var mx = 0;
                while (mx < encoded.ModuleWidth)
                {
                    if (!encoded.GetModule(mx, my)) { mx++; continue; }
                    var run = 1;
                    while (mx + run < encoded.ModuleWidth && encoded.GetModule(mx + run, my)) run++;
                    page.Elements.Add(new PrintablePageElement(
                        PrintableElementKind.Rectangle,
                        startX + (mx * cellW),
                        startY + (my * cellH),
                        run * cellW,
                        cellH,
                        FillRgba: fg));
                    mx += run;
                }
            }
            return;
        }

        var showCaption = h >= 5.2f;
        var captionH = showCaption ? MathF.Min(2.8f, h * 0.34f) : 0f;
        var barAreaH = MathF.Max(0.8f, h - captionH - (showCaption ? 0.2f : 0f));
        var modW = w / encoded.ModuleWidth;

        var bx = 0;
        while (bx < encoded.ModuleWidth)
        {
            if (!encoded.GetModule(bx, 0)) { bx++; continue; }
            var run = 1;
            while (bx + run < encoded.ModuleWidth && encoded.GetModule(bx + run, 0)) run++;
            page.Elements.Add(new PrintablePageElement(
                PrintableElementKind.Rectangle,
                x + (bx * modW),
                y,
                run * modW,
                barAreaH,
                FillRgba: fg));
            bx += run;
        }

        if (showCaption)
        {
            page.Elements.Add(new PrintablePageElement(
                PrintableElementKind.Text,
                x,
                y + barAreaH + 0.2f,
                w,
                captionH,
                encoded.NormalizedText,
                FontSizePt: Math.Clamp(captionH * 2.4f, 5f, 7.5f),
                Monospace: true,
                TextAlign: PrintableTextAlign.Center,
                ForegroundRgba: fg));
        }
    }

    private static BarcodeSymbology ParseBarcodeSymbology(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return BarcodeSymbology.Code128;
        var norm = name.Trim().Replace("-", string.Empty, StringComparison.Ordinal).Replace("_", string.Empty, StringComparison.Ordinal);
        if (norm.Equals("Code39", StringComparison.OrdinalIgnoreCase)) return BarcodeSymbology.Code39;
        if (norm.Equals("Ean13", StringComparison.OrdinalIgnoreCase)) return BarcodeSymbology.Ean13;
        if (norm.Equals("Ean8", StringComparison.OrdinalIgnoreCase)) return BarcodeSymbology.Ean8;
        if (norm.Equals("UpcA", StringComparison.OrdinalIgnoreCase)) return BarcodeSymbology.UpcA;
        if (norm.Equals("Itf", StringComparison.OrdinalIgnoreCase)) return BarcodeSymbology.Itf;
        if (norm.Equals("Codabar", StringComparison.OrdinalIgnoreCase)) return BarcodeSymbology.Codabar;
        if (norm.Equals("DataMatrix", StringComparison.OrdinalIgnoreCase) || norm.Equals("DataMatrixEcc200", StringComparison.OrdinalIgnoreCase))
            return BarcodeSymbology.DataMatrix;
        return BarcodeSymbology.Code128;
    }

    private static bool HasTotalPagesInVisibleExpressions(ReportDefinition definition)
    {
        static bool BandMentionsTotalPages(ReportBandDefinition? band)
        {
            if (band is null) return false;
            if (!string.IsNullOrWhiteSpace(band.VisibleExpression) && band.VisibleExpression.Contains("TotalPages", StringComparison.OrdinalIgnoreCase))
                return true;
            for (var i = 0; i < band.Elements.Count; i++)
            {
                var ve = band.Elements[i].VisibleExpression;
                if (!string.IsNullOrWhiteSpace(ve) && ve.Contains("TotalPages", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        if (definition.Bands is not null)
        {
            for (var i = 0; i < definition.Bands.Count; i++)
            {
                if (BandMentionsTotalPages(definition.Bands[i])) return true;
            }
        }

        if (definition.Groups is not null)
        {
            for (var g = 0; g < definition.Groups.Count; g++)
            {
                if (BandMentionsTotalPages(definition.Groups[g].HeaderBand) || BandMentionsTotalPages(definition.Groups[g].FooterBand))
                    return true;
            }
        }

        return false;
    }

    private ReportEvaluationContext WithPageNumbers(ReportEvaluationContext ctx, int pageNumber, int totalPages)
        => ctx.PageNumber == pageNumber && ctx.TotalPages == totalPages
            ? ctx
            : new()
            {
                CurrentRecord = ctx.EffectiveRecord,
                ScopeRecords = ctx.ScopeRecords,
                Parameters = ctx.Parameters,
                CustomAggregators = _customAggregators,
                PageNumber = pageNumber,
                TotalPages = totalPages,
                RowIndex = ctx.EffectiveRowIndex,
                GroupKey = ctx.GroupKey,
                RenderSession = ctx.RenderSession
            };

    private ReportEvaluationContext MakeContext(
        ReportRecord? current,
        IReadOnlyList<ReportRecord> scope,
        IReadOnlyDictionary<string, ReportValue> parameters,
        int pageNum,
        int totalPages,
        int rowIndex,
        ReportValue groupKey,
        ReportRenderSession? session = null) => new()
        {
            CurrentRecord = current,
            ScopeRecords = scope,
            Parameters = parameters,
            CustomAggregators = _customAggregators,
            PageNumber = pageNum,
            TotalPages = totalPages,
            RowIndex = rowIndex,
            GroupKey = groupKey,
            RenderSession = session
        };

    private static Dictionary<string, ReportValue> BuildMergedParameters(
        Dictionary<string, string>? defaults,
        IReadOnlyDictionary<string, ReportValue>? runtime)
    {
        var map = new Dictionary<string, ReportValue>(StringComparer.OrdinalIgnoreCase);
        if (defaults is not null)
        {
            foreach (var kv in defaults)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key))
                {
                    map[kv.Key] = ReportValue.ParseLiteralOrText(kv.Value);
                }
            }
        }
        if (runtime is not null)
        {
            foreach (var kv in runtime)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key))
                {
                    map[kv.Key] = kv.Value;
                }
            }
        }
        return map;
    }

    private List<ReportRecord> FilterRecords(
        IReadOnlyList<ReportRecord> records,
        string? filterExpression,
        Dictionary<string, ReportValue> parameters,
        ReportRenderSession? session = null)
    {
        if (string.IsNullOrWhiteSpace(filterExpression))
        {
            return [.. records];
        }

        var result = new List<ReportRecord>(records.Count);
        var filterCtx = MakeContext(null, records, parameters, 1, 1, 0, ReportValue.Null, session);
        for (var i = 0; i < records.Count; i++)
        {
            filterCtx.SetIterationRow(records[i], i + 1);
            if (ReportExpressionEvaluator.EvaluateCondition(filterExpression, filterCtx))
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
        ReportDefinition definition,
        ReportBandDefinition? detailBand,
        IReportDataSource? dataSource)
    {
        var cols = new List<TabularExportColumn>();
        var usedKeys = new HashSet<string>(StringComparer.Ordinal);

        static string AllocateUniqueKey(string? candidate, int fallbackIdx, HashSet<string> seen)
        {
            var baseKey = string.IsNullOrWhiteSpace(candidate)
                ? string.Create(CultureInfo.InvariantCulture, $"col-{fallbackIdx}")
                : candidate.Trim();
            if (seen.Add(baseKey)) return baseKey;
            var suffix = 2;
            while (true)
            {
                var next = string.Create(CultureInfo.InvariantCulture, $"{baseKey}_{suffix}");
                if (seen.Add(next)) return next;
                suffix++;
            }
        }

        if (detailBand is not null)
        {
            var orderedEls = new List<ReportElementDefinition>(detailBand.Elements);
            orderedEls.Sort(static (a, b) => SanitizeNonNegativeFloat(a.XMm, 0f).CompareTo(SanitizeNonNegativeFloat(b.XMm, 0f)));
            for (var i = 0; i < orderedEls.Count; i++)
            {
                var el = orderedEls[i];
                if (el.Kind is ReportElementKind.Field or ReportElementKind.Text or ReportElementKind.CheckBox)
                {
                    var style = el.Style ?? new ReportElementStyle();
                    var title = !string.IsNullOrWhiteSpace(el.Name)
                        ? el.Name
                        : (!string.IsNullOrWhiteSpace(el.Text) ? el.Text! : (el.Expression?.Trim('[', ']') ?? string.Create(CultureInfo.InvariantCulture, $"Col{i + 1}")));
                    var key = AllocateUniqueKey(el.Id, i + 1, usedKeys);
                    cols.Add(new TabularExportColumn(
                        key,
                        title,
                        MathF.Max(60f, SanitizePositiveFloat(el.WidthMm, 30f, 4f) * 3.6f),
                        style.Align,
                        style.Align == PrintableTextAlign.Right));
                }
            }
        }

        if (cols.Count == 0 && definition.Bands is not null)
        {
            for (var b = 0; b < definition.Bands.Count && cols.Count == 0; b++)
            {
                var els = definition.Bands[b].Elements;
                for (var e = 0; e < els.Count; e++)
                {
                    if (els[e].Kind == ReportElementKind.Table && els[e].TableColumns is { Count: > 0 } tCols)
                    {
                        for (var c = 0; c < tCols.Count; c++)
                        {
                            var tc = tCols[c];
                            var key = AllocateUniqueKey(string.Create(CultureInfo.InvariantCulture, $"tbl-{c}"), c + 1, usedKeys);
                            cols.Add(new TabularExportColumn(
                                key,
                                string.IsNullOrWhiteSpace(tc.Header) ? key : tc.Header,
                                MathF.Max(60f, SanitizePositiveFloat(tc.WidthMm, 30f, 4f) * 3.6f),
                                tc.Align,
                                tc.Align == PrintableTextAlign.Right));
                        }
                        break;
                    }
                }
            }
        }

        if (cols.Count == 0 && dataSource is not null)
        {
            for (var i = 0; i < dataSource.SchemaFields.Count; i++)
            {
                var f = dataSource.SchemaFields[i];
                var key = AllocateUniqueKey(f, i + 1, usedKeys);
                cols.Add(new TabularExportColumn(key, f, 120f));
            }
        }
        return cols;
    }

    private void PopulateFallbackTabularRows(
        List<TabularExportColumn> cols,
        List<IReadOnlyList<TabularExportCell>> rows,
        List<ReportRecord> records,
        Dictionary<string, ReportValue> parameters,
        ReportRenderSession session)
    {
        if (cols.Count == 0) return;
        for (var r = 0; r < records.Count; r++)
        {
            var rec = records[r];
            var row = new TabularExportCell[cols.Count];
            var ctx = MakeContext(rec, records, parameters, 1, 1, r + 1, ReportValue.Null, session);
            for (var c = 0; c < cols.Count; c++)
            {
                if (rec.TryGetField(cols[c].Title, out var fv) || rec.TryGetField(cols[c].Key, out fv))
                {
                    row[c] = ToTabularCell(fv, format: null);
                }
                else
                {
                    var rv = ReportExpressionEvaluator.Evaluate($"[{cols[c].Title}]", ctx);
                    row[c] = ToTabularCell(rv, format: null);
                }
            }
            rows.Add(row);
        }
    }

    private static int[] BuildTabularColumnElementIndexMap(
        List<TabularExportColumn> cols,
        ReportBandDefinition detailBand)
    {
        if (cols.Count == 0) return [];
        var map = new int[cols.Count];
        for (var c = 0; c < cols.Count; c++)
        {
            var key = cols[c].Key;
            var found = -1;
            for (var i = 0; i < detailBand.Elements.Count; i++)
            {
                if (detailBand.Elements[i].Id == key)
                {
                    found = i;
                    break;
                }
            }
            map[c] = found;
        }
        return map;
    }

    private static void AppendTabularRow(
        List<TabularExportColumn> cols,
        int[] colElementIndices,
        ReadOnlySpan<CapturedBandElementValue> capturedValues,
        List<IReadOnlyList<TabularExportCell>> rows,
        ReportBandDefinition detailBand,
        ReportEvaluationContext ctx)
    {
        if (cols.Count == 0) return;
        var row = new TabularExportCell[cols.Count];
        for (var c = 0; c < cols.Count; c++)
        {
            var col = cols[c];
            var elIdx = (uint)c < (uint)colElementIndices.Length ? colElementIndices[c] : -1;
            if ((uint)elIdx < (uint)detailBand.Elements.Count)
            {
                if ((uint)elIdx < (uint)capturedValues.Length && capturedValues[elIdx].Evaluated)
                {
                    var cap = capturedValues[elIdx];
                    row[c] = cap.IsVisible
                        ? ToTabularCellPreformatted(cap.RawValue, cap.FormattedText)
                        : TabularExportCell.Text(string.Empty);
                    continue;
                }

                var match = detailBand.Elements[elIdx];
                if (!ReportExpressionEvaluator.EvaluateCondition(match.VisibleExpression, ctx))
                {
                    row[c] = TabularExportCell.Text(string.Empty);
                    continue;
                }

                var format = match.Style?.FormatString;
                if (match.Aggregate != ReportAggregateKind.None)
                {
                    var aggVal = ReportExpressionEvaluator.ComputeAggregate(match.Aggregate, match.Expression, ctx, match.CustomAggregateName);
                    row[c] = ToTabularCell(aggVal, format);
                }
                else if (match.Kind == ReportElementKind.CheckBox)
                {
                    var checkedVal = !string.IsNullOrWhiteSpace(match.Expression) && ReportExpressionEvaluator.Evaluate(match.Expression, ctx).AsBoolean();
                    row[c] = TabularExportCell.Boolean(checkedVal, checkedVal ? "True" : "False");
                }
                else if (!string.IsNullOrWhiteSpace(match.Expression))
                {
                    var rv = ReportExpressionEvaluator.Evaluate(match.Expression, ctx);
                    row[c] = ToTabularCell(rv, format);
                }
                else
                {
                    row[c] = TabularExportCell.Text(match.Text);
                }
            }
            else if (ctx.EffectiveRecord is { } rec && rec.TryGetField(col.Key, out var fv))
            {
                row[c] = ToTabularCell(fv, format: null);
            }
            else
            {
                row[c] = TabularExportCell.Text(string.Empty);
            }
        }
        rows.Add(row);
    }

    private static TabularExportCell ToTabularCell(ReportValue rv, string? format)
        => ToTabularCellPreformatted(rv, rv.ToFormattedString(format));

    private static TabularExportCell ToTabularCellPreformatted(ReportValue rv, string formatted)
        => rv.Kind switch
        {
            ReportValueKind.Number when rv.TryGetNumber(out var n) => TabularExportCell.Number(n, formatted),
            ReportValueKind.Boolean => TabularExportCell.Boolean(rv.AsBoolean(), formatted),
            _ => TabularExportCell.Text(formatted)
        };

    private static TabularExportCell[]? TryBuildTabularSummaryRow(
        List<TabularExportColumn> cols,
        ReportBandDefinition reportFooter,
        ReportEvaluationContext ctx)
    {
        if (cols.Count == 0 || reportFooter.Elements.Count == 0) return null;
        if (!ReportExpressionEvaluator.EvaluateCondition(reportFooter.VisibleExpression, ctx)) return null;

        var cells = new TabularExportCell[cols.Count];
        var sb = new StringBuilder();
        for (var i = 0; i < reportFooter.Elements.Count; i++)
        {
            var el = reportFooter.Elements[i];
            if (!ReportExpressionEvaluator.EvaluateCondition(el.VisibleExpression, ctx)) continue;

            var txt = EvaluateElementTextNow(el, ctx);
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

    private static float SanitizePositiveFloat(float value, float fallback, float min)
        => float.IsFinite(value) && value >= min ? value : fallback;

    private static float SanitizeNonNegativeFloat(float value, float fallback)
        => float.IsFinite(value) && value >= 0f ? value : fallback;

    private readonly record struct CapturedBandElementValue(
        bool Evaluated,
        bool IsVisible,
        ReportValue RawValue,
        string FormattedText)
    {
        public static CapturedBandElementValue Hidden => new(Evaluated: true, IsVisible: false, ReportValue.Null, string.Empty);
    }

    private readonly record struct DeferredPageBinding(
        int ElementIndex,
        string Expression,
        string? FormatString,
        ReportEvaluationContext Context,
        bool IsBarcode = false,
        float XMm = 0f,
        float YMm = 0f,
        float WidthMm = 0f,
        float HeightMm = 0f,
        uint ForegroundRgba = 0u,
        string? BarcodeSymbology = null);

    private sealed class DraftPage(int pageNumber, float widthMm, float heightMm)
    {
        public int PageNumber { get; } = pageNumber;
        public float WidthMm { get; } = widthMm;
        public float HeightMm { get; } = heightMm;
        public float CursorYMm { get; set; }
        public bool HasBodyContent { get; set; }
        public List<PrintablePageElement> Elements { get; } = [];
        public List<DeferredPageBinding> DeferredBindings { get; } = [];
    }
}
