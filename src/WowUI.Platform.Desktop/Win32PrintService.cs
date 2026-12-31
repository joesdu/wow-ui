using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop;

/// <summary>
/// Pure Native-AOT Windows print service invoking <c>winspool.drv</c>, <c>gdi32.dll</c>, and <c>shell32.dll</c>
/// through <c>[LibraryImport]</c> (zero third-party packages, zero <c>[DllImport]</c>, zero reflection).
/// Supports enumerating installed local &amp; network printers, reading default printer &amp; <c>DEVMODEW</c> capabilities,
/// calibrated vector/text GDI page printing (including pre-printed form X/Y offset &amp; scale), and isolated temporary-file
/// shell <c>printto</c> handoff for raw PDF/HTML payloads.
/// </summary>
public sealed unsafe partial class Win32PrintService : IPrintService
{
    private const uint PrinterEnumLocal = 0x00000002u;
    private const uint PrinterEnumConnections = 0x00000004u;
    private const uint PrinterStatusOffline = 0x00000080u;
    private const uint PrinterAttributeWorkOffline = 0x00000400u;

    private const uint DmOrientation = 0x00000001u;
    private const uint DmPaperSize = 0x00000002u;
    private const uint DmPaperLength = 0x00000004u;
    private const uint DmPaperWidth = 0x00000008u;
    private const uint DmCopies = 0x00000100u;
    private const uint DmColor = 0x00000800u;
    private const uint DmDuplex = 0x00001000u;

    private const short DmOrientPortrait = 1;
    private const short DmOrientLandscape = 2;
    private const short DmPaperLetter = 1;
    private const short DmPaperLegal = 5;
    private const short DmPaperA3 = 8;
    private const short DmPaperA4 = 9;
    private const short DmPaperA5 = 11;
    private const short DmPaperUser = 256;

    private const short DmColorMonochrome = 1;
    private const short DmColorColor = 2;
    private const short DmDupSimplex = 1;
    private const short DmDupVertical = 2;
    private const short DmDupHorizontal = 3;

    private const int LogPixelsXIndex = 88;
    private const int LogPixelsYIndex = 90;
    private const int PhysicalOffsetXIndex = 112;
    private const int PhysicalOffsetYIndex = 113;
    private const int TransparentBkMode = 1;
    private const int NullBrushStock = 5;
    private const int PsSolid = 0;
    private const uint TaLeft = 0u;
    private const uint TaRight = 2u;
    private const uint TaCenter = 6u;

    public bool IsSupported => OperatingSystem.IsWindows();

    public string? UnavailableReason => OperatingSystem.IsWindows()
        ? null
        : UnsupportedPrintService.Instance.UnavailableReason;

    public IReadOnlyList<PrinterInfo> GetPrinters()
    {
        if (!OperatingSystem.IsWindows()) return [];
        return EnumerateWindowsPrinters();
    }

    public PrinterInfo? GetDefaultPrinter()
    {
        if (!OperatingSystem.IsWindows()) return null;
        var printers = EnumerateWindowsPrinters();
        for (var i = 0; i < printers.Count; i++)
        {
            if (printers[i].IsDefault) return printers[i];
        }
        return printers.Count > 0 ? printers[0] : null;
    }

    public Task<PrintJobResult> PrintAsync(
        PrintDocumentPayload payload,
        PrintOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (!OperatingSystem.IsWindows())
        {
            return UnsupportedPrintService.Instance.PrintAsync(payload, options, cancellationToken);
        }

        return Task.Run(
            () => OperatingSystem.IsWindows()
                ? PrintOnBackgroundThread(payload, options ?? new PrintOptions(), cancellationToken)
                : new PrintJobResult(PrintJobStatus.UnsupportedPlatform, options?.PrinterName, 0, UnsupportedPrintService.Instance.UnavailableReason),
            cancellationToken);
    }

    public Task<BatchPrintJobResult> PrintBatchAsync(
        IReadOnlyList<PrintDocumentPayload> payloads,
        PrintOptions? options = null,
        IProgress<BatchPrintProgress>? progress = null,
        CancellationToken cancellationToken = default)
        => PrintBatchRunner.RunAsync(this, payloads, options, progress, cancellationToken);

    /// <summary>Builds a populated Win32 <c>DEVMODEW</c> structure from <paramref name="options"/> (exposed internally for deterministic unit testing).</summary>
    internal static DevModeW BuildDevMode(PrintOptions options, string deviceName)
    {
        var dm = default(DevModeW);
        WriteFixedChars(dm.DeviceName, 32, deviceName);
        dm.SpecVersion = 0x0401;
        dm.Size = (ushort)sizeof(DevModeW);
        dm.Orientation = options.Orientation == PrintOrientation.Landscape ? DmOrientLandscape : DmOrientPortrait;
        dm.Copies = (short)Math.Clamp(options.SafeCopies, 1, 999);
        dm.Color = options.ColorMode == PrintColorMode.Monochrome ? DmColorMonochrome : DmColorColor;
        dm.Duplex = options.Duplex switch
        {
            PrintDuplexMode.DuplexLongEdge => DmDupVertical,
            PrintDuplexMode.DuplexShortEdge => DmDupHorizontal,
            _ => DmDupSimplex
        };

        dm.Fields = DmOrientation | DmPaperSize | DmCopies | DmColor | DmDuplex;
        switch (options.PaperSize.Kind)
        {
            case PrintPaperKind.Letter:
                dm.PaperSize = DmPaperLetter;
                break;
            case PrintPaperKind.Legal:
                dm.PaperSize = DmPaperLegal;
                break;
            case PrintPaperKind.A3:
                dm.PaperSize = DmPaperA3;
                break;
            case PrintPaperKind.A5:
                dm.PaperSize = DmPaperA5;
                break;
            case PrintPaperKind.Custom:
                dm.PaperSize = DmPaperUser;
                dm.PaperWidth = (short)Math.Clamp((int)MathF.Round(options.PaperSize.WidthMm * 10f), 250, 30000);
                dm.PaperLength = (short)Math.Clamp((int)MathF.Round(options.PaperSize.HeightMm * 10f), 250, 30000);
                dm.Fields |= DmPaperWidth | DmPaperLength;
                break;
            default:
                dm.PaperSize = DmPaperA4;
                break;
        }

        return dm;
    }

    [SupportedOSPlatform("windows")]
    private static List<PrinterInfo> EnumerateWindowsPrinters()
    {
        var defaultName = QueryDefaultPrinterName();
        var flags = PrinterEnumLocal | PrinterEnumConnections;
        uint needed = 0;
        uint returned = 0;
        _ = EnumPrintersW(flags, null, 2, null, 0, &needed, &returned);
        if (needed == 0)
        {
            return [];
        }

        var buffer = (byte*)NativeMemory.Alloc(needed);
        try
        {
            if (!EnumPrintersW(flags, null, 2, buffer, needed, &needed, &returned) || returned == 0)
            {
                return [];
            }

            var list = new List<PrinterInfo>((int)returned);
            var entries = (PrinterInfo2W*)buffer;
            for (uint i = 0; i < returned; i++)
            {
                ref readonly var entry = ref entries[i];
                var name = entry.PrinterName != null ? new string(entry.PrinterName) : string.Empty;
                if (string.IsNullOrWhiteSpace(name)) continue;

                var driver = entry.DriverName != null ? new string(entry.DriverName) : string.Empty;
                var port = entry.PortName != null ? new string(entry.PortName) : string.Empty;
                var isDefault = !string.IsNullOrEmpty(defaultName)
                    && string.Equals(name, defaultName, StringComparison.OrdinalIgnoreCase);
                var isOffline = (entry.Status & PrinterStatusOffline) != 0
                    || (entry.Attributes & PrinterAttributeWorkOffline) != 0;

                var supportsColor = true;
                var supportsDuplex = true;
                if (entry.DevMode != null)
                {
                    if ((entry.DevMode->Fields & DmColor) != 0)
                    {
                        supportsColor = entry.DevMode->Color == DmColorColor;
                    }
                    supportsDuplex = (entry.DevMode->Fields & DmDuplex) != 0;
                }

                list.Add(new PrinterInfo(
                    Name: name,
                    DriverName: driver,
                    PortName: port,
                    IsDefault: isDefault,
                    IsOnline: !isOffline,
                    Capabilities: new PrinterCapabilities(
                        SupportsColor: supportsColor,
                        SupportsDuplex: supportsDuplex,
                        MaxCopies: 999,
                        SupportedPapers: PrinterCapabilities.Default.SupportedPapers)));
            }
            return list;
        }
        finally
        {
            NativeMemory.Free(buffer);
        }
    }

    [SupportedOSPlatform("windows")]
    private static string? QueryDefaultPrinterName()
    {
        uint len = 0;
        _ = GetDefaultPrinterW(null, &len);
        if (len == 0) return null;

        var chars = stackalloc char[(int)Math.Min(len + 1, 512)];
        uint cap = Math.Min(len + 1, 512);
        return GetDefaultPrinterW(chars, &cap) && cap > 0
            ? new string(chars).TrimEnd('\0')
            : null;
    }

    [SupportedOSPlatform("windows")]
    private static PrintJobResult PrintOnBackgroundThread(
        PrintDocumentPayload payload,
        PrintOptions options,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new PrintJobResult(PrintJobStatus.Cancelled, options.PrinterName, 0, "Cancelled before spooling.");
        }

        var printers = EnumerateWindowsPrinters();
        PrinterInfo? target = null;
        if (string.IsNullOrWhiteSpace(options.PrinterName))
        {
            for (var i = 0; i < printers.Count; i++)
            {
                if (printers[i].IsDefault) { target = printers[i]; break; }
            }
            target ??= printers.Count > 0 ? printers[0] : null;
        }
        else
        {
            for (var i = 0; i < printers.Count; i++)
            {
                if (string.Equals(printers[i].Name, options.PrinterName, StringComparison.OrdinalIgnoreCase))
                {
                    target = printers[i];
                    break;
                }
            }
        }

        if (target is null)
        {
            return new PrintJobResult(
                PrintJobStatus.PrinterNotFound,
                options.PrinterName,
                0,
                $"Printer '{options.PrinterName ?? "(default)"}' was not found.");
        }

        var warnings = new List<string>();
        if (options.Duplex != PrintDuplexMode.Simplex && !target.Capabilities.SupportsDuplex)
        {
            warnings.Add($"Printer '{target.Name}' does not report duplex capability; continuing with driver default.");
        }

        if (payload.Kind is PrintPayloadKind.PdfBytes or PrintPayloadKind.HtmlUtf8)
        {
            return PrintViaIsolatedShellHandoff(payload, target.Name, options, warnings);
        }

        var pages = payload.Pages;
        if (pages is null || pages.Count == 0)
        {
            var fallbackPage = BuildPlainTextSinglePage(payload.TextContent ?? string.Empty, options);
            pages = [fallbackPage];
        }

        return PrintStructuredPagesViaGdi(pages, target.Name, options, warnings, cancellationToken);
    }

    [SupportedOSPlatform("windows")]
    private static PrintJobResult PrintViaIsolatedShellHandoff(
        PrintDocumentPayload payload,
        string printerName,
        PrintOptions options,
        List<string> warnings)
    {
        using var tempScope = new PrintTempFileScope();
        var ext = payload.Kind == PrintPayloadKind.PdfBytes ? ".pdf" : ".html";
        var bytes = payload.Kind == PrintPayloadKind.PdfBytes
            ? (payload.RawBytes ?? [])
            : Encoding.UTF8.GetBytes(payload.TextContent ?? string.Empty);

        var filePath = tempScope.WriteBytes($"{options.DocumentTitle}{ext}", bytes);
        var quotedPrinter = $"\"{printerName}\"";

        fixed (char* pVerb = "printto")
        fixed (char* pFile = filePath)
        fixed (char* pParams = quotedPrinter)
        {
            var sei = new ShellExecuteInfoW
            {
                Size = (uint)sizeof(ShellExecuteInfoW),
                Mask = 0x00000040u | 0x00000400u, // SEE_MASK_NOCLOSEPROCESS | SEE_MASK_FLAG_NO_UI
                Verb = pVerb,
                File = pFile,
                Parameters = pParams,
                Show = 0
            };

            if (!ShellExecuteExW(&sei))
            {
                return new PrintJobResult(
                    PrintJobStatus.Failed,
                    printerName,
                    0,
                    $"Windows shell printto association is not registered for '{ext}'.",
                    warnings);
            }

            if (sei.Process != 0)
            {
                _ = WaitForSingleObject(sei.Process, 15_000u);
                _ = CloseHandle(sei.Process);
            }
        }

        return new PrintJobResult(PrintJobStatus.Succeeded, printerName, options.SafeCopies, "Spool handoff completed.", warnings);
    }

    [SupportedOSPlatform("windows")]
    private static PrintJobResult PrintStructuredPagesViaGdi(
        IReadOnlyList<PrintablePage> pages,
        string printerName,
        PrintOptions options,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        var (firstPage, lastPage) = PrintBatchRunner.ResolvePageRange(pages.Count, options);
        if (lastPage < firstPage)
        {
            return new PrintJobResult(PrintJobStatus.Succeeded, printerName, 0, "Empty page range.", warnings);
        }

        var devMode = BuildDevMode(options, printerName);
        nint hdc;
        fixed (char* pDriver = "WINSPOOL")
        fixed (char* pDevice = printerName)
        {
            hdc = CreateDCW(pDriver, pDevice, null, &devMode);
        }

        if (hdc == 0)
        {
            return new PrintJobResult(PrintJobStatus.Failed, printerName, 0, $"CreateDCW failed for printer '{printerName}'.", warnings);
        }

        try
        {
            var dpiX = Math.Max(72, GetDeviceCaps(hdc, LogPixelsXIndex));
            var dpiY = Math.Max(72, GetDeviceCaps(hdc, LogPixelsYIndex));
            var physOffX = GetDeviceCaps(hdc, PhysicalOffsetXIndex);
            var physOffY = GetDeviceCaps(hdc, PhysicalOffsetYIndex);
            var mmToPxX = dpiX / 25.4f;
            var mmToPxY = dpiY / 25.4f;

            int jobId;
            fixed (char* pDocName = options.DocumentTitle)
            {
                var docInfo = new DocInfoW
                {
                    Size = sizeof(DocInfoW),
                    DocName = pDocName
                };
                jobId = StartDocW(hdc, &docInfo);
            }

            if (jobId <= 0)
            {
                return new PrintJobResult(PrintJobStatus.Failed, printerName, 0, "StartDocW failed.", warnings);
            }

            var printed = 0;
            var calibration = options.OverlayCalibration ?? PrintOverlayCalibration.Identity;
            _ = SetBkMode(hdc, TransparentBkMode);
            var nullBrush = GetStockObject(NullBrushStock);

            for (var p = firstPage; p <= lastPage; p++)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    _ = AbortDoc(hdc);
                    return new PrintJobResult(PrintJobStatus.Cancelled, printerName, printed, "Cancelled during page spooling.", warnings);
                }

                if (StartPage(hdc) <= 0)
                {
                    _ = AbortDoc(hdc);
                    return new PrintJobResult(PrintJobStatus.Failed, printerName, printed, $"StartPage failed on page {p}.", warnings);
                }

                var page = pages[p - 1];
                for (var i = 0; i < page.Elements.Count; i++)
                {
                    var el = page.Elements[i];
                    var (calX, calY) = calibration.TransformPoint(el.XMm, el.YMm);
                    var calW = el.WidthMm * calibration.SafeScaleX;
                    var calH = el.HeightMm * calibration.SafeScaleY;

                    var px = (int)MathF.Round(calX * mmToPxX) - physOffX;
                    var py = (int)MathF.Round(calY * mmToPxY) - physOffY;
                    var pw = Math.Max(1, (int)MathF.Round(calW * mmToPxX));
                    var ph = Math.Max(1, (int)MathF.Round(calH * mmToPxY));

                    switch (el.Kind)
                    {
                        case PrintableElementKind.Rectangle:
                        {
                            var hasFill = (el.FillRgba & 0xFFu) > 0;
                            var hasStroke = (el.StrokeRgba & 0xFFu) > 0 && el.StrokeWidthMm > 0f;
                            if (!hasFill && !hasStroke) break;

                            var brush = hasFill ? CreateSolidBrush(ToColorRef(el.FillRgba, options.ColorMode)) : nullBrush;
                            var pen = hasStroke
                                ? CreatePen(
                                    PsSolid,
                                    Math.Max(1, (int)MathF.Round(el.StrokeWidthMm * mmToPxX)),
                                    ToColorRef(el.StrokeRgba, options.ColorMode))
                                : CreatePen(PsSolid, 1, ToColorRef(el.FillRgba, options.ColorMode));
                            var oldBrush = SelectObject(hdc, brush);
                            var oldPen = SelectObject(hdc, pen);
                            _ = Rectangle(hdc, px, py, px + pw, py + ph);
                            _ = SelectObject(hdc, oldBrush);
                            _ = SelectObject(hdc, oldPen);
                            _ = DeleteObject(pen);
                            if (brush != nullBrush) _ = DeleteObject(brush);
                            break;
                        }

                        case PrintableElementKind.Line:
                        {
                            var pen = CreatePen(
                                PsSolid,
                                Math.Max(1, (int)MathF.Round(el.StrokeWidthMm * mmToPxX)),
                                ToColorRef((el.StrokeRgba & 0xFFu) > 0 ? el.StrokeRgba : 0x64748BFFu, options.ColorMode));
                            var oldPen = SelectObject(hdc, pen);
                            var isHorizontal = calH <= MathF.Max(1.0f, el.StrokeWidthMm * 2.5f) && calW > calH * 2f;
                            var isVertical = calW <= MathF.Max(1.0f, el.StrokeWidthMm * 2.5f) && calH > calW * 2f;
                            var endX = isVertical ? px : (px + (int)MathF.Round(calW * mmToPxX));
                            var endY = isHorizontal ? py : (py + (int)MathF.Round(calH * mmToPxY));
                            _ = MoveToEx(hdc, px, py, null);
                            _ = LineTo(hdc, endX, endY);
                            _ = SelectObject(hdc, oldPen);
                            _ = DeleteObject(pen);
                            break;
                        }

                        case PrintableElementKind.Text when !string.IsNullOrEmpty(el.Text):
                        {
                            var fontHeight = -(int)MathF.Round((el.FontSizePt * calibration.SafeScaleY * dpiY) / 72f);
                            var weight = el.Bold ? 700 : 400;
                            nint font;
                            fixed (char* pFace = el.Monospace ? "Consolas" : "Segoe UI")
                            {
                                font = CreateFontW(fontHeight, 0, 0, 0, weight, 0, 0, 0, 1, 0, 0, 0, 0, pFace);
                            }

                            var oldFont = SelectObject(hdc, font);
                            _ = SetTextColor(hdc, ToColorRef(el.ForegroundRgba, options.ColorMode));
                            var align = el.TextAlign switch
                            {
                                PrintableTextAlign.Center => TaCenter,
                                PrintableTextAlign.Right => TaRight,
                                _ => TaLeft
                            };
                            _ = SetTextAlign(hdc, align);
                            var tx = el.TextAlign switch
                            {
                                PrintableTextAlign.Center => px + (pw / 2),
                                PrintableTextAlign.Right => px + pw,
                                _ => px
                            };

                            fixed (char* pTxt = el.Text)
                            {
                                _ = TextOutW(hdc, tx, py, pTxt, el.Text.Length);
                            }

                            _ = SelectObject(hdc, oldFont);
                            _ = DeleteObject(font);
                            break;
                        }
                    }
                }

                _ = EndPage(hdc);
                printed++;
            }

            _ = EndDoc(hdc);
            return new PrintJobResult(PrintJobStatus.Succeeded, printerName, printed * options.SafeCopies, "OK", warnings);
        }
        finally
        {
            _ = DeleteDC(hdc);
        }
    }

    private static PrintablePage BuildPlainTextSinglePage(string text, PrintOptions options)
    {
        var (wMm, hMm) = options.PaperSize.GetEffectiveSizeMm(options.Orientation);
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var elements = new List<PrintablePageElement>(lines.Length);
        var y = options.Margins.TopMm;
        for (var i = 0; i < lines.Length && y < hMm - options.Margins.BottomMm; i++)
        {
            elements.Add(new PrintablePageElement(
                PrintableElementKind.Text,
                options.Margins.LeftMm,
                y,
                wMm - options.Margins.LeftMm - options.Margins.RightMm,
                5f,
                lines[i],
                FontSizePt: 10f,
                Monospace: true));
            y += 5f;
        }
        return new PrintablePage(1, wMm, hMm, elements, options.DocumentTitle);
    }

    private static uint ToColorRef(uint rgba, PrintColorMode mode)
    {
        var r = (byte)((rgba >> 24) & 0xFFu);
        var g = (byte)((rgba >> 16) & 0xFFu);
        var b = (byte)((rgba >> 8) & 0xFFu);
        if (mode == PrintColorMode.Monochrome)
        {
            var lum = (byte)Math.Clamp((int)((0.299f * r) + (0.587f * g) + (0.114f * b)), 0, 255);
            return lum | ((uint)lum << 8) | ((uint)lum << 16);
        }
        return r | ((uint)g << 8) | ((uint)b << 16);
    }

    private static void WriteFixedChars(char* dst, int capacity, string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            dst[0] = '\0';
            return;
        }
        var len = Math.Min(capacity - 1, value.Length);
        for (var i = 0; i < len; i++) dst[i] = value[i];
        dst[len] = '\0';
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DevModeW
    {
        public fixed char DeviceName[32];
        public ushort SpecVersion;
        public ushort DriverVersion;
        public ushort Size;
        public ushort DriverExtra;
        public uint Fields;
        public short Orientation;
        public short PaperSize;
        public short PaperLength;
        public short PaperWidth;
        public short Scale;
        public short Copies;
        public short DefaultSource;
        public short PrintQuality;
        public short Color;
        public short Duplex;
        public short YResolution;
        public short TTOption;
        public short Collate;
        public fixed char FormName[32];
        public ushort LogPixels;
        public uint BitsPerPel;
        public uint PelsWidth;
        public uint PelsHeight;
        public uint DisplayFlags;
        public uint DisplayFrequency;
        public uint IcmMethod;
        public uint IcmIntent;
        public uint MediaType;
        public uint DitherType;
        public uint Reserved1;
        public uint Reserved2;
        public uint PanningWidth;
        public uint PanningHeight;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PrinterInfo2W
    {
        public char* ServerName;
        public char* PrinterName;
        public char* ShareName;
        public char* PortName;
        public char* DriverName;
        public char* Comment;
        public char* Location;
        public DevModeW* DevMode;
        public char* SepFile;
        public char* PrintProcessor;
        public char* Datatype;
        public char* Parameters;
        public nint SecurityDescriptor;
        public uint Attributes;
        public uint Priority;
        public uint DefaultPriority;
        public uint StartTime;
        public uint UntilTime;
        public uint Status;
        public uint JobsCount;
        public uint AveragePpm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DocInfoW
    {
        public int Size;
        public char* DocName;
        public char* Output;
        public char* Datatype;
        public uint Type;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShellExecuteInfoW
    {
        public uint Size;
        public uint Mask;
        public nint Hwnd;
        public char* Verb;
        public char* File;
        public char* Parameters;
        public char* Directory;
        public int Show;
        public nint InstApp;
        public nint IdList;
        public char* Class;
        public nint KeyClass;
        public uint HotKey;
        public nint IconOrMonitor;
        public nint Process;
    }

    [LibraryImport("winspool.drv", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumPrintersW(
        uint flags,
        char* name,
        uint level,
        byte* printerEnum,
        uint cbBuf,
        uint* pcbNeeded,
        uint* pcReturned);

    [LibraryImport("winspool.drv", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetDefaultPrinterW(char* pszBuffer, uint* pcchBuffer);

    [LibraryImport("gdi32.dll", SetLastError = true)]
    private static partial nint CreateDCW(char* pwszDriver, char* pwszDevice, char* pszPort, DevModeW* pdm);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    private static partial int GetDeviceCaps(nint hdc, int index);

    [LibraryImport("gdi32.dll", SetLastError = true)]
    private static partial int StartDocW(nint hdc, DocInfoW* lpdi);

    [LibraryImport("gdi32.dll")]
    private static partial int EndDoc(nint hdc);

    [LibraryImport("gdi32.dll")]
    private static partial int AbortDoc(nint hdc);

    [LibraryImport("gdi32.dll")]
    private static partial int StartPage(nint hdc);

    [LibraryImport("gdi32.dll")]
    private static partial int EndPage(nint hdc);

    [LibraryImport("gdi32.dll")]
    private static partial int SetBkMode(nint hdc, int mode);

    [LibraryImport("gdi32.dll")]
    private static partial uint SetTextColor(nint hdc, uint color);

    [LibraryImport("gdi32.dll")]
    private static partial uint SetTextAlign(nint hdc, uint align);

    [LibraryImport("gdi32.dll")]
    private static partial nint GetStockObject(int i);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateSolidBrush(uint color);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreatePen(int iStyle, int cWidth, uint color);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateFontW(
        int cHeight,
        int cWidth,
        int cEscapement,
        int cOrientation,
        int cWeight,
        uint bItalic,
        uint bUnderline,
        uint bStrikeOut,
        uint iCharSet,
        uint iOutPrecision,
        uint iClipPrecision,
        uint iQuality,
        uint iPitchAndFamily,
        char* pszFaceName);

    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint hdc, nint h);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint ho);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Rectangle(nint hdc, int left, int top, int right, int bottom);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MoveToEx(nint hdc, int x, int y, void* lppt);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LineTo(nint hdc, int x, int y);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TextOutW(nint hdc, int x, int y, char* lpString, int c);

    [LibraryImport("shell32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShellExecuteExW(ShellExecuteInfoW* pExecInfo);

    [LibraryImport("kernel32.dll")]
    private static partial uint WaitForSingleObject(nint hHandle, uint dwMilliseconds);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint hObject);
}
