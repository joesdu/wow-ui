using System.Globalization;
using System.Text;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Multi-page print preview, pre-printed form overlay calibration (套打), batch spooling, and multi-format
/// document export workbench (<c>ArcPrintPreview.wowui</c> + <c>ArcPrintPreview.wowui.cs</c>).
/// </summary>
public partial class ArcPrintPreview
{
    private const int MinZoom = 50;
    private const int MaxZoom = 200;
    private const int ZoomStep = 25;

    internal sealed record PreviewLineView(int Index, string Text, bool IsBold);

    private readonly ArcScopedState<int> _currentPage = new(1);
    private readonly ArcScopedState<int> _printerIndex = new(0);
    private readonly ArcScopedState<PrintPaperKind> _paperKind = new(PrintPaperKind.A4);
    private readonly ArcScopedState<PrintOrientation> _orientation = new(PrintOrientation.Portrait);
    private readonly ArcScopedState<int> _copies = new(1);
    private readonly ArcScopedState<PrintColorMode> _colorMode = new(PrintColorMode.Color);
    private readonly ArcScopedState<PrintDuplexMode> _duplexMode = new(PrintDuplexMode.Simplex);
    private readonly ArcScopedState<PrintPageMargins> _margins = new(PrintPageMargins.Default);
    private readonly ArcScopedState<float> _offsetXMm = new(0f);
    private readonly ArcScopedState<float> _offsetYMm = new(0f);
    private readonly ArcScopedState<float> _scaleFactor = new(1f);
    private readonly ArcScopedState<bool> _isPrinting = new(false);
    private readonly ArcScopedState<string> _statusBanner = new(string.Empty);

    private IPrintService? _resolvedService;
    private CancellationTokenSource? _activeJobCts;
    private bool _optionsSeeded;

    /// <summary>Resolved <see cref="IPrintService"/> used for printer discovery and spooling.</summary>
    public IPrintService EffectivePrintService
        => _resolvedService ?? PrintService ?? PrintAmbient.TryGet(MountedArena) ?? UnsupportedPrintService.Instance;

    /// <summary>True when the current host supports native OS printer submission.</summary>
    public bool IsPrinterServiceSupported => EffectivePrintService.IsSupported;

    /// <summary>Printers discovered from <see cref="EffectivePrintService"/>.</summary>
    public IReadOnlyList<PrinterInfo> AvailablePrinters => EffectivePrintService.GetPrinters();

    /// <summary>Currently selected printer, or <see langword="null"/> when unavailable.</summary>
    public PrinterInfo? SelectedPrinter
    {
        get
        {
            var list = AvailablePrinters;
            if (list.Count == 0) return null;
            var idx = Math.Clamp(_printerIndex.Value, 0, list.Count - 1);
            return list[idx];
        }
    }

    /// <summary>True while an asynchronous print or batch print operation is running.</summary>
    public bool IsPrinting => _isPrinting.Value;

    /// <summary>1-based active preview page index.</summary>
    public int CurrentPage
    {
        get => PageCount == 0 ? 0 : Math.Clamp(_currentPage.Value, 1, PageCount);
        set => _currentPage.Value = Math.Max(1, value);
    }

    /// <summary>Configured number of copies (<c>1..999</c>).</summary>
    public int Copies
    {
        get => _copies.Value;
        set => _copies.Value = Math.Clamp(value, 1, 999);
    }

    /// <summary>Configured paper orientation.</summary>
    public PrintOrientation Orientation
    {
        get => _orientation.Value;
        set => _orientation.Value = value;
    }

    /// <summary>Configured paper kind.</summary>
    public PrintPaperKind PaperKind
    {
        get => _paperKind.Value;
        set => _paperKind.Value = value;
    }

    /// <summary>Configured pre-printed form X calibration offset in millimeters.</summary>
    public float CalibrationOffsetXMm
    {
        get => _offsetXMm.Value;
        set => _offsetXMm.Value = float.IsFinite(value) ? Math.Clamp(value, -100f, 100f) : 0f;
    }

    /// <summary>Configured pre-printed form Y calibration offset in millimeters.</summary>
    public float CalibrationOffsetYMm
    {
        get => _offsetYMm.Value;
        set => _offsetYMm.Value = float.IsFinite(value) ? Math.Clamp(value, -100f, 100f) : 0f;
    }

    /// <summary>Configured pre-printed form calibration scale factor (<c>0.5..2.0</c>).</summary>
    public float CalibrationScale
    {
        get => _scaleFactor.Value;
        set => _scaleFactor.Value = float.IsFinite(value) ? Math.Clamp(value, 0.5f, 2.0f) : 1f;
    }

    /// <summary>Builds the effective <see cref="PrintOptions"/> reflecting all current UI settings and calibration.</summary>
    public PrintOptions BuildCurrentOptions()
    {
        var baseOpts = InitialOptions ?? new PrintOptions();
        var paper = _paperKind.Value switch
        {
            PrintPaperKind.Letter => PrintPaperSize.Letter,
            PrintPaperKind.Legal => PrintPaperSize.Legal,
            PrintPaperKind.A3 => PrintPaperSize.A3,
            PrintPaperKind.A5 => PrintPaperSize.A5,
            PrintPaperKind.Custom => baseOpts.PaperSize.Kind == PrintPaperKind.Custom ? baseOpts.PaperSize : PrintPaperSize.A4,
            _ => PrintPaperSize.A4
        };

        var baseCal = baseOpts.OverlayCalibration ?? PrintOverlayCalibration.Identity;
        var cal = baseCal with
        {
            OffsetXMm = _offsetXMm.Value,
            OffsetYMm = _offsetYMm.Value,
            ScaleX = _scaleFactor.Value,
            ScaleY = _scaleFactor.Value
        };

        return baseOpts with
        {
            PrinterName = SelectedPrinter?.Name ?? baseOpts.PrinterName,
            DocumentTitle = DocumentTitle,
            Copies = _copies.Value,
            PaperSize = paper,
            Orientation = _orientation.Value,
            ColorMode = _colorMode.Value,
            Duplex = _duplexMode.Value,
            Margins = _margins.Value,
            OverlayCalibration = cal
        };
    }

    /// <summary>Resolved paginated <see cref="PrintablePage"/> list for the current document and paper settings.</summary>
    public IReadOnlyList<PrintablePage> EffectivePages
    {
        get
        {
            if (Pages is { Count: > 0 } explicitPages)
            {
                return explicitPages;
            }

            var opts = BuildCurrentOptions();
            if (Sheet is not null)
            {
                return WowUiPrintPaginator.PaginateTable(Sheet, opts);
            }

            if (BatchPayloads is { Count: > 0 } batch && batch[0].Pages is { Count: > 0 } batchPages)
            {
                return batchPages;
            }

            var (wMm, hMm) = opts.PaperSize.GetEffectiveSizeMm(opts.Orientation);
            return [new PrintablePage(1, wMm, hMm, [], DocumentTitle)];
        }
    }

    /// <summary>Total number of paginated preview pages.</summary>
    public int PageCount => EffectivePages.Count;

    internal bool CanPrevPage => CurrentPage > 1;
    internal bool CanNextPage => CurrentPage < PageCount;
    internal bool CanZoomIn => ClampZoom(ZoomPercent) < MaxZoom;
    internal bool CanZoomOut => ClampZoom(ZoomPercent) > MinZoom;

    internal string PageIndicatorText
        => string.Create(CultureInfo.InvariantCulture, $"{CurrentPage} / {PageCount}");

    internal string ZoomLabelText
        => string.Create(CultureInfo.InvariantCulture, $"{ClampZoom(ZoomPercent)}%");

    internal string OrientationLabel => _orientation.Value == PrintOrientation.Landscape ? "Landscape" : "Portrait";
    internal string PaperLabel => _paperKind.Value.ToString();

    internal string PaperAndOrientationText
        => SelectedPrinter is { } p ? p.Name : "No Printer";

    internal string SelectedPrinterBadgeText
        => IsPrinterServiceSupported
            ? (SelectedPrinter is { } p ? $"{p.Name} ({Copies}x)" : "Spooler Ready")
            : "Print Unsupported (Export Only)";

    internal string PrintButtonLabel
        => BatchPayloads is { Count: > 1 } b
            ? string.Create(CultureInfo.InvariantCulture, $"Batch Print ({b.Count})")
            : "Print";

    internal string CalibrationSummaryText
        => string.Create(
            CultureInfo.InvariantCulture,
            $"Overlay Calibration: X={_offsetXMm.Value:+0.#;-0.#;0}mm, Y={_offsetYMm.Value:+0.#;-0.#;0}mm, Scale={_scaleFactor.Value * 100f:0}%");

    internal string StatusBannerText
    {
        get
        {
            if (!string.IsNullOrEmpty(_statusBanner.Value)) return _statusBanner.Value;
            return IsPrinterServiceSupported ? string.Empty : (EffectivePrintService.UnavailableReason ?? string.Empty);
        }
    }

    internal string? OverlayTemplateName => InitialOptions?.OverlayCalibration?.TemplateName;

    internal float SheetDisplayWidthPx
    {
        get
        {
            var pages = EffectivePages;
            var active = pages[Math.Clamp(CurrentPage - 1, 0, pages.Count - 1)];
            var scale = ClampZoom(ZoomPercent) / 100f;
            return MathF.Round(active.WidthMm * 2.1f * scale);
        }
    }

    internal float SheetDisplayHeightPx
    {
        get
        {
            var pages = EffectivePages;
            var active = pages[Math.Clamp(CurrentPage - 1, 0, pages.Count - 1)];
            var scale = ClampZoom(ZoomPercent) / 100f;
            return MathF.Round(active.HeightMm * 1.15f * scale);
        }
    }

    internal IReadOnlyList<PreviewLineView> PreviewTextLines
    {
        get
        {
            var pages = EffectivePages;
            if (pages.Count == 0) return [];
            var page = pages[Math.Clamp(CurrentPage - 1, 0, pages.Count - 1)];
            var cal = BuildCurrentOptions().OverlayCalibration;

            // Group text elements on approximately the same horizontal row using a strictly transitive (cy, cx) sort
            var textEls = new List<(PrintablePageElement El, float Cx, float Cy)>();
            for (var i = 0; i < page.Elements.Count; i++)
            {
                var el = page.Elements[i];
                if (el.Kind == PrintableElementKind.Text
                    && !string.IsNullOrWhiteSpace(el.Text)
                    && float.IsFinite(el.XMm)
                    && float.IsFinite(el.YMm))
                {
                    var (cx, cy) = cal.TransformPoint(el.XMm, el.YMm);
                    textEls.Add((el, cx, cy));
                }
            }

            if (textEls.Count == 0)
            {
                return [];
            }

            textEls.Sort(static (a, b) =>
            {
                var cmpY = a.Cy.CompareTo(b.Cy);
                return cmpY != 0 ? cmpY : a.Cx.CompareTo(b.Cx);
            });

            var lines = new List<PreviewLineView>(24);
            var rowBuffer = new List<(PrintablePageElement El, float Cx)>(8);
            var sb = new StringBuilder();
            var rowAnchorY = textEls[0].Cy;

            void FlushRow()
            {
                if (rowBuffer.Count == 0 || lines.Count >= 24) return;
                rowBuffer.Sort(static (a, b) => a.Cx.CompareTo(b.Cx));
                sb.Clear();
                var bold = false;
                for (var r = 0; r < rowBuffer.Count; r++)
                {
                    if (r > 0) sb.Append("  |  ");
                    sb.Append(rowBuffer[r].El.Text);
                    bold |= rowBuffer[r].El.Bold;
                }
                lines.Add(new PreviewLineView(lines.Count, sb.ToString(), bold));
                rowBuffer.Clear();
            }

            for (var i = 0; i < textEls.Count && lines.Count < 24; i++)
            {
                var item = textEls[i];
                if (rowBuffer.Count > 0 && item.Cy - rowAnchorY > 1.8f)
                {
                    FlushRow();
                    rowAnchorY = item.Cy;
                }
                rowBuffer.Add((item.El, item.Cx));
            }

            FlushRow();
            return lines;
        }
    }

    public void NextPage() => CurrentPage = Math.Min(PageCount, CurrentPage + 1);
    public void PrevPage() => CurrentPage = Math.Max(1, CurrentPage - 1);
    public void GoToPage(int page) => CurrentPage = Math.Clamp(page, 1, Math.Max(1, PageCount));
    public void ZoomIn() => ZoomPercent = ClampZoom(ClampZoom(ZoomPercent) + ZoomStep);
    public void ZoomOut() => ZoomPercent = ClampZoom(ClampZoom(ZoomPercent) - ZoomStep);
    public void ResetZoom() => ZoomPercent = 100;

    /// <summary>Exports the current preview document as PDF 1.4 bytes.</summary>
    public byte[] ExportPdf()
    {
        var bytes = PdfExporter.ExportPages(EffectivePages, BuildCurrentOptions());
        _statusBanner.Value = string.Create(CultureInfo.InvariantCulture, $"Exported PDF ({bytes.Length} bytes)");
        OnExported?.Invoke("pdf", bytes);
        return bytes;
    }

    /// <summary>Exports the underlying <see cref="Sheet"/> (or synthesized page lines) as OpenXML <c>.xlsx</c> bytes.</summary>
    public byte[] ExportXlsx()
    {
        var targetSheet = Sheet ?? SynthesizeSheetFromPages();
        var bytes = XlsxExporter.ExportSheet(targetSheet);
        _statusBanner.Value = string.Create(CultureInfo.InvariantCulture, $"Exported XLSX ({bytes.Length} bytes)");
        OnExported?.Invoke("xlsx", bytes);
        return bytes;
    }

    /// <summary>Exports the current preview document as UTF-8 HTML5.</summary>
    public string ExportHtml()
    {
        var opts = BuildCurrentOptions();
        var html = Sheet is not null
            ? HtmlExporter.ExportTable(Sheet, opts)
            : HtmlExporter.ExportPages(EffectivePages, opts);
        var bytes = Encoding.UTF8.GetBytes(html);
        _statusBanner.Value = string.Create(CultureInfo.InvariantCulture, $"Exported HTML ({bytes.Length} bytes)");
        OnExported?.Invoke("html", bytes);
        return html;
    }

    /// <summary>Exports the underlying <see cref="Sheet"/> as RFC 4180 CSV.</summary>
    public string ExportCsv()
    {
        var csv = CsvExporter.ExportTable(Sheet ?? SynthesizeSheetFromPages());
        OnExported?.Invoke("csv", Encoding.UTF8.GetBytes(csv));
        return csv;
    }

    /// <summary>Rasterizes the currently displayed preview page into an RFC 2083 PNG byte array.</summary>
    public byte[] ExportCurrentPagePng(float dpi = 96f)
    {
        var pages = EffectivePages;
        var active = pages[Math.Clamp(CurrentPage - 1, 0, pages.Count - 1)];
        var png = PngPageExporter.ExportPageToPng(active, dpi, BuildCurrentOptions().OverlayCalibration);
        OnExported?.Invoke("png", png);
        return png;
    }

    /// <summary>Submits the active document (or <see cref="BatchPayloads"/>) asynchronously without blocking the UI thread.</summary>
    public async Task<PrintJobResult> PrintDocumentAsync(CancellationToken externalToken = default)
    {
        if (IsPrinting)
        {
            return new PrintJobResult(PrintJobStatus.Failed, SelectedPrinter?.Name, 0, "A print job is already in progress.");
        }

        _activeJobCts?.Dispose();
        _activeJobCts = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
        var token = _activeJobCts.Token;
        var scheduler = MountedArena is not null ? ReactiveScheduler.Current : null;

        _isPrinting.Value = true;
        _statusBanner.Value = "Spooling print job...";
        try
        {
            var opts = BuildCurrentOptions();
            var payload = PrintDocumentPayload.FromPages(DocumentTitle, EffectivePages);
            var res = await EffectivePrintService.PrintAsync(payload, opts, token).ConfigureAwait(false);
            PostToUi(scheduler, () =>
            {
                _statusBanner.Value = res.IsSuccess
                    ? string.Create(CultureInfo.InvariantCulture, $"Printed {res.PrintedPages} page(s) to {res.PrinterName}")
                    : (res.Message ?? res.Status.ToString());
                OnPrintCompleted?.Invoke(res);
            });
            return res;
        }
        finally
        {
            PostToUi(scheduler, () => _isPrinting.Value = false);
        }
    }

    /// <summary>Submits <see cref="BatchPayloads"/> asynchronously with live progress and cancellation support.</summary>
    public async Task<BatchPrintJobResult> PrintBatchDocumentsAsync(CancellationToken externalToken = default)
    {
        var payloads = BatchPayloads ?? [PrintDocumentPayload.FromPages(DocumentTitle, EffectivePages)];
        _activeJobCts?.Dispose();
        _activeJobCts = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
        var token = _activeJobCts.Token;
        var scheduler = MountedArena is not null ? ReactiveScheduler.Current : null;

        _isPrinting.Value = true;
        try
        {
            var opts = BuildCurrentOptions();
            var progress = new Progress<BatchPrintProgress>(p =>
            {
                PostToUi(scheduler, () =>
                {
                    _statusBanner.Value = string.Create(
                        CultureInfo.InvariantCulture,
                        $"Batch {p.CompletedItems}/{p.TotalItems} ({p.PrintedPages} pages, {p.FailedItems} failed)");
                });
            });

            var result = await EffectivePrintService.PrintBatchAsync(payloads, opts, progress, token).ConfigureAwait(false);
            PostToUi(scheduler, () =>
            {
                _statusBanner.Value = result.WasCancelled
                    ? string.Create(CultureInfo.InvariantCulture, $"Batch cancelled ({result.SucceededItems}/{result.TotalItems} succeeded)")
                    : string.Create(CultureInfo.InvariantCulture, $"Batch complete: {result.SucceededItems}/{result.TotalItems} ok, {result.FailedItems} failed");
                OnBatchPrintCompleted?.Invoke(result);
            });
            return result;
        }
        finally
        {
            PostToUi(scheduler, () => _isPrinting.Value = false);
        }
    }

    /// <summary>Cancels any currently running asynchronous print or batch print job.</summary>
    public void CancelActivePrint() => _activeJobCts?.Cancel();

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        var scheduler = ReactiveScheduler.Current;
        _currentPage.Attach(ref disposables, scheduler);
        _printerIndex.Attach(ref disposables, scheduler);
        _paperKind.Attach(ref disposables, scheduler);
        _orientation.Attach(ref disposables, scheduler);
        _copies.Attach(ref disposables, scheduler);
        _colorMode.Attach(ref disposables, scheduler);
        _duplexMode.Attach(ref disposables, scheduler);
        _margins.Attach(ref disposables, scheduler);
        _offsetXMm.Attach(ref disposables, scheduler);
        _offsetYMm.Attach(ref disposables, scheduler);
        _scaleFactor.Attach(ref disposables, scheduler);
        _isPrinting.Attach(ref disposables, scheduler);
        _statusBanner.Attach(ref disposables, scheduler);

        _resolvedService = PrintService ?? PrintAmbient.TryGet(ctx.Arena) ?? UnsupportedPrintService.Instance;
        SeedInitialOptionsIfNeeded();
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ActionDisposable(() =>
        {
            _activeJobCts?.Cancel();
            _activeJobCts?.Dispose();
            _activeJobCts = null;
            _resolvedService = null;
        }));

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = DocumentTitle;
            _ = CurrentPage;
            _ = ZoomPercent;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: string.IsNullOrWhiteSpace(DocumentTitle) ? "Print Preview" : DocumentTitle,
            value: $"Page {PageIndicatorText}, {ZoomLabelText}",
            isFocusable: true);
    }

    private void SeedInitialOptionsIfNeeded()
    {
        if (_optionsSeeded) return;
        _optionsSeeded = true;

        var printers = AvailablePrinters;
        for (var i = 0; i < printers.Count; i++)
        {
            if (printers[i].IsDefault)
            {
                _printerIndex.Value = i;
                break;
            }
        }

        if (InitialOptions is { } init)
        {
            _paperKind.Value = init.PaperSize.Kind;
            _orientation.Value = init.Orientation;
            _copies.Value = init.SafeCopies;
            _colorMode.Value = init.ColorMode;
            _duplexMode.Value = init.Duplex;
            _margins.Value = init.Margins;
            if (init.OverlayCalibration is { } cal)
            {
                _offsetXMm.Value = cal.SafeOffsetXMm;
                _offsetYMm.Value = cal.SafeOffsetYMm;
                _scaleFactor.Value = cal.SafeScaleX;
            }
        }
    }

    private TabularExportSheet SynthesizeSheetFromPages()
    {
        var lines = PreviewTextLines;
        var rows = new List<IReadOnlyList<TabularExportCell>>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            rows.Add([TabularExportCell.Text(lines[i].Text)]);
        }
        return new TabularExportSheet(DocumentTitle, [new TabularExportColumn("content", DocumentTitle, 420f)], rows, DocumentTitle);
    }

    private static void PostToUi(ReactiveScheduler? scheduler, Action action)
    {
        if (scheduler is not null) scheduler.PostToFrame(action);
        else action();
    }

    private void HandleCyclePrinter(RoutedEvent evt)
    {
        _ = evt;
        var count = AvailablePrinters.Count;
        if (count > 0) _printerIndex.Value = (_printerIndex.Peek() + 1) % count;
    }

    private void HandleToggleOrientation(RoutedEvent evt)
    {
        _ = evt;
        _orientation.Value = _orientation.Peek() == PrintOrientation.Portrait
            ? PrintOrientation.Landscape
            : PrintOrientation.Portrait;
    }

    private void HandleCyclePaper(RoutedEvent evt)
    {
        _ = evt;
        _paperKind.Value = _paperKind.Peek() switch
        {
            PrintPaperKind.A4 => PrintPaperKind.Letter,
            PrintPaperKind.Letter => PrintPaperKind.A5,
            _ => PrintPaperKind.A4
        };
    }

    private void HandlePrevPage(RoutedEvent evt) { _ = evt; PrevPage(); }
    private void HandleNextPage(RoutedEvent evt) { _ = evt; NextPage(); }
    private void HandleZoomIn(RoutedEvent evt) { _ = evt; ZoomIn(); }
    private void HandleZoomOut(RoutedEvent evt) { _ = evt; ZoomOut(); }
    private void HandleResetZoom(RoutedEvent evt) { _ = evt; ResetZoom(); }
    private void HandleExportPdfClick(RoutedEvent evt) { _ = evt; _ = ExportPdf(); }
    private void HandleExportXlsxClick(RoutedEvent evt) { _ = evt; _ = ExportXlsx(); }
    private void HandleExportHtmlClick(RoutedEvent evt) { _ = evt; _ = ExportHtml(); }
    private void HandleCancelClick(RoutedEvent evt) { _ = evt; CancelActivePrint(); }

    private void HandlePrintClick(RoutedEvent evt)
    {
        _ = evt;
        if (BatchPayloads is { Count: > 1 })
        {
            _ = PrintBatchDocumentsAsync();
        }
        else
        {
            _ = PrintDocumentAsync();
        }
    }

    private void HandleNudgeLeft(RoutedEvent evt) { _ = evt; CalibrationOffsetXMm -= 1f; }
    private void HandleNudgeRight(RoutedEvent evt) { _ = evt; CalibrationOffsetXMm += 1f; }
    private void HandleNudgeUp(RoutedEvent evt) { _ = evt; CalibrationOffsetYMm -= 1f; }
    private void HandleNudgeDown(RoutedEvent evt) { _ = evt; CalibrationOffsetYMm += 1f; }

    private void HandleResetCalibration(RoutedEvent evt)
    {
        _ = evt;
        CalibrationOffsetXMm = 0f;
        CalibrationOffsetYMm = 0f;
        CalibrationScale = 1f;
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key is VirtualKey.Right or VirtualKey.PageDown) { evt.PreventDefault(); NextPage(); }
        else if (key is VirtualKey.Left or VirtualKey.PageUp) { evt.PreventDefault(); PrevPage(); }
    }

    private static int ClampZoom(int zoom) => Math.Clamp(zoom, MinZoom, MaxZoom);
}
