using System.Buffers.Binary;
using System.Numerics;
using WowUI.Core;
using WowUI.Demo.Browser;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Browser;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Web;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Real SkiaSharp / Skwasm DisplayList rasterization, typography, texture LRU, RepaintBoundary SKPicture caching,
/// browser IME/font/ARIA/event/clipboard bridge, and <see cref="BrowserShowcaseHost"/> tests (M9-05 / Confirmed D-01).
/// </summary>
public sealed class SkiaWasmBackendTests
{
    [Fact]
    public void SkiaWasmRenderBackend_RasterizesRectRRectBorderAndExportsValidPngAndBmp()
    {
        using var backend = new SkiaWasmRenderBackend();
        var dl = new DisplayList { ClearColorRgba = 0xFF141414u };

        // Solid red rectangle at (10, 10, 80, 60)
        dl.DrawRect(new LayoutRect(10f, 10f, 80f, 60f), 0xFFFF2030u);

        // Rounded blue card at (110, 10, 100, 80) with radius 20 and white 3px border
        dl.DrawRRect(new LayoutRect(110f, 10f, 100f, 80f), 20f, 0xFF1677FFu);
        dl.DrawBorderRRect(new LayoutRect(110f, 10f, 100f, 80f), 20f, 3f, 0xFFFFFFFFu);

        backend.SubmitFrame(dl, 240f, 120f, scaleFactor: 1f);

        Assert.Equal(240, backend.SurfacePhysicalWidth);
        Assert.Equal(120, backend.SurfacePhysicalHeight);
        Assert.Equal(240 * 120 * 4, backend.PixelBufferRgba.Length);
        Assert.NotEqual(0, backend.PixelBufferAddress);

        // Background corner
        var bg = backend.SamplePixelRgba(2, 2);
        Assert.Equal((20, 20, 20, 255), bg);

        // Solid red rect center
        var redPx = backend.SamplePixelRgba(50, 40);
        Assert.True(redPx.R >= 250 && redPx.G <= 35 && redPx.B <= 52 && redPx.A == 255);

        // Rounded blue card interior
        var bluePx = backend.SamplePixelRgba(160, 50);
        Assert.True(bluePx.B >= 250 && bluePx.G is >= 115 and <= 125 && bluePx.R <= 26);

        // Rounded corner exterior pixel (111, 11) must stay dark background because radius = 20 cuts off the corner
        var cornerOut = backend.SamplePixelRgba(111, 11);
        Assert.True(cornerOut.R < 35 && cornerOut.B < 35);

        // White border along top straight edge (160, 10)
        var borderPx = backend.SamplePixelRgba(160, 10);
        Assert.True(borderPx.R > 200 && borderPx.G > 200 && borderPx.B > 200);

        // Verify PNG & BMP snapshot writers produce valid files decodable by SimdCodecs & VisualRegressionComparer
        var tempDir = Path.Combine(Path.GetTempPath(), $"wowui-skia-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var pngPath = Path.Combine(tempDir, "frame.png");
            var bmpPath = Path.Combine(tempDir, "frame.bmp");

            Assert.True(backend.SaveSnapshotPng(pngPath));
            Assert.True(backend.SaveSnapshotBmp(bmpPath));

            var pngBytes = File.ReadAllBytes(pngPath);
            Assert.True(pngBytes.Length > 64);
            Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A }, pngBytes[..8]);

            var decodedPng = SimdCodecsImageDecoder.Default.Decode(pngBytes);
            Assert.Equal(240, decodedPng.Width);
            Assert.Equal(120, decodedPng.Height);

            var bmpBytes = File.ReadAllBytes(bmpPath);
            var selfDiff = VisualRegressionComparer.Compare(bmpBytes, bmpBytes);
            Assert.True(selfDiff.IsMatch);
            Assert.Equal(0, selfDiff.MismatchedPixels);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void SkiaWasmRenderBackend_RasterizesLinearAndRadialGradientsAndBoxShadows()
    {
        using var backend = new SkiaWasmRenderBackend();
        var dl = new DisplayList { ClearColorRgba = 0xFFF5F5F5u };

        // 1. Outset Gaussian drop shadow beneath a white card
        var cardRect = new LayoutRect(20f, 20f, 120f, 60f);
        dl.DrawBoxShadow(cardRect, 10f, new BoxShadowEffect(0f, 8f, 16f, 2f, 0xB0000000u, Inset: false));
        dl.DrawRRect(cardRect, 10f, 0xFFFFFFFFu);

        // 2. Inset Gaussian shadow inside a white card
        var insetCard = new LayoutRect(170f, 20f, 120f, 60f);
        dl.DrawRRect(insetCard, 10f, 0xFFFFFFFFu);
        dl.DrawBoxShadow(insetCard, 10f, new BoxShadowEffect(0f, 6f, 14f, 0f, 0xAA000000u, Inset: true));

        // 3. Linear gradient (90deg left-to-right: red -> green)
        var linRect = new LayoutRect(20f, 110f, 120f, 60f);
        var linGrad = LinearGradientBrush.FromAngle(90f, [new GradientStop(0f, 0xFFFF0000u), new GradientStop(1f, 0xFF00CC00u)], GradientTileMode.Clamp);
        dl.DrawLinearGradientRRect(linRect, 8f, linGrad);

        // 4. Radial gradient (white focal center -> deep blue rim)
        var radRect = new LayoutRect(170f, 110f, 120f, 80f);
        var radGrad = new RadialGradientBrush(0.5f, 0.5f, 0.5f, [new GradientStop(0f, 0xFFFFFFFFu), new GradientStop(1f, 0xFF0020A0u)], GradientTileMode.Clamp);
        dl.DrawRadialGradientRRect(radRect, 12f, radGrad);

        backend.SubmitFrame(dl, 320f, 220f, scaleFactor: 1f);

        // Outset shadow directly below card bottom (y=86) is noticeably darker than clean light background (245)
        var cleanBg = backend.SamplePixelRgba(4, 210);
        var outerShadow = backend.SamplePixelRgba(80, 86);
        Assert.True(cleanBg.R - outerShadow.R >= 30, $"Expected outset shadow darkening: bg={cleanBg}, shadow={outerShadow}");

        // Inset shadow near top inner edge (y=24) is darker than pure white interior center (y=60)
        var insetEdge = backend.SamplePixelRgba(230, 24);
        var insetCenter = backend.SamplePixelRgba(230, 62);
        Assert.True(insetCenter.R > 240 && insetCenter.R - insetEdge.R >= 25, $"Expected inset shadow darkening: edge={insetEdge}, center={insetCenter}");

        // Linear gradient left side is red, right side is green
        var linLeft = backend.SamplePixelRgba(28, 140);
        var linRight = backend.SamplePixelRgba(132, 140);
        Assert.True(linLeft.R > linLeft.G + 120, $"Expected red on linear gradient left: {linLeft}");
        Assert.True(linRight.G > linRight.R + 100, $"Expected green on linear gradient right: {linRight}");

        // Radial gradient center is bright white, outer rim is deep blue
        var radCenter = backend.SamplePixelRgba(230, 150);
        var radRim = backend.SamplePixelRgba(282, 150);
        Assert.True(radCenter.R > 220 && radCenter.G > 220 && radCenter.B > 220, $"Expected white radial center: {radCenter}");
        Assert.True(radRim.B > radRim.R + 90, $"Expected deep blue radial rim: {radRim}");
    }

    [Fact]
    public void SkiaWasmRenderBackend_SupportsClipIntersectDifferenceSaveLayerOpacityAndMatrixTransforms()
    {
        using var backend = new SkiaWasmRenderBackend();
        var dl = new DisplayList { ClearColorRgba = 0xFF1F1F1Fu };

        // 1. ClipOperation.Difference punch-out hole: gold ring around dark hole
        dl.PushClipRRect(new LayoutRect(40f, 40f, 40f, 40f), 20f, ClipOperation.Difference);
        dl.DrawRRect(new LayoutRect(20f, 20f, 80f, 80f), 12f, 0xFFFAAD14u);
        dl.PopClip();

        // 2. ClipOperation.Intersect restricts draw to left half of target rect
        dl.PushClipRect(new LayoutRect(120f, 20f, 40f, 80f), ClipOperation.Intersect);
        dl.DrawRect(new LayoutRect(120f, 20f, 80f, 80f), 0xFF52C41Au);
        dl.PopClip();

        // 3. PushSaveLayer group opacity (50%): overlapping red + opaque blue inside SaveLayer must NOT bleed red through blue
        dl.PushSaveLayer(new LayoutRect(20f, 120f, 100f, 60f), 0.5f);
        dl.DrawRect(new LayoutRect(20f, 120f, 70f, 60f), 0xFFFF0000u);
        dl.DrawRect(new LayoutRect(50f, 120f, 70f, 60f), 0xFF0000FFu);
        dl.PopSaveLayer();

        // Compare against naive per-element 50% alpha overlap where red bleeds through blue
        dl.DrawRect(new LayoutRect(140f, 120f, 70f, 60f), 0x80FF0000u);
        dl.DrawRect(new LayoutRect(170f, 120f, 70f, 60f), 0x800000FFu);

        // 4. PushTransform + PushTransformMatrix (translate + 90deg rotation around origin)
        dl.PushTransform(280f, 40f);
        dl.PushTransform(Matrix3x2.CreateRotation(MathF.PI * 0.5f));
        // Local rect (0, 0, 40, 20) rotated +90deg becomes (-20..0, 0..40) relative to (280, 40) -> (260..280, 40..80)
        dl.DrawRect(new LayoutRect(0f, 0f, 40f, 20f), 0xFF00E5FFu);
        dl.PopTransform();
        dl.PopTransform();

        backend.SubmitFrame(dl, 320f, 200f, scaleFactor: 1f);

        // Difference hole center (60, 60) stays dark background #1F1F1F; ring (28, 60) is gold
        var holeCenter = backend.SamplePixelRgba(60, 60);
        var ringPx = backend.SamplePixelRgba(28, 60);
        Assert.True(holeCenter.R < 40 && holeCenter.G < 40 && holeCenter.B < 40, $"Expected dark punch-out hole: {holeCenter}");
        Assert.True(ringPx.R > 230 && ringPx.G > 150, $"Expected gold outer ring: {ringPx}");

        // Intersect clip: inside (140, 60) is green, outside (180, 60) is dark background
        var clipInside = backend.SamplePixelRgba(140, 60);
        var clipOutside = backend.SamplePixelRgba(180, 60);
        Assert.True(clipInside.G > 170 && clipInside.R < 100);
        Assert.True(clipOutside.R < 40 && clipOutside.G < 40 && clipOutside.B < 40);

        // SaveLayer overlap (70, 150): 50% pure blue over #1F1F1F -> low red (<30), high blue (>120)
        // Naive overlap (190, 150): 50% red + 50% blue over #1F1F1F -> higher red (>55)
        var saveOverlap = backend.SamplePixelRgba(70, 150);
        var naiveOverlap = backend.SamplePixelRgba(190, 150);
        Assert.True(saveOverlap.B > saveOverlap.R + 90, $"Expected clean blue in SaveLayer overlap: {saveOverlap}");
        Assert.True(naiveOverlap.R > saveOverlap.R + 30, $"Expected red bleed in naive alpha overlap: save={saveOverlap}, naive={naiveOverlap}");

        // Matrix3x2 90-degree rotated cyan rect lands at (270, 60), NOT unrotated (300, 50)
        var rotatedHit = backend.SamplePixelRgba(270, 60);
        var unrotatedMiss = backend.SamplePixelRgba(300, 50);
        Assert.True(rotatedHit.G > 200 && rotatedHit.B > 220 && rotatedHit.R < 30, $"Expected rotated cyan hit: {rotatedHit}");
        Assert.True(unrotatedMiss.R < 40 && unrotatedMiss.G < 40 && unrotatedMiss.B < 40, $"Expected unrotated spot empty: {unrotatedMiss}");
    }

    [Fact]
    public void SkiaWasmRenderBackend_DrawsSimdDecodedImagesWithFitModesAndLruTextureCache()
    {
        // Build a valid 8x4 uncompressed BMP with left half red (#FF0000) and right half blue (#0000FF),
        // then decode via WowUI's real SimdCodecsImageDecoder.
        var bmpBytes = CreateTwoToneBmp(8, 4, (255, 0, 0), (0, 0, 255));
        var decoded = SimdCodecsImageDecoder.Default.Decode(bmpBytes, premultiplyAlpha: true);
        Assert.Equal(8, decoded.Width);
        Assert.Equal(4, decoded.Height);

        var registry = new ImageSourceRegistry();
        var keyA = ImageKey.FromUri("asset://two-tone.bmp");
        var keyB = ImageKey.FromUri("asset://second.raw");
        var keyC = ImageKey.FromUri("asset://third.raw");
        registry.Register(keyA, decoded);

        // Tight budget holding at most 2 of these 8x4 images (each 128 bytes -> max 256 bytes)
        using var backend = new SkiaWasmRenderBackend(maxTextureCacheBytes: 256);

        var dl = new DisplayList { ClearColorRgba = 0xFF101010u, ImageRegistry = registry };
        // ImageFit.Contain inside 40x40 square -> 8x4 scales to 40x20 vertically centered (y=10..30), leaving top letterbox at y=2!
        dl.DrawImage(new LayoutRect(10f, 10f, 40f, 40f), keyA, ImageFit.Contain, ImageSampling.Nearest, radius: 0f, opacity: 1f);
        // ImageFit.Fill inside 40x40 square at x=70 -> fills entire box including y=12!
        dl.DrawImage(new LayoutRect(70f, 10f, 40f, 40f), keyA, ImageFit.Fill, ImageSampling.Nearest, radius: 8f, opacity: 1f);

        backend.SubmitFrame(dl, 160f, 80f, scaleFactor: 1f);

        // Contain letterbox top strip stays dark background; middle-left is red; middle-right is blue
        var containTop = backend.SamplePixelRgba(30, 12);
        var containLeft = backend.SamplePixelRgba(20, 30);
        var containRight = backend.SamplePixelRgba(40, 30);
        Assert.True(containTop.R < 30 && containTop.B < 30, $"Expected dark letterbox strip: {containTop}");
        Assert.True(containLeft.R > 220 && containLeft.B < 30, $"Expected red left half: {containLeft}");
        Assert.True(containRight.B > 220 && containRight.R < 30, $"Expected blue right half: {containRight}");

        // Fill mode fills top area (78, 14) with red, and hits the same cached SKImage (1 miss + 1 hit!)
        var fillTopLeft = backend.SamplePixelRgba(80, 14);
        Assert.True(fillTopLeft.R > 220 && fillTopLeft.B < 30, $"Expected red top-left in Fill mode: {fillTopLeft}");

        var stats1 = backend.GetCacheStats();
        Assert.Equal(1, stats1.CachedTextures);
        Assert.Equal(128L, stats1.TextureCacheBytes);
        Assert.Equal(1L, stats1.TextureCacheMisses);
        Assert.Equal(1L, stats1.TextureCacheHits);

        // Upload 2 more 128-byte textures to trigger LRU eviction (> 256 bytes budget)
        var greenPixels = CreateSolidRgba(8, 4, 0, 255, 0, 255);
        var yellowPixels = CreateSolidRgba(8, 4, 255, 255, 0, 255);
        registry.Register(keyB, new DecodedImage(8, 4, greenPixels));
        registry.Register(keyC, new DecodedImage(8, 4, yellowPixels));

        var dl2 = new DisplayList { ClearColorRgba = 0xFF101010u, ImageRegistry = registry };
        dl2.DrawImage(new LayoutRect(0f, 0f, 20f, 20f), keyB, ImageFit.Fill);
        dl2.DrawImage(new LayoutRect(30f, 0f, 20f, 20f), keyC, ImageFit.Fill);
        backend.SubmitFrame(dl2, 160f, 80f, scaleFactor: 1f);

        var stats2 = backend.GetCacheStats();
        Assert.Equal(2, stats2.CachedTextures);
        Assert.Equal(256L, stats2.TextureCacheBytes);
        Assert.True(stats2.TextureCacheEvictions >= 1);
    }

    [Fact]
    public void SkiaWasmRenderBackend_CachesRepaintBoundaryAsSkPictureAndTracksHitsAndInvalidation()
    {
        using var backend = new SkiaWasmRenderBackend();

        var layerV1 = new DisplayList();
        layerV1.DrawRRect(new LayoutRect(0f, 0f, 80f, 40f), 8f, 0xFF1677FFu);

        var frame1 = new DisplayList { ClearColorRgba = 0xFF101010u };
        frame1.RegisterLayer(42u, layerV1);
        frame1.DrawLayer(new LayoutRect(20f, 20f, 80f, 40f), layerId: 42u, layerVersion: 1u, opacity: 1f);
        backend.SubmitFrame(frame1, 140f, 90f, scaleFactor: 1f);

        var s1 = backend.GetCacheStats();
        Assert.Equal(1L, s1.DisplayListCacheMisses);
        Assert.Equal(0L, s1.DisplayListCacheHits);
        var bluePx = backend.SamplePixelRgba(60, 40);
        Assert.True(bluePx.B > 230 && bluePx.R < 40);

        // Second frame with same layerId + layerVersion -> SKPicture cache hit!
        backend.SubmitFrame(frame1, 140f, 90f, scaleFactor: 1f);
        var s2 = backend.GetCacheStats();
        Assert.Equal(1L, s2.DisplayListCacheMisses);
        Assert.Equal(1L, s2.DisplayListCacheHits);

        // Version 2 replaces color with green at 50% opacity -> cache miss + updated pixels
        var layerV2 = new DisplayList();
        layerV2.DrawRRect(new LayoutRect(0f, 0f, 80f, 40f), 8f, 0xFF00FF00u);
        var frame3 = new DisplayList { ClearColorRgba = 0xFF101010u };
        frame3.RegisterLayer(42u, layerV2);
        frame3.DrawLayer(new LayoutRect(20f, 20f, 80f, 40f), layerId: 42u, layerVersion: 2u, opacity: 0.5f);
        backend.SubmitFrame(frame3, 140f, 90f, scaleFactor: 1f);

        var s3 = backend.GetCacheStats();
        Assert.Equal(2L, s3.DisplayListCacheMisses);
        var halfGreenPx = backend.SamplePixelRgba(60, 40);
        Assert.True(halfGreenPx.G is >= 110 and <= 155 && halfGreenPx.B < 30, $"Expected 50% green layer composite: {halfGreenPx}");

        // Retire layer 42 -> disposed cleanly
        var frame4 = new DisplayList { ClearColorRgba = 0xFF101010u };
        frame4.RetireLayer(42u);
        backend.SubmitFrame(frame4, 140f, 90f, scaleFactor: 1f);
        Assert.Equal(1, backend.GetCacheStats().CachedDisplayLists); // fallback 1 when 0 cached layers & submitted > 0
    }

    [Fact]
    public void SkiaWasmRenderBackend_MeasuresAndRasterizesRichTextWithEllipsisDecorationsAndSpans()
    {
        using var backend = new SkiaWasmRenderBackend();

        // Measure plain text and confirm real Skia width grows with font size & length
        var mSmall = backend.TextMeasurer.Measure(new TextMeasureRequest("WowUI Skwasm", 14f));
        var mLarge = backend.TextMeasurer.Measure(new TextMeasureRequest("WowUI Skwasm", 28f));
        Assert.True(backend.TextMeasurer.IsNativeBacked);
        Assert.True(mSmall.Width > 40f && mSmall.Height > 14f);
        Assert.True(mLarge.Width > mSmall.Width * 1.5f);
        Assert.True(mLarge.Height > mSmall.Height * 1.5f);

        // Rich multi-span paragraph with maxLines + ellipsis truncation
        var spans = new TextSpanRun[]
        {
            new("WowUI ", ColorRgba: 0xFF4096FFu, FontSize: 20f, FontWeight: 700, Decorations: TextDecorations.Underline),
            new("Skwasm Rendering Engine with Long Truncated Tail ", ColorRgba: 0xFFFFFFFFu, FontSize: 16f, FontStyle: TextFontStyle.Italic, Decorations: TextDecorations.LineThrough),
            new("中文排版", ColorRgba: 0xFF52C41Au, FontSize: 16f, BackgroundRgba: 0x4452C41Au)
        };
        var truncatedStyle = new TextParagraphStyle
        {
            MaxLines = 1,
            Ellipsis = "...",
            Alignment = TextAlignment.Left,
            Spans = spans
        };

        var unconstrained = backend.MeasureRichText(null, 16f, float.PositiveInfinity, new TextParagraphStyle { Spans = spans });
        var clamped = backend.MeasureRichText(null, 16f, 140f, truncatedStyle);

        Assert.Equal(1, clamped.LineCount);
        Assert.True(clamped.DidExceedMaxLines);
        Assert.True(clamped.Width <= 142f);
        Assert.True(unconstrained.Width > clamped.Width * 1.5f);

        // Render rich text onto dark canvas and verify non-blank lit glyph pixels across multiple colors
        var dl = new DisplayList { ClearColorRgba = 0xFF101010u };
        dl.DrawRichText(new LayoutRect(12f, 16f, 440f, 60f), spans, 16f, 0xFFFFFFFFu);
        backend.SubmitFrame(dl, 480f, 100f, scaleFactor: 1f);

        var litPixels = 0;
        var blueLit = 0;
        var whiteLit = 0;
        for (var y = 10; y < 80; y++)
        {
            for (var x = 10; x < 460; x++)
            {
                var px = backend.SamplePixelRgba(x, y);
                if (px.R > 35 || px.G > 35 || px.B > 35)
                {
                    litPixels++;
                    if (px.B > px.R + 40) blueLit++;
                    if (px.R > 160 && px.G > 160 && px.B > 160) whiteLit++;
                }
            }
        }

        Assert.True(litPixels > 250, $"Expected crisp rasterized glyph pixels, got {litPixels}.");
        Assert.True(blueLit > 30, $"Expected blue span glyph pixels, got {blueLit}.");
        Assert.True(whiteLit > 50, $"Expected white span glyph pixels, got {whiteLit}.");
        Assert.True(backend.GetCacheStats().CachedParagraphs >= 1);

        // Graceful WebGL2 attach attempt without active GL context must return false without throwing
        Assert.False(backend.TryAttachWebGl2Surface(320, 240));
        Assert.Equal(SkiaWasmSurfaceMode.CpuRaster, backend.SurfaceMode);
    }

    [Fact]
    public void BrowserPlatformHost_UsesSkiaWasmByDefaultHandlesResizeRafClipboardAndEvents()
    {
        var jsHost = new InMemoryBrowserJsHost { AutoFlushAnimationFrames = false };
        using var host = new BrowserPlatformHost(width: 800f, height: 600f, devicePixelRatio: 1f, jsHost: jsHost);

        Assert.Equal(TargetPlatformKind.WebAssembly, host.Platform);
        Assert.Equal(RenderExecutionMode.SingleThreaded, host.PreferredExecutionMode);
        Assert.Equal(800f, jsHost.LastLogicalWidth);
        Assert.Equal(600f, jsHost.LastLogicalHeight);

        using var backend = host.CreateRenderBackend(SkiaWasmRenderBackendFactory.Instance);
        var skia = Assert.IsType<SkiaWasmRenderBackend>(backend);
        Assert.Same(skia, host.GetSkiaBackend());

        // Resize + HiDPI DPR change propagates to JS canvas and Skia surface
        host.OnViewportResized(640f, 360f, 2f);
        Assert.Equal(640f, host.CurrentMetrics.LogicalWidth);
        Assert.Equal(2f, host.CurrentMetrics.ScaleFactor);
        Assert.Equal(1280, skia.SurfacePhysicalWidth);
        Assert.Equal(720, skia.SurfacePhysicalHeight);

        // Single-threaded rAF scheduling & cancellation
        var frameTicks = 0;
        var cancelId = host.RequestAnimationFrame(_ => frameTicks += 100);
        host.CancelAnimationFrame(cancelId);
        host.RequestAnimationFrame(() => frameTicks++);
        Assert.Equal(1, jsHost.PendingAnimationFrameCount);
        jsHost.FlushAnimationFrames(16.67);
        Assert.Equal(1, frameTicks);

        // Submitting a frame pushes RGBA8888 pixels to JS host
        var dl = new DisplayList { ClearColorRgba = 0xFF1677FFu };
        dl.DrawRect(new LayoutRect(10, 10, 40, 40), 0xFFFFFFFFu);
        skia.SubmitFrame(dl, 640f, 360f, 2f);
        Assert.Equal(1, jsHost.RgbaPresentedFrameCount);
        Assert.Equal(1280, jsHost.LastPresentedWidth);
        Assert.Equal(720, jsHost.LastPresentedHeight);
        Assert.Equal(1280 * 720 * 4, jsHost.LastPresentedByteLength);

        // Clipboard round-trip
        Assert.True(host.Clipboard.SetText("WowUI Browser Clipboard"));
        Assert.True(host.Clipboard.TryGetText(out var clipText));
        Assert.Equal("WowUI Browser Clipboard", clipText);
        Assert.True(host.Clipboard.Clear());
        Assert.False(host.Clipboard.TryGetText(out _));

        // Legacy WOW2 backend remains available and intact
        using var legacy = new WebGpuRenderBackend();
        Assert.IsType<WebGpuRenderBackend>(legacy);

        // DOM key mapping parity
        Assert.Equal((ushort)0x0D, BrowserEventBridge.MapDomCodeToVirtualKey("Enter"));
        Assert.Equal((ushort)0x1B, BrowserEventBridge.MapDomCodeToVirtualKey("Escape"));
        Assert.Equal((ushort)'T', BrowserEventBridge.MapDomCodeToVirtualKey("KeyT"));
        Assert.Equal((ushort)0x7B, BrowserEventBridge.MapDomCodeToVirtualKey("F12"));
    }

    [Fact]
    public void BrowserImeBridge_HandlesFullCjkCompositionAndCaretTracking()
    {
        var jsHost = new InMemoryBrowserJsHost();
        var ime = new BrowserImeBridge(jsHost);

        var started = 0;
        var ended = 0;
        var preedits = new List<ImeCompositionUpdate>();
        var committed = new List<string>();

        ime.CompositionStarted += () => started++;
        ime.CompositionUpdated += u => preedits.Add(u);
        ime.CompositionCommitted += t => committed.Add(t);
        ime.CompositionEnded += () => ended++;

        var initialRect = new LayoutRect(48f, 120f, 2f, 22f);
        ime.BeginTextInput(initialRect);
        Assert.True(ime.IsTextInputActive);
        Assert.True(jsHost.IsImeInputVisible);
        Assert.Equal(initialRect, jsHost.LastImeCaretRect);

        // CJK Pinyin composition lifecycle
        ime.HandleCompositionStart();
        Assert.True(ime.IsComposing);
        Assert.Equal(1, started);

        ime.HandleCompositionUpdate("ni", 2);
        ime.HandleCompositionUpdate("nihao", 5);
        Assert.Equal("nihao", ime.CurrentPreedit);
        Assert.Equal(5, ime.CurrentPreeditCaretIndex);

        var movedRect = new LayoutRect(84f, 120f, 2f, 22f);
        ime.UpdateCaretRect(movedRect);
        Assert.Equal(movedRect, jsHost.LastImeCaretRect);

        // Direct input ignored while composing
        ime.HandleDirectInput("ignored");
        Assert.Empty(committed);

        // Commit CJK phrase
        ime.HandleCompositionEnd("你好世界");
        Assert.False(ime.IsComposing);
        Assert.Equal(string.Empty, ime.CurrentPreedit);
        Assert.Equal(1, ended);
        Assert.Equal(["你好世界"], committed);
        Assert.Equal(2, preedits.Count);

        // Direct input works once composition has ended
        ime.HandleDirectInput("!");
        Assert.Equal(["你好世界", "!"], committed);

        ime.EndTextInput();
        Assert.False(ime.IsTextInputActive);
        Assert.False(jsHost.IsImeInputVisible);
    }

    [Fact]
    public async Task BrowserFontLoader_LoadsWebFontBytesAsyncAndInvalidatesSkiaTextCaches()
    {
        var jsHost = new InMemoryBrowserJsHost();
        using var backend = new SkiaWasmRenderBackend(new FontRegistryOptions
        {
            IncludeSystemDefaultFonts = false,
            LazyLoadCjkFonts = false
        });
        var loader = new BrowserFontLoader(jsHost, backend);

        // Prime text cache before loading custom web font
        _ = backend.TextMeasurer.Measure(new TextMeasureRequest("WebFont Cache Check", 16f));
        var epochBefore = backend.FontManager.FontEpoch;

        // Invalid/empty bytes return false cleanly without crashing
        Assert.False(loader.RegisterFontBytes("BrokenFont", ReadOnlySpan<byte>.Empty));
        Assert.False(loader.RegisterFontBytes("BrokenFont", new byte[] { 1, 2, 3, 4 }));

        var realFontPath = FindAnySystemTtf();
        if (realFontPath is not null)
        {
            var realFontBytes = await File.ReadAllBytesAsync(realFontPath);
            jsHost.RegisterMockFontUrl("/assets/fonts/wowui-web.ttf", realFontBytes);

            var loadedEvents = new List<string>();
            loader.FontLoaded += f => loadedEvents.Add(f);

            var ok = await loader.LoadFontFromUrlAsync("WowUIWebFont", "/assets/fonts/wowui-web.ttf");
            Assert.True(ok);
            Assert.Equal(1, loader.LoadedUrlCount);
            Assert.Contains("WowUIWebFont", loadedEvents);
            Assert.True(backend.FontManager.FontEpoch > epochBefore);
            Assert.Contains("WowUIWebFont", backend.FontManager.GetRegisteredFamilies());
            Assert.Equal(0, backend.GetCacheStats().CachedParagraphs); // text caches invalidated

            // Second fetch of the same URL deduplicates cleanly
            Assert.True(await loader.LoadFontFromUrlAsync("WowUIWebFont", "/assets/fonts/wowui-web.ttf"));
            Assert.Equal(1, loader.LoadedUrlCount);
        }

        // Missing URL returns false cleanly
        Assert.False(await loader.LoadFontFromUrlAsync("MissingFont", "/assets/fonts/does-not-exist.ttf"));
    }

    [Fact]
    public void BrowserAriaBridge_DiffsSemanticsTreeMinimallyAndInvokesAccessibleButtons()
    {
        var jsHost = new InMemoryBrowserJsHost();
        using var aria = new BrowserAriaBridge(jsHost);

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "BrowserRoot");
        var btn = arena.CreateNode(ElementTag.Button, "ActionBtn");
        arena.SetText(btn, "Submit");
        arena.SetTabIndex(btn, 0);
        var check = arena.CreateNode(ElementTag.Div, "AgreeCheck");
        SemanticsTree.SetSemantics(arena, check, role: SemanticsRole.CheckBox, name: "Agree", isChecked: false, isFocusable: true);
        arena.AppendChild(root, btn);
        arena.AppendChild(root, check);

        var clicked = 0;
        arena.BindEvent(btn, EventKind.Click, () => clicked++);

        aria.Attach(arena, root);

        // Inactive client performs zero work and pushes zero patches
        Assert.False(aria.IsClientActive);
        Assert.Empty(aria.SyncSemantics("App"));
        Assert.Empty(jsHost.AppliedAriaBatches);

        // Activate assistive client -> emits initial Add patches for Window + Button + CheckBox
        aria.SetClientActive(true);
        var batch1 = aria.SyncSemantics("WowUI App");
        Assert.Equal(3, batch1.Count);
        Assert.All(batch1, p => Assert.Equal(BrowserAriaPatchKind.Add, p.Kind));
        var btnPatch = Assert.Single(batch1, p => p.NodeId == btn.RawValue);
        Assert.Equal("button", btnPatch.Role);
        Assert.Equal("Submit", btnPatch.Label);
        Assert.Equal(0, btnPatch.TabIndex);
        Assert.False(btnPatch.Disabled);

        var checkPatch = Assert.Single(batch1, p => p.NodeId == check.RawValue);
        Assert.Equal("checkbox", checkPatch.Role);
        Assert.Equal(false, checkPatch.Checked);

        // Unchanged sync produces zero patches
        Assert.Empty(aria.SyncSemantics("WowUI App", force: true));

        // Mutate checkbox checked state + button disabled state -> emits ONLY Update patches for changed nodes
        SemanticsTree.SetSemantics(arena, check, role: SemanticsRole.CheckBox, name: "Agree", isChecked: true, isFocusable: true);
        aria.NotifyPropertyChanged(check, AccessibilityPropertyKind.IsChecked, "false", "true");
        var batch2 = aria.SyncSemantics("WowUI App");
        var updatedCheck = Assert.Single(batch2);
        Assert.Equal(BrowserAriaPatchKind.Update, updatedCheck.Kind);
        Assert.Equal(check.RawValue, updatedCheck.NodeId);
        Assert.Equal(true, updatedCheck.Checked);

        // Screen-reader click invoke on enabled button succeeds; on disabled button rejected
        Assert.True(aria.TryInvokeNode(btn.RawValue));
        Assert.Equal(1, clicked);

        arena.SetStateFlag(btn, ElementStateFlags.Disabled, true);
        Assert.False(aria.TryInvokeNode(btn.RawValue));
        Assert.Equal(1, clicked);

        // Focus notification forwards to JS host
        aria.NotifyFocusChanged(check);
        Assert.Equal(check.RawValue, jsHost.LastFocusedAriaNodeId);

        // Destroying checkbox emits ONLY Remove patch for checkbox
        arena.DestroySubtree(check);
        aria.NotifyTreeChanged();
        var batch3 = aria.SyncSemantics("WowUI App");
        Assert.Contains(batch3, p => p.Kind == BrowserAriaPatchKind.Remove && p.NodeId == check.RawValue);

        // Source-generated JSON serialization is Native AOT safe
        var json = InMemoryBrowserJsHost.SerializeAriaPatchesJson(batch1);
        Assert.Contains("\"role\":\"button\"", json, StringComparison.Ordinal);
        Assert.Contains("\"label\":\"Submit\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void BrowserShowcaseHost_RendersDistinctNonBlankLightAndDarkSkiaFramesAndHandlesInteractions()
    {
        var jsHost = new InMemoryBrowserJsHost();
        using var host = new BrowserShowcaseHost(logicalWidth: 960f, logicalHeight: 540f, devicePixelRatio: 1f, jsHost: jsHost);

        Assert.Same(host.SkiaBackend, host.RichTextMeasurer);
        Assert.Same(host.SkiaBackend.TextMeasurer, host.Layout.TextMeasurer);

        // Render Light theme
        host.ApplyTheme(dark: false);
        var lightFrame = host.RenderFrameWithLiveTelemetry();
        Assert.False(lightFrame.Skipped);
        Assert.True(lightFrame.DrawCommands > 0);
        var lightStats = host.AnalyzeCurrentFramePixels();
        Assert.Equal(960, lightStats.PhysicalWidth);
        Assert.Equal(540, lightStats.PhysicalHeight);
        Assert.True(lightStats.NonBackgroundPixels > lightStats.TotalPixels / 10, $"Light frame appears blank: {lightStats}");
        Assert.True(lightStats.DistinctColors >= 16, $"Light frame has too few distinct colors: {lightStats}");
        var lightPixels = host.SkiaBackend.PixelBufferRgba.ToArray();

        // Increment counter and re-render: pixels update and RepaintBoundary SKPicture hits increase
        host.IncrementCounter();
        var afterClickFrame = host.RenderFrameWithLiveTelemetry();
        Assert.False(afterClickFrame.Skipped);
        Assert.Equal(1, host.App.ClickCount.Peek());
        Assert.True(host.SkiaBackend.GetCacheStats().DisplayListCacheHits > 0);

        // Switch to Dark theme -> visually distinct non-blank frame
        host.ApplyTheme(dark: true);
        var darkFrame = host.RenderFrameWithLiveTelemetry();
        Assert.False(darkFrame.Skipped);
        var darkStats = host.AnalyzeCurrentFramePixels();
        Assert.True(darkStats.NonBackgroundPixels > darkStats.TotalPixels / 10, $"Dark frame appears blank: {darkStats}");
        Assert.True(darkStats.DistinctColors >= 16, $"Dark frame has too few distinct colors: {darkStats}");
        var darkPixels = host.SkiaBackend.PixelBufferRgba.ToArray();

        Assert.False(lightPixels.AsSpan().SequenceEqual(darkPixels));
        Assert.True(jsHost.RgbaPresentedFrameCount >= 3);
    }

    [Fact]
    public void BrowserRafScheduler_CancelsIndividualTokenWithoutStallingSiblingCallbacks()
    {
        var nativeScheduleCalls = 0;
        var nativeCancelCalls = new List<int>();
        var nextNativeId = 100;

        var scheduler = new BrowserRafScheduler(
            scheduleNative: () =>
            {
                nativeScheduleCalls++;
                return nextNativeId++;
            },
            cancelNative: id => nativeCancelCalls.Add(id));

        var invoked = new List<string>();
        var tokenA = scheduler.Schedule(ts => invoked.Add($"A:{ts:F0}"));
        var tokenB = scheduler.Schedule(ts => invoked.Add($"B:{ts:F0}"));

        // Multiple managed requests coalesce onto one native rAF
        Assert.Equal(1, nativeScheduleCalls);
        Assert.Equal(2, scheduler.PendingCount);
        Assert.Equal(100, scheduler.ActiveNativeHandle);

        // Cancelling tokenA must NOT cancel native rAF while tokenB remains active
        Assert.True(scheduler.Cancel(tokenA));
        Assert.False(scheduler.Cancel(tokenA));
        Assert.Empty(nativeCancelCalls);
        Assert.Equal(1, scheduler.PendingCount);

        // Dispatching frame runs ONLY tokenB
        Assert.Equal(1, scheduler.DispatchFrame(16.0));
        Assert.Equal(["B:16"], invoked);
        Assert.Equal(0, scheduler.ActiveNativeHandle);

        // Cancelling the sole remaining token cancels native browser rAF cleanly
        var tokenC = scheduler.Schedule(ts => invoked.Add($"C:{ts:F0}"));
        Assert.Equal(2, nativeScheduleCalls);
        Assert.True(scheduler.Cancel(tokenC));
        Assert.Equal([101], nativeCancelCalls);
        Assert.Equal(0, scheduler.PendingCount);
        Assert.Equal(0, scheduler.DispatchFrame(32.0));
        Assert.Equal(["B:16"], invoked);
    }

    [Fact]
    public void BrowserImeBridge_DeduplicatesTrailingDirectInputImmediatelyAfterCompositionEnd()
    {
        var jsHost = new InMemoryBrowserJsHost();
        var ime = new BrowserImeBridge(jsHost);
        var committed = new List<string>();
        var direct = new List<string>();
        ime.CompositionCommitted += t => committed.Add(t);
        ime.DirectTextInput += t => direct.Add(t);

        ime.BeginTextInput(new LayoutRect(10, 20, 2, 18));
        ime.HandleCompositionStart();
        ime.HandleCompositionUpdate("nihao", 5);
        ime.HandleCompositionEnd("你好");

        // Browser echo trailing input immediately after compositionend must be suppressed once
        ime.HandleDirectInput("你好");
        Assert.Equal(["你好"], committed);
        Assert.Empty(direct);

        // Subsequent legitimate direct input (even identical text) fires normally
        ime.HandleDirectInput("你好");
        Assert.Equal(["你好", "你好"], committed);
        Assert.Equal(["你好"], direct);

        // Consecutive CJK compositions both commit cleanly
        ime.HandleCompositionStart();
        ime.HandleCompositionEnd("世界");
        ime.HandleDirectInput("!");
        Assert.Equal(["你好", "你好", "世界", "!"], committed);
        Assert.Equal(["你好", "!"], direct);
    }

    [Fact]
    public void SkiaWasmRenderBackend_HandlesIsolatedUtf16SurrogatesWithoutThrowingOrCorruptingFrames()
    {
        using var backend = new SkiaWasmRenderBackend();

        // Isolated high surrogate, isolated low surrogate, and valid surrogate pair
        const string malformedText = "BadHigh:\uD800 BadLow:\uDC00 Good:\uD83D\uDE00 OK";
        var measured = backend.TextMeasurer.Measure(new TextMeasureRequest(malformedText, 16f));
        Assert.True(measured.Width > 0f && measured.Height > 0f);

        var dl = new DisplayList { ClearColorRgba = 0xFF101010u };
        dl.DrawText(new LayoutRect(10f, 10f, 300f, 40f), malformedText, 16f, 0xFFFFFFFFu);
        backend.SubmitFrame(dl, 320f, 80f, scaleFactor: 1f);

        // Follow-up frame renders cleanly at exact coordinates (verifying root save/restore hygiene)
        var dl2 = new DisplayList { ClearColorRgba = 0xFF000000u };
        dl2.DrawRect(new LayoutRect(20f, 20f, 40f, 30f), 0xFF00FF00u);
        backend.SubmitFrame(dl2, 320f, 80f, scaleFactor: 1f);
        var greenPx = backend.SamplePixelRgba(40, 35);
        Assert.True(greenPx.G >= 250 && greenPx.R < 5 && greenPx.B < 5);
    }

    [Fact]
    public void BrowserWasmContracts_EnableUnsafeBlocksAndExportPlatformBrowserAssembly()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "WowUI.slnx")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);

        var browserCsproj = File.ReadAllText(Path.Combine(dir!.FullName, "src", "WowUI.Platform.Browser", "WowUI.Platform.Browser.csproj"));
        Assert.Contains("<AllowUnsafeBlocks>true</AllowUnsafeBlocks>", browserCsproj, StringComparison.Ordinal);

        var indexHtml = File.ReadAllText(Path.Combine(dir.FullName, "samples", "WowUI.Demo.Browser", "wwwroot", "index.html"));
        Assert.Contains("getAssemblyExports('WowUI.Platform.Browser')", indexHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("getAssemblyExports(config.mainAssemblyName)", indexHtml, StringComparison.Ordinal);
        Assert.Contains("dotnet.runMain()", indexHtml, StringComparison.Ordinal);

        var jsHostSource = File.ReadAllText(Path.Combine(dir.FullName, "src", "WowUI.Platform.Browser", "wwwroot", "wowui-skwasm.js"));
        Assert.Contains("preserveDrawingBuffer: true", jsHostSource, StringComparison.Ordinal);
        Assert.Contains("fetchFontBytesToSlot", jsHostSource, StringComparison.Ordinal);
        Assert.Contains("copyFetchedFontBytes", jsHostSource, StringComparison.Ordinal);

        Assert.True(File.Exists(Path.Combine(dir.FullName, "src", "WowUI.Rendering.Web", "wasm", "emscripten_sjlj_compat.c")));
        Assert.True(File.Exists(Path.Combine(dir.FullName, "samples", "WowUI.Demo.Browser", "wwwroot", "fonts", "CascadiaCode.ttf")));
    }

    [Fact]
    public void BrowserHost_WebGl2BlitWithoutNativeGlContext_UsesRgbaPresentationAndDispatchesRapidClicks()
    {
        var jsHost = new InMemoryBrowserJsHost { SupportsWebGl2 = true };
        Assert.False(((IBrowserJsHost)jsHost).HasNativeSkiaGlContext);

        using var showcase = new BrowserShowcaseHost(960f, 540f, 1f, jsHost);
        Assert.False(showcase.SkiaBackend.IsWebGl2Active);

        _ = showcase.RenderFrameWithLiveTelemetry();
        Assert.True(jsHost.RgbaPresentedFrameCount > 0);
        Assert.Equal(0, jsHost.WebGl2PresentedFrameCount);

        // Locate "+1 Reactive Click" button and verify rapid double-click still increments counter on Click.
        var clicksBefore = showcase.App.ClickCount.Peek();
        var renderRequests = 0;
        showcase.RenderRequested += () => renderRequests++;

        var btnNode = FindNodeByText(showcase.Arena, showcase.Root, "+1 Reactive Click");
        Assert.False(btnNode.IsNone);
        var box = showcase.Arena.GetBoxModel(btnNode).BorderBox;
        var cx = box.X + box.Width * 0.5f;
        var cy = box.Y + box.Height * 0.5f;

        showcase.PlatformHost.Events.HandlePointerEvent(BrowserPointerEventKind.Down, 1, cx, cy, clickCount: 2);
        showcase.PlatformHost.Events.HandlePointerEvent(BrowserPointerEventKind.Up, 1, cx, cy, clickCount: 2);

        Assert.Equal(clicksBefore + 1, showcase.App.ClickCount.Peek());
        Assert.True(renderRequests > 0);
    }

    private static NodeId FindNodeByText(NodeArena arena, NodeId root, string expectedText)
    {
        if (root.IsNone || !arena.IsAlive(root)) return NodeId.None;
        if (string.Equals(arena.GetText(root), expectedText, StringComparison.Ordinal))
        {
            return root;
        }
        var child = arena.GetTopology(root).FirstChild;
        while (!child.IsNone)
        {
            var found = FindNodeByText(arena, child, expectedText);
            if (!found.IsNone) return found;
            child = arena.GetTopology(child).NextSibling;
        }
        return NodeId.None;
    }

    private static byte[] CreateTwoToneBmp(int width, int height, (byte R, byte G, byte B) leftRgb, (byte R, byte G, byte B) rightRgb)
    {
        const int headerSize = 54;
        var pixelBytes = width * height * 4;
        var data = new byte[headerSize + pixelBytes];
        data[0] = (byte)'B';
        data[1] = (byte)'M';
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(2), (uint)data.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(10), headerSize);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(14), 40u);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(18), width);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(22), -height);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(26), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(28), 32);

        var idx = headerSize;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var c = x < width / 2 ? leftRgb : rightRgb;
                data[idx++] = c.B;
                data[idx++] = c.G;
                data[idx++] = c.R;
                data[idx++] = 255;
            }
        }
        return data;
    }

    private static byte[] CreateSolidRgba(int width, int height, byte r, byte g, byte b, byte a)
    {
        var buf = new byte[width * height * 4];
        for (var i = 0; i < buf.Length; i += 4)
        {
            buf[i] = r;
            buf[i + 1] = g;
            buf[i + 2] = b;
            buf[i + 3] = a;
        }
        return buf;
    }

    private static string? FindAnySystemTtf()
    {
        if (OperatingSystem.IsWindows())
        {
            var fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            foreach (var name in new[] { "segoeui.ttf", "arial.ttf", "consola.ttf" })
            {
                var p = Path.Combine(fontsDir, name);
                if (File.Exists(p)) return p;
            }
        }
        else if (OperatingSystem.IsLinux())
        {
            foreach (var p in new[] { "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", "/usr/share/fonts/truetype/noto/NotoSans-Regular.ttf", "/usr/share/fonts/TTF/DejaVuSans.ttf" })
            {
                if (File.Exists(p)) return p;
            }
        }
        else if (OperatingSystem.IsMacOS())
        {
            foreach (var p in new[] { "/System/Library/Fonts/SFNS.ttf", "/Library/Fonts/Arial.ttf" })
            {
                if (File.Exists(p)) return p;
            }
        }
        return null;
    }
}
