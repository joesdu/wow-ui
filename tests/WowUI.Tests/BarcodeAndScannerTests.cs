using System.Buffers.Binary;
using System.Diagnostics;
using WowUI.AntDesign;
using WowUI.ArcDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Comprehensive verification suite for 1D Barcodes (Code128, Code39, EAN-13, EAN-8, UPC-A, ITF, Codabar),
/// 2D Data Matrix (ISO/IEC 16022 ECC 200), PNG/SVG/VectorPath exports, <see cref="ArcBarcode"/> / <see cref="AntBarcode"/>,
/// keyboard-wedge scanner capture, and pluggable <see cref="IBarcodeCameraProvider"/> (GitHub Issue #55 / <c>FEAT-55</c>).
/// </summary>
public sealed class BarcodeAndScannerTests
{
    [Fact]
    public void AllLinearSymbologies_AndDataMatrixEcc200_EncodeStandardsCompliantPatterns_Checksums_Orientations_AndErrorStates()
    {
        // 1. Code 128 (Auto B + Auto C switching)
        var c128 = BarcodeEncoder.Encode("WOW-123456", new BarcodeEncodeOptions(BarcodeSymbology.Code128));
        Assert.True(c128.IsValid);
        Assert.Equal(1, c128.ModuleHeight);
        Assert.True(c128.ModuleWidth >= 68);
        Assert.True(c128.GetModule(0, 0));
        Assert.True(c128.GetModule(c128.ModuleWidth - 1, 0));

        // 2. Code 39 with Modulo-43 checksum ('CODE39' -> sum = 12+24+13+14+3+9 = 75 -> 75 % 43 = 32 -> 'W')
        var c39 = BarcodeEncoder.Encode("CODE39", new BarcodeEncodeOptions(BarcodeSymbology.Code39, IncludeChecksum: true));
        Assert.True(c39.IsValid);
        Assert.Equal("*CODE39W*", c39.NormalizedText);

        // 3. EAN-13 (12 digits -> auto Mod-10 check digit '400638133393' -> '1', exact 95 modules; wrong 13th digit fails)
        var ean13 = BarcodeEncoder.Encode("400638133393", new BarcodeEncodeOptions(BarcodeSymbology.Ean13));
        Assert.True(ean13.IsValid);
        Assert.Equal("4006381333931", ean13.NormalizedText);
        Assert.Equal(95, ean13.ModuleWidth);

        var badEan13 = BarcodeEncoder.Encode("4006381333939", new BarcodeEncodeOptions(BarcodeSymbology.Ean13));
        Assert.False(badEan13.IsValid);
        Assert.Contains("check digit", badEan13.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        // 4. EAN-8 (7 digits -> 8 digits, exact 67 modules)
        var ean8 = BarcodeEncoder.Encode("9638507", new BarcodeEncodeOptions(BarcodeSymbology.Ean8));
        Assert.True(ean8.IsValid);
        Assert.Equal("96385074", ean8.NormalizedText);
        Assert.Equal(67, ean8.ModuleWidth);

        // 5. UPC-A (11 digits -> 12 digits, exact 95 modules)
        var upcA = BarcodeEncoder.Encode("03600029145", new BarcodeEncodeOptions(BarcodeSymbology.UpcA));
        Assert.True(upcA.IsValid);
        Assert.Equal("036000291452", upcA.NormalizedText);
        Assert.Equal(95, upcA.ModuleWidth);

        // 6. ITF (Interleaved 2 of 5: odd length auto-padded to even pair)
        var itf = BarcodeEncoder.Encode("12345", new BarcodeEncodeOptions(BarcodeSymbology.Itf));
        Assert.True(itf.IsValid);
        Assert.Equal("012345", itf.NormalizedText);

        // 7. Codabar (auto-wrapped in A...A)
        var codabar = BarcodeEncoder.Encode("40156", new BarcodeEncodeOptions(BarcodeSymbology.Codabar));
        Assert.True(codabar.IsValid);
        Assert.Equal("A40156A", codabar.NormalizedText);

        // 8. Vertical orientation rotates 1D barcode dimensions
        var vertical = BarcodeEncoder.Encode("40156", new BarcodeEncodeOptions(BarcodeSymbology.Codabar, Orientation: BarcodeOrientation.Vertical));
        Assert.True(vertical.IsValid);
        Assert.Equal(1, vertical.ModuleWidth);
        Assert.Equal(codabar.ModuleWidth, vertical.ModuleHeight);

        // 9. Data Matrix ECC 200: verify solid L-finder left/bottom borders and alternating top/right timing tracks!
        var dm = BarcodeEncoder.Encode("WOWUI-DM-2026", new BarcodeEncodeOptions(BarcodeSymbology.DataMatrix));
        Assert.True(dm.IsValid);
        Assert.True(dm.Is2D);
        Assert.True(dm.ModuleWidth >= 14 && dm.ModuleWidth == dm.ModuleHeight);
        var n = dm.ModuleWidth;
        for (var i = 0; i < n; i++)
        {
            // Left solid finder column (x = 0) & Bottom solid finder row (y = n - 1)
            Assert.True(dm.GetModule(0, i), $"Data Matrix left L-finder must be dark at y={i}");
            Assert.True(dm.GetModule(i, n - 1), $"Data Matrix bottom L-finder must be dark at x={i}");
            // Top alternating timing row (y = 0: even x dark, odd x light)
            Assert.Equal((i % 2) == 0, dm.GetModule(i, 0));
            // Right alternating timing column (x = n - 1: odd y dark, even y light)
            Assert.Equal((i % 2) == 1, dm.GetModule(n - 1, i));
        }
    }

    [Fact]
    public void SvgAndPngExports_QuietZone_TextPlacement_AndArcAntVectorComponents_RenderCleanlyAndKeepQrCompatible()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "BarcodeUiRoot");
        var cache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();

        var arcBarcode = new ArcBarcode
        {
            Value = "4006381333931",
            Symbology = BarcodeSymbology.Ean13,
            QuietZoneModules = 5,
            ShowText = true,
            TextPosition = BarcodeTextPosition.Top
        };
        arcBarcode.Mount(arena, root);
        arcBarcode.ApplyTheme(arena, in theme, cache);
        Assert.True(arcBarcode.HasValidEncoding);
        Assert.True(VectorPathTable.For(arena).Count > 0);

        // SVG export respects quiet zone and top text placement
        var svg = arcBarcode.ExportSvg(scalePxPerModule: 2);
        Assert.StartsWith("<svg", svg, StringComparison.Ordinal);
        Assert.Contains("shape-rendering=\"crispEdges\"", svg, StringComparison.Ordinal);
        Assert.Contains(">4006381333931</text>", svg, StringComparison.Ordinal);

        // PNG export produces valid RFC 2083 PNG with exact pixel width = (95 + 2*5) * 2 = 210 px
        var png = arcBarcode.ExportPng(scalePxPerModule: 2);
        Assert.True(png.Length > 120);
        Assert.Equal(0x89, png[0]);
        Assert.Equal((byte)'P', png[1]);
        var pngWidth = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16, 4));
        Assert.Equal(210u, pngWidth);

        arcBarcode.Unmount(arena);
        Assert.Equal(0, VectorPathTable.For(arena).Count);

        // AntBarcode (DataMatrix + QR interop) & backwards-compatible AntQRCode / ArcQrCode
        var antBarcode = new AntBarcode { Value = "DM-ANT-01", Symbology = BarcodeSymbology.DataMatrix };
        antBarcode.Mount(arena, root);
        antBarcode.ApplyTheme(arena, in theme, cache);
        Assert.True(antBarcode.HasValidEncoding);
        Assert.True(VectorPathTable.For(arena).Count > 0);
        antBarcode.Unmount(arena);
        Assert.Equal(0, VectorPathTable.For(arena).Count);

        var arcQr = new ArcQrCode { Value = "https://wowui.dev" };
        arcQr.Mount(arena, root);
        arcQr.ApplyTheme(arena, in theme, cache);
        Assert.NotNull(arcQr.Matrix);
        arcQr.Unmount(arena);

        var antQr = new AntQRCode { Value = "https://wowui.dev" };
        antQr.Mount(arena, root);
        antQr.ApplyTheme(arena, in theme, cache);
        Assert.NotNull(antQr.Matrix);
        antQr.Unmount(arena);

        Assert.Equal(1, arena.ActiveCount);
    }

    [Fact]
    public async Task KeyboardWedgeScanner_AndCameraProvider_DistinguishFastScansFromHumanTyping_WithPrefixChecksumDebounceAndFallback()
    {
        var fakeClock = new FakeScannerTimeProvider();
        var wedgeOpts = new BarcodeWedgeOptions
        {
            MaxInterKeyIntervalMs = 40.0,
            RequiredPrefix = "]",
            RequiredSuffix = "#",
            DeduplicateConsecutiveChars = false,
            DuplicateScanDebounceMs = 300.0,
            RequireDigitsOnly = true,
            ValidateGs1Mod10Checksum = true
        };

        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "ScannerRoot");

        var completedScans = new List<BarcodeScanRecord>();
        var rejections = new List<string>();

        var arcScanner = new ArcBarcodeScannerInput
        {
            WedgeOptions = wedgeOpts,
            TimeProvider = fakeClock,
            OnScanCompleted = completedScans.Add,
            OnScanRejected = rejections.Add
        };

        using (scheduler.EnterScope())
        {
            arcScanner.Mount(arena, root);
        }

        // 1. Slow human typing (120ms per key + Enter): MUST NOT trigger scanner or swallow Enter!
        foreach (var ch in "hello")
        {
            fakeClock.AdvanceMs(120);
            arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, arcScanner.InputNode) { Text = ch.ToString(), IsIncrementalTextInput = true });
        }
        fakeClock.AdvanceMs(120);
        var slowEnter = new RoutedEvent(EventKind.KeyDown, arcScanner.InputNode) { KeyCode = (ushort)VirtualKey.Enter };
        arena.DispatchEvent(slowEnter);
        Assert.False(slowEnter.IsDefaultPrevented);
        Assert.Empty(completedScans);
        Assert.Equal("hello", arcScanner.DraftValue);

        // Clear typed text and pause before hardware scan
        using (scheduler.EnterScope())
        {
            arcScanner.DraftValue = string.Empty;
        }
        fakeClock.AdvanceMs(500);

        // 2. High-speed hardware wedge burst (6ms per key: "]4006381333931#" + Enter) -> accepted & input restored!
        foreach (var ch in "]4006381333931#")
        {
            fakeClock.AdvanceMs(6);
            arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, arcScanner.InputNode) { Text = ch.ToString(), IsIncrementalTextInput = true });
        }
        fakeClock.AdvanceMs(6);
        var fastEnter = new RoutedEvent(EventKind.KeyDown, arcScanner.InputNode) { KeyCode = (ushort)VirtualKey.Enter };
        arena.DispatchEvent(fastEnter);

        Assert.True(fastEnter.IsDefaultPrevented);
        Assert.Single(completedScans);
        Assert.Equal("4006381333931", completedScans[0].Payload);
        Assert.Equal(BarcodeScanSource.KeyboardWedge, completedScans[0].Source);
        Assert.Equal(string.Empty, arcScanner.DraftValue);

        // 3. Immediate duplicate scan 50ms later (< 300ms debounce) is suppressed; after 400ms it succeeds again
        foreach (var ch in "]4006381333931#")
        {
            fakeClock.AdvanceMs(5);
            arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, arcScanner.InputNode) { Text = ch.ToString(), IsIncrementalTextInput = true });
        }
        fakeClock.AdvanceMs(5);
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, arcScanner.InputNode) { KeyCode = (ushort)VirtualKey.Tab });
        Assert.Single(completedScans);
        Assert.NotEmpty(rejections);

        fakeClock.AdvanceMs(400);
        foreach (var ch in "]4006381333931#")
        {
            fakeClock.AdvanceMs(5);
            arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, arcScanner.InputNode) { Text = ch.ToString(), IsIncrementalTextInput = true });
        }
        fakeClock.AdvanceMs(5);
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, arcScanner.InputNode) { KeyCode = (ushort)VirtualKey.Tab });
        Assert.Equal(2, completedScans.Count);

        // 4. Unconfigured camera provider reports clear unavailable message without crashing
        var noCamRec = await arcScanner.TriggerCameraScanAsync().ConfigureAwait(true);
        Assert.Null(noCamRec);

        // 5. Configured camera provider on AntBarcodeScannerInput + HiddenCaptureOnly alongside normal input
        var antScans = new List<BarcodeScanRecord>();
        var antScanner = new AntBarcodeScannerInput
        {
            HiddenCaptureOnly = true,
            TimeProvider = fakeClock,
            CameraProvider = new StubCameraProvider("SKU-CAM-7788"),
            OnScanCompleted = antScans.Add
        };
        var siblingInput = arena.CreateNode(ElementTag.Input, "SiblingNormalInput");
        arena.AppendChild(root, siblingInput);

        using (scheduler.EnterScope())
        {
            antScanner.Mount(arena, root);
        }

        // Fast wedge burst fired while focus is on siblingInput is caught by HiddenCaptureOnly listener!
        fakeClock.AdvanceMs(500);
        foreach (var ch in "WAREHOUSE-99")
        {
            fakeClock.AdvanceMs(4);
            arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, siblingInput) { Text = ch.ToString(), IsIncrementalTextInput = true });
        }
        fakeClock.AdvanceMs(4);
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, siblingInput) { KeyCode = (ushort)VirtualKey.Enter });
        Assert.Single(antScans);
        Assert.Equal("WAREHOUSE-99", antScans[0].Payload);

        // Camera provider scan succeeds
        var camRec = await antScanner.TriggerCameraScanAsync().ConfigureAwait(true);
        Assert.NotNull(camRec);
        Assert.Equal("SKU-CAM-7788", camRec!.Payload);
        Assert.Equal(BarcodeScanSource.Camera, camRec.Source);
        Assert.Equal(2, antScanner.ScanHistory.Count);

        using (scheduler.EnterScope())
        {
            arcScanner.Unmount(arena);
            antScanner.Unmount(arena);
            arena.DestroySubtree(siblingInput);
        }
        Assert.Equal(1, arena.ActiveCount);
    }

    private sealed class FakeScannerTimeProvider : TimeProvider
    {
        private long _ticks = Stopwatch.Frequency * 10;
        private DateTimeOffset _utcNow = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

        public override long TimestampFrequency => Stopwatch.Frequency;
        public override long GetTimestamp() => _ticks;
        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void AdvanceMs(double ms)
        {
            _ticks += (long)(ms * Stopwatch.Frequency / 1000.0);
            _utcNow = _utcNow.AddMilliseconds(ms);
        }
    }

    private sealed class StubCameraProvider(string result) : IBarcodeCameraProvider
    {
        public bool IsAvailable => true;
        public string? UnavailableReason => null;
        public Task<string?> ScanOnceAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(result);
    }
}
