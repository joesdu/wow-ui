using System.Globalization;
using System.Text;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.Controls;

/// <summary>
/// Immutable 1D/2D barcode bit matrix produced by <see cref="BarcodeEncoder"/>, supporting
/// native GPU <see cref="VectorPath"/> generation, crisp standalone <c>SVG</c> export, and <c>PNG</c> raster export.
/// </summary>
public sealed class BarcodeEncodeResult
{
    private readonly bool[] _modules;

    private BarcodeEncodeResult(
        bool isValid,
        BarcodeSymbology symbology,
        string normalizedText,
        bool[] modules,
        int width,
        int height,
        bool is2D,
        BarcodeOrientation orientation,
        string? errorMessage)
    {
        IsValid = isValid;
        Symbology = symbology;
        NormalizedText = normalizedText;
        _modules = modules;
        ModuleWidth = width;
        ModuleHeight = height;
        Is2D = is2D;
        Orientation = orientation;
        ErrorMessage = errorMessage;
    }

    public bool IsValid { get; }
    public BarcodeSymbology Symbology { get; }
    public string NormalizedText { get; }
    public int ModuleWidth { get; }
    public int ModuleHeight { get; }
    public bool Is2D { get; }
    public BarcodeOrientation Orientation { get; }
    public string? ErrorMessage { get; }

    public static BarcodeEncodeResult Failure(BarcodeSymbology symbology, string? rawText, string error)
        => new(false, symbology, rawText ?? string.Empty, [], 0, 0, symbology is BarcodeSymbology.DataMatrix or BarcodeSymbology.QrCode, BarcodeOrientation.Horizontal, error);

    public static BarcodeEncodeResult Success(
        BarcodeSymbology symbology,
        string normalizedText,
        bool[] modules,
        int width,
        int height,
        bool is2D,
        BarcodeOrientation orientation)
        => new(true, symbology, normalizedText, modules, width, height, is2D, orientation, null);

    public bool GetModule(int x, int y)
        => IsValid && (uint)x < (uint)ModuleWidth && (uint)y < (uint)ModuleHeight && _modules[(y * ModuleWidth) + x];

    /// <summary>Builds a run-length-merged GPU <see cref="VectorPath"/> together with its logical viewBox dimensions.</summary>
    public (VectorPath Path, float ViewBoxWidth, float ViewBoxHeight) ToVectorPath(int quietZoneModules = 4, int linearBarHeightModules = 36)
    {
        if (!IsValid || ModuleWidth <= 0 || ModuleHeight <= 0)
        {
            return (new VectorPathBuilder().Build(), 1f, 1f);
        }

        var qz = Math.Clamp(quietZoneModules, 0, 16);
        var barH = Math.Clamp(linearBarHeightModules, 8, 240);
        var effW = Is2D ? ModuleWidth : (Orientation == BarcodeOrientation.Vertical ? barH : ModuleWidth);
        var effH = Is2D ? ModuleHeight : (Orientation == BarcodeOrientation.Vertical ? ModuleHeight : barH);
        var vbW = effW + (qz * 2);
        var vbH = effH + (qz * 2);

        var builder = new VectorPathBuilder();
        if (!Is2D && Orientation == BarcodeOrientation.Horizontal)
        {
            // Fast 1D horizontal bar run merging: one crisp rectangle per dark bar
            var x = 0;
            while (x < ModuleWidth)
            {
                if (!GetModule(x, 0)) { x++; continue; }
                var run = 1;
                while (x + run < ModuleWidth && GetModule(x + run, 0)) run++;
                AppendRect(builder, qz + x, qz, run, barH);
                x += run;
            }
        }
        else if (!Is2D && Orientation == BarcodeOrientation.Vertical)
        {
            var y = 0;
            while (y < ModuleHeight)
            {
                if (!GetModule(0, y)) { y++; continue; }
                var run = 1;
                while (y + run < ModuleHeight && GetModule(0, y + run)) run++;
                AppendRect(builder, qz, qz + y, barH, run);
                y += run;
            }
        }
        else
        {
            // 2D matrix (DataMatrix / QR): merge consecutive dark cells per scanline
            for (var y = 0; y < ModuleHeight; y++)
            {
                var x = 0;
                while (x < ModuleWidth)
                {
                    if (!GetModule(x, y)) { x++; continue; }
                    var run = 1;
                    while (x + run < ModuleWidth && GetModule(x + run, y)) run++;
                    AppendRect(builder, qz + x, qz + y, run, 1);
                    x += run;
                }
            }
        }

        return (builder.Build(), vbW, vbH);
    }

    /// <summary>Exports this barcode as a standalone crisp-edge UTF-8 <c>SVG</c> document.</summary>
    public string ToSvg(
        int quietZoneModules = 4,
        int scalePxPerModule = 3,
        bool showText = true,
        BarcodeTextPosition textPosition = BarcodeTextPosition.Bottom,
        string foregroundHex = "#000000",
        string backgroundHex = "#FFFFFF")
    {
        if (!IsValid || ModuleWidth <= 0 || ModuleHeight <= 0)
        {
            return "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"1\" height=\"1\"/>";
        }

        var qz = Math.Clamp(quietZoneModules, 0, 16);
        var scale = Math.Clamp(scalePxPerModule, 1, 32);
        const int barHModules = 36;
        var effW = Is2D ? ModuleWidth : (Orientation == BarcodeOrientation.Vertical ? barHModules : ModuleWidth);
        var effH = Is2D ? ModuleHeight : (Orientation == BarcodeOrientation.Vertical ? ModuleHeight : barHModules);

        var includeLabel = showText && textPosition != BarcodeTextPosition.None && !string.IsNullOrEmpty(NormalizedText);
        var labelBandPx = includeLabel ? 18 : 0;
        var topOffsetPx = includeLabel && textPosition == BarcodeTextPosition.Top ? labelBandPx : 0;

        var totalPxW = (effW + (qz * 2)) * scale;
        var totalPxH = ((effH + (qz * 2)) * scale) + labelBandPx;

        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder(2048);
        sb.Append(inv, $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{totalPxW}\" height=\"{totalPxH}\" viewBox=\"0 0 {totalPxW} {totalPxH}\" shape-rendering=\"crispEdges\">");
        sb.Append(inv, $"<rect width=\"{totalPxW}\" height=\"{totalPxH}\" fill=\"{XlsxExporter.EscapeXml(backgroundHex)}\"/>");
        sb.Append(inv, $"<g fill=\"{XlsxExporter.EscapeXml(foregroundHex)}\">");

        if (!Is2D && Orientation == BarcodeOrientation.Horizontal)
        {
            var x = 0;
            while (x < ModuleWidth)
            {
                if (!GetModule(x, 0)) { x++; continue; }
                var run = 1;
                while (x + run < ModuleWidth && GetModule(x + run, 0)) run++;
                sb.Append(inv, $"<rect x=\"{(qz + x) * scale}\" y=\"{topOffsetPx + (qz * scale)}\" width=\"{run * scale}\" height=\"{barHModules * scale}\"/>");
                x += run;
            }
        }
        else if (!Is2D && Orientation == BarcodeOrientation.Vertical)
        {
            var y = 0;
            while (y < ModuleHeight)
            {
                if (!GetModule(0, y)) { y++; continue; }
                var run = 1;
                while (y + run < ModuleHeight && GetModule(0, y + run)) run++;
                sb.Append(inv, $"<rect x=\"{qz * scale}\" y=\"{topOffsetPx + ((qz + y) * scale)}\" width=\"{barHModules * scale}\" height=\"{run * scale}\"/>");
                y += run;
            }
        }
        else
        {
            for (var y = 0; y < ModuleHeight; y++)
            {
                var x = 0;
                while (x < ModuleWidth)
                {
                    if (!GetModule(x, y)) { x++; continue; }
                    var run = 1;
                    while (x + run < ModuleWidth && GetModule(x + run, y)) run++;
                    sb.Append(inv, $"<rect x=\"{(qz + x) * scale}\" y=\"{topOffsetPx + ((qz + y) * scale)}\" width=\"{run * scale}\" height=\"{scale}\"/>");
                    x += run;
                }
            }
        }

        sb.Append("</g>");
        if (includeLabel)
        {
            var textY = textPosition == BarcodeTextPosition.Top ? 13 : (totalPxH - 4);
            sb.Append(inv, $"<text x=\"{totalPxW / 2}\" y=\"{textY}\" text-anchor=\"middle\" font-family=\"Consolas, monospace\" font-size=\"12\" fill=\"{XlsxExporter.EscapeXml(foregroundHex)}\">{XlsxExporter.EscapeXml(NormalizedText)}</text>");
        }
        sb.Append("</svg>");
        return sb.ToString();
    }

    /// <summary>Exports this barcode as a crisp integer-scaled RFC 2083 <c>PNG</c> byte array using <see cref="ColorRgba"/> colors.</summary>
    public byte[] ToPng(
        int quietZoneModules,
        int scalePxPerModule,
        ColorRgba foreground,
        ColorRgba background)
        => ToPng(
            quietZoneModules,
            scalePxPerModule,
            ((uint)foreground.R << 24) | ((uint)foreground.G << 16) | ((uint)foreground.B << 8) | foreground.A,
            ((uint)background.R << 24) | ((uint)background.G << 16) | ((uint)background.B << 8) | background.A);

    /// <summary>Exports this barcode as a crisp integer-scaled RFC 2083 <c>PNG</c> byte array (zero external dependencies; colors in <c>0xRRGGBBAA</c> order).</summary>
    public byte[] ToPng(
        int quietZoneModules = 4,
        int scalePxPerModule = 3,
        uint foregroundRgba = 0x000000FFu,
        uint backgroundRgba = 0xFFFFFFFFu)
    {
        if (!IsValid || ModuleWidth <= 0 || ModuleHeight <= 0)
        {
            return [];
        }

        var qz = Math.Clamp(quietZoneModules, 0, 16);
        var scale = Math.Clamp(scalePxPerModule, 1, 24);
        const int barHModules = 36;
        var effW = Is2D ? ModuleWidth : (Orientation == BarcodeOrientation.Vertical ? barHModules : ModuleWidth);
        var effH = Is2D ? ModuleHeight : (Orientation == BarcodeOrientation.Vertical ? ModuleHeight : barHModules);

        var imgW = (effW + (qz * 2)) * scale;
        var imgH = (effH + (qz * 2)) * scale;
        var rgba = new byte[imgW * imgH * 4];

        var bgR = (byte)((backgroundRgba >> 24) & 0xFFu);
        var bgG = (byte)((backgroundRgba >> 16) & 0xFFu);
        var bgB = (byte)((backgroundRgba >> 8) & 0xFFu);
        var bgA = (byte)(backgroundRgba & 0xFFu);
        for (var i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = bgR;
            rgba[i + 1] = bgG;
            rgba[i + 2] = bgB;
            rgba[i + 3] = bgA;
        }

        var fgR = (byte)((foregroundRgba >> 24) & 0xFFu);
        var fgG = (byte)((foregroundRgba >> 16) & 0xFFu);
        var fgB = (byte)((foregroundRgba >> 8) & 0xFFu);
        var fgA = (byte)(foregroundRgba & 0xFFu);

        for (var my = 0; my < effH; my++)
        {
            for (var mx = 0; mx < effW; mx++)
            {
                var dark = Is2D
                    ? GetModule(mx, my)
                    : (Orientation == BarcodeOrientation.Vertical ? GetModule(0, my) : GetModule(mx, 0));
                if (!dark) continue;

                var px0 = (qz + mx) * scale;
                var py0 = (qz + my) * scale;
                for (var dy = 0; dy < scale; dy++)
                {
                    var rowBase = ((py0 + dy) * imgW + px0) * 4;
                    for (var dx = 0; dx < scale; dx++)
                    {
                        var idx = rowBase + (dx * 4);
                        rgba[idx] = fgR;
                        rgba[idx + 1] = fgG;
                        rgba[idx + 2] = fgB;
                        rgba[idx + 3] = fgA;
                    }
                }
            }
        }

        return PngPageExporter.EncodeRgbaToPng(rgba, imgW, imgH);
    }

    private static void AppendRect(VectorPathBuilder b, float x, float y, float w, float h)
    {
        b.MoveTo(x, y)
         .LineTo(x + w, y)
         .LineTo(x + w, y + h)
         .LineTo(x, y + h)
         .Close();
    }
}

/// <summary>Unified entry point encoding 1D barcodes and 2D Data Matrix ECC 200 symbols.</summary>
public static class BarcodeEncoder
{
    public static BarcodeEncodeResult Encode(
        string? value,
        BarcodeEncodeOptions? options = null,
        Func<string, (bool[] Modules, int Size)>? customQrProvider = null)
    {
        var opts = options ?? new BarcodeEncodeOptions();
        bool ok;
        bool[] raw;
        string norm;
        string? err;

        switch (opts.Symbology)
        {
            case BarcodeSymbology.Code128:
                ok = LinearBarcodeEncoder.TryEncodeCode128(value, out raw, out norm, out err);
                return Finish1D(ok, opts, norm, raw, err);

            case BarcodeSymbology.Code39:
                ok = LinearBarcodeEncoder.TryEncodeCode39(value, opts.IncludeChecksum, opts.WideToNarrowRatio, out raw, out norm, out err);
                return Finish1D(ok, opts, norm, raw, err);

            case BarcodeSymbology.Ean13:
                ok = LinearBarcodeEncoder.TryEncodeEan13(value, out raw, out norm, out err);
                return Finish1D(ok, opts, norm, raw, err);

            case BarcodeSymbology.Ean8:
                ok = LinearBarcodeEncoder.TryEncodeEan8(value, out raw, out norm, out err);
                return Finish1D(ok, opts, norm, raw, err);

            case BarcodeSymbology.UpcA:
                ok = LinearBarcodeEncoder.TryEncodeUpcA(value, out raw, out norm, out err);
                return Finish1D(ok, opts, norm, raw, err);

            case BarcodeSymbology.Itf:
                ok = LinearBarcodeEncoder.TryEncodeItf(value, opts.IncludeChecksum, opts.WideToNarrowRatio, out raw, out norm, out err);
                return Finish1D(ok, opts, norm, raw, err);

            case BarcodeSymbology.Codabar:
                ok = LinearBarcodeEncoder.TryEncodeCodabar(value, opts.WideToNarrowRatio, out raw, out norm, out err);
                return Finish1D(ok, opts, norm, raw, err);

            case BarcodeSymbology.DataMatrix:
                if (!DataMatrixEncoder.TryEncode(value, out var dm, out var dmSize, out err))
                {
                    return BarcodeEncodeResult.Failure(opts.Symbology, value, err ?? "Invalid Data Matrix payload.");
                }
                if (opts.Orientation == BarcodeOrientation.Vertical)
                {
                    dm = RotateSquare90Clockwise(dm, dmSize);
                }
                return BarcodeEncodeResult.Success(opts.Symbology, value!, dm, dmSize, dmSize, is2D: true, opts.Orientation);

            case BarcodeSymbology.QrCode:
                if (string.IsNullOrEmpty(value))
                {
                    return BarcodeEncodeResult.Failure(opts.Symbology, value, "QR Code payload cannot be empty.");
                }
                if (customQrProvider is null)
                {
                    return BarcodeEncodeResult.Failure(
                        opts.Symbology,
                        value,
                        "QR Code encoding requires a customQrProvider delegate (use AntBarcode/ArcBarcode or pass a QR matrix encoder).");
                }
                var (qrMods, qrSize) = customQrProvider(value);
                if (qrMods is null || qrSize <= 0 || qrMods.Length < (long)qrSize * qrSize)
                {
                    return BarcodeEncodeResult.Failure(opts.Symbology, value, "QR Code provider returned an invalid module matrix.");
                }
                if (opts.Orientation == BarcodeOrientation.Vertical)
                {
                    qrMods = RotateSquare90Clockwise(qrMods, qrSize);
                }
                return BarcodeEncodeResult.Success(opts.Symbology, value, qrMods, qrSize, qrSize, is2D: true, opts.Orientation);

            default:
                return BarcodeEncodeResult.Failure(opts.Symbology, value, $"Unsupported symbology '{opts.Symbology}'.");
        }
    }

    private static BarcodeEncodeResult Finish1D(
        bool ok,
        BarcodeEncodeOptions opts,
        string normalized,
        bool[] bars,
        string? error)
    {
        if (!ok || bars.Length == 0)
        {
            return BarcodeEncodeResult.Failure(opts.Symbology, normalized, error ?? "Invalid barcode value.");
        }

        return opts.Orientation == BarcodeOrientation.Vertical
            ? BarcodeEncodeResult.Success(opts.Symbology, normalized, bars, width: 1, height: bars.Length, is2D: false, opts.Orientation)
            : BarcodeEncodeResult.Success(opts.Symbology, normalized, bars, width: bars.Length, height: 1, is2D: false, opts.Orientation);
    }

    private static bool[] RotateSquare90Clockwise(bool[] src, int n)
    {
        var dst = new bool[n * n];
        for (var y = 0; y < n; y++)
        {
            for (var x = 0; x < n; x++)
            {
                dst[(x * n) + (n - 1 - y)] = src[(y * n) + x];
            }
        }
        return dst;
    }
}
