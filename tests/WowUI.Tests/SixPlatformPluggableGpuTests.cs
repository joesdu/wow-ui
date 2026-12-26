using System.Buffers.Binary;
using System.Text;
using Microsoft.Extensions.Logging;
using WowUI.AntDesign;
using WowUI.AntDesign.Mobile;
using WowUI.Browser;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Layout;
using WowUI.Mobile;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Browser;
using WowUI.Platform.Mobile.Android;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Gpu;
using WowUI.Rendering.Impeller;
using WowUI.Rendering.Web;
using WowUI.Style;
using Xunit;
using DisposableBag = WowUI.Core.DisposableBag;

namespace WowUI.Tests;

/// <summary>
/// MEM-06 through MEM-09 verification tests covering all 6 target platforms under the unified
/// pluggable <c>WowUI.Rendering.Gpu</c> default rendering engine (<c>D-14</c>):
/// <list type="bullet">
///   <item>Browser WebGL 2.0 SDF batch device + <c>BrowserCanvasTextEngine</c> (ASCII, CJK, Color Emoji, 0 KB font download) + opt-in <c>UseSkiaWasm()</c></item>
///   <item>Mobile (<c>WowUI.Mobile</c>) default <c>WowUI.Rendering.Gpu</c> (Android GLES3 / iOS Metal) + opt-in <c>UseImpeller()</c> + custom <c>UseRenderBackend()</c></item>
///   <item>Pure C# <c>ttcf</c> (<c>.ttc</c>) TrueType Collection parsing, <c>COLR</c>/<c>CPAL</c> v0 multi-layer color glyph rasterization, and zero-LOH <c>MemoryMappedFile</c> loading</item>
///   <item><c>AppleCoreTextEngine</c> non-Apple runtime safety and pure <c>[LibraryImport]</c> AOT source audit</item>
/// </list>
/// </summary>
public sealed class SixPlatformPluggableGpuTests
{
    [Fact]
    public void BrowserHost_DefaultsToWebGl2GpuWithCanvasSystemTypography_AndSupportsOptInSkiaWasmAndCustomBackend()
    {
        // 1. Default WowUIBrowserApplication uses WowUI.Rendering.Gpu (WebGL 2.0 + BrowserCanvasTextEngine) with zero SkiaSharp
        var jsHost = new InMemoryBrowserJsHost
        {
            SupportsWebGl2 = true,
            AutoFlushAnimationFrames = false
        };

        var gpuBuilder = WowUIBrowserApplication.CreateBuilder();
        gpuBuilder.Logging.ClearProviders();
        gpuBuilder.ConfigureBrowser(b =>
        {
            b.Width = 640f;
            b.Height = 360f;
            b.DevicePixelRatio = 2f;
            b.JsHost = jsHost;
        });
        gpuBuilder.UseAntDesign();

        using (var gpuApp = gpuBuilder.Build())
        using (var gpuSession = gpuApp.CreateSession<BrowserRichShowcaseView>())
        {
            var gpuBackend = Assert.IsType<GpuRenderBackend>(gpuSession.Backend);
            Assert.Contains("WebGL 2.0 Live GPU", gpuBackend.BackendName, StringComparison.Ordinal);

            var frame1 = gpuSession.RenderFrame(forceRender: true);
            Assert.False(frame1.Skipped);
            Assert.True(frame1.DrawCommands > 0);
            Assert.True(jsHost.WebGl2PresentedFrameCount >= 1);

            var lightCap = gpuSession.CaptureRenderedFrame();
            Assert.True(lightCap.Succeeded);
            Assert.Equal(1280, lightCap.Frame.Width);
            Assert.Equal(720, lightCap.Frame.Height);

            gpuSession.ApplyTheme();
            using (gpuSession.EnterSchedulerScope())
            {
                var cfg = (ConfigProvider)gpuApp.Services.GetService(typeof(ConfigProvider))!;
                cfg.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
            }
            var frame2 = gpuSession.RenderFrame(forceRender: true);
            Assert.False(frame2.Skipped);
            var darkCap = gpuSession.CaptureRenderedFrame();
            Assert.True(darkCap.Succeeded);
            Assert.False(lightCap.Frame.Pixels.AsSpan().SequenceEqual(darkCap.Frame.Pixels));
        }

        // 2. Opt-in builder.UseSkiaWasm() switches seamlessly to SkiaWasmRenderBackend
        var skiaJsHost = new InMemoryBrowserJsHost { AutoFlushAnimationFrames = false };
        var skiaBuilder = WowUIBrowserApplication.CreateBuilder();
        skiaBuilder.Logging.ClearProviders();
        skiaBuilder.ConfigureBrowser(b =>
        {
            b.Width = 400f;
            b.Height = 240f;
            b.DevicePixelRatio = 1f;
            b.JsHost = skiaJsHost;
        });
        skiaBuilder.UseSkiaWasm();
        skiaBuilder.UseAntDesign();

        using (var skiaApp = skiaBuilder.Build())
        using (var skiaSession = skiaApp.CreateSession<BrowserRichShowcaseView>())
        {
            var skia = Assert.IsType<SkiaWasmRenderBackend>(skiaSession.Backend);
            Assert.Same(skia, skiaSession.GetSkiaBackend());
            _ = skiaSession.RenderFrame(forceRender: true);
            Assert.True(skiaJsHost.RgbaPresentedFrameCount >= 1);
        }

        // 3. Custom user IWowUIRenderBackendFactory works via builder.UseRenderBackend(...)
        var customBuilder = WowUIBrowserApplication.CreateBuilder();
        customBuilder.Logging.ClearProviders();
        customBuilder.UseRenderBackend(static (surface, opts) => new CustomStubBackend("CustomWebGpu", opts.ExecutionMode), "CustomWebGpu");
        using (var customApp = customBuilder.Build())
        using (var customSession = customApp.CreateSession<BrowserRichShowcaseView>())
        {
            Assert.Equal("CustomWebGpu", customSession.Backend.BackendName);
        }
    }

    [Fact]
    public void MobileHost_DefaultsToGpuRendererOnAndroidAndIos_AndSupportsOptInImpellerAndSurfaceRecovery()
    {
        // 1. Android default WowUIMobileApplication uses GpuRenderBackend and selects OpenGL ES 3.0 directly (PreferNativeVulkan = false)
        var androidBuilder = WowUIMobileApplication.CreateBuilder();
        androidBuilder.Logging.ClearProviders();
        androidBuilder.ConfigureMobile(m => m.Platform = TargetPlatformKind.Android);
        androidBuilder.UseAntDesignMobile();

        using (var androidApp = androidBuilder.Build())
        using (var androidSession = androidApp.CreateSession<MobileGpuTestView>())
        {
            var gpuBackend = Assert.IsType<GpuRenderBackend>(androidSession.Backend);
            Assert.StartsWith("WowUI.Gpu", gpuBackend.BackendName, StringComparison.Ordinal);

            androidSession.Platform.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
            androidSession.Platform.OnSurfaceCreated(0x3101, physicalWidth: 1080, physicalHeight: 2400, scaleFactor: 3f);
            Assert.Equal(AndroidGraphicsBackendKind.OpenGles3, androidSession.Platform.AndroidHost!.ActiveBackendKind);

            var f1 = androidSession.RenderFrame(forceRender: true);
            Assert.False(f1.Skipped);
            Assert.True(f1.DrawCommands > 0);

            // SurfaceDestroyed -> SurfaceRecreated preserves session & backend cleanly
            androidSession.Platform.OnSurfaceDestroyed();
            var lost = androidSession.RenderFrame(forceRender: true);
            Assert.Equal(0, lost.DrawCommands);

            androidSession.Platform.OnSurfaceCreated(0x3102, physicalWidth: 1080, physicalHeight: 2400, scaleFactor: 3f);
            var f2 = androidSession.RenderFrame(forceRender: true);
            Assert.False(f2.Skipped);
            Assert.True(f2.DrawCommands > 0);
        }

        // 2. iOS default WowUIMobileApplication uses GpuRenderBackend
        var iosBuilder = WowUIMobileApplication.CreateBuilder();
        iosBuilder.Logging.ClearProviders();
        iosBuilder.ConfigureMobile(m => m.Platform = TargetPlatformKind.IOS);
        iosBuilder.UseAntDesignMobile();

        using (var iosApp = iosBuilder.Build())
        using (var iosSession = iosApp.CreateSession<MobileGpuTestView>())
        {
            Assert.IsType<GpuRenderBackend>(iosSession.Backend);
            iosSession.Platform.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
            iosSession.Platform.OnSurfaceCreated(0x4101, physicalWidth: 1179, physicalHeight: 2556, scaleFactor: 3f);
            var iosFrame = iosSession.RenderFrame(forceRender: true);
            Assert.False(iosFrame.Skipped);
            Assert.True(iosFrame.DrawCommands > 0);
        }

        // 3. Opt-in builder.UseImpeller() switches WowUIMobileApplication to ImpellerRenderBackend
        var impellerBuilder = WowUIMobileApplication.CreateBuilder();
        impellerBuilder.Logging.ClearProviders();
        impellerBuilder.ConfigureMobile(m => m.Platform = TargetPlatformKind.Android);
        impellerBuilder.UseImpeller();
        using (var impApp = impellerBuilder.Build())
        using (var impSession = impApp.CreateSession<MobileGpuTestView>())
        {
            Assert.IsType<ImpellerRenderBackend>(impSession.Backend);
        }
    }

    [Fact]
    public void TrueTypeFontParser_SupportsTtcCollections_ColrCpalV0ColorGlyphs_AndZeroLohMemoryMappedFiles()
    {
        var ttcBytes = BuildSyntheticTtcWithColrCpal();

        // 1. Collection face count & distinct face parsing from a 2-face ttcf (.ttc) buffer
        Assert.Equal(2, TrueTypeFontParser.GetCollectionFaceCount(ttcBytes));
        Assert.Equal(0, TrueTypeFontParser.GetCollectionFaceCount([1, 2, 3, 4]));

        Assert.True(TrueTypeFontParser.TryReadFamilyName(ttcBytes, out var fam0, faceIndex: 0));
        Assert.True(TrueTypeFontParser.TryReadFamilyName(ttcBytes, out var fam1, faceIndex: 1));
        Assert.Equal("WowTestSans", fam0);
        Assert.Equal("WowTestEmoji", fam1);
        Assert.False(TrueTypeFontParser.TryOpenMemory(ttcBytes, 1u, out _, faceIndex: 2));

        // 2. COLR v0 + CPAL v0 multi-layer color glyph rasterization on face 1
        Assert.True(TrueTypeFontParser.TryOpenMemory(ttcBytes, 2u, out var emojiFace, faceIndex: 1));
        using (emojiFace)
        {
            Assert.True(emojiFace!.HasColorTable);
            var rocketGid = emojiFace.MapCodePointToGlyphIndex(0x1F680);
            Assert.NotEqual((ushort)0, rocketGid);
            Assert.True(emojiFace.HasColorGlyph(rocketGid));

            var ok = emojiFace.TryRasterizeColorGlyph(
                codePoint: 0x1F680,
                pixelHeight: 32f,
                out var rgba,
                out var w,
                out var h,
                out _,
                out _,
                out var adv);
            Assert.True(ok);
            Assert.True(w > 4 && h > 4);
            Assert.Equal(w * h * 4, rgba.Length);
            Assert.True(adv > 8f);

            // Verify non-grayscale color pixels (CPAL layer 0 is Red #FF2020, layer 1 is Cyan #00D0FF)
            var coloredPixels = 0;
            for (var i = 0; i < rgba.Length; i += 4)
            {
                if (rgba[i + 3] > 0 && (rgba[i] != rgba[i + 1] || rgba[i + 1] != rgba[i + 2]))
                {
                    coloredPixels++;
                }
            }
            Assert.True(coloredPixels > 10, $"Expected multi-layer colored pixels from COLR/CPAL v0, got {coloredPixels}.");
        }

        // 3. Zero-LOH MemoryMappedFile disk font loading + clean handle release on Dispose()
        var tempTtcPath = Path.Combine(Path.GetTempPath(), $"wowui-font-mmap-{Guid.NewGuid():N}.ttc");
        File.WriteAllBytes(tempTtcPath, ttcBytes);
        try
        {
            Assert.True(TrueTypeFontParser.TryOpenFile(tempTtcPath, 3u, out var mappedFace, out var len, faceIndex: 1));
            using (mappedFace)
            {
                Assert.Equal(ttcBytes.Length, len);
                Assert.True(mappedFace!.IsMemoryMapped);
                Assert.True(mappedFace.TryRasterizeColorGlyph(0x1F680, 24f, out var px, out var mw, out var mh, out _, out _, out _));
                Assert.Equal(mw * mh * 4, px.Length);
            }

            // Disposing mappedFace must release OS file mapping immediately so File.Delete succeeds on Windows
            File.Delete(tempTtcPath);
            Assert.False(File.Exists(tempTtcPath));
        }
        finally
        {
            if (File.Exists(tempTtcPath))
            {
                File.Delete(tempTtcPath);
            }
        }
    }

    [Fact]
    public void AppleCoreTextEngine_IsSafeOnNonAppleHosts_AndUsesPureLibraryImportZeroReflection()
    {
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsIOS())
        {
            Assert.False(AppleCoreTextEngine.TryCreate(options: null, out var engine));
            Assert.Null(engine);
        }

        var repoRoot = FindRepoRoot();
        var coreTextPath = Path.Combine(repoRoot, "src", "WowUI.Rendering.Gpu", "Typography", "AppleCoreTextEngine.cs");
        Assert.True(File.Exists(coreTextPath));
        var src = File.ReadAllText(coreTextPath, Encoding.UTF8);

        Assert.Contains("[LibraryImport(", src, StringComparison.Ordinal);
        Assert.Contains("CTFontCreateForString", src, StringComparison.Ordinal);
        Assert.Contains("CTFontDrawGlyphs", src, StringComparison.Ordinal);
        Assert.Contains("CTFontManagerCreateFontDescriptorFromData", src, StringComparison.Ordinal);
        Assert.DoesNotContain("[DllImport", src, StringComparison.Ordinal);
        Assert.DoesNotContain("GetType().GetProperty", src, StringComparison.Ordinal);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "WowUI.slnx"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Could not locate WowUI.slnx.");
    }

    /// <summary>
    /// Synthesizes a valid minimal 2-face OpenType <c>ttcf</c> (<c>.ttc</c>) binary containing:
    /// glyph 0 (<c>.notdef</c>), glyph 1 (outer box <c>[0,0]..[800,800]</c>), glyph 2 (inner box <c>[200,200]..[600,600]</c>),
    /// glyph 3 (base color emoji mapped to <c>U+1F680</c> via format-12 <c>cmap</c>), plus <c>CPAL</c> v0 and <c>COLR</c> v0 tables.
    /// </summary>
    private static byte[] BuildSyntheticTtcWithColrCpal()
    {
        // Build shared tables: head (54B), hhea (36B), maxp (32B), hmtx (16B), cmap (format 12, 40B), loca (short, 10B), glyf, CPAL, COLR, and two name tables.
        var head = new byte[54];
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(0, 4), 0x00010000u);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(18, 2), 1000); // unitsPerEm = 1000
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(36, 2), 0);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(38, 2), 0);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(40, 2), 800);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(42, 2), 800);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(50, 2), 0); // indexToLocFormat = 0 (short offsets / 2)

        var hhea = new byte[36];
        BinaryPrimitives.WriteUInt32BigEndian(hhea.AsSpan(0, 4), 0x00010000u);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(4, 2), 800);   // ascent
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(6, 2), -200);  // descent
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34, 2), 4);   // numberOfHMetrics = 4

        var maxp = new byte[32];
        BinaryPrimitives.WriteUInt32BigEndian(maxp.AsSpan(0, 4), 0x00010000u);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(4, 2), 4);    // numGlyphs = 4

        var hmtx = new byte[16];
        for (var g = 0; g < 4; g++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(hmtx.AsSpan(g * 4, 2), 900); // advanceWidth = 900
            BinaryPrimitives.WriteInt16BigEndian(hmtx.AsSpan(g * 4 + 2, 2), 0);
        }

        // Glyphs: g0 = empty, g1 = box(0,0..800,800), g2 = box(200,200..600,600), g3 = box(0,0..800,800)
        var g1 = BuildSimpleRectGlyph(0, 0, 800, 800);
        var g2 = BuildSimpleRectGlyph(200, 200, 600, 600);
        var g3 = BuildSimpleRectGlyph(0, 0, 800, 800);
        var glyf = new byte[g1.Length + g2.Length + g3.Length];
        g1.CopyTo(glyf, 0);
        g2.CopyTo(glyf, g1.Length);
        g3.CopyTo(glyf, g1.Length + g2.Length);

        var loca = new byte[10]; // 5 ushort entries (offset / 2): g0=0, g1=0, g2=len1/2, g3=(len1+len2)/2, end=(len1+len2+len3)/2
        BinaryPrimitives.WriteUInt16BigEndian(loca.AsSpan(0, 2), 0);
        BinaryPrimitives.WriteUInt16BigEndian(loca.AsSpan(2, 2), 0);
        BinaryPrimitives.WriteUInt16BigEndian(loca.AsSpan(4, 2), (ushort)(g1.Length / 2));
        BinaryPrimitives.WriteUInt16BigEndian(loca.AsSpan(6, 2), (ushort)((g1.Length + g2.Length) / 2));
        BinaryPrimitives.WriteUInt16BigEndian(loca.AsSpan(8, 2), (ushort)(glyf.Length / 2));

        // cmap with format 12 subtable mapping 'A' (0x41) -> glyph 1 and U+1F680 -> glyph 3
        var cmap = new byte[4 + 8 + 16 + 2 * 12];
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(0, 2), 0);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(2, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(4, 2), 3);  // platform 3 (Windows)
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(6, 2), 10); // encoding 10 (UCS-4)
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(8, 4), 12u);
        // Format 12 header at offset 12
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(12, 2), 12);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(16, 4), 16u + 24u);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(24, 4), 2u); // 2 groups
        // Group 0: 0x41..0x41 -> glyph 1
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(28, 4), 0x41u);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(32, 4), 0x41u);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(36, 4), 1u);
        // Group 1: 0x1F680..0x1F680 -> glyph 3
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(40, 4), 0x1F680u);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(44, 4), 0x1F680u);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(48, 4), 3u);

        // CPAL v0: 1 palette with 2 BGRA entries: [0] = BGRA(0x20, 0x20, 0xFF, 0xFF) Red, [1] = BGRA(0xFF, 0xD0, 0x00, 0xFF) Cyan
        var cpal = new byte[14 + 8];
        BinaryPrimitives.WriteUInt16BigEndian(cpal.AsSpan(0, 2), 0);  // version 0
        BinaryPrimitives.WriteUInt16BigEndian(cpal.AsSpan(2, 2), 2);  // numPaletteEntries = 2
        BinaryPrimitives.WriteUInt16BigEndian(cpal.AsSpan(4, 2), 1);  // numPalettes = 1
        BinaryPrimitives.WriteUInt16BigEndian(cpal.AsSpan(6, 2), 2);  // numColorRecords = 2
        BinaryPrimitives.WriteUInt32BigEndian(cpal.AsSpan(8, 4), 14u);// colorRecordsArrayOffset = 14
        BinaryPrimitives.WriteUInt16BigEndian(cpal.AsSpan(12, 2), 0); // palette[0] first color index = 0
        cpal[14] = 0x20; cpal[15] = 0x20; cpal[16] = 0xFF; cpal[17] = 0xFF;
        cpal[18] = 0xFF; cpal[19] = 0xD0; cpal[20] = 0x00; cpal[21] = 0xFF;

        // COLR v0: 1 BaseGlyphRecord (glyph 3 -> firstLayer=0, numLayers=2), 2 LayerRecords: (g1, pal 0), (g2, pal 1)
        var colr = new byte[14 + 6 + 8];
        BinaryPrimitives.WriteUInt16BigEndian(colr.AsSpan(0, 2), 0);  // version 0
        BinaryPrimitives.WriteUInt16BigEndian(colr.AsSpan(2, 2), 1);  // numBaseGlyphRecords = 1
        BinaryPrimitives.WriteUInt32BigEndian(colr.AsSpan(4, 4), 14u);// baseGlyphRecordsOffset = 14
        BinaryPrimitives.WriteUInt32BigEndian(colr.AsSpan(8, 4), 20u);// layerRecordsOffset = 20
        BinaryPrimitives.WriteUInt16BigEndian(colr.AsSpan(12, 2), 2); // numLayerRecords = 2
        // BaseGlyphRecord[0]
        BinaryPrimitives.WriteUInt16BigEndian(colr.AsSpan(14, 2), 3); // glyphId = 3
        BinaryPrimitives.WriteUInt16BigEndian(colr.AsSpan(16, 2), 0); // firstLayerIndex = 0
        BinaryPrimitives.WriteUInt16BigEndian(colr.AsSpan(18, 2), 2); // numLayers = 2
        // LayerRecord[0] & [1]
        BinaryPrimitives.WriteUInt16BigEndian(colr.AsSpan(20, 2), 1); // layerGlyphId = 1
        BinaryPrimitives.WriteUInt16BigEndian(colr.AsSpan(22, 2), 0); // paletteIndex = 0
        BinaryPrimitives.WriteUInt16BigEndian(colr.AsSpan(24, 2), 2); // layerGlyphId = 2
        BinaryPrimitives.WriteUInt16BigEndian(colr.AsSpan(26, 2), 1); // paletteIndex = 1

        var name0 = BuildNameTable("WowTestSans");
        var name1 = BuildNameTable("WowTestEmoji");

        // Assemble TTC header (20 bytes) + Face 0 directory (8 tables: 12 + 8*16 = 140B) + Face 1 directory (10 tables: 12 + 10*16 = 172B) + table payloads
        using var ms = new MemoryStream();
        const int ttcHeaderLen = 20;
        const int dir0Offset = ttcHeaderLen;
        const int dir0Len = 12 + 8 * 16;
        const int dir1Offset = dir0Offset + dir0Len;
        const int dir1Len = 12 + 10 * 16;
        var curOffset = dir1Offset + dir1Len;

        (uint Tag, byte[] Data)[] allPayloads =
        [
            (0x636D6170u, cmap),
            (0x676C7966u, glyf),
            (0x68656164u, head),
            (0x68686561u, hhea),
            (0x686D7478u, hmtx),
            (0x6C6F6361u, loca),
            (0x6D617870u, maxp),
            (0x434F4C52u, colr),
            (0x4350414Cu, cpal),
            (0x6E616D30u, name0),
            (0x6E616D31u, name1)
        ];

        var offsets = new Dictionary<uint, (int Offset, int Length)>();
        foreach (var (tag, bytes) in allPayloads)
        {
            offsets[tag] = (curOffset, bytes.Length);
            curOffset += (bytes.Length + 3) & ~3;
        }

        var buf = new byte[curOffset];
        // TTC header: 'ttcf', version 1.0, numFonts = 2, offsets = [dir0Offset, dir1Offset]
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(0, 4), 0x74746366u);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(4, 4), 0x00010000u);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(8, 4), 2u);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(12, 4), (uint)dir0Offset);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(16, 4), (uint)dir1Offset);

        (uint Tag, (int Offset, int Length) Entry)[] face0Tables =
        [
            (0x636D6170u, offsets[0x636D6170u]),
            (0x676C7966u, offsets[0x676C7966u]),
            (0x68656164u, offsets[0x68656164u]),
            (0x68686561u, offsets[0x68686561u]),
            (0x686D7478u, offsets[0x686D7478u]),
            (0x6C6F6361u, offsets[0x6C6F6361u]),
            (0x6D617870u, offsets[0x6D617870u]),
            (0x6E616D65u, offsets[0x6E616D30u])
        ];

        (uint Tag, (int Offset, int Length) Entry)[] face1Tables =
        [
            (0x434F4C52u, offsets[0x434F4C52u]),
            (0x4350414Cu, offsets[0x4350414Cu]),
            (0x636D6170u, offsets[0x636D6170u]),
            (0x676C7966u, offsets[0x676C7966u]),
            (0x68656164u, offsets[0x68656164u]),
            (0x68686561u, offsets[0x68686561u]),
            (0x686D7478u, offsets[0x686D7478u]),
            (0x6C6F6361u, offsets[0x6C6F6361u]),
            (0x6D617870u, offsets[0x6D617870u]),
            (0x6E616D65u, offsets[0x6E616D31u])
        ];

        WriteSfntDirectory(buf.AsSpan(dir0Offset, dir0Len), face0Tables);
        WriteSfntDirectory(buf.AsSpan(dir1Offset, dir1Len), face1Tables);

        foreach (var (tag, bytes) in allPayloads)
        {
            bytes.CopyTo(buf, offsets[tag].Offset);
        }

        return buf;
    }

    private static void WriteSfntDirectory(Span<byte> dest, (uint Tag, (int Offset, int Length) Entry)[] tables)
    {
        Array.Sort(tables, static (a, b) => a.Tag.CompareTo(b.Tag));
        BinaryPrimitives.WriteUInt32BigEndian(dest[..4], 0x00010000u);
        BinaryPrimitives.WriteUInt16BigEndian(dest.Slice(4, 2), (ushort)tables.Length);
        for (var i = 0; i < tables.Length; i++)
        {
            var rec = dest.Slice(12 + i * 16, 16);
            BinaryPrimitives.WriteUInt32BigEndian(rec[..4], tables[i].Tag);
            BinaryPrimitives.WriteUInt32BigEndian(rec.Slice(4, 4), 0u);
            BinaryPrimitives.WriteUInt32BigEndian(rec.Slice(8, 4), (uint)tables[i].Entry.Offset);
            BinaryPrimitives.WriteUInt32BigEndian(rec.Slice(12, 4), (uint)tables[i].Entry.Length);
        }
    }

    private static byte[] BuildNameTable(string familyName)
    {
        var strBytes = Encoding.BigEndianUnicode.GetBytes(familyName);
        var buf = new byte[6 + 12 + strBytes.Length];
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(0, 2), 0);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(2, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(4, 2), 18);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(6, 2), 3); // Windows
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(8, 2), 1); // Unicode BMP
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(10, 2), 0x0409);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(12, 2), 1); // Name ID 1 = Font Family
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(14, 2), (ushort)strBytes.Length);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(16, 2), 0);
        strBytes.CopyTo(buf, 18);
        return buf;
    }

    private static byte[] BuildSimpleRectGlyph(short xMin, short yMin, short xMax, short yMax)
    {
        // 1 contour, 4 on-curve points: (xMin,yMin) -> (xMin,yMax) -> (xMax,yMax) -> (xMax,yMin)
        // Header (10B) + endPts[1] (2B) + instructionLen (2B) + 4 flags (4B) + 4 short X deltas (8B) + 4 short Y deltas (8B) = 34B (even for short loca!)
        var g = new byte[34];
        BinaryPrimitives.WriteInt16BigEndian(g.AsSpan(0, 2), 1); // numberOfContours = 1
        BinaryPrimitives.WriteInt16BigEndian(g.AsSpan(2, 2), xMin);
        BinaryPrimitives.WriteInt16BigEndian(g.AsSpan(4, 2), yMin);
        BinaryPrimitives.WriteInt16BigEndian(g.AsSpan(6, 2), xMax);
        BinaryPrimitives.WriteInt16BigEndian(g.AsSpan(8, 2), yMax);
        BinaryPrimitives.WriteUInt16BigEndian(g.AsSpan(10, 2), 3); // endPt = 3
        BinaryPrimitives.WriteUInt16BigEndian(g.AsSpan(12, 2), 0); // instructionLength = 0
        // Flags: bit 0 = OnCurve (1), bit 1/2 = 0 (2-byte signed deltas)
        g[14] = 0x01;
        g[15] = 0x01;
        g[16] = 0x01;
        g[17] = 0x01;
        // X deltas: xMin, 0, (xMax - xMin), 0
        BinaryPrimitives.WriteInt16BigEndian(g.AsSpan(18, 2), xMin);
        BinaryPrimitives.WriteInt16BigEndian(g.AsSpan(20, 2), 0);
        BinaryPrimitives.WriteInt16BigEndian(g.AsSpan(22, 2), (short)(xMax - xMin));
        BinaryPrimitives.WriteInt16BigEndian(g.AsSpan(24, 2), 0);
        // Y deltas: yMin, (yMax - yMin), 0, (yMin - yMax)
        BinaryPrimitives.WriteInt16BigEndian(g.AsSpan(26, 2), yMin);
        BinaryPrimitives.WriteInt16BigEndian(g.AsSpan(28, 2), (short)(yMax - yMin));
        BinaryPrimitives.WriteInt16BigEndian(g.AsSpan(30, 2), 0);
        BinaryPrimitives.WriteInt16BigEndian(g.AsSpan(32, 2), (short)(yMin - yMax));
        return g;
    }

    public sealed class BrowserRichShowcaseView : WowComponent
    {
        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, "browser-gpu-root");
            StyleResolver.SetInlineStyle(ctx.Arena, root, new StyleDeclaration
            {
                Padding = new EdgeInsets(16f, 16f, 16f, 16f),
                Gap = 10f
            });

            var title = ctx.CreateElement(ElementTag.Text, "browser-gpu-title");
            ctx.Arena.SetText(title, "WowUI WebGL2 SDF 你好世界 🚀");
            ctx.AttachChild(root, title);

            var btn = new AntButton { Type = AntButtonType.Primary, Text = "WebGL2 1x SDF" };
            ctx.MountChild(btn, root, ref disposables);
            return root;
        }
    }

    public sealed class MobileGpuTestView : WowComponent
    {
        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, "mobile-gpu-root");
            var label = ctx.CreateElement(ElementTag.Text, "mobile-gpu-label");
            ctx.Arena.SetText(label, "WowUI Mobile 1x GPU 移动端 🚀");
            ctx.AttachChild(root, label);

            var btn = new AdmButton { Color = AdmButtonColor.Primary, Text = "Tap GPU" };
            ctx.MountChild(btn, root, ref disposables);
            return root;
        }
    }

    private sealed class CustomStubBackend(string name, RenderExecutionMode mode) : IRenderBackend
    {
        public string BackendName => name;
        public RenderExecutionMode ExecutionMode => mode;
        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor) { }
        public GpuCacheStats GetCacheStats() => default;
        public void Dispose() { }
    }
}
