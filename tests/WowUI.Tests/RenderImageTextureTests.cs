using Sdcb.SimdCodecs.Abstractions;
using Sdcb.SimdCodecs.Bmp;
using Sdcb.SimdCodecs.Gif;
using Sdcb.SimdCodecs.Jpeg;
using Sdcb.SimdCodecs.Png;
using Sdcb.SimdCodecs.Qoi;
using Sdcb.SimdCodecs.Webp;
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.DevTools;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Rendering.Web;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class RenderImageTextureTests
{
    private static byte[] MakeSolidRgba(int width, int height, byte r, byte g, byte b, byte a)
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

    private static byte[] MakeSolidRgb(int width, int height, byte r, byte g, byte b)
    {
        var buf = new byte[width * height * 3];
        for (var i = 0; i < buf.Length; i += 3)
        {
            buf[i] = r;
            buf[i + 1] = g;
            buf[i + 2] = b;
        }
        return buf;
    }

    [Fact]
    public void SimdCodecsImageDecoder_DecodesAllSixFormats_AndRejectsInvalidStreams()
    {
        var decoder = SimdCodecsImageDecoder.Default;

        // 1. PNG (with semi-transparent alpha)
        var pngSrc = MakeSolidRgba(16, 12, 200, 100, 50, 128);
        var pngBytes = PngWriter.Encode(pngSrc, 16, 12);
        Assert.Equal(ImageFormatKind.Png, decoder.DetectFormat(pngBytes));
        Assert.True(decoder.TryGetImageInfo(pngBytes, out var pw, out var ph, out var pf));
        Assert.Equal((16, 12, ImageFormatKind.Png), (pw, ph, pf));
        var pngStraight = decoder.Decode(pngBytes, premultiplyAlpha: false);
        Assert.Equal(16 * 12 * 4L, pngStraight.ByteSize);
        Assert.False(pngStraight.IsPremultiplied);
        Assert.Equal((200, 100, 50, 128), (pngStraight.Rgba8888Pixels[0], pngStraight.Rgba8888Pixels[1], pngStraight.Rgba8888Pixels[2], pngStraight.Rgba8888Pixels[3]));

        // 2. JPEG
        var jpegSrc = MakeSolidRgb(24, 16, 220, 60, 40);
        var jpegBytes = JpegEncoder.Encode(jpegSrc, 24, 16, channels: 3, new JpegEncodeOptions { Quality = 95 });
        Assert.Equal(ImageFormatKind.Jpeg, decoder.DetectFormat(jpegBytes));
        var jpegDecoded = decoder.Decode(jpegBytes, premultiplyAlpha: true);
        Assert.Equal((24, 16, ImageFormatKind.Jpeg), (jpegDecoded.Width, jpegDecoded.Height, jpegDecoded.SourceFormat));
        Assert.InRange(jpegDecoded.Rgba8888Pixels[0], 205, 235);
        Assert.InRange(jpegDecoded.Rgba8888Pixels[1], 45, 75);
        Assert.InRange(jpegDecoded.Rgba8888Pixels[2], 25, 55);
        Assert.Equal(255, jpegDecoded.Rgba8888Pixels[3]);

        // 3. WebP (lossless with alpha)
        var webpSrc = MakeSolidRgba(14, 10, 82, 196, 26, 200);
        var webpBytes = WebpEncoder.EncodeLossless(webpSrc, 14, 10, PixelFormat.Rgba32);
        Assert.Equal(ImageFormatKind.Webp, decoder.DetectFormat(webpBytes));
        var webpDecoded = decoder.Decode(webpBytes, premultiplyAlpha: false);
        Assert.Equal((14, 10, ImageFormatKind.Webp), (webpDecoded.Width, webpDecoded.Height, webpDecoded.SourceFormat));
        Assert.Equal((82, 196, 26, 200), (webpDecoded.Rgba8888Pixels[0], webpDecoded.Rgba8888Pixels[1], webpDecoded.Rgba8888Pixels[2], webpDecoded.Rgba8888Pixels[3]));

        // 4. BMP
        var bmpSrc = MakeSolidRgba(12, 8, 22, 119, 255, 255);
        var bmpBytes = BmpEncoder.Encode(bmpSrc, 12, 8, PixelFormat.Rgba32);
        Assert.Equal(ImageFormatKind.Bmp, decoder.DetectFormat(bmpBytes));
        var bmpDecoded = decoder.Decode(bmpBytes, premultiplyAlpha: true);
        Assert.Equal((12, 8, ImageFormatKind.Bmp), (bmpDecoded.Width, bmpDecoded.Height, bmpDecoded.SourceFormat));
        Assert.Equal((22, 119, 255, 255), (bmpDecoded.Rgba8888Pixels[0], bmpDecoded.Rgba8888Pixels[1], bmpDecoded.Rgba8888Pixels[2], bmpDecoded.Rgba8888Pixels[3]));

        // 5. GIF
        var gifSrc = MakeSolidRgba(10, 10, 114, 46, 209, 255);
        var gifBytes = GifEncoder.Encode(gifSrc, 10, 10, channels: 4);
        Assert.Equal(ImageFormatKind.Gif, decoder.DetectFormat(gifBytes));
        var gifDecoded = decoder.Decode(gifBytes, premultiplyAlpha: true);
        Assert.Equal((10, 10, ImageFormatKind.Gif), (gifDecoded.Width, gifDecoded.Height, gifDecoded.SourceFormat));
        Assert.Equal((114, 46, 209, 255), (gifDecoded.Rgba8888Pixels[0], gifDecoded.Rgba8888Pixels[1], gifDecoded.Rgba8888Pixels[2], gifDecoded.Rgba8888Pixels[3]));

        // 6. QOI
        var qoiSrc = MakeSolidRgba(8, 6, 19, 194, 194, 180);
        var qoiBytes = QoiEncoder.Encode(qoiSrc, 8, 6, PixelFormat.Rgba32);
        Assert.Equal(ImageFormatKind.Qoi, decoder.DetectFormat(qoiBytes));
        var qoiDecoded = decoder.Decode(qoiBytes, premultiplyAlpha: false);
        Assert.Equal((8, 6, ImageFormatKind.Qoi), (qoiDecoded.Width, qoiDecoded.Height, qoiDecoded.SourceFormat));
        Assert.Equal((19, 194, 194, 180), (qoiDecoded.Rgba8888Pixels[0], qoiDecoded.Rgba8888Pixels[1], qoiDecoded.Rgba8888Pixels[2], qoiDecoded.Rgba8888Pixels[3]));

        // 7. Unknown and truncated/corrupt streams
        byte[] unknown = [0x01, 0x02, 0x03, 0x04, 0x05];
        Assert.Equal(ImageFormatKind.Unknown, decoder.DetectFormat(unknown));
        Assert.False(decoder.TryDecode(unknown, out _));
        Assert.Throws<NotSupportedException>(() => decoder.Decode(unknown));

        var truncatedPng = pngBytes[..12];
        Assert.False(decoder.TryDecode(truncatedPng, out _));
        Assert.Throws<InvalidDataException>(() => decoder.Decode(truncatedPng));
    }

    [Fact]
    public void AlphaPremultiplication_HandlesZeroSemiTransparentAndOpaquePixelsAccurately()
    {
        // 4 pixels: transparent (a=0), quarter alpha (a=64), half alpha (a=128), opaque (a=255)
        byte[] straight =
        [
            255, 128, 64, 0,
            255, 120, 40, 64,
            255, 100, 50, 128,
            22, 119, 255, 255
        ];

        var pngBytes = PngWriter.Encode(straight, 4, 1);
        var simdPremul = SimdCodecsImageDecoder.Default.Decode(pngBytes, premultiplyAlpha: true);
        Assert.True(simdPremul.IsPremultiplied);

        var manual = new DecodedImage(4, 1, straight, isPremultiplied: false).ToPremultiplied();
        Assert.True(manual.IsPremultiplied);

        // Pixel 0 (a=0): RGB must be strictly 0 (zero fringe!)
        Assert.Equal((0, 0, 0, 0), (simdPremul.Rgba8888Pixels[0], simdPremul.Rgba8888Pixels[1], simdPremul.Rgba8888Pixels[2], simdPremul.Rgba8888Pixels[3]));
        Assert.Equal((0, 0, 0, 0), (manual.Rgba8888Pixels[0], manual.Rgba8888Pixels[1], manual.Rgba8888Pixels[2], manual.Rgba8888Pixels[3]));

        // Pixel 1 (a=64): 255*64/255 = 64, 120*64/255 ≈ 30, 40*64/255 ≈ 10
        Assert.InRange(Math.Abs(simdPremul.Rgba8888Pixels[4] - 64), 0, 1);
        Assert.InRange(Math.Abs(simdPremul.Rgba8888Pixels[5] - 30), 0, 1);
        Assert.InRange(Math.Abs(simdPremul.Rgba8888Pixels[6] - 10), 0, 1);
        Assert.Equal(64, simdPremul.Rgba8888Pixels[7]);
        Assert.Equal((64, 30, 10, 64), (manual.Rgba8888Pixels[4], manual.Rgba8888Pixels[5], manual.Rgba8888Pixels[6], manual.Rgba8888Pixels[7]));

        // Pixel 2 (a=128): 255*128/255 = 128, 100*128/255 ≈ 50, 50*128/255 ≈ 25
        Assert.InRange(Math.Abs(simdPremul.Rgba8888Pixels[8] - 128), 0, 1);
        Assert.InRange(Math.Abs(simdPremul.Rgba8888Pixels[9] - 50), 0, 1);
        Assert.InRange(Math.Abs(simdPremul.Rgba8888Pixels[10] - 25), 0, 1);
        Assert.Equal(128, simdPremul.Rgba8888Pixels[11]);

        // Pixel 3 (a=255): unchanged
        Assert.Equal((22, 119, 255, 255), (simdPremul.Rgba8888Pixels[12], simdPremul.Rgba8888Pixels[13], simdPremul.Rgba8888Pixels[14], simdPremul.Rgba8888Pixels[15]));
        Assert.Same(manual, manual.ToPremultiplied());
    }

    [Fact]
    public void ImageFitCalculator_ComputesExactRectsForFillContainCoverAndNone()
    {
        var target = new LayoutRect(10f, 20f, 100f, 100f);

        // Fill: full source -> full target
        ImageFitCalculator.ComputeSourceAndDestRects(200f, 100f, target, ImageFit.Fill, out var fillSrc, out var fillDst);
        Assert.Equal(new LayoutRect(0f, 0f, 200f, 100f), fillSrc);
        Assert.Equal(target, fillDst);

        // Contain (200x100 wide image in 100x100 box): scaled to 100x50 centered vertically at y=45
        ImageFitCalculator.ComputeSourceAndDestRects(200f, 100f, target, ImageFit.Contain, out var conSrc, out var conDst);
        Assert.Equal(new LayoutRect(0f, 0f, 200f, 100f), conSrc);
        Assert.Equal(new LayoutRect(10f, 45f, 100f, 50f), conDst);

        // Cover (200x100 wide image in 100x100 box): center-cropped to 100x100 at src x=50
        ImageFitCalculator.ComputeSourceAndDestRects(200f, 100f, target, ImageFit.Cover, out var covSrc, out var covDst);
        Assert.Equal(new LayoutRect(50f, 0f, 100f, 100f), covSrc);
        Assert.Equal(target, covDst);

        // None (smaller 40x30 image in 100x100 box): 1:1 centered at (40, 55)
        ImageFitCalculator.ComputeSourceAndDestRects(40f, 30f, target, ImageFit.None, out var noneSmallSrc, out var noneSmallDst);
        Assert.Equal(new LayoutRect(0f, 0f, 40f, 30f), noneSmallSrc);
        Assert.Equal(new LayoutRect(40f, 55f, 40f, 30f), noneSmallDst);

        // None (larger 200x140 image in 100x100 box): center 100x100 crop drawn at full target
        ImageFitCalculator.ComputeSourceAndDestRects(200f, 140f, target, ImageFit.None, out var noneBigSrc, out var noneBigDst);
        Assert.Equal(new LayoutRect(50f, 20f, 100f, 100f), noneBigSrc);
        Assert.Equal(target, noneBigDst);
    }

    [Fact]
    public void ImpellerTextureCache_EnforcesLruBudget_EvictsLeastRecentlyUsed_AndReuploadsSeamlessly()
    {
        // Each 32x32 RGBA8888 texture is exactly 4,096 bytes. Budget = 8,192 bytes (holds exactly 2 textures).
        const long texBytes = 32L * 32L * 4L;
        using var backend = new ImpellerRenderBackend(
            ImpellerGraphicsApi.Vulkan,
            RenderExecutionMode.DualThreadPipelined,
            maxTextureCacheBytes: texBytes * 2);

        var imgA = new DecodedImage(32, 32, MakeSolidRgba(32, 32, 255, 0, 0, 255));
        var imgB = new DecodedImage(32, 32, MakeSolidRgba(32, 32, 0, 255, 0, 255));
        var imgC = new DecodedImage(32, 32, MakeSolidRgba(32, 32, 0, 0, 255, 255));
        var keyA = ImageKey.FromUri("lru://a");
        var keyB = ImageKey.FromUri("lru://b");
        var keyC = ImageKey.FromUri("lru://c");

        // Frame 1: Draw A & B -> cache = [B, A], 2 misses, 0 hits, 0 evictions, 8,192 B
        var dl = new DisplayList();
        dl.DrawImage(new LayoutRect(0, 0, 32, 32), keyA, imgA);
        dl.DrawImage(new LayoutRect(40, 0, 32, 32), keyB, imgB);
        backend.SubmitFrame(dl, 200f, 100f, 1f);
        backend.Flush();

        var s1 = backend.GetCacheStats();
        Assert.Equal(2, s1.CachedTextures);
        Assert.Equal(texBytes * 2, s1.TextureCacheBytes);
        Assert.Equal(texBytes * 2, s1.TextureCacheMaxBytes);
        Assert.Equal(0, s1.TextureCacheHits);
        Assert.Equal(2, s1.TextureCacheMisses);
        Assert.Equal(0, s1.TextureCacheEvictions);
        Assert.True(s1.EstimatedGpuMemoryBytes >= texBytes * 2);

        // Frame 2: Touch A (hit -> promotes A to MRU, B is now LRU), then draw C -> evicts B!
        dl.Clear();
        dl.DrawImage(new LayoutRect(0, 0, 32, 32), keyA, imgA); // HIT -> MRU
        dl.DrawImage(new LayoutRect(80, 0, 32, 32), keyC, imgC); // MISS -> evicts B
        backend.SubmitFrame(dl, 200f, 100f, 1f);
        backend.Flush();

        var s2 = backend.GetCacheStats();
        Assert.Equal(2, s2.CachedTextures);
        Assert.Equal(texBytes * 2, s2.TextureCacheBytes);
        Assert.Equal(1, s2.TextureCacheHits);
        Assert.Equal(3, s2.TextureCacheMisses);
        Assert.Equal(1, s2.TextureCacheEvictions);

        // Frame 3: Draw A again -> HIT (proves A survived and B was the one evicted!); then draw B -> MISS (re-uploads B and evicts C!)
        dl.Clear();
        dl.DrawImage(new LayoutRect(0, 0, 32, 32), keyA, imgA); // HIT
        dl.DrawImage(new LayoutRect(40, 0, 32, 32), keyB, imgB); // MISS (re-upload) -> evicts C
        backend.SubmitFrame(dl, 200f, 100f, 1f);
        backend.Flush();

        var s3 = backend.GetCacheStats();
        Assert.Equal(2, s3.CachedTextures);
        Assert.Equal(texBytes * 2, s3.TextureCacheBytes);
        Assert.Equal(2, s3.TextureCacheHits);
        Assert.Equal(4, s3.TextureCacheMisses);
        Assert.Equal(2, s3.TextureCacheEvictions);

        // Runtime budget shrink to 1 texture immediately evicts 1 entry
        backend.SetMaxTextureCacheBytes(texBytes);
        var s4 = backend.GetCacheStats();
        Assert.Equal(1, s4.CachedTextures);
        Assert.Equal(texBytes, s4.TextureCacheBytes);
        Assert.Equal(3, s4.TextureCacheEvictions);

        // Oversized single texture (> budget) uses transient upload WITHOUT wiping the healthy cached texture
        var bigImg = new DecodedImage(64, 64, MakeSolidRgba(64, 64, 255, 255, 0, 255)); // 16,384 B > 4,096 B
        dl.Clear();
        dl.DrawImage(new LayoutRect(0, 0, 64, 64), ImageKey.FromUri("lru://big"), bigImg);
        backend.SubmitFrame(dl, 200f, 100f, 1f);
        backend.Flush();

        var s5 = backend.GetCacheStats();
        Assert.Equal(1, s5.CachedTextures);
        Assert.Equal(texBytes, s5.TextureCacheBytes);
        Assert.Equal(3, s5.TextureCacheEvictions);
    }

    [Fact]
    public void DecodedImage_IsTrulyImmutable_AndContentIdPreventsStaleCacheHitsOnKeyReuse()
    {
        var mutable = MakeSolidRgba(8, 8, 10, 20, 30, 255);
        var img1 = new DecodedImage(8, 8, mutable);

        // Mutating caller array after construction must not affect DecodedImage
        mutable[0] = 250;
        mutable[1] = 240;
        Assert.Equal(10, img1.Rgba8888Pixels[0]);
        Assert.Equal(20, img1.Rgba8888Memory.Span[1]);
        Assert.Equal(30, img1.PixelSpan[2]);

        var img2 = new DecodedImage(8, 8, MakeSolidRgba(8, 8, 90, 80, 70, 255));
        var img3 = new DecodedImage(8, 8, MakeSolidRgba(8, 8, 1, 2, 3, 255));
        Assert.True(img1.ContentId > 0);
        Assert.True(img2.ContentId > img1.ContentId);
        Assert.True(img3.ContentId > img2.ContentId);

        using var backend = new ImpellerRenderBackend(ImpellerGraphicsApi.Vulkan, RenderExecutionMode.SingleThreaded);
        var registry = new ImageSourceRegistry();
        var key = ImageKey.FromUri("stale://same-key");

        // 1. Register img1 -> Draw (miss #1), Draw again (hit #1)
        registry.Register(key, img1);
        var dl = new DisplayList { ImageRegistry = registry };
        dl.DrawImage(new LayoutRect(0, 0, 8, 8), key);
        backend.SubmitFrame(dl, 64f, 64f, 1f);
        backend.SubmitFrame(dl, 64f, 64f, 1f);
        Assert.Equal(1, backend.GetCacheStats().TextureCacheHits);
        Assert.Equal(1, backend.GetCacheStats().TextureCacheMisses);

        // 2. Unregister -> Re-register img2 (same key, same size, version restarts at 1) -> MUST miss (#2), NOT hit!
        Assert.True(registry.Unregister(key));
        Assert.Equal(1u, registry.Register(key, img2));
        dl.Clear();
        dl.ImageRegistry = registry;
        dl.DrawImage(new LayoutRect(0, 0, 8, 8), key);
        backend.SubmitFrame(dl, 64f, 64f, 1f);
        Assert.Equal(1, backend.GetCacheStats().TextureCacheHits);
        Assert.Equal(2, backend.GetCacheStats().TextureCacheMisses);

        // 3. Clear -> Re-register img3 -> MUST miss (#3)!
        registry.Clear();
        Assert.Equal(1u, registry.Register(key, img3));
        dl.Clear();
        dl.ImageRegistry = registry;
        dl.DrawImage(new LayoutRect(0, 0, 8, 8), key);
        backend.SubmitFrame(dl, 64f, 64f, 1f);
        Assert.Equal(1, backend.GetCacheStats().TextureCacheHits);
        Assert.Equal(3, backend.GetCacheStats().TextureCacheMisses);

        // 4. Direct DrawImage(key, img1) with same default version 1u -> MUST miss (#4) because ContentId differs from img3!
        dl.Clear();
        dl.DrawImage(new LayoutRect(0, 0, 8, 8), key, img1);
        backend.SubmitFrame(dl, 64f, 64f, 1f);
        Assert.Equal(1, backend.GetCacheStats().TextureCacheHits);
        Assert.Equal(4, backend.GetCacheStats().TextureCacheMisses);
    }

    [Fact]
    public void RenderFramePipeline_InvalidatesRepaintBoundaryLayers_OnImageSourceRegistryMutations()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend(ImpellerGraphicsApi.Vulkan, RenderExecutionMode.SingleThreaded);
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        DisplayList? lastSubmitted = null;
        backend.RasterFrameExecuting += dl => lastSubmitted = dl;

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var boundary = arena.CreateNode(ElementTag.Div, "BoundaryCard");
        arena.SetBoundaries(boundary, NodeBoundaryFlags.RepaintBoundary);
        arena.GetLayoutSpec(boundary) = new NodeLayoutSpec { HasExplicitWidth = true, Width = 64f, HasExplicitHeight = true, Height = 64f };
        arena.AppendChild(root, boundary);

        var key = ImageKey.FromUri("rb://photo");
        var img1 = new DecodedImage(8, 8, MakeSolidRgba(8, 8, 255, 0, 0, 255));
        var img2 = new DecodedImage(8, 8, MakeSolidRgba(8, 8, 0, 255, 0, 255));
        pipeline.Images.Register(key, img1);
        pipeline.SetNodeImage(boundary, key, ImageFit.Cover);

        // Frame 1: records boundary with img1
        Assert.False(pipeline.TickFrame(root, 200f, 200f).Skipped);
        Assert.Equal(1, pipeline.GetBoundaryRecordCount(boundary));
        Assert.True(lastSubmitted!.TryGetLayer(boundary.RawValue, out var layer1));
        Assert.Equal(img1.ContentId, layer1!.Commands.Single(c => c.Kind == DisplayListCommandKind.DrawImage).Image!.ContentId);

        // Clean tick skips
        Assert.False(pipeline.NeedsFrame(root, 200f, 200f));
        Assert.True(pipeline.TickFrame(root, 200f, 200f).Skipped);

        // Replace image in registry -> NeedsFrame wakes, boundary re-records with img2
        pipeline.Images.Register(key, img2);
        Assert.True(pipeline.NeedsFrame(root, 200f, 200f));
        Assert.False(pipeline.TickFrame(root, 200f, 200f).Skipped);
        Assert.Equal(2, pipeline.GetBoundaryRecordCount(boundary));
        Assert.True(lastSubmitted.TryGetLayer(boundary.RawValue, out var layer2));
        Assert.Equal(img2.ContentId, layer2!.Commands.Single(c => c.Kind == DisplayListCommandKind.DrawImage).Image!.ContentId);

        // Unregister image -> NeedsFrame wakes, boundary re-records with Image == null
        Assert.True(pipeline.Images.Unregister(key));
        Assert.True(pipeline.NeedsFrame(root, 200f, 200f));
        Assert.False(pipeline.TickFrame(root, 200f, 200f).Skipped);
        Assert.Equal(3, pipeline.GetBoundaryRecordCount(boundary));
        Assert.True(lastSubmitted.TryGetLayer(boundary.RawValue, out var layer3));
        Assert.Null(layer3!.Commands.Single(c => c.Kind == DisplayListCommandKind.DrawImage).Image);
    }

    [Fact]
    public void DualThreadPipelined_SnapshotFreezesKeyOnlyImagesAndNestedLayers_WithoutTouchingLiveRegistryOnRasterThread()
    {
        using var backend = new ImpellerRenderBackend(ImpellerGraphicsApi.Vulkan, RenderExecutionMode.DualThreadPipelined);
        using var gateEntered = new ManualResetEventSlim(false);
        using var releaseGate = new ManualResetEventSlim(false);

        ImageSourceRegistry? observedRegistry = null;
        long observedTopContentId = -1;
        long observedLayerAContentId = -1;
        DecodedImage? observedLayerMissingImg = new DecodedImage(1, 1, MakeSolidRgba(1, 1, 1, 1, 1, 255));

        backend.RasterFrameExecuting += dl =>
        {
            if (dl.Commands.Count > 0 && dl.Commands[0].Text == "Gate")
            {
                gateEntered.Set();
                Assert.True(releaseGate.Wait(TimeSpan.FromSeconds(5)));
                return;
            }

            observedRegistry = dl.ImageRegistry;
            var topCmd = dl.Commands.First(c => c.Kind == DisplayListCommandKind.DrawImage);
            observedTopContentId = topCmd.Image?.ContentId ?? 0;

            Assert.True(dl.TryGetLayer(42u, out var snapLayer));
            observedLayerAContentId = snapLayer!.Commands[0].Image?.ContentId ?? 0;
            observedLayerMissingImg = snapLayer.Commands[1].Image;
        };

        // Block Raster thread on Frame 1
        var gateList = new DisplayList();
        gateList.DrawText(new LayoutRect(0, 0, 50, 20), "Gate", 14f, 0xFFFFFFFFu);
        backend.SubmitFrame(gateList, 200f, 200f, 1f);
        Assert.True(gateEntered.Wait(TimeSpan.FromSeconds(5)));

        var registry = new ImageSourceRegistry();
        var keyA = ImageKey.FromUri("dual://a");
        var keyMissing = ImageKey.FromUri("dual://missing");
        var imgA1 = new DecodedImage(4, 4, MakeSolidRgba(4, 4, 255, 0, 0, 255));
        var imgA2 = new DecodedImage(4, 4, MakeSolidRgba(4, 4, 0, 255, 0, 255));
        var imgLate = new DecodedImage(4, 4, MakeSolidRgba(4, 4, 0, 0, 255, 255));
        registry.Register(keyA, imgA1);

        // Build key-only DrawImage commands (both top-level AND inside a nested layer BEFORE attaching ImageRegistry)
        var nestedLayer = new DisplayList();
        nestedLayer.DrawImage(new LayoutRect(0, 0, 20, 20), keyA);
        nestedLayer.DrawImage(new LayoutRect(24, 0, 20, 20), keyMissing);

        var frame2 = new DisplayList();
        frame2.DrawImage(new LayoutRect(0, 0, 20, 20), keyA);
        frame2.RegisterLayer(42u, nestedLayer);
        frame2.DrawLayer(new LayoutRect(0, 30, 50, 20), layerId: 42u, layerVersion: 1u);
        frame2.ImageRegistry = registry;

        // Enqueue Frame 2 -> CopyFrom runs on submission thread and freezes all images!
        backend.SubmitFrame(frame2, 200f, 200f, 1f);

        // Immediately mutate the live registry before Frame 2 even starts on the Raster thread!
        registry.Register(keyA, imgA2);
        registry.Register(keyMissing, imgLate);
        registry.Clear();

        releaseGate.Set();
        backend.Flush();

        Assert.Null(observedRegistry);
        Assert.Equal(imgA1.ContentId, observedTopContentId);
        Assert.Equal(imgA1.ContentId, observedLayerAContentId);
        Assert.Null(observedLayerMissingImg);
    }

    [Fact]
    public void ImageSourceRegistry_AutoAllocatedKeys_NeverOverwriteExplicitKeys()
    {
        var registry = new ImageSourceRegistry();
        var explicit1 = new DecodedImage(2, 2, MakeSolidRgba(2, 2, 11, 22, 33, 255));
        var explicit2 = new DecodedImage(2, 2, MakeSolidRgba(2, 2, 44, 55, 66, 255));

        registry.Register(ImageKey.FromId(1), explicit1);
        registry.Register(ImageKey.FromId(2), explicit2);

        var pngBytes = PngWriter.Encode(MakeSolidRgba(2, 2, 77, 88, 99, 255), 2, 2);
        var autoKey1 = registry.RegisterEncoded(pngBytes);
        var autoKey2 = registry.Register(new DecodedImage(2, 2, MakeSolidRgba(2, 2, 100, 110, 120, 255)));

        Assert.NotEqual(ImageKey.FromId(1), autoKey1);
        Assert.NotEqual(ImageKey.FromId(2), autoKey1);
        Assert.NotEqual(autoKey1, autoKey2);
        Assert.Equal(4, registry.Count);

        Assert.True(registry.TryGet(ImageKey.FromId(1), out var check1, out _));
        Assert.Equal(explicit1.ContentId, check1!.ContentId);
        Assert.True(registry.TryGet(ImageKey.FromId(2), out var check2, out _));
        Assert.Equal(explicit2.ContentId, check2!.ContentId);
    }

    [Fact]
    public void Pipeline_DevToolsMemoryTelemetry_AndWebGpuDrawImageRoundTrip_StaySynchronized()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend(ImpellerGraphicsApi.Vulkan, RenderExecutionMode.SingleThreaded);
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var imgNode = arena.CreateNode(ElementTag.Image, "Avatar");
        arena.GetLayoutSpec(imgNode) = new NodeLayoutSpec { HasExplicitWidth = true, Width = 64f, HasExplicitHeight = true, Height = 64f };
        arena.GetVisualStyle(imgNode).BorderRadius = 16f;
        arena.AppendChild(root, imgNode);

        var pngBytes = PngWriter.Encode(MakeSolidRgba(40, 30, 22, 119, 255, 255), 40, 30);
        var key = ImageKey.FromUri("app://avatar.png");
        var version = pipeline.Images.RegisterEncoded(key, pngBytes);
        Assert.Equal(1u, version);
        Assert.Equal(1, pipeline.Images.Count);
        Assert.Equal(40 * 30 * 4L, pipeline.Images.TotalDecodedBytes);

        pipeline.SetNodeImage(imgNode, key, ImageFit.Cover, ImageSampling.Nearest);
        Assert.NotNull(pipeline.GetNodeImage(imgNode));

        var m1 = pipeline.TickFrame(root, 400f, 300f);
        Assert.False(m1.Skipped);

        // Second frame hits GPU texture cache
        pipeline.RequestFrame();
        _ = pipeline.TickFrame(root, 400f, 300f);

        var config = new ConfigProvider(new ThemeConfig { Algorithms = [ThemeAlgorithm.Default] });
        var devTools = new DevToolsAgent(arena, pipeline, backend, scheduler, config.StyleCache, () => config.Theme.Value);
        var snap = devTools.CaptureFullSnapshot(root);
        var json = devTools.CaptureSnapshotJson(root);

        const long expectedTexBytes = 40L * 30L * 4L;
        Assert.Equal(1, snap.Memory.GpuCachedTextures);
        Assert.Equal(expectedTexBytes, snap.Memory.GpuTextureMemoryBytes);
        Assert.True(snap.Memory.EstimatedGpuMemoryBytes >= expectedTexBytes);
        Assert.Equal(1, snap.Memory.GpuTextureCacheHits);
        Assert.Equal(1, snap.Memory.GpuTextureCacheMisses);
        Assert.Equal(0, snap.Memory.GpuTextureCacheEvictions);
        Assert.Contains("\"gpuCachedTextures\": 1", json, StringComparison.Ordinal);
        Assert.Contains($"\"gpuTextureMemoryBytes\": {expectedTexBytes}", json, StringComparison.Ordinal);

        // Destroying node prunes per-node image spec cleanly
        arena.DestroySubtree(imgNode);
        _ = pipeline.TickFrame(root, 400f, 300f);
        Assert.Null(pipeline.GetNodeImage(imgNode));

        // WebGPU binary protocol v2 lossless DrawImage round-trip + malformed payload rejection
        var dl = new DisplayList { ClearColorRgba = 0xFF141414u };
        dl.DrawImage(new LayoutRect(12f, 24f, 180f, 96f), key, ImageFit.Cover, ImageSampling.Nearest, radius: 14f, opacity: 0.85f, imageVersion: 3u);

        using var webBackend = new WebGpuRenderBackend();
        var len = webBackend.EncodeDisplayList(dl, 800f, 600f, 1.5f, expandLayers: false);
        Assert.Equal(len, webBackend.LastEncodedFrame.Length);

        var decoded = WebGpuRenderBackend.DecodeDisplayList(webBackend.LastEncodedFrame);
        Assert.Single(decoded.Commands);
        var cmd = decoded.Commands[0];
        Assert.Equal(DisplayListCommandKind.DrawImage, cmd.Kind);
        Assert.Equal(new LayoutRect(12f, 24f, 180f, 96f), cmd.Rect);
        Assert.Equal(14f, cmd.Radius);
        Assert.Equal(0.85f, cmd.Opacity, precision: 4);
        Assert.Equal(key, cmd.ImageKey);
        Assert.Equal(3u, cmd.ImageVersion);
        Assert.Equal(ImageFit.Cover, cmd.ImageFit);
        Assert.Equal(ImageSampling.Nearest, cmd.ImageSampling);

        // Corrupt ImageFit & ImageSampling rejected
        var badFit = webBackend.LastEncodedFrame.ToArray();
        badFit[^2] = 9;
        Assert.Throws<InvalidDataException>(() => WebGpuRenderBackend.DecodeDisplayList(badFit));

        var badSampling = webBackend.LastEncodedFrame.ToArray();
        badSampling[^1] = 7;
        Assert.Throws<InvalidDataException>(() => WebGpuRenderBackend.DecodeDisplayList(badSampling));
    }

    [Fact]
    public void ImageSourceRegistry_LruBudget_EvictsLeastRecentlyUsedRespectsTryGetAndSupportsUnbounded()
    {
        // Default budget aligns with 64 MiB GPU texture cache
        var defaultRegistry = new ImageSourceRegistry();
        Assert.Equal(ImageSourceRegistry.DefaultMaxDecodedBytes, defaultRegistry.MaxDecodedBytes);
        Assert.Equal(64L * 1024L * 1024L, defaultRegistry.MaxDecodedBytes);

        // Each 16x16 RGBA8888 image is 1,024 bytes; budget = 2,048 bytes holds 2 images
        const long tileBytes = 16L * 16L * 4L;
        var registry = new ImageSourceRegistry(maxDecodedBytes: tileBytes * 2);
        var k1 = ImageKey.FromUri("lru://1");
        var k2 = ImageKey.FromUri("lru://2");
        var k3 = ImageKey.FromUri("lru://3");
        var k4 = ImageKey.FromUri("lru://4");

        registry.Register(k1, new DecodedImage(16, 16, MakeSolidRgba(16, 16, 10, 20, 30, 255)));
        registry.Register(k2, new DecodedImage(16, 16, MakeSolidRgba(16, 16, 40, 50, 60, 255)));
        Assert.Equal(2, registry.Count);
        Assert.Equal(tileBytes * 2, registry.TotalDecodedBytes);
        Assert.Equal(0L, registry.EvictionCount);

        // TryPeek on k1 does NOT promote k1; TryGet on k1 DOES promote k1 so k2 becomes the LRU victim
        Assert.True(registry.TryPeek(k1, out _, out _));
        Assert.True(registry.TryGet(k1, out _, out _));

        registry.Register(k3, new DecodedImage(16, 16, MakeSolidRgba(16, 16, 70, 80, 90, 255)));
        Assert.Equal(2, registry.Count);
        Assert.Equal(tileBytes * 2, registry.TotalDecodedBytes);
        Assert.Equal(1L, registry.EvictionCount);
        Assert.True(registry.TryPeek(k1, out _, out _));
        Assert.False(registry.TryPeek(k2, out _, out _));
        Assert.True(registry.TryPeek(k3, out _, out _));

        // Oversized single entry (> MaxDecodedBytes) evicts older entries while staying retrievable itself
        var hugeKey = ImageKey.FromUri("lru://huge");
        var huge = new DecodedImage(32, 32, MakeSolidRgba(32, 32, 200, 100, 50, 255)); // 4,096 B > 2,048 B
        registry.Register(hugeKey, huge);
        Assert.Equal(1, registry.Count);
        Assert.Equal(huge.ByteSize, registry.TotalDecodedBytes);
        Assert.True(registry.TryGet(hugeKey, out var gotHuge, out _));
        Assert.Equal(huge.ContentId, gotHuge!.ContentId);

        // SetMaxDecodedBytes(tileBytes) immediately trims oversized entry and increments MutationVersion
        var verBeforeTrim = registry.MutationVersion;
        registry.SetMaxDecodedBytes(tileBytes);
        Assert.Equal(0, registry.Count);
        Assert.Equal(0L, registry.TotalDecodedBytes);
        Assert.True(registry.MutationVersion > verBeforeTrim);

        // SetMaxDecodedBytes(0) disables automatic LRU eviction (unbounded)
        registry.SetMaxDecodedBytes(0L);
        Assert.Equal(0L, registry.MaxDecodedBytes);
        registry.Register(k1, new DecodedImage(16, 16, MakeSolidRgba(16, 16, 1, 2, 3, 255)));
        registry.Register(k2, new DecodedImage(16, 16, MakeSolidRgba(16, 16, 4, 5, 6, 255)));
        registry.Register(k3, new DecodedImage(16, 16, MakeSolidRgba(16, 16, 7, 8, 9, 255)));
        registry.Register(k4, new DecodedImage(16, 16, MakeSolidRgba(16, 16, 10, 11, 12, 255)));
        Assert.Equal(4, registry.Count);
        Assert.Equal(tileBytes * 4, registry.TotalDecodedBytes);
    }

    [Fact]
    public void DesktopSession_AppliesConfiguredImageAndTextureCacheBudgets()
    {
        var opts = new WowUI.Desktop.WowUIDesktopOptions
        {
            Headless = true,
            MaxImageCacheBytes = 8L * 1024L * 1024L,
            MaxTextureCacheBytes = 16L * 1024L * 1024L
        };
        var cloned = opts.Clone();
        Assert.Equal(8L * 1024L * 1024L, cloned.MaxImageCacheBytes);
        Assert.Equal(16L * 1024L * 1024L, cloned.MaxTextureCacheBytes);

        var builder = WowUI.Desktop.WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.MaxImageCacheBytes = 4096L;
        builder.Window.MaxTextureCacheBytes = 12L * 1024L * 1024L;
        using var app = builder.Build();
        var exitCode = app.Run(session =>
        {
            Assert.Equal(4096L, session.Pipeline.Images.MaxDecodedBytes);
            return 0;
        });
        Assert.Equal(0, exitCode);
    }
}

[Collection(nameof(AllocationTestGroup))]
public sealed class RenderImageTextureZeroAllocTests(ITestOutputHelper output)
{
    private sealed class CountingBackend : IRenderBackend
    {
        public int Commands { get; private set; }
        public string BackendName => nameof(CountingBackend);
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
            => Commands += displayList.CommandCount;
        public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);
        public void Dispose() { }
    }

    [Fact]
    public void TickFrame_WithNodeImage_SteadyStateAllocatesZeroBytes()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var imgNode = arena.CreateNode(ElementTag.Image, "Banner");
        arena.GetLayoutSpec(imgNode) = new NodeLayoutSpec { HasExplicitWidth = true, Width = 320f, HasExplicitHeight = true, Height = 180f };
        arena.GetVisualStyle(imgNode).BorderRadius = 12f;
        arena.AppendChild(root, imgNode);

        using var backend = new CountingBackend();
        var pipeline = new RenderFramePipeline(arena, new ReactiveScheduler(), new FlexLayoutEngine(), backend);
        var key = ImageKey.FromUri("zeroalloc://banner");
        var pixels = new byte[16 * 16 * 4];
        pipeline.SetNodeImage(imgNode, key, new DecodedImage(16, 16, pixels), ImageFit.Cover, ImageSampling.Linear);

        var first = pipeline.TickFrame(root, 800f, 600f);
        Assert.False(first.Skipped);
        Assert.True(first.DrawCommands >= 1);

        for (var i = 0; i < 64; i++)
        {
            pipeline.RequestFrame();
            _ = pipeline.TickFrame(root, 800f, 600f);
        }

        var g0Before = GC.CollectionCount(0);
        var g1Before = GC.CollectionCount(1);
        var g2Before = GC.CollectionCount(2);
        var bytesBefore = GC.GetAllocatedBytesForCurrentThread();
        long peakFrameBytes = 0;
        const int frames = 200;
        for (var i = 0; i < frames; i++)
        {
            pipeline.RequestFrame();
            var m = pipeline.TickFrame(root, 800f, 600f);
            peakFrameBytes = Math.Max(peakFrameBytes, m.ManagedAllocatedBytesDelta);
        }
        var totalBytes = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;
        var g0 = GC.CollectionCount(0) - g0Before;
        var g1 = GC.CollectionCount(1) - g1Before;
        var g2 = GC.CollectionCount(2) - g2Before;

        output.WriteLine($"Image steady repaint ({frames} frames): total={totalBytes} B, peak={peakFrameBytes} B/frame, GC=({g0}/{g1}/{g2})");
        Assert.Equal(0L, totalBytes);
        Assert.Equal(0L, peakFrameBytes);
        Assert.Equal(0, g0);
        Assert.Equal(0, g1);
        Assert.Equal(0, g2);
    }
}
