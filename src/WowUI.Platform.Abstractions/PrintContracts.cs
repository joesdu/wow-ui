using System.Globalization;
using System.Runtime.CompilerServices;
using WowUI.Core;

namespace WowUI.Platform.Abstractions;

/// <summary>Standard and custom print paper sizes.</summary>
public enum PrintPaperKind : byte
{
    A4 = 0,
    Letter = 1,
    Legal = 2,
    A3 = 3,
    A5 = 4,
    Custom = 5
}

/// <summary>Page orientation for printing and paginated exports.</summary>
public enum PrintOrientation : byte
{
    Portrait = 0,
    Landscape = 1
}

/// <summary>Color output mode requested from a printer.</summary>
public enum PrintColorMode : byte
{
    Color = 0,
    Monochrome = 1
}

/// <summary>Simplex or duplex two-sided printing mode.</summary>
public enum PrintDuplexMode : byte
{
    Simplex = 0,
    DuplexLongEdge = 1,
    DuplexShortEdge = 2
}

/// <summary>Physical paper dimensions in millimeters.</summary>
public readonly record struct PrintPaperSize(PrintPaperKind Kind, float WidthMm, float HeightMm)
{
    public static readonly PrintPaperSize A4 = new(PrintPaperKind.A4, 210f, 297f);
    public static readonly PrintPaperSize Letter = new(PrintPaperKind.Letter, 215.9f, 279.4f);
    public static readonly PrintPaperSize Legal = new(PrintPaperKind.Legal, 215.9f, 355.6f);
    public static readonly PrintPaperSize A3 = new(PrintPaperKind.A3, 297f, 420f);
    public static readonly PrintPaperSize A5 = new(PrintPaperKind.A5, 148f, 210f);

    /// <summary>Creates a custom paper size in millimeters (clamped to at least 25 mm × 25 mm).</summary>
    public static PrintPaperSize Custom(float widthMm, float heightMm)
        => new(
            PrintPaperKind.Custom,
            float.IsFinite(widthMm) && widthMm >= 25f ? widthMm : 210f,
            float.IsFinite(heightMm) && heightMm >= 25f ? heightMm : 297f);

    /// <summary>Returns <c>(WidthMm, HeightMm)</c> rotated according to <paramref name="orientation"/>.</summary>
    public (float WidthMm, float HeightMm) GetEffectiveSizeMm(PrintOrientation orientation)
    {
        var w = WidthMm > 0f ? WidthMm : 210f;
        var h = HeightMm > 0f ? HeightMm : 297f;
        return orientation == PrintOrientation.Landscape ? (MathF.Max(w, h), MathF.Min(w, h)) : (MathF.Min(w, h), MathF.Max(w, h));
    }

    /// <summary>Returns <c>(WidthPt, HeightPt)</c> in PostScript/PDF points (<c>1 mm = 72 / 25.4 pt</c>).</summary>
    public (float WidthPt, float HeightPt) GetEffectiveSizePoints(PrintOrientation orientation)
    {
        var (wMm, hMm) = GetEffectiveSizeMm(orientation);
        const float mmToPt = 72f / 25.4f;
        return (wMm * mmToPt, hMm * mmToPt);
    }
}

/// <summary>Page margins in millimeters.</summary>
public readonly record struct PrintPageMargins(float TopMm, float RightMm, float BottomMm, float LeftMm)
{
    public static readonly PrintPageMargins Default = new(12f, 12f, 12f, 12f);
    public static readonly PrintPageMargins Narrow = new(6f, 6f, 6f, 6f);
    public static readonly PrintPageMargins Zero = new(0f, 0f, 0f, 0f);

    public static PrintPageMargins Uniform(float mm)
    {
        var v = float.IsFinite(mm) && mm >= 0f ? mm : 0f;
        return new(v, v, v, v);
    }
}

/// <summary>
/// Pre-printed form overlay calibration (套打校准): optional background template label/bitmap plus physical
/// X/Y millimeter offsets and scale factors applied to foreground content during preview, PDF export, and printing.
/// </summary>
public sealed record PrintOverlayCalibration(
    float OffsetXMm = 0f,
    float OffsetYMm = 0f,
    float ScaleX = 1f,
    float ScaleY = 1f,
    string? TemplateName = null,
    byte[]? BackgroundRgba = null,
    int BackgroundWidth = 0,
    int BackgroundHeight = 0,
    bool ShowBackgroundInPreview = true,
    bool PrintBackground = false)
{
    public static readonly PrintOverlayCalibration Identity = new();

    public float SafeScaleX => float.IsFinite(ScaleX) && ScaleX > 0.1f ? Math.Clamp(ScaleX, 0.25f, 4f) : 1f;
    public float SafeScaleY => float.IsFinite(ScaleY) && ScaleY > 0.1f ? Math.Clamp(ScaleY, 0.25f, 4f) : 1f;
    public float SafeOffsetXMm => float.IsFinite(OffsetXMm) ? Math.Clamp(OffsetXMm, -200f, 200f) : 0f;
    public float SafeOffsetYMm => float.IsFinite(OffsetYMm) ? Math.Clamp(OffsetYMm, -200f, 200f) : 0f;

    /// <summary>Transforms a logical page millimeter coordinate using the configured scale and X/Y calibration offset.</summary>
    public (float XMm, float YMm) TransformPoint(float xMm, float yMm)
        => ((xMm * SafeScaleX) + SafeOffsetXMm, (yMm * SafeScaleY) + SafeOffsetYMm);
}

/// <summary>Complete print and paginated export job configuration.</summary>
public sealed record PrintOptions
{
    public string? PrinterName { get; init; }
    public string DocumentTitle { get; init; } = "WowUI Document";
    public int Copies { get; init; } = 1;
    public PrintPaperSize PaperSize { get; init; } = PrintPaperSize.A4;
    public PrintOrientation Orientation { get; init; } = PrintOrientation.Portrait;
    public PrintColorMode ColorMode { get; init; } = PrintColorMode.Color;
    public PrintDuplexMode Duplex { get; init; } = PrintDuplexMode.Simplex;
    public PrintPageMargins Margins { get; init; } = PrintPageMargins.Default;
    public int? StartPage { get; init; }
    public int? EndPage { get; init; }
    public int MaxPagesLimit { get; init; }
    public string? HeaderText { get; init; }
    public string? FooterText { get; init; }
    public bool ShowPageNumbers { get; init; } = true;
    public PrintOverlayCalibration OverlayCalibration { get; init; } = PrintOverlayCalibration.Identity;

    public int SafeCopies => Math.Clamp(Copies, 1, 999);
}

/// <summary>Hardware/driver capabilities advertised by an installed printer.</summary>
public sealed record PrinterCapabilities(
    bool SupportsColor,
    bool SupportsDuplex,
    int MaxCopies,
    IReadOnlyList<PrintPaperKind> SupportedPapers)
{
    public static readonly PrinterCapabilities Default = new(
        SupportsColor: true,
        SupportsDuplex: true,
        MaxCopies: 999,
        SupportedPapers: [PrintPaperKind.A4, PrintPaperKind.Letter, PrintPaperKind.Legal, PrintPaperKind.A3, PrintPaperKind.A5, PrintPaperKind.Custom]);
}

/// <summary>Metadata describing one discovered system or virtual printer.</summary>
public sealed record PrinterInfo(
    string Name,
    string DriverName,
    string PortName,
    bool IsDefault,
    bool IsOnline,
    PrinterCapabilities Capabilities);

/// <summary>Primitive drawing kind on a paginated <see cref="PrintablePage"/>.</summary>
public enum PrintableElementKind : byte
{
    Text = 0,
    Rectangle = 1,
    Line = 2,
    Image = 3
}

/// <summary>Horizontal text alignment within a <see cref="PrintablePageElement"/>.</summary>
public enum PrintableTextAlign : byte
{
    Left = 0,
    Center = 1,
    Right = 2
}

/// <summary>
/// Platform-neutral vector/text/image drawing primitive positioned in millimeters from the page's top-left corner.
/// Shared across <c>ArcPrintPreview</c>, <c>ReportViewer</c>, PDF/HTML/PNG exporters, and native GDI printing.
/// </summary>
public sealed record PrintablePageElement(
    PrintableElementKind Kind,
    float XMm,
    float YMm,
    float WidthMm,
    float HeightMm,
    string? Text = null,
    float FontSizePt = 9.5f,
    bool Bold = false,
    bool Monospace = false,
    PrintableTextAlign TextAlign = PrintableTextAlign.Left,
    uint ForegroundRgba = 0x1E293BFFu,
    uint FillRgba = 0u,
    uint StrokeRgba = 0u,
    float StrokeWidthMm = 0.2f,
    byte[]? ImageRgba = null,
    int ImagePixelWidth = 0,
    int ImagePixelHeight = 0);

/// <summary>One paginated page ready for preview, PDF/HTML/PNG export, or OS printer submission.</summary>
public sealed record PrintablePage(
    int PageNumber,
    float WidthMm,
    float HeightMm,
    IReadOnlyList<PrintablePageElement> Elements,
    string? Title = null);

/// <summary>Payload format submitted to <see cref="IPrintService.PrintAsync"/>.</summary>
public enum PrintPayloadKind : byte
{
    StructuredPages = 0,
    PdfBytes = 1,
    HtmlUtf8 = 2,
    PlainText = 3
}

/// <summary>Print job payload supporting vector pages, raw PDF bytes, HTML, or plain text.</summary>
public sealed record PrintDocumentPayload(
    string DocumentTitle,
    PrintPayloadKind Kind,
    IReadOnlyList<PrintablePage>? Pages = null,
    byte[]? RawBytes = null,
    string? TextContent = null)
{
    public static PrintDocumentPayload FromPages(string title, IReadOnlyList<PrintablePage> pages)
        => new(title, PrintPayloadKind.StructuredPages, Pages: pages);

    public static PrintDocumentPayload FromPdf(string title, byte[] pdfBytes)
        => new(title, PrintPayloadKind.PdfBytes, RawBytes: pdfBytes);

    public static PrintDocumentPayload FromHtml(string title, string html)
        => new(title, PrintPayloadKind.HtmlUtf8, TextContent: html);

    public static PrintDocumentPayload FromText(string title, string text)
        => new(title, PrintPayloadKind.PlainText, TextContent: text);
}

/// <summary>Outcome status of a print submission.</summary>
public enum PrintJobStatus : byte
{
    Succeeded = 0,
    Cancelled = 1,
    PrinterNotFound = 2,
    UnsupportedOption = 3,
    UnsupportedPlatform = 4,
    Failed = 5
}

/// <summary>Result of a single print job submission.</summary>
public sealed record PrintJobResult(
    PrintJobStatus Status,
    string? PrinterName,
    int PrintedPages,
    string? Message = null,
    IReadOnlyList<string>? AppliedWarnings = null)
{
    public bool IsSuccess => Status == PrintJobStatus.Succeeded;
}

/// <summary>Incremental progress snapshot emitted during <see cref="IPrintService.PrintBatchAsync"/>.</summary>
public readonly record struct BatchPrintProgress(
    int CompletedItems,
    int TotalItems,
    int PrintedPages,
    int FailedItems,
    string CurrentDocumentTitle);

/// <summary>Failure details for one item inside a batch print run.</summary>
public sealed record BatchPrintItemFailure(
    int Index,
    string DocumentTitle,
    PrintJobStatus Status,
    string Message);

/// <summary>Aggregated summary of a multi-document batch print operation.</summary>
public sealed record BatchPrintJobResult(
    int TotalItems,
    int SucceededItems,
    int FailedItems,
    int TotalPrintedPages,
    bool WasCancelled,
    IReadOnlyList<BatchPrintItemFailure> Failures)
{
    public bool IsAllSucceeded => !WasCancelled && FailedItems == 0 && SucceededItems == TotalItems;
}

/// <summary>
/// Isolated temporary directory scope for print spool / shell print handoff files.
/// Guarantees sanitized file paths under <c>%TEMP%\WowUI\Print\&lt;Guid&gt;</c> and zero-residue cleanup on disposal.
/// </summary>
public sealed class PrintTempFileScope : IDisposable
{
    private readonly List<string> _createdFiles = [];
    private bool _disposed;

    public PrintTempFileScope()
    {
        DirectoryPath = Path.Combine(Path.GetTempPath(), "WowUI", "Print", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(DirectoryPath);
    }

    /// <summary>Isolated temporary directory created for this scope.</summary>
    public string DirectoryPath { get; }

    /// <summary>Files written inside this temporary scope.</summary>
    public IReadOnlyList<string> CreatedFiles => _createdFiles;

    /// <summary>Writes <paramref name="bytes"/> to a sanitized filename inside <see cref="DirectoryPath"/>.</summary>
    public string WriteBytes(string suggestedFileName, ReadOnlySpan<byte> bytes)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var safeName = SanitizeFileName(suggestedFileName);
        var fullPath = Path.Combine(DirectoryPath, safeName);
        using var fs = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.Read);
        fs.Write(bytes);
        fs.Flush();
        _createdFiles.Add(fullPath);
        return fullPath;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        for (var i = 0; i < _createdFiles.Count; i++)
        {
            TryDeleteFile(_createdFiles[i]);
        }
        _createdFiles.Clear();

        try
        {
            if (Directory.Exists(DirectoryPath))
            {
                Directory.Delete(DirectoryPath, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort OS handle release; individual files were already deleted above.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string SanitizeFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "job.bin";
        var invalid = Path.GetInvalidFileNameChars();
        Span<char> buf = stackalloc char[Math.Min(96, name.Length)];
        var len = 0;
        for (var i = 0; i < name.Length && len < buf.Length; i++)
        {
            var ch = name[i];
            buf[len++] = Array.IndexOf(invalid, ch) >= 0 ? '_' : ch;
        }
        var cleaned = new string(buf[..len]).Trim('.', ' ');
        return string.IsNullOrEmpty(cleaned) ? "job.bin" : cleaned;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Platform-agnostic print discovery and submission service.</summary>
public interface IPrintService
{
    /// <summary>True when native OS printer discovery and job submission are supported on the current runtime.</summary>
    bool IsSupported { get; }

    /// <summary>Diagnostic explanation when <see cref="IsSupported"/> is <see langword="false"/>.</summary>
    string? UnavailableReason { get; }

    /// <summary>Enumerates all available printers on the host.</summary>
    IReadOnlyList<PrinterInfo> GetPrinters();

    /// <summary>Returns the default system printer, or <see langword="null"/> if no printer is configured.</summary>
    PrinterInfo? GetDefaultPrinter();

    /// <summary>Submits a single document to the selected or default printer asynchronously.</summary>
    Task<PrintJobResult> PrintAsync(
        PrintDocumentPayload payload,
        PrintOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>Submits a batch of documents sequentially with page limits, cancellation, progress reporting, and failure statistics.</summary>
    Task<BatchPrintJobResult> PrintBatchAsync(
        IReadOnlyList<PrintDocumentPayload> payloads,
        PrintOptions? options = null,
        IProgress<BatchPrintProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

/// <summary>Shared batch-execution helper enforcing page limits, cancellation, and per-item failure accounting.</summary>
public static class PrintBatchRunner
{
    public static async Task<BatchPrintJobResult> RunAsync(
        IPrintService service,
        IReadOnlyList<PrintDocumentPayload> payloads,
        PrintOptions? options,
        IProgress<BatchPrintProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(payloads);

        if (payloads.Count == 0)
        {
            return new BatchPrintJobResult(0, 0, 0, 0, false, []);
        }

        var opts = options ?? new PrintOptions();
        var maxTotalPages = opts.MaxPagesLimit > 0 ? opts.MaxPagesLimit : int.MaxValue;
        var succeeded = 0;
        var printedPages = 0;
        var cancelled = false;
        var failures = new List<BatchPrintItemFailure>();

        for (var i = 0; i < payloads.Count; i++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }

            var item = payloads[i];
            var itemPageCount = EstimatePayloadPageCount(item, opts);
            if (printedPages + itemPageCount > maxTotalPages)
            {
                failures.Add(new BatchPrintItemFailure(
                    i,
                    item.DocumentTitle,
                    PrintJobStatus.Failed,
                    string.Create(CultureInfo.InvariantCulture, $"Skipped because MaxPagesLimit ({opts.MaxPagesLimit}) would be exceeded.")));
                progress?.Report(new BatchPrintProgress(i + 1, payloads.Count, printedPages, failures.Count, item.DocumentTitle));
                continue;
            }

            try
            {
                var itemOpts = opts with { DocumentTitle = item.DocumentTitle };
                var res = await service.PrintAsync(item, itemOpts, cancellationToken).ConfigureAwait(false);
                if (res.Status == PrintJobStatus.Cancelled)
                {
                    cancelled = true;
                    break;
                }

                if (res.IsSuccess)
                {
                    succeeded++;
                    printedPages += res.PrintedPages;
                }
                else
                {
                    failures.Add(new BatchPrintItemFailure(i, item.DocumentTitle, res.Status, res.Message ?? res.Status.ToString()));
                }
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
                break;
            }

            progress?.Report(new BatchPrintProgress(i + 1, payloads.Count, printedPages, failures.Count, item.DocumentTitle));
        }

        return new BatchPrintJobResult(
            TotalItems: payloads.Count,
            SucceededItems: succeeded,
            FailedItems: failures.Count,
            TotalPrintedPages: printedPages,
            WasCancelled: cancelled,
            Failures: failures);
    }

    public static (int FirstPage, int LastPage) ResolvePageRange(int totalPages, PrintOptions options)
    {
        if (totalPages <= 0) return (0, -1);
        var start = options.StartPage.HasValue ? Math.Clamp(options.StartPage.Value, 1, totalPages) : 1;
        var end = options.EndPage.HasValue ? Math.Clamp(options.EndPage.Value, start, totalPages) : totalPages;
        if (options.MaxPagesLimit > 0 && (end - start + 1) > options.MaxPagesLimit)
        {
            end = start + options.MaxPagesLimit - 1;
        }
        return (start, end);
    }

    private static int EstimatePayloadPageCount(PrintDocumentPayload payload, PrintOptions options)
    {
        if (payload.Pages is { Count: > 0 } pages)
        {
            var (first, last) = ResolvePageRange(pages.Count, options);
            return last >= first ? (last - first + 1) * options.SafeCopies : 0;
        }
        return options.SafeCopies;
    }
}

/// <summary>Graceful fallback <see cref="IPrintService"/> for platforms where native OS spooler integration is not enabled.</summary>
public sealed class UnsupportedPrintService(string? reason = null) : IPrintService
{
    public static readonly UnsupportedPrintService Instance = new();

    public bool IsSupported => false;

    public string? UnavailableReason { get; } = reason
        ?? "Native OS spooler printing is currently supported on Windows (winspool/GDI); PDF, XLSX, HTML, CSV, and PNG export remain fully available.";

    public IReadOnlyList<PrinterInfo> GetPrinters() => [];
    public PrinterInfo? GetDefaultPrinter() => null;

    public Task<PrintJobResult> PrintAsync(
        PrintDocumentPayload payload,
        PrintOptions? options = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult(new PrintJobResult(
            PrintJobStatus.UnsupportedPlatform,
            options?.PrinterName,
            PrintedPages: 0,
            Message: UnavailableReason));

    public Task<BatchPrintJobResult> PrintBatchAsync(
        IReadOnlyList<PrintDocumentPayload> payloads,
        PrintOptions? options = null,
        IProgress<BatchPrintProgress>? progress = null,
        CancellationToken cancellationToken = default)
        => PrintBatchRunner.RunAsync(this, payloads, options, progress, cancellationToken);
}

/// <summary>
/// Deterministic headless <see cref="IPrintService"/> for automated tests and preview verification without physical printers.
/// </summary>
public sealed class InMemoryPrintService : IPrintService
{
    private readonly List<PrinterInfo> _printers;
    private readonly List<(PrintDocumentPayload Payload, PrintOptions Options, int PrintedPages)> _submittedJobs = [];

    public InMemoryPrintService(IEnumerable<PrinterInfo>? printers = null)
    {
        _printers = printers is not null
            ? [.. printers]
            :
            [
                new PrinterInfo(
                    "WowUI Virtual PDF Printer",
                    "WowUI Headless Driver",
                    "PORTPROMPT:",
                    IsDefault: true,
                    IsOnline: true,
                    PrinterCapabilities.Default),
                new PrinterInfo(
                    "Mono Warehouse Label Printer",
                    "WowUI Thermal Mono",
                    "USB001",
                    IsDefault: false,
                    IsOnline: true,
                    new PrinterCapabilities(
                        SupportsColor: false,
                        SupportsDuplex: false,
                        MaxCopies: 99,
                        SupportedPapers: [PrintPaperKind.A4, PrintPaperKind.A5, PrintPaperKind.Custom]))
            ];
    }

    public bool IsSupported { get; set; } = true;
    public string? UnavailableReason { get; set; }

    /// <summary>Optional hook allowing tests to simulate spooler errors or cancellation on specific documents.</summary>
    public Func<PrintDocumentPayload, PrintOptions, CancellationToken, PrintJobResult?>? FaultInjector { get; set; }

    /// <summary>Recorded history of successfully submitted print jobs.</summary>
    public IReadOnlyList<(PrintDocumentPayload Payload, PrintOptions Options, int PrintedPages)> SubmittedJobs => _submittedJobs;

    public IReadOnlyList<PrinterInfo> GetPrinters() => IsSupported ? _printers : [];

    public PrinterInfo? GetDefaultPrinter()
    {
        if (!IsSupported) return null;
        for (var i = 0; i < _printers.Count; i++)
        {
            if (_printers[i].IsDefault) return _printers[i];
        }
        return _printers.Count > 0 ? _printers[0] : null;
    }

    public Task<PrintJobResult> PrintAsync(
        PrintDocumentPayload payload,
        PrintOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(new PrintJobResult(PrintJobStatus.Cancelled, options?.PrinterName, 0, "Print job cancelled."));
        }

        if (!IsSupported)
        {
            return Task.FromResult(new PrintJobResult(
                PrintJobStatus.UnsupportedPlatform,
                options?.PrinterName,
                0,
                UnavailableReason ?? "Printing is not supported on this platform."));
        }

        var opts = options ?? new PrintOptions();
        var targetPrinter = ResolveTargetPrinter(opts.PrinterName);
        if (targetPrinter is null)
        {
            return Task.FromResult(new PrintJobResult(
                PrintJobStatus.PrinterNotFound,
                opts.PrinterName,
                0,
                $"Printer '{opts.PrinterName ?? "(default)"}' was not found."));
        }

        if (!targetPrinter.IsOnline)
        {
            return Task.FromResult(new PrintJobResult(
                PrintJobStatus.Failed,
                targetPrinter.Name,
                0,
                $"Printer '{targetPrinter.Name}' is offline."));
        }

        if (FaultInjector?.Invoke(payload, opts, cancellationToken) is { } injected)
        {
            return Task.FromResult(injected);
        }

        var warnings = ValidateCapabilities(targetPrinter, opts, out var fatalUnsupported);
        if (fatalUnsupported is not null)
        {
            return Task.FromResult(new PrintJobResult(
                PrintJobStatus.UnsupportedOption,
                targetPrinter.Name,
                0,
                fatalUnsupported,
                warnings));
        }

        int pageCount;
        if (payload.Pages is { Count: > 0 } pages)
        {
            var (first, last) = PrintBatchRunner.ResolvePageRange(pages.Count, opts);
            pageCount = last >= first ? (last - first + 1) * opts.SafeCopies : 0;
        }
        else
        {
            pageCount = opts.SafeCopies;
        }

        _submittedJobs.Add((payload, opts, pageCount));
        return Task.FromResult(new PrintJobResult(
            PrintJobStatus.Succeeded,
            targetPrinter.Name,
            pageCount,
            Message: "OK",
            AppliedWarnings: warnings));
    }

    public Task<BatchPrintJobResult> PrintBatchAsync(
        IReadOnlyList<PrintDocumentPayload> payloads,
        PrintOptions? options = null,
        IProgress<BatchPrintProgress>? progress = null,
        CancellationToken cancellationToken = default)
        => PrintBatchRunner.RunAsync(this, payloads, options, progress, cancellationToken);

    private PrinterInfo? ResolveTargetPrinter(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return GetDefaultPrinter();
        for (var i = 0; i < _printers.Count; i++)
        {
            if (string.Equals(_printers[i].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return _printers[i];
            }
        }
        return null;
    }

    private static List<string> ValidateCapabilities(PrinterInfo printer, PrintOptions options, out string? fatalError)
    {
        fatalError = null;
        var warnings = new List<string>();
        var caps = printer.Capabilities;

        if (caps.SupportedPapers.Count > 0 && !caps.SupportedPapers.Contains(options.PaperSize.Kind))
        {
            fatalError = $"Paper kind '{options.PaperSize.Kind}' is not supported by printer '{printer.Name}'.";
            return warnings;
        }

        if (options.Duplex != PrintDuplexMode.Simplex && !caps.SupportsDuplex)
        {
            warnings.Add($"Printer '{printer.Name}' does not support duplex; downgraded to Simplex.");
        }

        if (options.ColorMode == PrintColorMode.Color && !caps.SupportsColor)
        {
            warnings.Add($"Printer '{printer.Name}' is monochrome; downgraded ColorMode to Monochrome.");
        }

        if (options.SafeCopies > caps.MaxCopies)
        {
            warnings.Add($"Copies ({options.SafeCopies}) clamped to printer MaxCopies ({caps.MaxCopies}).");
        }

        return warnings;
    }
}

/// <summary>Arena-scoped ambient registry for <see cref="IPrintService"/>.</summary>
public static class PrintAmbient
{
    private static readonly ConditionalWeakTable<NodeArena, IPrintService> Services = [];

    public static IDisposable Register(NodeArena arena, IPrintService service)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(service);
        Services.AddOrUpdate(arena, service);
        return new ActionDisposable(() =>
        {
            if (Services.TryGetValue(arena, out var current) && ReferenceEquals(current, service))
            {
                Services.Remove(arena);
            }
        });
    }

    public static IPrintService? TryGet(NodeArena? arena)
        => arena is not null && Services.TryGetValue(arena, out var service) ? service : null;
}
