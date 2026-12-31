using System.Globalization;
using System.Text;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;

namespace WowUI.Reporting;

/// <summary>
/// Read-only runtime banded report viewer component (<c>ReportViewer.wowui</c> + <c>ReportViewer.wowui.cs</c>).
/// Completely decoupled from <see cref="ReportDesigner"/> so production runtime apps deploy without designer overhead.
/// </summary>
public partial class ReportViewer
{
    private const int MinZoom = 50;
    private const int MaxZoom = 200;
    private const int ZoomStep = 25;

    internal sealed record ViewerLineItem(int Index, string Text, bool IsBold);

    private static readonly ReportDocumentEngine DefaultEngine = new();

    private ReactiveScheduler? _mountedScheduler;
    private ReportDefinition? _cachedDef;
    private IReportDataSource? _cachedDataSource;
    private IReadOnlyDictionary<string, ReportValue>? _cachedParameters;
    private ReportDocumentEngine? _cachedEngine;
    private int _cachedRevision = int.MinValue;
    private int _manualInvalidateCounter;
    private int _cachedInvalidateCounter = -1;
    private ReportRenderedDocument? _cachedDocument;

    /// <summary>Optional <see cref="NodeArena"/> used to resolve ambient <see cref="IPrintService"/> when <see cref="PrintService"/> is unset.</summary>
    public NodeArena? HostArena { get; set; }

    /// <summary>Forces the next read of <see cref="RenderedDocument"/> to re-evaluate the report definition.</summary>
    public void InvalidateCache() => _manualInvalidateCounter++;

    /// <summary>Evaluated &amp; paginated <see cref="ReportRenderedDocument"/> for the current <see cref="Definition"/> and <see cref="DataSource"/>.</summary>
    public ReportRenderedDocument RenderedDocument
    {
        get
        {
            var def = Definition;
            var ds = DataSource;
            var prm = Parameters;
            var eng = Engine ?? DefaultEngine;
            var rev = Revision;

            if (_cachedDocument is not null
                && ReferenceEquals(_cachedDef, def)
                && ReferenceEquals(_cachedDataSource, ds)
                && ReferenceEquals(_cachedParameters, prm)
                && ReferenceEquals(_cachedEngine, eng)
                && _cachedRevision == rev
                && _cachedInvalidateCounter == _manualInvalidateCounter)
            {
                return _cachedDocument;
            }

            var effectiveDef = def ?? new ReportDefinition { Title = "Empty Report" };
            var rendered = eng.Render(effectiveDef, ds, prm);
            _cachedDef = def;
            _cachedDataSource = ds;
            _cachedParameters = prm;
            _cachedEngine = eng;
            _cachedRevision = rev;
            _cachedInvalidateCounter = _manualInvalidateCounter;
            _cachedDocument = rendered;
            return rendered;
        }
    }

    public int PageCount => RenderedDocument.PageCount;

    public int NormalizedCurrentPage => PageCount == 0 ? 0 : Math.Clamp(CurrentPage, 1, PageCount);

    internal string DisplayTitle => Definition?.Title ?? "Report Viewer";
    internal bool CanPrevPage => NormalizedCurrentPage > 1;
    internal bool CanNextPage => NormalizedCurrentPage < PageCount;
    internal bool CanZoomIn => ClampZoom(ZoomPercent) < MaxZoom;
    internal bool CanZoomOut => ClampZoom(ZoomPercent) > MinZoom;

    internal string PageIndicatorText
        => string.Create(CultureInfo.InvariantCulture, $"{NormalizedCurrentPage} / {PageCount}");

    internal string ZoomLabelText
        => string.Create(CultureInfo.InvariantCulture, $"{ClampZoom(ZoomPercent)}%");

    internal float SheetWidthPx
    {
        get
        {
            var doc = RenderedDocument;
            if (doc.Pages.Count == 0) return 0f;
            var page = doc.Pages[Math.Clamp(NormalizedCurrentPage - 1, 0, doc.Pages.Count - 1)];
            return MathF.Round(page.WidthMm * 2.2f * (ClampZoom(ZoomPercent) / 100f));
        }
    }

    internal float SheetHeightPx
    {
        get
        {
            var doc = RenderedDocument;
            if (doc.Pages.Count == 0) return 0f;
            var page = doc.Pages[Math.Clamp(NormalizedCurrentPage - 1, 0, doc.Pages.Count - 1)];
            return MathF.Round(page.HeightMm * 1.1f * (ClampZoom(ZoomPercent) / 100f));
        }
    }

    internal IReadOnlyList<ViewerLineItem> ActivePageLines
    {
        get
        {
            var doc = RenderedDocument;
            if (doc.Pages.Count == 0) return [];
            var page = doc.Pages[Math.Clamp(NormalizedCurrentPage - 1, 0, doc.Pages.Count - 1)];

            var texts = new List<PrintablePageElement>();
            for (var i = 0; i < page.Elements.Count; i++)
            {
                if (page.Elements[i].Kind == PrintableElementKind.Text && !string.IsNullOrWhiteSpace(page.Elements[i].Text))
                {
                    texts.Add(page.Elements[i]);
                }
            }

            if (texts.Count == 0) return [];

            // Strictly transitive lexical sort by (YMm, XMm), followed by horizontal row clustering and XMm sort per row.
            texts.Sort(static (a, b) =>
            {
                var cy = a.YMm.CompareTo(b.YMm);
                return cy != 0 ? cy : a.XMm.CompareTo(b.XMm);
            });

            var lines = new List<ViewerLineItem>();
            var rowBuffer = new List<PrintablePageElement>(8);
            var sb = new StringBuilder();
            var rowAnchorY = texts[0].YMm;

            void FlushRowBuffer()
            {
                if (rowBuffer.Count == 0) return;
                rowBuffer.Sort(static (a, b) => a.XMm.CompareTo(b.XMm));
                sb.Clear();
                var bold = false;
                for (var r = 0; r < rowBuffer.Count; r++)
                {
                    if (r > 0) sb.Append("   ");
                    sb.Append(rowBuffer[r].Text);
                    bold |= rowBuffer[r].Bold;
                }
                lines.Add(new ViewerLineItem(lines.Count, sb.ToString(), bold));
                rowBuffer.Clear();
            }

            for (var i = 0; i < texts.Count; i++)
            {
                var el = texts[i];
                if (rowBuffer.Count > 0 && el.YMm - rowAnchorY > 1.8f)
                {
                    FlushRowBuffer();
                    rowAnchorY = el.YMm;
                }
                rowBuffer.Add(el);
            }

            FlushRowBuffer();
            return lines;
        }
    }

    public void NextPage() => CurrentPage = Math.Min(Math.Max(1, PageCount), NormalizedCurrentPage + 1);
    public void PrevPage() => CurrentPage = Math.Max(1, NormalizedCurrentPage - 1);
    public void GoToPage(int page) => CurrentPage = Math.Clamp(page, 1, Math.Max(1, PageCount));
    public void ZoomIn() => ZoomPercent = ClampZoom(ClampZoom(ZoomPercent) + ZoomStep);
    public void ZoomOut() => ZoomPercent = ClampZoom(ClampZoom(ZoomPercent) - ZoomStep);
    public void ResetZoom() => ZoomPercent = 100;

    public byte[] ExportPdf()
    {
        var bytes = RenderedDocument.ExportPdf();
        OnExported?.Invoke("pdf", bytes);
        return bytes;
    }

    public byte[] ExportXlsx()
    {
        var bytes = RenderedDocument.ExportXlsx();
        OnExported?.Invoke("xlsx", bytes);
        return bytes;
    }

    public string ExportHtml()
    {
        var html = RenderedDocument.ExportHtml();
        OnExported?.Invoke("html", Encoding.UTF8.GetBytes(html));
        return html;
    }

    public string ExportCsv()
    {
        var csv = RenderedDocument.ExportCsv();
        OnExported?.Invoke("csv", Encoding.UTF8.GetBytes(csv));
        return csv;
    }

    public byte[] ExportCurrentPagePng(float dpi = 96f)
    {
        var png = RenderedDocument.ExportPagePng(NormalizedCurrentPage, dpi);
        OnExported?.Invoke("png", png);
        return png;
    }

    public async Task<PrintJobResult> PrintAsync(CancellationToken cancellationToken = default)
    {
        var doc = RenderedDocument;
        var svc = PrintService ?? PrintAmbient.TryGet(HostArena ?? HostNodeArena) ?? UnsupportedPrintService.Instance;
        var scheduler = _mountedScheduler;
        var res = await svc.PrintAsync(doc.CreatePrintPayload(), doc.PrintOptions, cancellationToken).ConfigureAwait(false);
        var callback = OnPrintCompleted;
        if (callback is not null)
        {
            if (scheduler is not null && !scheduler.CheckAccess())
            {
                scheduler.PostToFrame(() => callback(res));
            }
            else
            {
                callback(res);
            }
        }
        return res;
    }

    protected override void OnMounted()
    {
        _mountedScheduler = ReactiveScheduler.Current;
        base.OnMounted();
    }

    protected override void OnUnmounting()
    {
        _mountedScheduler = null;
        _cachedDocument = null;
        base.OnUnmounting();
    }

    private void HandlePrevClick(RoutedEvent evt) { _ = evt; PrevPage(); }
    private void HandleNextClick(RoutedEvent evt) { _ = evt; NextPage(); }
    private void HandleZoomInClick(RoutedEvent evt) { _ = evt; ZoomIn(); }
    private void HandleZoomOutClick(RoutedEvent evt) { _ = evt; ZoomOut(); }
    private void HandleResetZoomClick(RoutedEvent evt) { _ = evt; ResetZoom(); }
    private void HandleExportPdfClick(RoutedEvent evt) { _ = evt; _ = ExportPdf(); }
    private void HandleExportXlsxClick(RoutedEvent evt) { _ = evt; _ = ExportXlsx(); }
    private void HandleExportHtmlClick(RoutedEvent evt) { _ = evt; _ = ExportHtml(); }
    private void HandleExportCsvClick(RoutedEvent evt) { _ = evt; _ = ExportCsv(); }
    private void HandleExportPngClick(RoutedEvent evt) { _ = evt; _ = ExportCurrentPagePng(); }
    private void HandlePrintClick(RoutedEvent evt) { _ = evt; _ = PrintAsync(); }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key is VirtualKey.Right or VirtualKey.PageDown) { evt.PreventDefault(); NextPage(); }
        else if (key is VirtualKey.Left or VirtualKey.PageUp) { evt.PreventDefault(); PrevPage(); }
    }

    private static int ClampZoom(int z) => Math.Clamp(z, MinZoom, MaxZoom);
}
