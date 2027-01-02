using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WowUI.Core;
using WowUI.Demo.Mobile;
using WowUI.Desktop;
using WowUI.Hosting;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Platform.Mobile.Android;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Gpu;
using WowUI.Rendering.Impeller;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

[CollectionDefinition(nameof(MobileHostStaticStateGroup), DisableParallelization = true)]
public sealed class MobileHostStaticStateGroup;

/// <summary>
/// Verification suite for <c>WowUI.Rendering.Gpu</c> (<c>MEM-04</c>/<c>MEM-05</c>): default pluggable engine selection,
/// <c>UseGpuRenderer()</c> / <c>UseImpeller()</c> / custom <c>UseRenderBackend(...)</c> switching, analytical SVG vector
/// coverage rasterization, dynamic R8/RGBA8 shelf atlas packing, and compilation of all 19 <see cref="DisplayListCommandKind"/> commands.
/// </summary>
[Collection(nameof(MobileHostStaticStateGroup))]
public sealed class GpuRenderBackendTests
{
    [Fact]
    public void DesktopBuilder_DefaultsToWowUiGpu_AndAllowsSwitchingToImpellerOrCustomEngine()
    {
        // 1. Out-of-the-box default is WowUI.Rendering.Gpu
        var defaultBuilder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        using (var defaultApp = defaultBuilder.Build())
        {
            var factory = defaultApp.Services.GetRequiredService<IWowUIRenderBackendFactory>();
            Assert.IsType<GpuRenderBackendFactory>(factory);
            Assert.Equal("WowUI.Gpu", factory.EngineName);
        }

        // 2. builder.UseImpeller() switches to NImpeller
        var impellerBuilder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        impellerBuilder.UseImpeller();
        using (var impellerApp = impellerBuilder.Build())
        {
            var factory = impellerApp.Services.GetRequiredService<IWowUIRenderBackendFactory>();
            Assert.IsType<ImpellerRenderBackendFactory>(factory);
        }

        // 3. builder.UseGpuRenderer(...) switches back and applies custom options
        var gpuBuilder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        gpuBuilder.UseImpeller();
        gpuBuilder.UseGpuRenderer(o =>
        {
            o.MaxTextureCacheBytes = 12L * 1024 * 1024;
            o.TrimCachesOnMinimize = true;
        });
        using (var gpuApp = gpuBuilder.Build())
        {
            var factory = gpuApp.Services.GetRequiredService<IWowUIRenderBackendFactory>();
            Assert.IsType<GpuRenderBackendFactory>(factory);
            using var backend = factory.CreateBackend(
                NativeRenderSurface.CreateHeadless(800, 600, 1f),
                new RenderBackendCreationOptions(RenderExecutionMode.SingleThreaded));
            Assert.IsType<GpuRenderBackend>(backend);
            Assert.Equal(12L * 1024 * 1024, backend.MaxTextureCacheBytes);
        }

        // 4. Custom user rendering engine via builder.UseRenderBackend(...)
        var customCreated = 0;
        var customBuilder = WowUIDesktopApplication.CreateBuilder(["--headless"]);
        customBuilder.Logging.ClearProviders();
        customBuilder.UseRenderBackend(
            (surface, opts) =>
            {
                customCreated++;
                return new CustomMockBackend(opts.ExecutionMode, surface.PhysicalWidth, surface.PhysicalHeight);
            },
            engineName: "MyCustomDx12Engine");

        using (var customApp = customBuilder.Build())
        {
            var factory = customApp.Services.GetRequiredService<IWowUIRenderBackendFactory>();
            Assert.Equal("MyCustomDx12Engine", factory.EngineName);
            using var created = factory.CreateBackend(
                NativeRenderSurface.CreateHeadless(1024, 768, 1.5f),
                new RenderBackendCreationOptions(RenderExecutionMode.SingleThreaded));
            Assert.Equal(1, customCreated);
            Assert.Equal("MyCustomDx12Engine (1024x768)", created.BackendName);
        }
    }

    [Fact]
    public void GpuAnalyticPathRasterizer_ProducesAntialiasedCoverageForNonZeroEvenOddAndStrokes()
    {
        // Hollow ring via EvenOdd (outer 24x24 square + inner 12x12 square same winding)
        var builder = new VectorPathBuilder();
        builder.MoveTo(2f, 2f);
        builder.LineTo(22f, 2f);
        builder.LineTo(22f, 22f);
        builder.LineTo(2f, 22f);
        builder.Close();

        builder.MoveTo(7f, 7f);
        builder.LineTo(17f, 7f);
        builder.LineTo(17f, 17f);
        builder.LineTo(7f, 17f);
        builder.Close();
        var ringPath = builder.Build();

        var evenOddBuf = new byte[24 * 24];
        var okEvenOdd = GpuAnalyticPathRasterizer.RasterizeFill(
            ringPath, 24, 24, 1f, 1f, 0f, 0f, VectorFillRule.EvenOdd, evenOddBuf);
        Assert.True(okEvenOdd);
        Assert.Equal((byte)255, evenOddBuf[(4 * 24) + 12]);   // Outer ring band = solid
        Assert.Equal((byte)0, evenOddBuf[(12 * 24) + 12]);    // Center hole = knocked out by EvenOdd!

        var nonZeroBuf = new byte[24 * 24];
        var okNonZero = GpuAnalyticPathRasterizer.RasterizeFill(
            ringPath, 24, 24, 1f, 1f, 0f, 0f, VectorFillRule.NonZero, nonZeroBuf);
        Assert.True(okNonZero);
        Assert.Equal((byte)255, nonZeroBuf[(12 * 24) + 12]);  // Center filled under NonZero same-winding!

        // Diagonal cubic curve stroke produces intermediate anti-aliased edge alpha (0 < alpha < 255)
        var curveBuilder = new VectorPathBuilder();
        curveBuilder.MoveTo(3f, 3f);
        curveBuilder.CubicTo(10f, 2f, 14f, 22f, 21f, 21f);
        var curvePath = curveBuilder.Build();

        var strokeBuf = new byte[24 * 24];
        var okStroke = GpuAnalyticPathRasterizer.RasterizeStroke(
            curvePath, 24, 24, 1f, 1f, 0f, 0f,
            strokeWidthViewBox: 2.5f,
            VectorStrokeCap.Round,
            VectorStrokeJoin.Round,
            strokeBuf);
        Assert.True(okStroke);

        var hasPartialCoverage = false;
        var hasHighCoverage = false;
        for (var i = 0; i < strokeBuf.Length; i++)
        {
            if (strokeBuf[i] is > 16 and < 240) hasPartialCoverage = true;
            if (strokeBuf[i] >= 240) hasHighCoverage = true;
        }
        Assert.True(hasHighCoverage, "Expected solid interior coverage along stroked cubic curve.");
        Assert.True(hasPartialCoverage, "Expected smooth sub-pixel anti-aliased edge coverage without MSAA.");
    }

    [Fact]
    public void GpuRenderBackend_CompilesAll19DisplayListCommands_CachesRepaintBoundaries_AndSupportsDualThread()
    {
        using var backend = new GpuRenderBackend(RenderExecutionMode.SingleThreaded);

        var layerDl = new DisplayList();
        layerDl.DrawRRect(new LayoutRect(0, 0, 120, 40), 8f, 0x2563EBFF);
        layerDl.DrawText(new LayoutRect(8, 8, 100, 24), "Cached Layer", 14f, 0xFFFFFFFF);

        var iconBuilder = new VectorPathBuilder();
        iconBuilder.MoveTo(4f, 12f);
        iconBuilder.LineTo(10f, 18f);
        iconBuilder.LineTo(20f, 6f);
        var checkPath = iconBuilder.Build();

        var pixels = new byte[16 * 16 * 4];
        Array.Fill(pixels, (byte)200);
        var decodedImg = DecodedImage.CreateFromOwnedBuffer(16, 16, pixels, isPremultiplied: true);

        var dl = new DisplayList { ClearColorRgba = 0x111318FF };
        dl.RegisterLayer(1u, layerDl);

        dl.DrawRect(new LayoutRect(0, 0, 800, 60), 0x1E222DFF);
        dl.DrawRRect(new LayoutRect(16, 72, 240, 120), 12f, 0x282E3DFF, new CornerRadii(12f, 4f, 16f, 8f, 0x0F));
        dl.DrawBorderRRect(new LayoutRect(16, 72, 240, 120), 12f, 1.5f, 0x4B5563FF, CssBorderStyle.Dashed);
        dl.DrawLine(16f, 200f, 256f, 200f, 1f, 0x6B7280FF, CssBorderStyle.Dotted);
        dl.DrawBoxShadow(new LayoutRect(16, 72, 240, 120), 12f, new BoxShadowEffect(0f, 6f, 18f, 0f, 0x00000066, false));

        var linGrad = LinearGradientBrush.FromAngle(90f, [new GradientStop(0f, 0x3B82F6FF), new GradientStop(0.5f, 0x8B5CF6FF), new GradientStop(1f, 0xEC4899FF)]);
        dl.DrawLinearGradientRRect(new LayoutRect(280, 72, 180, 60), 10f, linGrad);

        var radGrad = new RadialGradientBrush(0.5f, 0.5f, 0.5f, [new GradientStop(0f, 0x10B981FF), new GradientStop(1f, 0x047857FF)]);
        dl.DrawRadialGradientRRect(new LayoutRect(280, 140, 180, 60), 10f, radGrad);

        dl.PushClipRect(new LayoutRect(10, 10, 760, 560));
        dl.PushClipRRect(new LayoutRect(12, 12, 756, 556), 14f);
        dl.PushTransform(4f, 4f);
        dl.PushTransform(Matrix3x2.CreateRotation(0.05f, new Vector2(100f, 100f)));

        dl.DrawRichText(
            new LayoutRect(20, 220, 400, 40),
            [
                new TextSpanRun("WowUI ", ColorRgba: 0xFFFFFFFF, FontWeight: 700),
                new TextSpanRun("1x GPU ", ColorRgba: 0x60A5FAFF, BackgroundRgba: 0x1E3A8A88, Decorations: TextDecorations.Underline)
            ],
            defaultFontSize: 15f,
            defaultColorRgba: 0xE5E7EBFF,
            style: new TextParagraphStyle { TextShadow = new TextShadowToken(1f, 1f, 3f, new ColorRgba(0, 0, 0, 140)) });

        dl.DrawImage(new LayoutRect(480, 72, 48, 48), ImageKey.FromId(42), decodedImg, ImageFit.Cover, ImageSampling.Linear, radius: 8f);
        dl.DrawPath(new LayoutRect(540, 72, 24, 24), VectorPathLayer.Stroked(checkPath, 24f, 0x22C55EFF, 2f, VectorStrokeCap.Round, VectorStrokeJoin.Round));
        dl.DrawLayer(new LayoutRect(20, 280, 120, 40), layerId: 1u, layerVersion: 1u);

        dl.PushSaveLayer(new LayoutRect(20, 340, 200, 80), 0.65f);
        dl.DrawRRect(new LayoutRect(20, 340, 120, 60), 8f, 0xEF4444FF);
        dl.DrawRRect(new LayoutRect(60, 355, 120, 60), 8f, 0x3B82F6FF);
        dl.PopSaveLayer();

        dl.PopTransform();
        dl.PopTransform();
        dl.PopClip();
        dl.PopClip();

        backend.SubmitFrame(dl, 800f, 600f, 1.25f);
        backend.SubmitFrame(dl, 800f, 600f, 1.25f); // Second frame hits RepaintBoundary cache + atlas cache!

        Assert.Equal(2, backend.SubmittedFrames);
        Assert.Equal(2, backend.CompletedFrames);
        var stats = backend.GetCacheStats();
        Assert.True(stats.DisplayListCacheHits >= 1, "Expected RepaintBoundary layer cache hit on second frame.");
        Assert.Equal(1, stats.CachedTextures);

        // Live switch to DualThreadPipelined and back
        backend.SetExecutionMode(RenderExecutionMode.DualThreadPipelined);
        Assert.Equal(RenderExecutionMode.DualThreadPipelined, backend.ExecutionMode);
        backend.SubmitFrame(dl, 800f, 600f, 1.25f);
        backend.Flush();
        Assert.Equal(3, backend.CompletedFrames);

        backend.TrimMemory(clearDisplayListCaches: true, clearTextures: true);
        Assert.Equal(0, backend.GetCacheStats().CachedTextures);
    }

    [Fact]
    public void GpuTextureCache_SameFrameReplacement_PremultipliesPayloadOnce()
    {
        const int imageSize = 128;
        var pixels = new byte[imageSize * imageSize * 4];
        Array.Fill(pixels, (byte)200);
        var firstImage = DecodedImage.CreateFromOwnedBuffer(imageSize, imageSize, pixels, isPremultiplied: false);
        var replacementImage = DecodedImage.CreateFromOwnedBuffer(imageSize, imageSize, pixels, isPremultiplied: false);
        var key = ImageKey.FromId(0xCACEu);
        var cache = new GpuTextureCache();
        using var device = new RecordingLiveGpuDevice(256, 256, 1f);

        cache.BeginFrame();
        var firstHandle = cache.GetOrUpload(device, key, 1u, firstImage, out var firstTransient);
        Assert.NotEqual(0UL, firstHandle);
        Assert.False(firstTransient);

        var allocatedBeforeReplacement = GC.GetAllocatedBytesForCurrentThread();
        var replacementHandle = cache.GetOrUpload(device, key, 2u, replacementImage, out var replacementTransient);
        var allocatedForReplacement = GC.GetAllocatedBytesForCurrentThread() - allocatedBeforeReplacement;
        cache.EndFrame();

        Assert.NotEqual(0UL, replacementHandle);
        Assert.True(replacementTransient);
        Assert.Equal(2, device.TotalTextureUploads);
        Assert.True(
            allocatedForReplacement < replacementImage.ByteSize * 2,
            $"Same-frame replacement allocated {allocatedForReplacement} bytes; expected one premultiplication buffer ({replacementImage.ByteSize} bytes), not two.");
    }

    [Fact]
    public void GpuBatchCompiler_SaveLayerAnalysis_PairsGroupsOnce_AndPreservesTransparentAndSingleDrawFastPaths()
    {
        var compiler = new GpuBatchCompiler(new GpuShelfAtlas(), new GpuTextureCache(), new Lock());
        using var textEngine = new ManagedFallbackTextEngine(FontRegistryOptions.Default, isHeadless: true);
        var displayList = new DisplayList();

        displayList.PushSaveLayer(new LayoutRect(0f, 0f, 100f, 100f), 0f);
        displayList.DrawRect(new LayoutRect(0f, 0f, 40f, 40f), 0xFFFFFFFFu);
        displayList.PopSaveLayer();
        displayList.PushSaveLayer(new LayoutRect(0f, 0f, 100f, 100f), 0.5f);
        displayList.DrawRect(new LayoutRect(10f, 10f, 40f, 40f), 0xFFFFFFFFu);
        displayList.PopSaveLayer();
        displayList.PushSaveLayer(new LayoutRect(0f, 0f, 100f, 100f), 0.5f);
        displayList.DrawLine(0f, 0f, 80f, 0f, 1f, 0xFFFFFFFFu);
        displayList.PopSaveLayer();

        compiler.Compile(displayList, device: null, textEngine, 100, 100, 1f, 1f, isOnRasterThread: true);

        Assert.Equal(1, compiler.SaveLayerAnalysisBuildCount);
        Assert.Equal(displayList.CommandCount, compiler.SaveLayerAnalysisCommandsScanned);
        Assert.Equal(0, compiler.OffscreenPasses.Length);
        Assert.Equal(2, compiler.RootInstances.Length);
    }

    [Fact]
    public void GpuBatchCompiler_SaveLayerAnalysis_PreservesMultiDrawOffscreenPass()
    {
        var compiler = new GpuBatchCompiler(new GpuShelfAtlas(), new GpuTextureCache(), new Lock());
        using var textEngine = new ManagedFallbackTextEngine(FontRegistryOptions.Default, isHeadless: true);
        var displayList = new DisplayList();
        displayList.PushSaveLayer(new LayoutRect(0f, 0f, 100f, 100f), 0.5f);
        displayList.DrawRect(new LayoutRect(0f, 0f, 60f, 60f), 0xFFFFFFFFu);
        displayList.DrawRRect(new LayoutRect(20f, 20f, 60f, 60f), 8f, 0xFF0000FFu);
        displayList.PopSaveLayer();

        compiler.Compile(displayList, device: null, textEngine, 100, 100, 1f, 1f, isOnRasterThread: true);

        Assert.Single(compiler.OffscreenPasses.ToArray());
        Assert.NotEmpty(compiler.RootInstances.ToArray());
    }

    [Fact]
    public void GpuBatchCompiler_NestedDisplayListWithoutSaveLayer_UsesCappedDirectCount()
    {
        var compiler = new GpuBatchCompiler(new GpuShelfAtlas(), new GpuTextureCache(), new Lock());
        using var textEngine = new ManagedFallbackTextEngine(FontRegistryOptions.Default, isHeadless: true);
        var nested = new DisplayList();
        nested.DrawRect(new LayoutRect(0f, 0f, 20f, 20f), 0xFFFFFFFFu);
        nested.DrawRRect(new LayoutRect(10f, 10f, 20f, 20f), 4f, 0xFF00FFFFu);

        var displayList = new DisplayList();
        displayList.RegisterLayer(11u, nested);
        displayList.PushSaveLayer(new LayoutRect(0f, 0f, 100f, 100f), 0.5f);
        displayList.DrawLayer(new LayoutRect(0f, 0f, 30f, 30f), 11u, 1u);
        displayList.PopSaveLayer();

        compiler.Compile(displayList, device: null, textEngine, 100, 100, 1f, 1f, isOnRasterThread: true);

        Assert.Single(compiler.OffscreenPasses.ToArray());
        Assert.Equal(1, compiler.SaveLayerAnalysisBuildCount);
        Assert.Equal(displayList.CommandCount, compiler.SaveLayerAnalysisCommandsScanned);
    }

    [Fact]
    public void GpuBatchCompiler_SaveLayerAnalysis_RetiresActiveArraysAcrossLayerVersionChanges_AndTrimsPool()
    {
        var compiler = new GpuBatchCompiler(new GpuShelfAtlas(), new GpuTextureCache(), new Lock());
        using var textEngine = new ManagedFallbackTextEngine(FontRegistryOptions.Default, isHeadless: true);

        var firstLayer = new DisplayList();
        firstLayer.DrawRect(new LayoutRect(0f, 0f, 20f, 20f), 0xFFFFFFFFu);
        var firstFrame = new DisplayList();
        firstFrame.RegisterLayer(7u, firstLayer);
        firstFrame.PushSaveLayer(new LayoutRect(0f, 0f, 100f, 100f), 0.5f);
        firstFrame.DrawLayer(new LayoutRect(0f, 0f, 20f, 20f), 7u, 1u);
        firstFrame.DrawRect(new LayoutRect(20f, 20f, 20f, 20f), 0xFFFFFFFFu);
        firstFrame.PopSaveLayer();

        compiler.Compile(firstFrame, device: null, textEngine, 100, 100, 1f, 1f, isOnRasterThread: true);
        Assert.Single(compiler.OffscreenPasses.ToArray());

        var secondLayer = new DisplayList();
        secondLayer.DrawRRect(new LayoutRect(0f, 0f, 20f, 20f), 4f, 0xFF00FFFFu);
        var secondFrame = new DisplayList();
        secondFrame.RegisterLayer(7u, secondLayer);
        secondFrame.PushSaveLayer(new LayoutRect(0f, 0f, 100f, 100f), 0.5f);
        secondFrame.DrawLayer(new LayoutRect(0f, 0f, 20f, 20f), 7u, 2u);
        secondFrame.DrawRect(new LayoutRect(20f, 20f, 20f, 20f), 0xFFFFFFFFu);
        secondFrame.PopSaveLayer();

        compiler.Compile(secondFrame, device: null, textEngine, 100, 100, 1f, 1f, isOnRasterThread: true);
        Assert.Single(compiler.OffscreenPasses.ToArray());

        compiler.ClearCaches(trimScratchArrays: true);
        Assert.Equal(0, compiler.SaveLayerAnalysisPoolCount);
    }

    [Fact]
    public void PrecompiledDxbcShaders_AreEmbeddedWithValidDxbcMagicHeaders()
    {
        var vs = GpuShaders.PrecompiledVsDxbc;
        var ps = GpuShaders.PrecompiledPsDxbc;

        Assert.True(vs.Length > 512, $"Expected precompiled VS DXBC > 512 bytes, got {vs.Length}.");
        Assert.True(ps.Length > 4096, $"Expected precompiled PS DXBC > 4096 bytes, got {ps.Length}.");
        Assert.True(vs[..4].SequenceEqual("DXBC"u8), "Expected DXBC magic header on precompiled vertex shader.");
        Assert.True(ps[..4].SequenceEqual("DXBC"u8), "Expected DXBC magic header on precompiled pixel shader.");
    }

    [Fact]
    public void CssCommaSeparatedFontStack_ResolvesFirstAvailableCustomEmbeddedFont_InDirectWriteAndFallbackEngines()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "WowUI.slnx")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);

        var cascadiaPath = Path.Combine(dir!.FullName, "samples", "WowUI.Demo.Browser", "wwwroot", "fonts", "CascadiaCode.ttf");
        Assert.True(File.Exists(cascadiaPath));
        var cascadiaBytes = File.ReadAllBytes(cascadiaPath);

        var fontOpts = new FontRegistryOptions
        {
            IncludeSystemDefaultFonts = true,
            CustomFonts =
            [
                new FontRegistration(
                    FamilyAlias: "Cascadia Mono",
                    FilePath: null,
                    FontData: cascadiaBytes,
                    LazyLoad: false,
                    ScriptCoverage: FontScriptCoverage.Monospace | FontScriptCoverage.Latin,
                    Weight: 400,
                    Style: TextFontStyle.Normal)
            ]
        };

        const string probe = "0000000000000000000000000000000000000000000000000000000000000000";
        const string cssStack = "MissingCustomFontXYZ, Cascadia Mono, JetBrains Mono, Consolas, Segoe UI, monospace";

        // 1. ManagedFallbackTextEngine
        using (var managed = new ManagedFallbackTextEngine(fontOpts, isHeadless: false))
        {
            var stackMetrics = managed.MeasureText(new TextMeasureRequest(probe, 14f, float.PositiveInfinity, 400, 0f, cssStack));
            var directMetrics = managed.MeasureText(new TextMeasureRequest(probe, 14f, float.PositiveInfinity, 400, 0f, "Cascadia Mono"));
            Assert.Equal(directMetrics.Width, stackMetrics.Width, precision: 2);
            Assert.Equal(14.0 * 1200.0 / 2048.0, stackMetrics.Width / probe.Length, precision: 2);
        }

        // 2. Win32DirectWriteTextEngine (on Windows host)
        if (OperatingSystem.IsWindows() && Win32DirectWriteTextEngine.TryCreate(fontOpts, out var dwrite))
        {
            using (dwrite)
            {
                var stackMetrics = dwrite!.MeasureText(new TextMeasureRequest(probe, 14f, float.PositiveInfinity, 400, 0f, cssStack));
                var segoeMetrics = dwrite.MeasureText(new TextMeasureRequest(probe, 14f, float.PositiveInfinity, 400, 0f, "Segoe UI"));
                Assert.Equal(14.0 * 1200.0 / 2048.0, stackMetrics.Width / probe.Length, precision: 2);
                Assert.NotEqual(segoeMetrics.Width, stackMetrics.Width);
            }
        }
    }

    [Fact]
    public void Win32DirectWrite_UsesScriptAwareFallbackChainForRegisteredCjkFamily()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var cjkBytes = BuildSyntheticOttoCffFont(isCff2: false, cjkAdvance: 250);
        var options = new FontRegistryOptions
        {
            PrimaryFamily = FontRegistryOptions.DefaultSansFamily,
            IncludeSystemDefaultFonts = false,
            DefaultFallbackChain = [FontRegistryOptions.DefaultSansFamily, "Issue33Cjk"],
            CustomFonts =
            [
                new FontRegistration(
                    FamilyAlias: "Issue33Cjk",
                    FontData: cjkBytes,
                    LazyLoad: false,
                    ScriptCoverage: FontScriptCoverage.Cjk)
            ]
        };

        Assert.True(Win32DirectWriteTextEngine.TryCreate(options, out var engine));
        using (engine!)
        {
            var atlas = new GpuShelfAtlas();
            var glyphs = new List<PositionedGlyphQuad>();
            var decorations = new List<PositionedDecorationRect>();
            engine.LayoutAndRasterizeParagraph(
                "中A",
                new LayoutRect(0f, 0f, 200f, 40f),
                16f,
                0xFFFFFFFFu,
                1f,
                style: null,
                atlas,
                glyphs,
                decorations);

            Assert.Equal(2, glyphs.Count);
            Assert.InRange(
                glyphs[1].PhysX,
                3f,
                8f);
        }
    }

    [Fact]
    public void InvalidateTextCaches_ClearsGlyphAtlasBeforeRerasterizingCjkText()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.True(Win32DirectWriteTextEngine.TryCreate(FontRegistryOptions.Default, out var textEngine));
        var surface = new NativeRenderSurface
        {
            Kind = NativeRenderSurfaceKind.OpenGles,
            PhysicalWidth = 1200,
            PhysicalHeight = 600,
            ScaleFactor = 1.5f
        };
        var device = new RecordingLiveGpuDevice(1200, 600, 1.5f);
        using var backend = new GpuRenderBackend(device, textEngine!, in surface, RenderExecutionMode.SingleThreaded);
        var displayList = new DisplayList();
        displayList.DrawText(
            new LayoutRect(3.25f, 0f, 360f, 40f),
            "启动应用后连接已保存的设备",
            14f,
            0xFFFFFFFFu,
            new TextParagraphStyle { FontWeight = 600 });

        backend.SubmitFrame(displayList, 800f, 400f, 1.5f);
        var firstSyncCount = device.R8AtlasSyncCount;
        Assert.True(firstSyncCount > 0);

        backend.InvalidateTextCaches();
        backend.SubmitFrame(displayList, 800f, 400f, 1.5f);

        Assert.True(
            device.R8AtlasSyncCount > firstSyncCount,
            "Invalidating typography must clear the glyph atlas; otherwise stale CJK UVs/bearings can survive a font change.");
    }

    [Fact]
    public async Task MobileChartsOnHighDpiGpu_TightCropsVectors_NeverUsesEvictedTexturesMidFrame_ClicksCleanly_AndFastBlitsScroll()
    {
        // Simulate a flagship 1440x3200 @ 3.5x Android screen running the full 4-chart MobileShowcaseHost (Area, Column, Pie, Gauge).
        const float logicalW = 412f;
        const float logicalH = 915f;
        const float scale = 3.5f;
        var physW = (int)MathF.Round(logicalW * scale);
        var physH = (int)MathF.Round(logicalH * scale);

        var platform = new MobilePlatformHost(TargetPlatformKind.Android, new SafeAreaInsets(48f, 0f, 16f, 0f));
        using var showcase = new MobileShowcaseHost(platform, ownsPlatformHost: true, useGpuRenderer: true);
        platform.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        platform.OnSurfaceCreated(0x7001, physW, physH, scale);

        var liveShowcaseGpu = Assert.IsType<GpuRenderBackend>(showcase.Backend);
        liveShowcaseGpu.SetExecutionMode(RenderExecutionMode.SingleThreaded);

        // Navigate to /charts so AreaChart, ColumnChart, PieChart, and GaugeChart all mount at 3.5x DPI.
        var nav = await showcase.Router.NavigateAsync("/charts");
        Assert.True(nav.IsSuccess);

        var mockDevice = new RecordingLiveGpuDevice(physW, physH, scale);
        var textEngine = new ManagedFallbackTextEngine(FontRegistryOptions.Default, isHeadless: true);
        var surface = new NativeRenderSurface
        {
            Kind = NativeRenderSurfaceKind.OpenGles,
            PhysicalWidth = physW,
            PhysicalHeight = physH,
            ScaleFactor = scale
        };

        // 1. Even under an ultra-tight 1 MiB texture budget (forcing mid-frame overflow across multiple large charts),
        //    every single ExternalImage batch in RenderAndPresent must reference a currently LIVE (non-deleted) GPU texture!
        using (var constrainedBackend = new GpuRenderBackend(
            mockDevice,
            textEngine,
            in surface,
            RenderExecutionMode.SingleThreaded,
            maxTextureCacheBytes: 1024L * 1024L))
        {
            DisplayList? capturedChartsDl = null;
            liveShowcaseGpu.RasterFrameExecuting += dl =>
            {
                capturedChartsDl = new DisplayList();
                capturedChartsDl.CopyFrom(dl);
            };

            var initialFrame = showcase.RenderFrame(forceRender: true);
            Assert.False(initialFrame.Skipped);
            Assert.NotNull(capturedChartsDl);

            constrainedBackend.SubmitFrame(capturedChartsDl!, logicalW, logicalH, scale);
            Assert.Equal(1, mockDevice.PresentCount);
            Assert.Equal(0, mockDevice.DanglingTextureBatchCount);
            Assert.True(mockDevice.LineSegmentInstanceCount >= 4, "Expected chart gridlines/axes to emit 0-texture analytical LineSegment instances.");
            Assert.True(mockDevice.AlphaMaskInstanceCount >= 12, "Expected tight-cropped scatter markers, bars, and wedges to pack into the 1-byte R8 shelf atlas.");
        }

        // 2. Under the default 32 MiB budget, all 4 charts fit comfortably with 0 evictions, clicking a chart mounts its tooltip
        //    without any dangling/unmasked green wash, and 12 consecutive touch-scroll frames fast-blit RepaintBoundaries with 0 texture uploads!
        var scrollDevice = new RecordingLiveGpuDevice(physW, physH, scale);
        var scrollText = new ManagedFallbackTextEngine(FontRegistryOptions.Default, isHeadless: true);
        using var defaultBudgetBackend = new GpuRenderBackend(
            scrollDevice,
            scrollText,
            in surface,
            RenderExecutionMode.SingleThreaded,
            maxTextureCacheBytes: GpuTextureCache.DefaultMaxBytes);

        DisplayList? latestDl = null;
        liveShowcaseGpu.RasterFrameExecuting += dl =>
        {
            latestDl = new DisplayList();
            latestDl.CopyFrom(dl);
        };

        _ = showcase.RenderFrame(forceRender: true);
        Assert.NotNull(latestDl);
        defaultBudgetBackend.SubmitFrame(latestDl!, logicalW, logicalH, scale);
        Assert.Equal(0, scrollDevice.DanglingTextureBatchCount);
        Assert.Equal(0, defaultBudgetBackend.GetCacheStats().TextureCacheEvictions);

        var uploadsAfterFirstChartFrame = scrollDevice.TotalTextureUploads;

        // Simulate 12 smooth touch-scroll frames down the Charts page
        showcase.DispatchTouch(new TouchPoint(0, 206f, 620f, 1f, TouchPhase.Began), timestampMs: 100.0);
        _ = showcase.RenderFrame();
        for (var step = 1; step <= 12; step++)
        {
            showcase.DispatchTouch(new TouchPoint(0, 206f, 620f - (step * 18f), 1f, TouchPhase.Moved), timestampMs: 100.0 + (step * 8.33));
            var scrollMetrics = showcase.RenderFrame();
            if (!scrollMetrics.Skipped && latestDl is not null)
            {
                defaultBudgetBackend.SubmitFrame(latestDl, logicalW, logicalH, scale);
            }
        }
        showcase.DispatchTouch(new TouchPoint(0, 206f, 620f - (12 * 18f), 0f, TouchPhase.Ended), timestampMs: 210.0);
        _ = showcase.RenderFrame();

        // Scroll frames over visible charts must reuse cached RepaintBoundary instances & textures (0 evictions, 0 dangling textures).
        Assert.Equal(0, scrollDevice.DanglingTextureBatchCount);
        Assert.Equal(0, defaultBudgetBackend.GetCacheStats().TextureCacheEvictions);
        Assert.True(defaultBudgetBackend.GetCacheStats().DisplayListCacheHits >= 12);

        // Reset scroll to top and tap/click inside AreaChart to trigger tooltip & active hit state ("点击图表还呈现出全绿色" regression)
        _ = await showcase.Router.NavigateAsync("/home");
        _ = await showcase.Router.NavigateAsync("/charts");
        _ = showcase.RenderFrame(forceRender: true);
        defaultBudgetBackend.SubmitFrame(latestDl!, logicalW, logicalH, scale);

        var uploadsBeforeTap = scrollDevice.TotalTextureUploads;
        showcase.DispatchTouch(new TouchPoint(1, 180f, 260f, 1f, TouchPhase.Began), timestampMs: 500.0);
        showcase.DispatchTouch(new TouchPoint(1, 180f, 260f, 0f, TouchPhase.Ended), timestampMs: 530.0);
        var clickFrame = showcase.RenderFrame(forceRender: true);
        Assert.False(clickFrame.Skipped);
        Assert.NotNull(latestDl);

        defaultBudgetBackend.SubmitFrame(latestDl!, logicalW, logicalH, scale);
        Assert.Equal(0, scrollDevice.DanglingTextureBatchCount);
        Assert.Equal(uploadsBeforeTap, scrollDevice.TotalTextureUploads);
        _ = uploadsAfterFirstChartFrame;

        // 3. Verify GpuShelfAtlas layout-epoch invalidation when the R8 plane resets at 2048x2048 max capacity:
        //    vector masks are deliberately capped below the glyph area, so fill the remaining capacity with glyphs.
        var atlas = new GpuShelfAtlas();
        var initialEpoch = atlas.R8LayoutEpoch;
        var dummyMask = new byte[120 * 120];
        Array.Fill(dummyMask, (byte)255);
        var vectorMaskStopped = false;
        for (uint m = 1; m <= 600; m++)
        {
            var vectorKey = new GpuVectorMaskKey(m, 120, 120, 1, 0, 0, 0, 0, 0, 1);
            if (!vectorMaskStopped && !atlas.TryInsertVectorMask(in vectorKey, 120, 120, dummyMask, out _))
            {
                vectorMaskStopped = true;
            }

            var glyphKey = 0x100000UL + m;
            if (!atlas.TryInsertAlphaGlyph(glyphKey, 120, 120, dummyMask, out _))
            {
                atlas.BeginFrame(); // Grows 1024x1024 -> 2048x1024 -> 2048x2048 -> resets at max capacity.
            }
        }
        Assert.True(vectorMaskStopped, "Expected vector masks to stop before consuming the glyph reserve.");
        Assert.True(atlas.R8LayoutEpoch > initialEpoch + 2, "Expected R8LayoutEpoch to increment across both atlas growth and max-capacity reset.");
    }

    [Fact]
    public void GpuShelfAtlas_VectorMaskChurnPreservesGlyphInsertionCapacity()
    {
        var atlas = new GpuShelfAtlas();
        var mask = new byte[120 * 120];
        Array.Fill(mask, (byte)255);
        var vectorCount = 0;
        for (uint keyId = 1; keyId <= 256; keyId++)
        {
            var key = new GpuVectorMaskKey(keyId, 120, 120, 1, 0, 0, 0, 0, 0, 1);
            if (!atlas.TryInsertVectorMask(in key, 120, 120, mask, out _))
            {
                break;
            }

            vectorCount++;
        }

        Assert.InRange(vectorCount, 1, 256);
        Assert.True(atlas.TryInsertAlphaGlyph(0xCAFEUL, 32, 32, new byte[32 * 32], out _));
        Assert.True(atlas.TryInsertAlphaGlyph(0xCAFFUL, 32, 32, new byte[32 * 32], out _));
    }

    [Fact]
    public void Issue36_StaticCjkTextAndUiElements_NeverLeakGlyphsOrFlicker_DuringContinuousDynamicVectorRepaint()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var waveNode = arena.CreateNode(ElementTag.Div, "Wave");
        arena.SetBoundaries(waveNode, NodeBoundaryFlags.RepaintBoundary);

        var cardNode = arena.CreateNode(ElementTag.Div, "PeersCard");
        var headingNode = arena.CreateNode(ElementTag.Text, "Heading");
        arena.SetText(headingNode, "附近设备");
        var emptyStateNode = arena.CreateNode(ElementTag.Text, "EmptyState");
        arena.SetText(emptyStateNode, "尚未发现共享设备");
        var subTitleNode = arena.CreateNode(ElementTag.Text, "SubTitle");
        arena.SetText(subTitleNode, "在同一局域网的另一台设备上开启共享 · 48 kHz / 16 bit");

        arena.AppendChild(cardNode, headingNode);
        arena.AppendChild(cardNode, emptyStateNode);
        arena.AppendChild(cardNode, subTitleNode);
        arena.AppendChild(root, waveNode);
        arena.AppendChild(root, cardNode);

        var clsRoot = CssAtomRegistry.Intern("fix36-root");
        var clsWave = CssAtomRegistry.Intern("fix36-wave");
        var clsCard = CssAtomRegistry.Intern("fix36-card");
        var clsH2 = CssAtomRegistry.Intern("fix36-h2");
        var clsH3 = CssAtomRegistry.Intern("fix36-h3");
        var clsQuiet = CssAtomRegistry.Intern("fix36-quiet");

        arena.ToggleClass(root, clsRoot, true);
        arena.ToggleClass(waveNode, clsWave, true);
        arena.ToggleClass(cardNode, clsCard, true);
        arena.ToggleClass(headingNode, clsH2, true);
        arena.ToggleClass(emptyStateNode, clsH3, true);
        arena.ToggleClass(subTitleNode, clsQuiet, true);

        var css = new StyleSheetBuilder(scopeId: 0);
        css.Rule(clsRoot).FlexColumn().Width(960f).Height(540f).Padding(24f).Gap(16f).Background(new ColorRgba(12, 16, 24, 255));
        css.Rule(clsWave).Width(440f).Height(142f);
        css.Rule(clsCard).FlexColumn().Padding(20f).Gap(10f).BorderRadius(16f).Background(new ColorRgba(19, 23, 34, 255));
        css.Rule(clsH2).FontSize(17f).FontWeight(650).Color(new ColorRgba(240, 244, 250, 255));
        css.Rule(clsH3).FontSize(15f).FontWeight(600).Color(new ColorRgba(240, 244, 250, 255));
        css.Rule(clsQuiet).FontSize(13f).FontWeight(400).Color(new ColorRgba(164, 177, 194, 255));
        StyleResolver.ApplyStyleTree(arena, root, css.Build());

        var surface = new NativeRenderSurface
        {
            Kind = NativeRenderSurfaceKind.OpenGles,
            PhysicalWidth = 1200,
            PhysicalHeight = 675,
            ScaleFactor = 1.25f
        };
        var device = new RecordingLiveGpuDevice(1200, 675, 1.25f);
        var textEngine = GpuPlatformFactory.CreateTextEngine(FontRegistryOptions.Default, isHeadless: false, in surface);
        using var backend = new GpuRenderBackend(device, textEngine, in surface, RenderExecutionMode.SingleThreaded);
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine(backend.TextMeasurer);
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        static NodeVectorPathSpec BuildWaveSpec(float phase)
        {
            const float w = 440f;
            const float h = 142f;
            const float mid = h * 0.51f;
            const float top = h * 0.39f;
            var swell = 0.72f * MathF.Sin(phase * 17f);
            var layers = new VectorPathLayer[10];
            for (var j = 0; j < 8; j++)
            {
                var pb = VectorPath.CreateBuilder(49);
                for (var i = 0; i <= 48; i++)
                {
                    var u = i / 48f;
                    var s = MathF.Sin(u * MathF.PI);
                    var y = mid + (top * s * s * MathF.Sin((11f * u) + (j * 0.4f) + swell));
                    if (i == 0) pb.MoveTo(u * w, y);
                    else pb.LineTo(u * w, y);
                }
                layers[j] = new VectorPathLayer(pb.Build(), w, h, 0u, false, 0x8856E2C2u, false, 1.4f, StrokeCap: VectorStrokeCap.Round);
            }

            // Compact center bar buckets (<= 160px tight bounding box) exercising the R8 vector partition
            for (var bk = 0; bk < 2; bk++)
            {
                var bb = VectorPath.CreateBuilder(16);
                for (var b = 0; b < 8; b++)
                {
                    var x = 180f + (bk * 20f) + (b * 8f);
                    var bh = 8f + (18f * MathF.Abs(MathF.Sin(phase * 9f + b)));
                    bb.MoveTo(x, mid - bh);
                    bb.LineTo(x, mid + bh);
                }
                layers[8 + bk] = new VectorPathLayer(bb.Build(), w, h, 0u, false, 0xCC56E2C2u, false, 2.2f, StrokeCap: VectorStrokeCap.Round);
            }

            return new NodeVectorPathSpec(layers);
        }

        VectorPathTable.For(arena).Set(arena, waveNode, BuildWaveSpec(0f));
        var frame1 = pipeline.TickFrame(root, 960f, 540f, 1.25f);
        Assert.False(frame1.Skipped);

        var cardPhysTop = arena.GetBoxModel(cardNode).BorderBox.Y * 1.25f;
        static List<(Vector4 Quad, Vector4 Uv)> ExtractStaticCardGlyphQuads(ReadOnlySpan<GpuPrimitiveInstance> instances, float minPhysY)
        {
            var result = new List<(Vector4, Vector4)>();
            for (var i = 0; i < instances.Length; i++)
            {
                ref readonly var inst = ref instances[i];
                var kind = (GpuPrimitiveKind)(int)MathF.Round(inst.V6.Z);
                if (kind == GpuPrimitiveKind.AlphaMaskQuad && inst.V6.W < 0f && inst.V0.Y >= minPhysY)
                {
                    result.Add((inst.V0, inst.V4));
                }
            }
            return result;
        }

        var baselineGlyphs = ExtractStaticCardGlyphQuads(device.LastRootInstances, cardPhysTop);
        Assert.True(baselineGlyphs.Count >= 20, $"Expected static CJK labels to emit >= 20 glyph quads, got {baselineGlyphs.Count}.");
        var glyphsAfterFirstFrame = backend.GetCacheStats().CachedParagraphs;
        Assert.True(glyphsAfterFirstFrame > 0);

        // Repaint dynamic vector waveform for 500 frames: static CJK glyphs must NEVER re-insert per frame (0 leak)
        // and every static glyph quad + card primitive must remain pixel- and UV-identical on every single frame.
        for (var f = 1; f <= 500; f++)
        {
            VectorPathTable.For(arena).Set(arena, waveNode, BuildWaveSpec(f * 0.031f));
            var tick = pipeline.TickFrame(root, 960f, 540f, 1.25f);
            Assert.False(tick.Skipped);
            Assert.Equal(0, device.DanglingTextureBatchCount);

            var currentGlyphs = ExtractStaticCardGlyphQuads(device.LastRootInstances, cardPhysTop);
            Assert.Equal(baselineGlyphs.Count, currentGlyphs.Count);
            for (var g = 0; g < baselineGlyphs.Count; g++)
            {
                Assert.Equal(baselineGlyphs[g].Quad, currentGlyphs[g].Quad);
                Assert.Equal(baselineGlyphs[g].Uv, currentGlyphs[g].Uv);
            }
        }

        var glyphsAfter500Frames = backend.GetCacheStats().CachedParagraphs;
        Assert.Equal(glyphsAfterFirstFrame, glyphsAfter500Frames);
    }

    [Fact]
    public void Issue36_MidFrameAtlasGrowth_PreservesAllGlyphsAndRescalesUvs_AndHoverHighlightHasZeroSubpixelJitter()
    {
        // 1. Mid-frame R8 atlas growth (1024x1024 -> 2048x1024): pre-fill an R8 atlas close to 1024x1024 capacity,
        //    then compile a frame emitting two DrawText commands that cross the 1024x1024 boundary mid-frame.
        //    Earlier emitted glyph quads in the same frame must have their UVs rescaled cleanly and zero glyphs dropped.
        var atlas = new GpuShelfAtlas();
        var block = new byte[120 * 120];
        Array.Fill(block, (byte)200);
        // 8 blocks per 1024px row (122px padded each = 976px), 8 rows = 976px Y -> leaves < 122px vertical space in 1024x1024.
        for (var i = 0; i < 64; i++)
        {
            Assert.True(atlas.TryInsertAlphaGlyph(0x900000UL + (ulong)i, 120, 120, block, out _));
        }
        Assert.Equal(1024, atlas.R8Width);
        Assert.Equal(1024, atlas.R8Height);

        var texCache = new GpuTextureCache();
        var typoLock = new Lock();
        var compiler = new GpuBatchCompiler(atlas, texCache, typoLock);
        var surface = new NativeRenderSurface
        {
            Kind = NativeRenderSurfaceKind.OpenGles,
            PhysicalWidth = 1000,
            PhysicalHeight = 400,
            ScaleFactor = 1.25f
        };
        var device = new RecordingLiveGpuDevice(1000, 400, 1.25f);
        using var textEngine = GpuPlatformFactory.CreateTextEngine(FontRegistryOptions.Default, isHeadless: false, in surface);

        var dl = new DisplayList();
        // Force enough large distinct glyphs in one frame to overflow the remaining ~48px bottom strip of 1024x1024 mid-frame.
        dl.DrawText(new LayoutRect(10f, 10f, 900f, 80f), "第一行静态标题附近设备尚未发现", 44f, 0xFFFFFFFFu);
        dl.DrawText(new LayoutRect(10f, 110f, 900f, 80f), "第二行动态扩容验证共享传输音频路由设置", 44f, 0xFFFFFFFFu);

        compiler.Compile(dl, device, textEngine, 1000, 400, 1.25f, 1.25f, isOnRasterThread: true);
        Assert.True(atlas.R8Width > 1024 || atlas.R8Height > 1024, "Expected mid-frame glyph insertions to grow R8 plane in-place.");

        var rootInsts = compiler.RootInstances;
        Assert.True(rootInsts.Length >= 25, $"Expected all glyphs across both lines to survive mid-frame growth, got {rootInsts.Length}.");
        for (var i = 0; i < rootInsts.Length; i++)
        {
            ref readonly var inst = ref rootInsts[i];
            // First-line glyphs packed in [0..1024] of the newly widened 2048px atlas must have rescaled U1 <= 0.5f!
            if (inst.V0.Y < 110f * 1.25f && atlas.R8Width == 2048)
            {
                Assert.True(inst.V4.Z <= 0.501f, $"Expected pre-growth glyph U1 to rescale into left half (<= 0.5), got U1={inst.V4.Z:F4}.");
            }
        }

        // 2. Hover highlight & half-pixel (.5) 1px translation stability:
        //    (a) Color-only highlight must produce bit-identical glyph positions;
        //    (b) +/- 0.0004px floating-point ULP perturbation around an integer X coordinate must NOT flip quarter-pixel subBin;
        //    (c) A -1.0 physical-pixel hover lift from Y=15.5 -> 14.5 must shift glyph Y by strictly -1px (never -2px Banker's Rounding jump).
        var dlNormal = new DisplayList();
        dlNormal.DrawText(new LayoutRect(101.0001f, 15.5f, 240f, 39f), "刷新附近设备", 14f, 0xFFA4B1C2u);
        compiler.Compile(dlNormal, device, textEngine, 1000, 400, 1f, 1f, isOnRasterThread: true);
        var normalQuads = compiler.RootInstances.ToArray();

        var dlHighlightUlp = new DisplayList();
        dlHighlightUlp.DrawText(new LayoutRect(100.9999f, 15.5f, 240f, 39f), "刷新附近设备", 14f, 0xFFFFFFFFu);
        compiler.Compile(dlHighlightUlp, device, textEngine, 1000, 400, 1f, 1f, isOnRasterThread: true);
        var highlightQuads = compiler.RootInstances.ToArray();

        Assert.Equal(normalQuads.Length, highlightQuads.Length);
        for (var i = 0; i < normalQuads.Length; i++)
        {
            Assert.Equal(normalQuads[i].V0, highlightQuads[i].V0);
            Assert.Equal(normalQuads[i].V4, highlightQuads[i].V4);
        }

        var dlHoverLift1Px = new DisplayList();
        dlHoverLift1Px.DrawText(new LayoutRect(101.0001f, 14.5f, 240f, 39f), "刷新附近设备", 14f, 0xFFFFFFFFu);
        compiler.Compile(dlHoverLift1Px, device, textEngine, 1000, 400, 1f, 1f, isOnRasterThread: true);
        var liftedQuads = compiler.RootInstances.ToArray();

        Assert.Equal(normalQuads.Length, liftedQuads.Length);
        for (var i = 0; i < normalQuads.Length; i++)
        {
            Assert.Equal(normalQuads[i].V0.X, liftedQuads[i].V0.X);
            Assert.Equal(normalQuads[i].V0.Y - 1f, liftedQuads[i].V0.Y);
        }
    }

    [Fact]
    public void TrueTypeFontParser_DecodesOpenTypeCff1AndCff2CubicOutlines_WithoutTofuFallback()
    {
        // 1. OpenType 'OTTO' + 'CFF ' (v1) cubic glyph mapped to '中' (U+4E2D) and '•' (U+2022)
        var cff1FontBytes = BuildSyntheticOttoCffFont(isCff2: false);
        Assert.True(TrueTypeFontParser.TryOpenMemory(cff1FontBytes, 10u, out var cff1Face));
        using (cff1Face)
        {
            Assert.False(cff1Face!.HasTrueTypeOutlines);
            Assert.True(cff1Face.HasCffOutlines);
            Assert.True(cff1Face.HasRasterizableOutlines);

            var cjkGid = cff1Face.MapCodePointToGlyphIndex('中');
            var bulletGid = cff1Face.MapCodePointToGlyphIndex('•');
            Assert.NotEqual((ushort)0, cjkGid);
            Assert.NotEqual((ushort)0, bulletGid);

            Assert.True(cff1Face.TryRasterizeGlyph(cjkGid, 36f, 0f, out var alpha1, out var w1, out var h1, out _, out _));
            Assert.True(w1 >= 12 && h1 >= 12);
            AssertHasSmoothCurvedGlyphCoverage(alpha1);

            Assert.True(cff1Face.TryRasterizeGlyph(bulletGid, 36f, 0f, out var bulletAlpha, out var bw, out var bh, out _, out _));
            Assert.True(bw >= 8 && bh >= 8);
            AssertHasSmoothCurvedGlyphCoverage(bulletAlpha);
        }

        // 2. OpenType 'OTTO' + 'CFF2' (v2, matching Android 13-17 NotoSansCJK-Regular.ttc) with FDArray + FDSelect + vstore + blend
        var cff2FontBytes = BuildSyntheticOttoCffFont(isCff2: true);
        Assert.True(TrueTypeFontParser.TryOpenMemory(cff2FontBytes, 11u, out var cff2Face));
        using (cff2Face)
        {
            Assert.False(cff2Face!.HasTrueTypeOutlines);
            Assert.True(cff2Face.HasCffOutlines);
            Assert.True(cff2Face.HasRasterizableOutlines);

            var chartCjkGid = cff2Face.MapCodePointToGlyphIndex('图');
            var starGid = cff2Face.MapCodePointToGlyphIndex('★');
            Assert.NotEqual((ushort)0, chartCjkGid);
            Assert.NotEqual((ushort)0, starGid);

            Assert.True(cff2Face.TryRasterizeGlyph(chartCjkGid, 40f, 0.25f, out var alpha2, out var w2, out var h2, out _, out _));
            Assert.True(w2 >= 12 && h2 >= 12);
            AssertHasSmoothCurvedGlyphCoverage(alpha2);

            // Verify ManagedFallbackTextEngine renders CFF2 Chinese & symbols via real outlines (never uniform 210 tofu fill)
            var opts = new FontRegistryOptions
            {
                IncludeSystemDefaultFonts = false,
                PrimaryFamily = "TestCff2",
                DefaultFallbackChain = ["TestCff2"],
                CustomFonts =
                [
                    new FontRegistration("TestCff2", FilePath: null, FontData: cff2FontBytes, LazyLoad: false, ScriptCoverage: FontScriptCoverage.All)
                ]
            };

            using var engine = new ManagedFallbackTextEngine(opts, isHeadless: false);
            var atlas = new GpuShelfAtlas();
            var glyphs = new List<PositionedGlyphQuad>();
            var decos = new List<PositionedDecorationRect>();
            engine.LayoutAndRasterizeParagraph("图★", new LayoutRect(0, 0, 200, 60), 20f, 0xFFFFFFFFu, 2f, null, atlas, glyphs, decos);
            Assert.Equal(2, glyphs.Count);
            Assert.True(atlas.HasR8Data);
        }
    }

    [Fact]
    public void AndroidSurfaceHost_WiresSystemTypographyBridge_RoutingMonochromeChineseAndSymbolsToR8AndColorEmojiToRgba8()
    {
        var bridge = new FakeAndroidSystemTypographyBridge();
        using var host = new AndroidSurfaceHost(new AndroidSurfaceHostOptions
        {
            InitialDensity = 3f,
            AttachNativeImpeller = true,
            SystemTypographyBridge = bridge
        });

        using var backend = Assert.IsType<GpuRenderBackend>(host.CreateRenderBackend(GpuRenderBackendFactory.Instance));
        backend.SetExecutionMode(RenderExecutionMode.SingleThreaded);

        // Layout measurement works immediately via Android system bridge even before SurfaceChanged
        var measured = backend.TextMeasurer.Measure(new TextMeasureRequest("图表性能 • 120FPS ★ 🚀", 16f));
        Assert.True(measured.Width > 80f);
        Assert.True(bridge.MeasureCallCount > 0);

        // Attach simulated OpenGL ES surface via mock device to verify glyph atlas routing
        var mockDevice = new RecordingLiveGpuDevice(1080, 2400, 3f);
        var surfaceWithBridge = new NativeRenderSurface
        {
            Kind = NativeRenderSurfaceKind.OpenGles,
            PhysicalWidth = 1080,
            PhysicalHeight = 2400,
            ScaleFactor = 3f,
            SystemTypographyBridge = bridge
        };
        var sysTextEngine = GpuPlatformFactory.CreateTextEngine(FontRegistryOptions.Default, isHeadless: false, in surfaceWithBridge);
        using var liveBackend = new GpuRenderBackend(mockDevice, sysTextEngine, in surfaceWithBridge, RenderExecutionMode.SingleThreaded);

        var dl = new DisplayList();
        dl.DrawText(new LayoutRect(16, 24, 360, 48), "图表 • ★ 🚀", 18f, 0x1677FFFFu);
        liveBackend.SubmitFrame(dl, 360f, 800f, 3f);

        // Monochrome Chinese ('图', '表') and symbols ('•', '★') pack into R8 (AlphaMaskQuad, tinted by CSS foreground 0x1677FFFF),
        // whereas Color Emoji ('🚀') packs into premultiplied RGBA8 (RgbaTextureQuad)!
        Assert.Equal(4, mockDevice.AlphaMaskInstanceCount);
        Assert.Equal(1, mockDevice.RgbaTextureInstanceCount);
        Assert.True(mockDevice.R8AtlasSynced);
        Assert.True(mockDevice.RgbaAtlasSynced);
    }

    [Fact]
    public void BrowserCanvasTextEngine_UsesNativeFontVerticalMetricsAndHalfLeading_CenteringLatinAndCjkGlyphsWithButtonsAndIcons()
    {
        // Models Xiaomi MiSansVF / Android system sans proportions: ascent = 1.044 * em, descent = 0.282 * em,
        // cap-height = 0.740 * em, CJK ink = [-0.80 * em .. +0.13 * em].
        var miSansBridge = new MiSansLikeSystemTypographyBridge(supportsVerticalMetrics: true);
        using var engine = new BrowserCanvasTextEngine(miSansBridge, new FontRegistryOptions { IncludeSystemDefaultFonts = false });
        var atlas = new GpuShelfAtlas();

        // 1. CSS half-leading baseline must exceed 1.0 * fontSize inside a 1.35 * fontSize line box (not the old 0.80 * fontSize).
        var m = engine.MeasureText(new TextMeasureRequest("Back to Tab", FontSize: 15f));
        Assert.Equal(15f * 1.35f, m.Height, precision: 2);
        Assert.True(m.AlphabeticBaseline > 15f * 1.0f, $"Expected half-leading baseline > 15.0, got {m.AlphabeticBaseline:F3}.");

        // 2. Inside a 44dp (132px @ 3.0x) Middle-aligned button / NavBar row, both Latin capitals ("BT")
        //    and Chinese ideographs ("中文") must align with the container's physical vertical centerline (66.0px).
        var buttonBoxPhys = new LayoutRect(0f, 0f, 360f, 132f);
        var middleStyle = new TextParagraphStyle { BaselineAlignment = TextBaselineAlignment.Middle };

        var latinGlyphs = new List<PositionedGlyphQuad>();
        var decos = new List<PositionedDecorationRect>();
        engine.LayoutAndRasterizeParagraph("BT", buttonBoxPhys, 15f, 0xFFFFFFFFu, 3f, middleStyle, atlas, latinGlyphs, decos);
        Assert.Equal(2, latinGlyphs.Count);
        var latinMidY = latinGlyphs[0].PhysY + (latinGlyphs[0].PhysHeight * 0.5f);
        Assert.InRange(MathF.Abs(latinMidY - 66f), 0f, 2.2f);

        var cjkGlyphs = new List<PositionedGlyphQuad>();
        engine.LayoutAndRasterizeParagraph("中文", buttonBoxPhys, 17f, 0xFFFFFFFFu, 3f, middleStyle, atlas, cjkGlyphs, decos);
        Assert.Equal(2, cjkGlyphs.Count);
        var cjkMidY = cjkGlyphs[0].PhysY + (cjkGlyphs[0].PhysHeight * 0.5f);
        Assert.InRange(MathF.Abs(cjkMidY - 66f), 0f, 2.2f);

        // 3. Fallback path (when TryGetSystemFontVerticalMetrics returns false, e.g. WebGL2 mock) also centers via half-leading.
        var fallbackBridge = new MiSansLikeSystemTypographyBridge(supportsVerticalMetrics: false);
        using var fallbackEngine = new BrowserCanvasTextEngine(fallbackBridge, new FontRegistryOptions { IncludeSystemDefaultFonts = false });
        var fbGlyphs = new List<PositionedGlyphQuad>();
        fallbackEngine.LayoutAndRasterizeParagraph("BT", buttonBoxPhys, 15f, 0xFFFFFFFFu, 3f, middleStyle, atlas, fbGlyphs, decos);
        Assert.Equal(2, fbGlyphs.Count);
        var fbMidY = fbGlyphs[0].PhysY + (fbGlyphs[0].PhysHeight * 0.5f);
        Assert.InRange(MathF.Abs(fbMidY - 66f), 0f, 2.2f);
    }

    [Fact]
    public void SingleLineInput_VerticallyCentersTextAndCaret_InsideExplicitHeightInputBox()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var rootCls = CssAtomRegistry.Intern("test-single-line-input-row");
        arena.ToggleClass(root, rootCls, true);

        // Explicit-height single-line <input> WITHOUT flex-direction:row / align-items:center
        var input = arena.CreateNode(ElementTag.Input, "input");
        var inputCls = CssAtomRegistry.Intern("test-single-line-input-align");
        arena.ToggleClass(input, inputCls, true);
        arena.AppendChild(root, input);
        arena.SetText(input, "Hello 中文");
        arena.SetStateFlag(input, ElementStateFlags.Focus, true);
        TextInputStateTable.For(arena).UpdateCaretAndSelection(arena, input, caretIndex: 8, selectionStart: 8, selectionEnd: 8, isShowingPlaceholder: false);

        var css = new StyleSheetBuilder((ushort)0);
        css.Rule(rootCls)
            .FlexRow()
            .AlignCenter()
            .Width(320f)
            .Height(44f);
        css.Rule(inputCls)
            .Width(240f)
            .Height(40f)
            .FontSize(16f)
            .WhiteSpaceNoWrap()
            .Color(new ColorRgba(31, 31, 31, 255));
        var sheet = css.Build();
        StyleResolver.ApplyStyleTree(arena, root, sheet);

        var bridge = new MiSansLikeSystemTypographyBridge(supportsVerticalMetrics: true);
        var surface = new NativeRenderSurface
        {
            Kind = NativeRenderSurfaceKind.OpenGles,
            PhysicalWidth = 960,
            PhysicalHeight = 132,
            ScaleFactor = 3f,
            SystemTypographyBridge = bridge
        };
        var mockDevice = new RecordingLiveGpuDevice(960, 132, 3f);
        var textEngine = GpuPlatformFactory.CreateTextEngine(FontRegistryOptions.Default, isHeadless: false, in surface);
        using var gpuBackend = new GpuRenderBackend(mockDevice, textEngine, in surface, RenderExecutionMode.SingleThreaded);
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine(gpuBackend.TextMeasurer);
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, gpuBackend);

        DisplayList? capturedDl = null;
        pipeline.OverlayPaintHook = dl =>
        {
            var snap = new DisplayList();
            snap.CopyFrom(dl);
            capturedDl = snap;
        };

        var frame = pipeline.TickFrame(root, 320f, 44f, 3f);
        Assert.False(frame.Skipped);
        Assert.NotNull(capturedDl);

        DisplayListCommand? inputTextCmd = null;
        DisplayListCommand? caretRectCmd = null;
        for (var i = 0; i < capturedDl!.Commands.Count; i++)
        {
            var cmd = capturedDl.Commands[i];
            if (cmd.Kind == DisplayListCommandKind.DrawText && cmd.Text == "Hello 中文")
            {
                inputTextCmd = cmd;
            }
            else if (cmd.Kind == DisplayListCommandKind.DrawRect && MathF.Abs(cmd.Rect.Width - 1.5f) < 0.2f && cmd.Rect.Height >= 14f)
            {
                caretRectCmd = cmd;
            }
        }

        Assert.NotNull(inputTextCmd);
        Assert.NotNull(caretRectCmd);

        // Single-line nowrap <input> must automatically upgrade to TextBaselineAlignment.Middle
        // and vertically center both its text box and active caret around the row's 22.0dp horizontal centerline.
        Assert.Equal(TextBaselineAlignment.Middle, inputTextCmd!.Value.TextStyle?.BaselineAlignment);
        var inputCenterY = inputTextCmd.Value.Rect.Y + (inputTextCmd.Value.Rect.Height * 0.5f);
        var caretCenterY = caretRectCmd!.Value.Rect.Y + (caretRectCmd.Value.Rect.Height * 0.5f);
        Assert.Equal(22f, inputCenterY, precision: 2);
        Assert.InRange(MathF.Abs(caretCenterY - 22f), 0f, 0.2f);
    }

    private static void AssertHasSmoothCurvedGlyphCoverage(ReadOnlySpan<byte> alpha)
    {
        var hasZero = false;
        var hasOpaque = false;
        var hasPartialEdge = false;
        var allTofu210 = true;

        for (var i = 0; i < alpha.Length; i++)
        {
            var v = alpha[i];
            if (v != 210) allTofu210 = false;
            if (v == 0) hasZero = true;
            else if (v >= 245) hasOpaque = true;
            else if (v is >= 12 and <= 235) hasPartialEdge = true;
        }

        Assert.False(allTofu210, "Glyph must not fall back to solid 210 tofu block.");
        Assert.True(hasZero && hasOpaque && hasPartialEdge, "Expected anti-aliased curved CFF/CFF2 glyph coverage.");
    }

    [Theory]
    [InlineData("开关", 2)]
    [InlineData("中中中", 3)]
    [InlineData("A。", 2)]
    [InlineData("A🚀", 2)]
    [InlineData("开关\r\n中", 3)]
    [InlineData("⚠️", 1)]
    [InlineData("A❤️", 2)]
    [InlineData("1️⃣中", 2)]
    [InlineData("\r开关", 2)]
    [InlineData("开\n\r关", 2)]
    [InlineData("A\u200BB", 2)]
    public void AppleCoreTextEngine_NarrowWidth_PreservesEachCluster(string text, int expectedLines)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS() || OperatingSystem.IsIOS(), "Requires Apple CoreText.");
        Assert.True(AppleCoreTextEngine.TryCreate(options: null, out var engine));
        using (engine)
        {
            // Grid min-content measurement can offer less than a single glyph's advance.
            var request = new TextMeasureRequest(text, FontSize: 14f, MaxWidth: 1f);
            Assert.Equal(expectedLines, engine.MeasureText(in request).LineCount);
            Assert.Equal(expectedLines, engine.MeasureRichText(text, 14f, 1f, style: null).LineCount);
        }
    }

    [Fact]
    public void AppleCoreTextEngine_WideClusterOverflow_MeasuresAndDrawsOnTheNextLine()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS() || OperatingSystem.IsIOS(), "Requires Apple CoreText.");
        Assert.True(AppleCoreTextEngine.TryCreate(options: null, out var engine));
        using (engine)
        {
            const float fontSize = 14f;
            var single = engine.MeasureText(new TextMeasureRequest("中", fontSize));
            var width = single.Width;
            var metrics = engine.MeasureRichText("中中", fontSize, width, style: null);
            Assert.Equal(2, metrics.LineCount);
            Assert.Equal(single.Width, metrics.Width, precision: 2);

            var glyphs = new List<PositionedGlyphQuad>();
            engine.LayoutAndRasterizeParagraph("中中", new LayoutRect(0f, 0f, width, metrics.Height),
                fontSize, 0xFFFF_FFFFu, 1f, null, new GpuShelfAtlas(), glyphs, []);
            Assert.Equal(2, glyphs.Count);
            Assert.True(glyphs[1].PhysY > glyphs[0].PhysY);
        }
    }

    [Fact]
    public void AppleCoreTextEngine_WrapAfterWideCluster_PreservesWordAndLetterSpacing()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS() || OperatingSystem.IsIOS(), "Requires Apple CoreText.");
        Assert.True(AppleCoreTextEngine.TryCreate(options: null, out var engine));
        using (engine)
        {
            const float fontSize = 14f;
            var style = new TextParagraphStyle { LetterSpacing = 1f };
            float Width(string text) => engine.MeasureRichText(text, fontSize, float.PositiveInfinity, style).Width;

            // The first Latin letter fits exactly, but the whole word belongs on the next line.
            var width = Width("中中i");
            var wrapped = engine.MeasureRichText("中中ii", fontSize, width, style);
            Assert.Equal(2, wrapped.LineCount);
            Assert.Equal(Width("中中"), wrapped.Width, precision: 2);

            // A stray carriage return after a wide cluster must not suppress that break opportunity.
            var strayCrWrapped = engine.MeasureRichText("中中\rii", fontSize, width, style);
            Assert.Equal(2, strayCrWrapped.LineCount);
            Assert.Equal(Width("中中"), strayCrWrapped.Width, precision: 2);

            // Shaped color keycap emoji (first code point '1', IsColorGlyph = true) must also wrap like a wide cluster.
            var keycapWrapped = engine.MeasureRichText("1️⃣ii", fontSize, Width("1️⃣i"), style);
            Assert.Equal(2, keycapWrapped.LineCount);
            Assert.Equal(Width("1️⃣"), keycapWrapped.Width, precision: 2);

            // Zero-width space (U+200B) offers a soft break without adding extra letter-spacing.
            Assert.Equal(Width("abcd"), Width("ab\u200Bcd"), precision: 2);
            var zwspWrapped = engine.MeasureRichText("ab\u200Bcd", fontSize, Width("abc"), style);
            Assert.Equal(2, zwspWrapped.LineCount);
            Assert.Equal(MathF.Max(Width("ab"), Width("cd")), zwspWrapped.Width, precision: 2);

            var zwspSymmetric = engine.MeasureRichText("ab\u200Bab", fontSize, Width("aba"), style);
            Assert.Equal(2, zwspSymmetric.LineCount);
            Assert.Equal(Width("ab"), zwspSymmetric.Width, precision: 2);

            var breakAll = new TextParagraphStyle { LetterSpacing = 1f, WordBreak = CssWordBreak.BreakAll };
            var split = engine.MeasureRichText("中中ii", fontSize, width, breakAll);
            Assert.Equal(2, split.LineCount);
            Assert.Equal(width, split.Width, precision: 2);
        }
    }

    [Fact]
    public void AppleCoreTextEngine_WrapCore_HandlesZeroWidthFormattersColorKeycapsAndStrayCarriageReturns()
    {
        static AppleCoreTextEngine.StyledGlyphCluster Cluster(
            int cp,
            float advance,
            float lineHeight = 20f,
            float ascent = 16f,
            bool isColor = false,
            nint shapedLine = 0) => new(
                CodePoint: cp,
                Utf16Start: 0,
                Utf16Length: cp > 0xFFFF ? 2 : 1,
                FontSizeLogical: 14f,
                FontWeight: 400,
                FontStyle: TextFontStyle.Normal,
                Family: FontRegistryOptions.DefaultSansFamily,
                ColorRgba: 0xFFFF_FFFFu,
                BackgroundRgba: 0u,
                Decorations: TextDecorations.None,
                DecorationColorRgba: 0u,
                AdvanceLogical: advance,
                LineHeightLogical: lineHeight,
                AscentLogical: ascent,
                LogicalFontId: 1u,
                LogicalFontRef: 0,
                GlyphId: 1,
                IsColorGlyph: isColor,
                ShapedLine: shapedLine);

        var lines = new List<AppleCoreTextEngine.LaidOutLine>();
        Span<byte> flags = stackalloc byte[16];
        var spacedStyle = new TextParagraphStyle { LetterSpacing = 2f };

        // 1. Standalone/cross-span VS16 (U+FE0F) must not split onto its own phantom line or add letter-spacing.
        var heartThenCjk = new List<AppleCoreTextEngine.StyledGlyphCluster>
        {
            Cluster(0x2764, 14f, isColor: true),
            Cluster(0xFE0F, 0f),
            Cluster('中', 14f)
        };
        AppleCoreTextEngine.BuildWrappedClusterLinesCore(heartThenCjk, flags[..heartThenCjk.Count], 14f, 1f, spacedStyle, lines);
        Assert.Equal(2, lines.Count);
        Assert.Equal(2, lines[0].Count);
        Assert.Equal(14f, lines[0].WidthLogical, precision: 3);
        Assert.Equal(1, lines[1].Count);
        Assert.Equal(14f, lines[1].WidthLogical, precision: 3);

        AppleCoreTextEngine.BuildWrappedClusterLinesCore(heartThenCjk, flags[..heartThenCjk.Count], 14f, float.PositiveInfinity, spacedStyle, lines);
        Assert.Single(lines);
        Assert.Equal(30f, lines[0].WidthLogical, precision: 3); // 14 + 2 + 14

        // 2. Shaped color keycap/symbol emoji (ASCII base code point '1', IsColorGlyph = true) wraps cleanly before a word.
        var keycapAndWord = new List<AppleCoreTextEngine.StyledGlyphCluster>
        {
            Cluster('1', 18f, isColor: true, shapedLine: 1),
            Cluster('i', 4f),
            Cluster('i', 4f)
        };
        AppleCoreTextEngine.BuildWrappedClusterLinesCore(keycapAndWord, flags[..keycapAndWord.Count], 14f, 25f, spacedStyle, lines);
        Assert.Equal(2, lines.Count);
        Assert.Equal(18f, lines[0].WidthLogical, precision: 3);
        Assert.Equal(10f, lines[1].WidthLogical, precision: 3); // 'i' (4) + spacing (2) + 'i' (4)

        // 3. Cross-span ZWJ (U+200D) glues joined emoji across an earlier break and still terminates at 1px without blank lines.
        var cjkAndZwjEmoji = new List<AppleCoreTextEngine.StyledGlyphCluster>
        {
            Cluster('中', 14f),
            Cluster(0x1F469, 14f, isColor: true),
            Cluster(0x200D, 0f),
            Cluster(0x1F4BB, 14f, isColor: true)
        };
        AppleCoreTextEngine.BuildWrappedClusterLinesCore(cjkAndZwjEmoji, flags[..cjkAndZwjEmoji.Count], 14f, 28f, style: null, lines);
        Assert.Equal(2, lines.Count);
        Assert.Equal(1, lines[0].Count);
        Assert.Equal(14f, lines[0].WidthLogical, precision: 3);
        Assert.Equal(3, lines[1].Count);
        Assert.Equal(28f, lines[1].WidthLogical, precision: 3);

        AppleCoreTextEngine.BuildWrappedClusterLinesCore(cjkAndZwjEmoji[1..], flags[..3], 14f, 1f, style: null, lines);
        Assert.Equal(2, lines.Count);

        // 4. ZWSP (U+200B) acts as a zero-width break opportunity without contributing letter-spacing or phantom lines,
        //    preserving distinct proportional line widths (e.g. SF Pro 14pt "ab" = 17.0234375 vs wider "cd" = 17.1328125).
        var zwspWords = new List<AppleCoreTextEngine.StyledGlyphCluster>
        {
            Cluster('a', 7.8046875f),
            Cluster('b', 8.21875f),
            Cluster(0x200B, 0f),
            Cluster('c', 7.9140625f),
            Cluster('d', 8.21875f)
        };
        var proportionalStyle = new TextParagraphStyle { LetterSpacing = 1f };
        AppleCoreTextEngine.BuildWrappedClusterLinesCore(zwspWords, flags[..zwspWords.Count], 14f, 25.9375f, proportionalStyle, lines);
        Assert.Equal(2, lines.Count);
        Assert.Equal(17.0234375f, lines[0].WidthLogical, precision: 3); // "ab" + 1px spacing, zero trailing spacing for U+200B
        Assert.Equal(3, lines[1].StartCluster);
        Assert.Equal(17.1328125f, lines[1].WidthLogical, precision: 3); // "cd" + 1px spacing

        AppleCoreTextEngine.BuildWrappedClusterLinesCore(
            [Cluster('A', 8f), Cluster(0x200B, 0f), Cluster('B', 8f)],
            flags[..3],
            14f,
            1f,
            spacedStyle,
            lines);
        Assert.Equal(2, lines.Count);

        // 5. Leading or mid-line stray '\r' must neither emit a phantom empty line nor erase a preceding wide-cluster break.
        var leadingCr = new List<AppleCoreTextEngine.StyledGlyphCluster>
        {
            Cluster('\r', 0f),
            Cluster('开', 14f),
            Cluster('关', 14f)
        };
        AppleCoreTextEngine.BuildWrappedClusterLinesCore(leadingCr, flags[..leadingCr.Count], 14f, 1f, spacedStyle, lines);
        Assert.Equal(2, lines.Count);
        Assert.Equal(1, lines[0].StartCluster);
        Assert.Equal(14f, lines[0].WidthLogical, precision: 3);

        var midCr = new List<AppleCoreTextEngine.StyledGlyphCluster>
        {
            Cluster('中', 14f),
            Cluster('\r', 0f),
            Cluster('i', 4f),
            Cluster('i', 4f)
        };
        AppleCoreTextEngine.BuildWrappedClusterLinesCore(midCr, flags[..midCr.Count], 14f, 20f, spacedStyle, lines);
        Assert.Equal(2, lines.Count);
        Assert.Equal(14f, lines[0].WidthLogical, precision: 3);
        Assert.Equal(10f, lines[1].WidthLogical, precision: 3);

        // 6. An overflowing taller span cluster must not inflate the preceding line's height or baseline.
        var mixedSizes = new List<AppleCoreTextEngine.StyledGlyphCluster>
        {
            Cluster('中', 14f, lineHeight: 20f, ascent: 16f),
            Cluster('大', 28f, lineHeight: 40f, ascent: 32f)
        };
        AppleCoreTextEngine.BuildWrappedClusterLinesCore(mixedSizes, flags[..mixedSizes.Count], 14f, 14f, style: null, lines);
        Assert.Equal(2, lines.Count);
        Assert.Equal(20f, lines[0].HeightLogical, precision: 3);
        Assert.Equal(16f, lines[0].BaselineLogical, precision: 3);
        Assert.Equal(40f, lines[1].HeightLogical, precision: 3);
        Assert.Equal(32f, lines[1].BaselineLogical, precision: 3);
    }

    [Fact]
    public void BrowserCanvasAndManagedFallbackTextEngine_WrapMixedCjkLatinAndTrailingPunctuation_WithoutIndexOutOfRange()
    {
        const string mixedParagraph =
            "无需配置颜色时，顶部自动采样头部背景延伸至挖孔状态栏并按 WCAG 亮度自动切换白/黑时间电量图标；底部悬浮胶囊栏开启穿透后彻底消除底部白条。";

        var bridge = new MiSansLikeSystemTypographyBridge(supportsVerticalMetrics: true);
        using var canvasEngine = new BrowserCanvasTextEngine(
            bridge,
            new FontRegistryOptions { IncludeSystemDefaultFonts = false });
        using var fallbackEngine = new ManagedFallbackTextEngine(
            new FontRegistryOptions { IncludeSystemDefaultFonts = true },
            isHeadless: false);
        var atlas = new GpuShelfAtlas();

        var glyphs = new List<PositionedGlyphQuad>();
        var decorations = new List<PositionedDecorationRect>();

        for (var maxWidth = 36f; maxWidth <= 380f; maxWidth += 7f)
        {
            var req = new TextMeasureRequest(
                Text: mixedParagraph,
                FontSize: 13f,
                MaxWidth: maxWidth,
                FontWeight: 400,
                LineHeight: 1.45f);

            var canvasMetrics = canvasEngine.MeasureText(in req);
            Assert.True(canvasMetrics.LineCount >= 2);
            Assert.True(canvasMetrics.Width > 0f && canvasMetrics.Width <= maxWidth + 20f);

            var richMetrics = canvasEngine.MeasureRichText(mixedParagraph, 13f, maxWidth, style: null);
            Assert.True(richMetrics.LineCount >= 2);

            glyphs.Clear();
            decorations.Clear();
            canvasEngine.LayoutAndRasterizeParagraph(
                mixedParagraph,
                new LayoutRect(0f, 0f, maxWidth * 3f, canvasMetrics.Height * 3f),
                defaultFontSizeLogical: 13f,
                defaultColorRgba: 0x1118_27FFu,
                scaleFactor: 3f,
                style: null,
                atlas,
                glyphs,
                decorations);
            Assert.NotEmpty(glyphs);

            var fallbackMetrics = fallbackEngine.MeasureText(in req);
            Assert.True(fallbackMetrics.LineCount >= 2);
            Assert.True(fallbackMetrics.Width > 0f);
        }
    }

    [Fact]
    public async Task UnixOpenGlesGpuDevice_DetachSurface_CallsReleaseCurrent_AllowingCrossThreadReattach()
    {
        var provider = new ThreadStrictOpenGlesProvider();
        var device = new UnixOpenGlesGpuDevice(preferUncappedPresent: false);

        // Bind and detach on a dedicated simulated Raster thread; DetachSurface() MUST unbind EGL from that thread.
        await Task.Run(() =>
        {
            device.BindProviderForLifecycleTest(provider);
            Assert.NotEqual(0, provider.BoundThreadId);
            device.DetachSurface();
        });

        Assert.Equal(0, provider.BoundThreadId);
        Assert.True(provider.ReleaseCurrentCount >= 1);
        Assert.True(provider.MakeCurrent(), "UI thread MakeCurrent must succeed without EGL_BAD_ACCESS after Raster DetachSurface().");
        provider.ReleaseCurrent();

        // Failed AttachOrReattachSurface rollback on Raster thread must also unbind EGL cleanly.
        var surface = NativeRenderSurface.CreateOpenGles(provider, 1080, 2400, 3f);
        await Task.Run(() =>
        {
            device.AttachOrReattachSurface(in surface);
            device.Dispose();
        });
        Assert.Equal(0, provider.BoundThreadId);
        Assert.True(provider.MakeCurrent());
        provider.ReleaseCurrent();
    }

    private static byte[] BuildSyntheticOttoCffFont(bool isCff2, ushort cjkAdvance = 1000)
    {
        // Glyph 0: .notdef, Glyph 1: cubic circle/ring ('中' / '图'), Glyph 2: cubic circle ('•' / '★')
        var head = new byte[54];
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(0, 4), 0x00010000u);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(18, 2), 1000);

        var hhea = new byte[36];
        BinaryPrimitives.WriteUInt32BigEndian(hhea.AsSpan(0, 4), 0x00010000u);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(4, 2), 820);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(6, 2), -180);
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34, 2), 3);

        var maxp = new byte[6];
        BinaryPrimitives.WriteUInt32BigEndian(maxp.AsSpan(0, 4), 0x00005000u); // OpenType CFF maxp version 0.5
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(4, 2), 3);

        var hmtx = new byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(hmtx.AsSpan(0, 2), 500);
        BinaryPrimitives.WriteUInt16BigEndian(hmtx.AsSpan(4, 2), cjkAdvance);
        BinaryPrimitives.WriteUInt16BigEndian(hmtx.AsSpan(8, 2), 600);

        // cmap format 12: map U+2022 / U+2605 -> glyph 2, U+4E2D / U+56FE -> glyph 1
        uint symCp = isCff2 ? 0x2605u : 0x2022u;
        uint cjkCp = isCff2 ? 0x56FEu : 0x4E2Du;
        var cmap = new byte[4 + 8 + 16 + (2 * 12)];
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(2, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(4, 2), 3);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(6, 2), 10);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(8, 4), 12u);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(12, 2), 12);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(16, 4), 40u);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(24, 4), 2u);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(28, 4), symCp);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(32, 4), symCp);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(36, 4), 2u);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(40, 4), cjkCp);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(44, 4), cjkCp);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(48, 4), 1u);

        var nameBytes = Encoding.BigEndianUnicode.GetBytes(isCff2 ? "WowCff2Test" : "WowCff1Test");
        var name = new byte[18 + nameBytes.Length];
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(2, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(4, 2), 18);
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(6, 2), 3);
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(8, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(10, 2), 0x0409);
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(12, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(14, 2), (ushort)nameBytes.Length);
        nameBytes.CopyTo(name, 18);

        var cffPayload = isCff2 ? BuildMinimalCff2Table() : BuildMinimalCff1Table();
        var cffTag = isCff2 ? 0x43464632u : 0x43464620u;

        (uint Tag, byte[] Data)[] tables =
        [
            (cffTag, cffPayload),
            (0x636D6170u, cmap),
            (0x68656164u, head),
            (0x68686561u, hhea),
            (0x686D7478u, hmtx),
            (0x6D617870u, maxp),
            (0x6E616D65u, name)
        ];
        Array.Sort(tables, static (a, b) => a.Tag.CompareTo(b.Tag));

        var dirLen = 12 + (tables.Length * 16);
        var totalLen = dirLen;
        for (var i = 0; i < tables.Length; i++)
        {
            totalLen += (tables[i].Data.Length + 3) & ~3;
        }

        var sfnt = new byte[totalLen];
        BinaryPrimitives.WriteUInt32BigEndian(sfnt.AsSpan(0, 4), 0x4F54544Fu); // 'OTTO'
        BinaryPrimitives.WriteUInt16BigEndian(sfnt.AsSpan(4, 2), (ushort)tables.Length);

        var dataPos = dirLen;
        for (var i = 0; i < tables.Length; i++)
        {
            var rec = sfnt.AsSpan(12 + (i * 16), 16);
            BinaryPrimitives.WriteUInt32BigEndian(rec[..4], tables[i].Tag);
            BinaryPrimitives.WriteUInt32BigEndian(rec.Slice(8, 4), (uint)dataPos);
            BinaryPrimitives.WriteUInt32BigEndian(rec.Slice(12, 4), (uint)tables[i].Data.Length);
            tables[i].Data.CopyTo(sfnt, dataPos);
            dataPos += (tables[i].Data.Length + 3) & ~3;
        }

        return sfnt;
    }

    private static byte[] BuildMinimalCff1Table()
    {
        static void PushInt(List<byte> dst, short v)
        {
            dst.Add(28);
            dst.Add((byte)(v >> 8));
            dst.Add((byte)(v & 0xFF));
        }

        // Charstring for a smooth closed cubic oval: rmoveto(500, 100), rrcurveto(220,0, 350,140, 0,300), rrcurveto(0,160, -130,300, -350,0),
        // rrcurveto(-220,0, -350,-140, 0,-300), rrcurveto(0,-160, 130,-300, 350,0), endchar
        var csOval = new List<byte>();
        PushInt(csOval, 500); PushInt(csOval, 100); csOval.Add(21); // rmoveto
        PushInt(csOval, 220); PushInt(csOval, 0); PushInt(csOval, 130); PushInt(csOval, 140); PushInt(csOval, 0); PushInt(csOval, 160); csOval.Add(8);
        PushInt(csOval, 0); PushInt(csOval, 160); PushInt(csOval, -130); PushInt(csOval, 140); PushInt(csOval, -220); PushInt(csOval, 0); csOval.Add(8);
        PushInt(csOval, -220); PushInt(csOval, 0); PushInt(csOval, -130); PushInt(csOval, -140); PushInt(csOval, 0); PushInt(csOval, -160); csOval.Add(8);
        PushInt(csOval, 0); PushInt(csOval, -160); PushInt(csOval, 130); PushInt(csOval, -140); PushInt(csOval, 220); PushInt(csOval, 0); csOval.Add(8);
        csOval.Add(14); // endchar

        byte[] cs0 = [14]; // .notdef
        var cs1 = csOval.ToArray();
        var cs2 = csOval.ToArray();

        var nameIdx = PackCff1Index([Encoding.ASCII.GetBytes("WowCff1")]);
        var strIdx = PackCff1Index([]);
        var gsubrIdx = PackCff1Index([]);
        var charStringsIdx = PackCff1Index([cs0, cs1, cs2]);

        // Compute exact CharStrings offset using fixed 5-byte Top DICT integer operator (29 + int32 + op 17 = 6 bytes)
        byte[] topDictEntry = new byte[6];
        var topDictIdxPlaceholder = PackCff1Index([topDictEntry]);
        var charStringsOffset = 4 + nameIdx.Length + topDictIdxPlaceholder.Length + strIdx.Length + gsubrIdx.Length;

        topDictEntry[0] = 29;
        BinaryPrimitives.WriteInt32BigEndian(topDictEntry.AsSpan(1, 4), charStringsOffset);
        topDictEntry[5] = 17; // CharStrings
        var topDictIdx = PackCff1Index([topDictEntry]);

        using var ms = new MemoryStream();
        ms.Write([1, 0, 4, 1]); // CFF v1 header
        ms.Write(nameIdx);
        ms.Write(topDictIdx);
        ms.Write(strIdx);
        ms.Write(gsubrIdx);
        ms.Write(charStringsIdx);
        return ms.ToArray();
    }

    private static byte[] BuildMinimalCff2Table()
    {
        static void PushInt(List<byte> dst, short v)
        {
            dst.Add(28);
            dst.Add((byte)(v >> 8));
            dst.Add((byte)(v & 0xFF));
        }

        // CFF2 charstring exercising vsindex (15) + blend (16, with 1 variation region) + cubic curves (no endchar in CFF2!)
        var csCff2 = new List<byte>();
        PushInt(csCff2, 0); csCff2.Add(15); // vsindex 0
        // blend 2 base coords (480, 120) + 2 deltas (15, -10) with n=2 -> pops deltas and keeps (480, 120)
        PushInt(csCff2, 480); PushInt(csCff2, 120); PushInt(csCff2, 15); PushInt(csCff2, -10); PushInt(csCff2, 2); csCff2.Add(16);
        csCff2.Add(21); // rmoveto(480, 120)
        PushInt(csCff2, 200); PushInt(csCff2, 0); PushInt(csCff2, 140); PushInt(csCff2, 140); PushInt(csCff2, 0); PushInt(csCff2, 180); csCff2.Add(8);
        PushInt(csCff2, 0); PushInt(csCff2, 180); PushInt(csCff2, -140); PushInt(csCff2, 140); PushInt(csCff2, -200); PushInt(csCff2, 0); csCff2.Add(8);
        PushInt(csCff2, -200); PushInt(csCff2, 0); PushInt(csCff2, -140); PushInt(csCff2, -140); PushInt(csCff2, 0); PushInt(csCff2, -180); csCff2.Add(8);
        PushInt(csCff2, 0); PushInt(csCff2, -180); PushInt(csCff2, 140); PushInt(csCff2, -140); PushInt(csCff2, 200); PushInt(csCff2, 0); csCff2.Add(8);

        var gsubrIdx = PackCff2Index([]);
        var charStringsIdx = PackCff2Index([[28, 0, 0], csCff2.ToArray(), csCff2.ToArray()]);

        // Minimal VariationStore with 1 ItemVariationData subtable having regionIndexCount = 1
        var vstore = new byte[2 + 12 + 8];
        BinaryPrimitives.WriteUInt16BigEndian(vstore.AsSpan(0, 2), 20); // store length
        BinaryPrimitives.WriteUInt16BigEndian(vstore.AsSpan(2, 2), 1);  // format = 1
        BinaryPrimitives.WriteUInt32BigEndian(vstore.AsSpan(4, 4), 12u);
        BinaryPrimitives.WriteUInt16BigEndian(vstore.AsSpan(8, 2), 1);  // itemVariationDataCount = 1
        BinaryPrimitives.WriteUInt32BigEndian(vstore.AsSpan(10, 4), 12u); // subtable offset = 12
        BinaryPrimitives.WriteUInt16BigEndian(vstore.AsSpan(14, 2), 0); // itemCount
        BinaryPrimitives.WriteUInt16BigEndian(vstore.AsSpan(16, 2), 0); // wordDeltaCount
        BinaryPrimitives.WriteUInt16BigEndian(vstore.AsSpan(18, 2), 1); // regionIndexCount = 1!

        // FDArray with 1 Font DICT (empty Private DICT 0,0) + FDSelect Format 0 ([0, 0, 0])
        byte[] fd0 = [139, 139, 18]; // Private(size=0, off=0)
        var fdArrayIdx = PackCff2Index([fd0]);
        byte[] fdSelect = [0, 0, 0, 0];

        // Top DICT: 4 entries using fixed 5-byte int32 encoding (6 or 7 bytes each):
        // CharStrings (op 17: 6B) + vstore (op 24: 6B) + FDArray (op 12 36: 7B) + FDSelect (op 12 37: 7B) = 26 bytes
        const int hdrLen = 5;
        const int topDictLen = 26;
        var gsubrOff = hdrLen + topDictLen;
        var charStringsOff = gsubrOff + gsubrIdx.Length;
        var vstoreOff = charStringsOff + charStringsIdx.Length;
        var fdArrayOff = vstoreOff + vstore.Length;
        var fdSelectOff = fdArrayOff + fdArrayIdx.Length;

        var topDict = new byte[topDictLen];
        topDict[0] = 29; BinaryPrimitives.WriteInt32BigEndian(topDict.AsSpan(1, 4), charStringsOff); topDict[5] = 17;
        topDict[6] = 29; BinaryPrimitives.WriteInt32BigEndian(topDict.AsSpan(7, 4), vstoreOff); topDict[11] = 24;
        topDict[12] = 29; BinaryPrimitives.WriteInt32BigEndian(topDict.AsSpan(13, 4), fdArrayOff); topDict[17] = 12; topDict[18] = 36;
        topDict[19] = 29; BinaryPrimitives.WriteInt32BigEndian(topDict.AsSpan(20, 4), fdSelectOff); topDict[24] = 12; topDict[25] = 37;

        using var ms = new MemoryStream();
        ms.Write([2, 0, 5, 0, topDictLen]);
        ms.Write(topDict);
        ms.Write(gsubrIdx);
        ms.Write(charStringsIdx);
        ms.Write(vstore);
        ms.Write(fdArrayIdx);
        ms.Write(fdSelect);
        return ms.ToArray();
    }

    private static byte[] PackCff1Index(byte[][] items)
    {
        if (items.Length == 0)
        {
            return [0, 0];
        }

        using var ms = new MemoryStream();
        Span<byte> u16 = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(u16, (ushort)items.Length);
        ms.Write(u16);
        ms.WriteByte(2); // offSize = 2

        var off = 1;
        for (var i = 0; i <= items.Length; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(u16, (ushort)off);
            ms.Write(u16);
            if (i < items.Length) off += items[i].Length;
        }
        for (var i = 0; i < items.Length; i++)
        {
            ms.Write(items[i]);
        }
        return ms.ToArray();
    }

    private static byte[] PackCff2Index(byte[][] items)
    {
        if (items.Length == 0)
        {
            return [0, 0, 0, 0];
        }

        using var ms = new MemoryStream();
        Span<byte> u32 = stackalloc byte[4];
        Span<byte> u16 = stackalloc byte[2];
        BinaryPrimitives.WriteUInt32BigEndian(u32, (uint)items.Length);
        ms.Write(u32);
        ms.WriteByte(2); // offSize = 2

        var off = 1;
        for (var i = 0; i <= items.Length; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(u16, (ushort)off);
            ms.Write(u16);
            if (i < items.Length) off += items[i].Length;
        }
        for (var i = 0; i < items.Length; i++)
        {
            ms.Write(items[i]);
        }
        return ms.ToArray();
    }

    [Fact]
    public void CssFontWeightAndLineHeight_DirectAndParentInherited_PropagateToLayoutAndDrawText_WithExplicitOverridePrecedence()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var unstyledBox = arena.CreateNode(ElementTag.Div, "UnstyledBox");
        var unstyledText = arena.CreateNode(ElementTag.Text, "UnstyledText");
        arena.SetText(unstyledText, "Plain Regular");
        arena.AppendChild(unstyledBox, unstyledText);
        arena.AppendChild(root, unstyledBox);

        var direct500 = arena.CreateNode(ElementTag.Text, "Direct500");
        arena.SetText(direct500, "Medium 500");
        arena.AppendChild(root, direct500);

        var direct600 = arena.CreateNode(ElementTag.Text, "Direct600");
        arena.SetText(direct600, "Semibold 600");
        arena.AppendChild(root, direct600);

        var direct650Extras = arena.CreateNode(ElementTag.Text, "Direct650Extras");
        arena.SetText(direct650Extras, "Bold 650 Italic");
        arena.AppendChild(root, direct650Extras);

        var direct700Compact = arena.CreateNode(ElementTag.Text, "Direct700Compact");
        arena.SetText(direct700Compact, "Heading Compact\nSecond Line");
        arena.AppendChild(root, direct700Compact);

        var inheritedSection = arena.CreateNode(ElementTag.Div, "InheritedSection");
        var inheritedWrapper = arena.CreateNode(ElementTag.Div, "InheritedWrapper");
        var inheritedChildText = arena.CreateNode(ElementTag.Text, "InheritedChildText");
        arena.SetText(inheritedChildText, "Inherited Bold\nSecond Line");
        var resetGrandchildText = arena.CreateNode(ElementTag.Text, "ResetGrandchildText");
        arena.SetText(resetGrandchildText, "Reset Normal");
        var partialOverrideText = arena.CreateNode(ElementTag.Text, "PartialOverrideText");
        arena.SetText(partialOverrideText, "Ellipsis Inherits Weight");
        var explicitOverrideText = arena.CreateNode(ElementTag.Text, "ExplicitOverrideText");
        arena.SetText(explicitOverrideText, "Explicit 400 Override");

        arena.AppendChild(inheritedWrapper, inheritedChildText);
        arena.AppendChild(inheritedWrapper, resetGrandchildText);
        arena.AppendChild(inheritedWrapper, partialOverrideText);
        arena.AppendChild(inheritedWrapper, explicitOverrideText);
        arena.AppendChild(inheritedSection, inheritedWrapper);
        arena.AppendChild(root, inheritedSection);

        var clsRoot = CssAtomRegistry.Intern("fix28-root");
        var clsPlainBox = CssAtomRegistry.Intern("fix28-plain-box");
        var clsW500 = CssAtomRegistry.Intern("fix28-w500");
        var clsW600 = CssAtomRegistry.Intern("fix28-w600");
        var clsW650Extras = CssAtomRegistry.Intern("fix28-w650-extras");
        var clsW700Compact = CssAtomRegistry.Intern("fix28-w700-compact");
        var clsInherited = CssAtomRegistry.Intern("fix28-inherited");
        var clsReset = CssAtomRegistry.Intern("fix28-reset");

        arena.ToggleClass(root, clsRoot, true);
        arena.ToggleClass(unstyledBox, clsPlainBox, true);
        arena.ToggleClass(direct500, clsW500, true);
        arena.ToggleClass(direct600, clsW600, true);
        arena.ToggleClass(direct650Extras, clsW650Extras, true);
        arena.ToggleClass(direct700Compact, clsW700Compact, true);
        arena.ToggleClass(inheritedSection, clsInherited, true);
        arena.ToggleClass(resetGrandchildText, clsReset, true);

        var css = new StyleSheetBuilder(scopeId: 0);
        css.Rule(clsRoot).FlexColumn().Width(420f);
        css.Rule(clsPlainBox).Background(new ColorRgba(250, 250, 250, 255)).Color(new ColorRgba(34, 34, 34, 255));
        css.Rule(clsW500).FontSize(16f).FontWeight(500).LineHeight(1.5f);
        css.Rule(clsW600).FontSize(16f).FontWeight(600).LineHeight(1.75f);
        css.Rule(clsW650Extras)
            .FontSize(16f)
            .FontWeight(650)
            .LineHeight(1.6f)
            .FontStyle(CssFontStyle.Italic)
            .TextDecoration(CssTextDecorationLine.Underline)
            .LetterSpacing(1f);
        css.Rule(clsW700Compact).FontSize(16f).FontWeight(700).LineHeight(1.2f);
        css.Rule(clsInherited).FontSize(16f).FontWeight(700).LineHeight(2.0f);
        css.Rule(clsReset).FontWeight(400).LineHeight(0f); // CSS `line-height: normal`

        StyleResolver.ApplyStyleTree(arena, root, css.Build());

        using var backend = new CustomMockBackend(RenderExecutionMode.SingleThreaded, 420, 600);
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine(EstimatedTextMeasurer.Instance);
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        // Partial SetNodeTextStyle (no FontWeight/LineHeight specified) must still inherit CSS FontWeight=700 & LineHeight=2.0
        pipeline.SetNodeTextStyle(partialOverrideText, new TextParagraphStyle
        {
            MaxLines = 1,
            Ellipsis = "…"
        });

        // Explicit SetNodeTextStyle FontWeight/LineHeight must take precedence over CSS
        pipeline.SetNodeTextStyle(explicitOverrideText, new TextParagraphStyle
        {
            FontWeight = 400,
            LineHeight = 1.15f
        });

        DisplayList? capturedFirst = null;
        pipeline.OverlayPaintHook = dl =>
        {
            var copy = new DisplayList();
            copy.CopyFrom(dl);
            capturedFirst = copy;
        };

        var frame1 = pipeline.TickFrame(root, 420f, 600f, 1f);
        Assert.False(frame1.Skipped);
        Assert.NotNull(capturedFirst);

        static TextParagraphStyle? FindDrawTextStyle(DisplayList dl, string text)
        {
            for (var i = 0; i < dl.Commands.Count; i++)
            {
                var cmd = dl.Commands[i];
                if (cmd.Kind == DisplayListCommandKind.DrawText && cmd.Text == text)
                {
                    return cmd.TextStyle;
                }
            }

            throw new Xunit.Sdk.XunitException($"DrawText command for '{text}' was not recorded.");
        }

        // 1. Unstyled text inside a box without font-weight/line-height preserves default null paragraph style (natural line-height)
        Assert.Null(FindDrawTextStyle(capturedFirst!, "Plain Regular"));

        // 2. Direct CSS rules (including 1.5f == DefaultLineHeight when explicitly declared) propagate to DrawText
        var style500 = FindDrawTextStyle(capturedFirst!, "Medium 500");
        Assert.NotNull(style500);
        Assert.Equal(500, style500!.FontWeight);
        Assert.Equal(1.5f, style500.LineHeight, precision: 3);

        var style600 = FindDrawTextStyle(capturedFirst!, "Semibold 600");
        Assert.NotNull(style600);
        Assert.Equal(600, style600!.FontWeight);
        Assert.Equal(1.75f, style600.LineHeight, precision: 3);

        var style650 = FindDrawTextStyle(capturedFirst!, "Bold 650 Italic");
        Assert.NotNull(style650);
        Assert.Equal(650, style650!.FontWeight);
        Assert.Equal(1.6f, style650.LineHeight, precision: 3);
        Assert.Equal(TextFontStyle.Italic, style650.FontStyle);
        Assert.True((style650.Decorations & TextDecorations.Underline) != 0);
        Assert.Equal(1f, style650.LetterSpacing, precision: 3);

        var style700Compact = FindDrawTextStyle(capturedFirst!, "Heading Compact\nSecond Line");
        Assert.NotNull(style700Compact);
        Assert.Equal(700, style700Compact!.FontWeight);
        Assert.Equal(1.2f, style700Compact.LineHeight, precision: 3);

        // 3. Parent-inherited font-weight: 700 and line-height: 2.0 propagate through intermediate wrapper to child text
        var styleInherited = FindDrawTextStyle(capturedFirst!, "Inherited Bold\nSecond Line");
        Assert.NotNull(styleInherited);
        Assert.Equal(700, styleInherited!.FontWeight);
        Assert.Equal(2.0f, styleInherited.LineHeight, precision: 3);

        // Layout height reflects CSS line-height (2 lines * 16px * 2.0 = 64px vs 2 lines * 16px * 1.2 = 38.4px)
        var compactHeight = arena.GetBoxModel(direct700Compact).ContentBox.Height;
        var inheritedHeight = arena.GetBoxModel(inheritedChildText).ContentBox.Height;
        Assert.Equal(38.4f, compactHeight, precision: 1);
        Assert.Equal(64.0f, inheritedHeight, precision: 1);

        // 4. Grandchild CSS reset (`font-weight: 400; line-height: normal`) restores default regular/normal style
        var styleReset = FindDrawTextStyle(capturedFirst!, "Reset Normal");
        Assert.Null(styleReset);

        // 5. SetNodeTextStyle precedence: partial style inherits CSS FontWeight/LineHeight; explicit style overrides CSS
        var stylePartial = FindDrawTextStyle(capturedFirst!, "Ellipsis Inherits Weight");
        Assert.NotNull(stylePartial);
        Assert.Equal(700, stylePartial!.FontWeight);
        Assert.Equal(2.0f, stylePartial.LineHeight, precision: 3);
        Assert.Equal(1u, stylePartial.MaxLines);
        Assert.Equal("…", stylePartial.Ellipsis);
        Assert.Equal(32.0f, arena.GetBoxModel(partialOverrideText).ContentBox.Height, precision: 1);

        var styleExplicit = FindDrawTextStyle(capturedFirst!, "Explicit 400 Override");
        Assert.NotNull(styleExplicit);
        Assert.Equal(400, styleExplicit!.FontWeight);
        Assert.Equal(1.15f, styleExplicit.LineHeight, precision: 3);
        Assert.Equal(18.4f, arena.GetBoxModel(explicitOverrideText).ContentBox.Height, precision: 1);

        // 6. Second repaint reuses the exact cached immutable TextParagraphStyle instances
        DisplayList? capturedSecond = null;
        pipeline.OverlayPaintHook = dl =>
        {
            var copy = new DisplayList();
            copy.CopyFrom(dl);
            capturedSecond = copy;
        };
        arena.MarkDirty(root, DirtyFlags.Paint);
        var frame2 = pipeline.TickFrame(root, 420f, 600f, 1f);
        Assert.False(frame2.Skipped);
        Assert.NotNull(capturedSecond);
        Assert.Same(style500, FindDrawTextStyle(capturedSecond!, "Medium 500"));
        Assert.Same(style600, FindDrawTextStyle(capturedSecond!, "Semibold 600"));
        Assert.Same(styleInherited, FindDrawTextStyle(capturedSecond!, "Inherited Bold\nSecond Line"));
        Assert.Same(stylePartial, FindDrawTextStyle(capturedSecond!, "Ellipsis Inherits Weight"));
    }

    [Fact]
    public void CssFontWeightAndLineHeight_LiveGpuTextEngine_RendersHeavierBoldGlyphsAndTallerLineBoxesWithoutSetNodeTextStyle()
    {
        static (long AtlasAlphaSum, float TextBoxWidth, float MultiLineHeight, int RecordedWeight, float RecordedLineHeight) RenderSample(
            int cssFontWeight,
            float cssLineHeight,
            bool setOnParentContainer)
        {
            var arena = new NodeArena();
            var root = arena.CreateNode(ElementTag.Root, "Root");
            var container = arena.CreateNode(ElementTag.Div, "Container");
            var headline = arena.CreateNode(ElementTag.Text, "Headline");
            arena.SetText(headline, "AudioRelaySharp 音频中继 Bold");
            var paragraph = arena.CreateNode(ElementTag.Text, "Paragraph");
            arena.SetText(paragraph, "First line\nSecond line");

            arena.AppendChild(container, headline);
            arena.AppendChild(container, paragraph);
            arena.AppendChild(root, container);

            var clsRoot = CssAtomRegistry.Intern("fix28-gpu-root");
            var clsTarget = CssAtomRegistry.Intern("fix28-gpu-target");
            arena.ToggleClass(root, clsRoot, true);
            arena.ToggleClass(setOnParentContainer ? container : headline, clsTarget, true);
            if (!setOnParentContainer)
            {
                arena.ToggleClass(paragraph, clsTarget, true);
            }

            var css = new StyleSheetBuilder(scopeId: 0);
            css.Rule(clsRoot)
                .FlexColumn()
                .Width(520f)
                .Background(new ColorRgba(255, 255, 255, 255));
            css.Rule(clsTarget)
                .FontFamily("Segoe UI")
                .FontSize(22f)
                .FontWeight(cssFontWeight)
                .LineHeight(cssLineHeight)
                .Color(new ColorRgba(20, 20, 20, 255));

            StyleResolver.ApplyStyleTree(arena, root, css.Build());

            var surface = new NativeRenderSurface
            {
                Kind = NativeRenderSurfaceKind.OpenGles,
                PhysicalWidth = 520,
                PhysicalHeight = 220,
                ScaleFactor = 1f
            };
            var mockDevice = new RecordingLiveGpuDevice(520, 220, 1f);
            var textEngine = GpuPlatformFactory.CreateTextEngine(FontRegistryOptions.Default, isHeadless: false, in surface);
            using var gpuBackend = new GpuRenderBackend(mockDevice, textEngine, in surface, RenderExecutionMode.SingleThreaded);
            var scheduler = new ReactiveScheduler();
            var layout = new FlexLayoutEngine(gpuBackend.TextMeasurer);
            var pipeline = new RenderFramePipeline(arena, scheduler, layout, gpuBackend);

            int recordedWeight = 400;
            float recordedLh = 0f;
            pipeline.OverlayPaintHook = dl =>
            {
                for (var i = 0; i < dl.Commands.Count; i++)
                {
                    var cmd = dl.Commands[i];
                    if (cmd.Kind == DisplayListCommandKind.DrawText && cmd.Text == "AudioRelaySharp 音频中继 Bold")
                    {
                        recordedWeight = cmd.TextStyle?.FontWeight ?? 400;
                        recordedLh = cmd.TextStyle?.LineHeight ?? 0f;
                    }
                }
            };

            var frame = pipeline.TickFrame(root, 520f, 220f, 1f);
            Assert.False(frame.Skipped);
            Assert.True(mockDevice.R8AtlasSynced);

            return (
                AtlasAlphaSum: mockDevice.TotalR8DirtyAlphaSum,
                TextBoxWidth: arena.GetBoxModel(headline).ContentBox.Width,
                MultiLineHeight: arena.GetBoxModel(paragraph).ContentBox.Height,
                RecordedWeight: recordedWeight,
                RecordedLineHeight: recordedLh);
        }

        var regular400 = RenderSample(cssFontWeight: 400, cssLineHeight: 1.2f, setOnParentContainer: false);
        var semibold600 = RenderSample(cssFontWeight: 600, cssLineHeight: 1.5f, setOnParentContainer: false);
        var inheritedBold700 = RenderSample(cssFontWeight: 700, cssLineHeight: 2.0f, setOnParentContainer: true);

        Assert.Equal(400, regular400.RecordedWeight);
        Assert.Equal(1.2f, regular400.RecordedLineHeight, precision: 3);
        Assert.Equal(600, semibold600.RecordedWeight);
        Assert.Equal(1.5f, semibold600.RecordedLineHeight, precision: 3);
        Assert.Equal(700, inheritedBold700.RecordedWeight);
        Assert.Equal(2.0f, inheritedBold700.RecordedLineHeight, precision: 3);

        // Line-height multiplier must expand multi-line layout height across both native DirectWrite and fallback engines
        Assert.True(
            semibold600.MultiLineHeight > regular400.MultiLineHeight + 8f,
            $"Expected line-height 1.5 ({semibold600.MultiLineHeight:F2}px) > line-height 1.2 ({regular400.MultiLineHeight:F2}px).");
        Assert.True(
            inheritedBold700.MultiLineHeight > semibold600.MultiLineHeight + 14f,
            $"Expected inherited line-height 2.0 ({inheritedBold700.MultiLineHeight:F2}px) > line-height 1.5 ({semibold600.MultiLineHeight:F2}px).");

        if (OperatingSystem.IsWindows())
        {
            // On Windows DirectWrite, Segoe UI / Microsoft YaHei Bold (700) and Semibold (600) rasterize strictly heavier R8 ink coverage than Regular (400)
            Assert.True(
                semibold600.AtlasAlphaSum > regular400.AtlasAlphaSum,
                $"Expected CSS font-weight 600 R8 ink ({semibold600.AtlasAlphaSum}) > Regular 400 ({regular400.AtlasAlphaSum}).");
            Assert.True(
                inheritedBold700.AtlasAlphaSum > regular400.AtlasAlphaSum,
                $"Expected parent-inherited CSS font-weight 700 R8 ink ({inheritedBold700.AtlasAlphaSum}) > Regular 400 ({regular400.AtlasAlphaSum}).");
        }
    }

    [Fact]
    public void Issue83_DetachSurfaceKeepContext_ReattachesWithoutDisposingDeviceOrLosingCpuEvictedGpuTextures_AndD3d11DeviceLostRecoversAcrossMultipleWindows()
    {
        // 1. DetachSurfaceKeepContext -> AttachSurface fast rebind preserving GPU-resident textures whose CPU pixels were evicted
        var surface = new NativeRenderSurface
        {
            Kind = NativeRenderSurfaceKind.OpenGles,
            PhysicalWidth = 320,
            PhysicalHeight = 200,
            ScaleFactor = 1f
        };
        var mockDevice = new LifecycleTrackingGpuDevice(320, 200);
        var textEngine = GpuPlatformFactory.CreateTextEngine(FontRegistryOptions.Default, isHeadless: false, in surface);
        using (var backend = new GpuRenderBackend(mockDevice, textEngine, in surface, RenderExecutionMode.SingleThreaded))
        {
            var registry = new ImageSourceRegistry();
            var pixels = new byte[16 * 16 * 4];
            for (var i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = 24;
                pixels[i + 1] = 144;
                pixels[i + 2] = 255;
                pixels[i + 3] = 255;
            }
            var img = DecodedImage.CreateFromOwnedBuffer(16, 16, pixels, isPremultiplied: false);
            var imgKey = ImageKey.FromUri("resident://avatar");
            _ = registry.Register(imgKey, img);

            var dl1 = new DisplayList { ClearColorRgba = 0xFFFF_FFFFu, ImageRegistry = registry };
            dl1.DrawImage(new LayoutRect(10, 10, 64, 64), imgKey, img, ImageFit.Fill);
            dl1.DrawText(new LayoutRect(10, 90, 200, 30), "Resident GPU Texture", 16f, 0xFF111111u);
            backend.SubmitFrame(dl1, 320f, 200f, 1f);

            Assert.Equal(1, mockDevice.PresentCount);
            Assert.Equal(1, mockDevice.TotalTextureUploads);
            Assert.Equal(1, backend.GetCacheStats().CachedTextures);

            // Simulate ImageSourceRegistry LRU eviction of CPU pixels: only GPU texture in GpuTextureCache remains!
            Assert.True(registry.Unregister(imgKey));
            Assert.False(registry.TryGet(imgKey, out _, out _));

            // Background -> DetachSurfaceKeepContext -> Foreground -> AttachSurface
            backend.DetachSurfaceKeepContext();
            Assert.False(backend.HasAttachedSurface);
            Assert.True(backend.IsContextAlive);
            Assert.Equal(1, backend.SurfaceDetachCount);
            Assert.Equal(0, mockDevice.DisposeCount);

            backend.AttachSurface(in surface);
            Assert.True(backend.HasAttachedSurface);
            Assert.True(backend.IsNativeGpuActive);
            Assert.Equal(1, backend.SurfaceReattachCount);
            Assert.Equal(0, mockDevice.DisposeCount);
            Assert.Equal(1, backend.GetCacheStats().CachedTextures);

            // Frame 2 references imgKey with key-only DrawImage and CPU registry evicted -> must draw resident GPU texture cleanly!
            var dl2 = new DisplayList { ClearColorRgba = 0xFFFF_FFFFu, ImageRegistry = registry };
            dl2.DrawImage(new LayoutRect(10, 10, 64, 64), imgKey, ImageFit.Fill);
            backend.SubmitFrame(dl2, 320f, 200f, 1f);

            Assert.Equal(2, mockDevice.PresentCount);
            Assert.Equal(0, mockDevice.DanglingTextureBatchCount);
            Assert.Equal(1, mockDevice.LastExternalImageBatchCount);
        }

        // 2. Real Windows Direct3D 11 multi-window TDR (DXGI_ERROR_DEVICE_REMOVED) self-healing & fast surface rebind
        if (OperatingSystem.IsWindows())
        {
            var createOpts = new WindowCreateOptions { DeferShow = true };
            using var winA = new WowUI.Platform.Desktop.Win32NativeWindow("Issue83-WinA", 240, 160, enableDirectComposition: false, createOpts);
            using var winB = new WowUI.Platform.Desktop.Win32NativeWindow("Issue83-WinB", 240, 160, enableDirectComposition: false, createOpts);

            var descA = new Win32RenderSurface(winA.HInstance, winA.Hwnd, winA.PresentationHwnd, winA.IsDirectCompositionActive);
            var descB = new Win32RenderSurface(winB.HInstance, winB.Hwnd, winB.PresentationHwnd, winB.IsDirectCompositionActive);
            var surfA = NativeRenderSurface.CreateWin32(in descA, winA.PhysicalWidth, winA.PhysicalHeight, winA.ScaleFactor);
            var surfB = NativeRenderSurface.CreateWin32(in descB, winB.PhysicalWidth, winB.PhysicalHeight, winB.ScaleFactor);

            var opts = new RenderBackendCreationOptions(ExecutionMode: RenderExecutionMode.SingleThreaded);
            using var backendA = new GpuRenderBackend(in surfA, in opts);
            using var backendB = new GpuRenderBackend(in surfB, in opts);

            if (backendA.IsNativeGpuActive && backendB.IsNativeGpuActive)
            {
                var redPixels = new byte[8 * 8 * 4];
                for (var i = 0; i < redPixels.Length; i += 4)
                {
                    redPixels[i] = 235;
                    redPixels[i + 1] = 45;
                    redPixels[i + 2] = 45;
                    redPixels[i + 3] = 255;
                }
                var redImg = DecodedImage.CreateFromOwnedBuffer(8, 8, redPixels, isPremultiplied: false);
                var reg = new ImageSourceRegistry();
                var redKey = ImageKey.FromUri("tdr://red");
                _ = reg.Register(redKey, redImg);

                static DisplayList BuildTdrTestFrame(ImageSourceRegistry r, ImageKey k, DecodedImage img, string label)
                {
                    var dl = new DisplayList { ClearColorRgba = 0xFFFF_FFFFu, ImageRegistry = r };
                    dl.DrawImage(new LayoutRect(8, 8, 48, 48), k, img, ImageFit.Fill);
                    dl.DrawText(new LayoutRect(8, 68, 220, 40), label, 18f, 0xFF0F172Au);
                    return dl;
                }

                backendA.SubmitFrame(BuildTdrTestFrame(reg, redKey, redImg, "WinA Before TDR"), 240f, 160f, 1f);
                backendB.SubmitFrame(BuildTdrTestFrame(reg, redKey, redImg, "WinB Before TDR"), 240f, 160f, 1f);
                Assert.Equal(1, backendA.GpuPresentedFrames);
                Assert.Equal(1, backendB.GpuPresentedFrames);

                // Inject DXGI_ERROR_DEVICE_REMOVED on Window A's Present -> shared D3D11 device is marked lost
                backendA.SimulateDeviceLostOnNextPresentForTesting();

                backendA.RequestNextFrameCapture();
                backendA.SubmitFrame(BuildTdrTestFrame(reg, redKey, redImg, "WinA After TDR"), 240f, 160f, 1f);
                Assert.True(backendA.IsNativeGpuActive);
                Assert.True(backendA.TryConsumeCapturedFrame(out var capA));
                Assert.True(capA.Succeeded, capA.FailureReason ?? "WinA capture failed after TDR");
                Assert.True(CountNonWhitePixels(capA.Frame) > 100, "Expected re-uploaded glyph & image pixels on WinA after TDR.");
                // Verify the red image region at (24, 24) re-uploaded and rendered red (not blank white!)
                Assert.True(capA.Frame.TryGetPixelRgba(24, 24, out var rA, out var gA, out var bA, out _));
                Assert.True(rA > 180 && gA < 90 && bA < 90, $"Expected red image pixel on WinA after TDR, got ({rA},{gA},{bA})");
                // Verify dark glyph ink exists in text box region [8..220, 68..108] (not white glyph blocks!)
                Assert.True(CountDarkTextPixels(capA.Frame, 8, 68, 220, 108) > 30, "Expected re-uploaded R8 glyph ink on WinA after TDR.");

                // Window B (which shared the lost ID3D11Device!) must ALSO migrate cleanly with zero crash or white glyph blocks
                backendB.RequestNextFrameCapture();
                backendB.SubmitFrame(BuildTdrTestFrame(reg, redKey, redImg, "WinB After TDR"), 240f, 160f, 1f);
                Assert.True(backendB.IsNativeGpuActive);
                Assert.True(backendB.TryConsumeCapturedFrame(out var capB));
                Assert.True(capB.Succeeded, capB.FailureReason ?? "WinB capture failed after shared TDR");
                Assert.True(capB.Frame.TryGetPixelRgba(24, 24, out var rB, out var gB, out var bB, out _));
                Assert.True(rB > 180 && gB < 90 && bB < 90, $"Expected red image pixel on WinB after shared TDR, got ({rB},{gB},{bB})");
                Assert.True(CountDarkTextPixels(capB.Frame, 8, 68, 220, 108) > 30, "Expected re-uploaded R8 glyph ink on WinB after shared TDR.");

                // Also verify live Win32 D3D11 DetachSurfaceKeepContext -> AttachSurface fast path
                var reattachBefore = backendA.SurfaceReattachCount;
                backendA.DetachSurfaceKeepContext();
                Assert.False(backendA.HasAttachedSurface);
                Assert.True(backendA.IsContextAlive);
                backendA.AttachSurface(in surfA);
                Assert.True(backendA.IsNativeGpuActive);
                Assert.Equal(reattachBefore + 1, backendA.SurfaceReattachCount);
            }
        }
    }

    private static int CountNonWhitePixels(CapturedFrame frame)
    {
        var count = 0;
        for (var y = 0; y < frame.Height; y += 2)
        {
            for (var x = 0; x < frame.Width; x += 2)
            {
                if (frame.TryGetPixelRgba(x, y, out var r, out var g, out var b, out _)
                    && (r < 245 || g < 245 || b < 245))
                {
                    count++;
                }
            }
        }
        return count;
    }

    private static int CountDarkTextPixels(CapturedFrame frame, int x0, int y0, int x1, int y1)
    {
        var count = 0;
        var maxX = Math.Min(frame.Width, x1);
        var maxY = Math.Min(frame.Height, y1);
        for (var y = Math.Max(0, y0); y < maxY; y++)
        {
            for (var x = Math.Max(0, x0); x < maxX; x++)
            {
                if (frame.TryGetPixelRgba(x, y, out var r, out var g, out var b, out _)
                    && r < 100 && g < 100 && b < 100)
                {
                    count++;
                }
            }
        }
        return count;
    }

    private sealed class LifecycleTrackingGpuDevice(int w, int h) : IGpuDeviceBackend
    {
        private readonly HashSet<ulong> _liveTextures = [];
        private ulong _nextHandle;
        private bool _attached = true;
        private bool _disposed;

        public string ApiName => "OpenGL ES 3.0";
        public string PlatformLabel => "Android-GLES3-LifecycleMock";
        public bool IsLiveHardware => !_disposed && _attached;
        public bool HasLiveDeviceContext => !_disposed;
        public uint DeviceGeneration => 1u;
        public bool SupportsFrameCapture => false;

        public int DisposeCount { get; private set; }
        public int PresentCount { get; private set; }
        public int TotalTextureUploads { get; private set; }
        public int DanglingTextureBatchCount { get; private set; }
        public int LastExternalImageBatchCount { get; private set; }

        public void OnSurfaceChanged(int physicalWidth, int physicalHeight, float scaleFactor, int backingPhysicalWidth = 0, int backingPhysicalHeight = 0)
        {
            _ = (w, h, physicalWidth, physicalHeight, scaleFactor, backingPhysicalWidth, backingPhysicalHeight);
        }

        public void SetPreferUncappedPresent(bool preferUncapped) { }
        public void DetachSurface() => _attached = false;
        public void AttachOrReattachSurface(in NativeRenderSurface surface)
        {
            if (!_disposed && surface.Kind != NativeRenderSurfaceKind.Headless)
            {
                _attached = true;
            }
        }

        public void SyncR8Atlas(int width, int height, ReadOnlySpan<byte> fullPixels, int dirtyX, int dirtyY, int dirtyW, int dirtyH, uint version) { }
        public void SyncRgbaAtlas(int width, int height, ReadOnlySpan<byte> fullPixels, int dirtyX, int dirtyY, int dirtyW, int dirtyH, uint version) { }

        public ulong UploadTexture(ulong existingHandle, int width, int height, ReadOnlySpan<byte> premultipliedRgba8888)
        {
            TotalTextureUploads++;
            var handle = existingHandle != 0UL ? existingHandle : ++_nextHandle;
            _liveTextures.Add(handle);
            return handle;
        }

        public void ReleaseTexture(ulong textureHandle) => _liveTextures.Remove(textureHandle);

        public bool RenderAndPresent(
            ReadOnlySpan<GpuPrimitiveInstance> rootInstances,
            ReadOnlySpan<GpuDrawBatch> allBatches,
            int rootBatchStart,
            int rootBatchCount,
            ReadOnlySpan<GpuPrimitiveInstance> offscreenInstances,
            ReadOnlySpan<GpuOffscreenLayerPass> offscreenPasses,
            uint clearColorRgba,
            int viewportPhysicalWidth,
            int viewportPhysicalHeight,
            bool captureFrame,
            out FrameCaptureResult capturedFrame)
        {
            capturedFrame = default;
            if (_disposed || !_attached) return false;
            PresentCount++;
            LastExternalImageBatchCount = 0;

            for (var b = 0; b < rootBatchCount; b++)
            {
                ref readonly var batch = ref allBatches[rootBatchStart + b];
                if (batch.TextureKind == GpuBatchTextureKind.ExternalImage)
                {
                    LastExternalImageBatchCount++;
                    if (!_liveTextures.Contains(batch.TextureHandle))
                    {
                        DanglingTextureBatchCount++;
                    }
                }
            }
            return true;
        }

        public void TrimMemory() { }
        public void Dispose()
        {
            _disposed = true;
            _attached = false;
            DisposeCount++;
            _liveTextures.Clear();
        }
    }

    private sealed class RecordingLiveGpuDevice(int w, int h, float scale) : IGpuDeviceBackend
    {
        private readonly HashSet<ulong> _liveTextures = [];
        private ulong _nextHandle;

        public string ApiName => "OpenGL ES 3.0";
        public string PlatformLabel => "Android-GLES3-Mock";
        public bool IsLiveHardware => true;
        public bool SupportsFrameCapture => false;

        public int PresentCount { get; private set; }
        public int TotalTextureUploads { get; private set; }
        public int DanglingTextureBatchCount { get; private set; }
        public int LineSegmentInstanceCount { get; private set; }
        public int AlphaMaskInstanceCount { get; private set; }
        public int RgbaTextureInstanceCount { get; private set; }
        public GpuPrimitiveInstance[] LastRootInstances { get; private set; } = [];
        public bool R8AtlasSynced { get; private set; }
        public int R8AtlasSyncCount { get; private set; }
        public bool RgbaAtlasSynced { get; private set; }
        public long TotalR8DirtyAlphaSum { get; private set; }

        public void OnSurfaceChanged(int physicalWidth, int physicalHeight, float scaleFactor, int backingPhysicalWidth = 0, int backingPhysicalHeight = 0)
        {
            _ = (w, h, scale, physicalWidth, physicalHeight, scaleFactor, backingPhysicalWidth, backingPhysicalHeight);
        }

        public void SetPreferUncappedPresent(bool preferUncapped) { }
        public void DetachSurface() { }
        public void AttachOrReattachSurface(in NativeRenderSurface surface) { }

        public void SyncR8Atlas(int width, int height, ReadOnlySpan<byte> fullPixels, int dirtyX, int dirtyY, int dirtyW, int dirtyH, uint version)
        {
            _ = (height, version);
            if (width > 0 && !fullPixels.IsEmpty)
            {
                R8AtlasSynced = true;
                R8AtlasSyncCount++;
                for (var row = 0; row < dirtyH; row++)
                {
                    var rowOffset = ((dirtyY + row) * width) + dirtyX;
                    if (rowOffset < 0 || rowOffset + dirtyW > fullPixels.Length) continue;
                    var rowSpan = fullPixels.Slice(rowOffset, dirtyW);
                    for (var col = 0; col < rowSpan.Length; col++)
                    {
                        TotalR8DirtyAlphaSum += rowSpan[col];
                    }
                }
            }
        }

        public void SyncRgbaAtlas(int width, int height, ReadOnlySpan<byte> fullPixels, int dirtyX, int dirtyY, int dirtyW, int dirtyH, uint version)
        {
            if (width > 0 && height > 0 && !fullPixels.IsEmpty) RgbaAtlasSynced = true;
        }

        public ulong UploadTexture(ulong existingHandle, int width, int height, ReadOnlySpan<byte> premultipliedRgba8888)
        {
            TotalTextureUploads++;
            var handle = existingHandle != 0UL ? existingHandle : ++_nextHandle;
            _liveTextures.Add(handle);
            return handle;
        }

        public void ReleaseTexture(ulong textureHandle) => _liveTextures.Remove(textureHandle);

        public bool RenderAndPresent(
            ReadOnlySpan<GpuPrimitiveInstance> rootInstances,
            ReadOnlySpan<GpuDrawBatch> allBatches,
            int rootBatchStart,
            int rootBatchCount,
            ReadOnlySpan<GpuPrimitiveInstance> offscreenInstances,
            ReadOnlySpan<GpuOffscreenLayerPass> offscreenPasses,
            uint clearColorRgba,
            int viewportPhysicalWidth,
            int viewportPhysicalHeight,
            bool captureFrame,
            out FrameCaptureResult capturedFrame)
        {
            capturedFrame = default;
            PresentCount++;
            LastRootInstances = rootInstances.ToArray();
            LineSegmentInstanceCount = 0;
            AlphaMaskInstanceCount = 0;
            RgbaTextureInstanceCount = 0;

            for (var b = 0; b < rootBatchCount; b++)
            {
                ref readonly var batch = ref allBatches[rootBatchStart + b];
                if (batch.TextureKind == GpuBatchTextureKind.ExternalImage && !_liveTextures.Contains(batch.TextureHandle))
                {
                    DanglingTextureBatchCount++;
                }

                for (var k = 0; k < batch.InstanceCount; k++)
                {
                    var kind = (GpuPrimitiveKind)(int)MathF.Round(rootInstances[batch.InstanceStart + k].V6.Z);
                    if (kind == GpuPrimitiveKind.LineSegment) LineSegmentInstanceCount++;
                    else if (kind == GpuPrimitiveKind.AlphaMaskQuad) AlphaMaskInstanceCount++;
                    else if (kind == GpuPrimitiveKind.RgbaTextureQuad) RgbaTextureInstanceCount++;
                }
            }

            return true;
        }

        public void TrimMemory() { }
        public void Dispose() => _liveTextures.Clear();
    }

    private sealed class FakeAndroidSystemTypographyBridge : INativeSystemTypographyBridge
    {
        public bool SupportsSystemTypography => true;
        public int MeasureCallCount { get; private set; }

        public float MeasureSystemTextAdvance(string text, string fontFamily, float fontSizePx, int fontWeight, bool italic)
        {
            MeasureCallCount++;
            return string.IsNullOrEmpty(text) ? 0f : text.Length * fontSizePx * 0.85f;
        }

        public bool TryRasterizeSystemGlyph(
            string clusterText,
            string fontFamily,
            float fontSizePhysPx,
            int fontWeight,
            bool italic,
            Span<byte> destinationBuffer,
            out WebGl2SystemGlyphMetrics metrics)
        {
            var isTrueColorEmoji = clusterText.Length >= 2 && char.IsHighSurrogate(clusterText[0]);
            var w = Math.Clamp((int)MathF.Round(fontSizePhysPx * 0.7f), 6, 32);
            var h = Math.Clamp((int)MathF.Round(fontSizePhysPx * 0.75f), 6, 32);
            if (isTrueColorEmoji)
            {
                for (var i = 0; i < w * h; i++)
                {
                    destinationBuffer[i * 4] = 255;
                    destinationBuffer[(i * 4) + 1] = 140;
                    destinationBuffer[(i * 4) + 2] = 40;
                    destinationBuffer[(i * 4) + 3] = 255;
                }
            }
            else
            {
                destinationBuffer[..(w * h)].Fill(220);
            }

            metrics = new WebGl2SystemGlyphMetrics(w, h, 1f, -h * 0.85f, fontSizePhysPx * 0.85f, IsColorRgba: isTrueColorEmoji);
            return true;
        }
    }

    private sealed class MiSansLikeSystemTypographyBridge(bool supportsVerticalMetrics) : INativeSystemTypographyBridge
    {
        public bool SupportsSystemTypography => true;

        public float MeasureSystemTextAdvance(string text, string fontFamily, float fontSizePx, int fontWeight, bool italic)
        {
            _ = (fontFamily, fontWeight, italic);
            return string.IsNullOrEmpty(text) ? 0f : text.Length * fontSizePx * 0.75f;
        }

        public bool TryGetSystemFontVerticalMetrics(
            string fontFamily,
            float fontSizePx,
            int fontWeight,
            bool italic,
            out float ascentPx,
            out float descentPx,
            out float lineGapPx)
        {
            _ = (fontFamily, fontWeight, italic);
            if (!supportsVerticalMetrics)
            {
                ascentPx = 0f;
                descentPx = 0f;
                lineGapPx = 0f;
                return false;
            }

            ascentPx = fontSizePx * 1.022f;
            descentPx = fontSizePx * 0.282f;
            lineGapPx = fontSizePx * 0.022f;
            return true;
        }

        public bool TryRasterizeSystemGlyph(
            string clusterText,
            string fontFamily,
            float fontSizePhysPx,
            int fontWeight,
            bool italic,
            Span<byte> destinationBuffer,
            out WebGl2SystemGlyphMetrics metrics)
        {
            _ = (fontFamily, fontWeight, italic);
            var isCjk = clusterText.Length > 0 && clusterText[0] >= 0x4E00;
            var w = Math.Clamp((int)MathF.Round(fontSizePhysPx * (isCjk ? 0.90f : 0.65f)), 4, 96);
            var topAboveBaseline = MathF.Round(fontSizePhysPx * (isCjk ? 0.80f : 0.74f));
            var bottomBelowBaseline = MathF.Round(fontSizePhysPx * (isCjk ? 0.13f : 0.0f));
            var h = Math.Clamp((int)(topAboveBaseline + bottomBelowBaseline), 4, 96);
            destinationBuffer[..(w * h)].Fill(230);

            metrics = new WebGl2SystemGlyphMetrics(
                PixelWidth: w,
                PixelHeight: h,
                BearingXPhys: 1f,
                BearingYPhys: -topAboveBaseline,
                AdvanceXPhys: fontSizePhysPx * (isCjk ? 1.0f : 0.70f),
                IsColorRgba: false);
            return true;
        }
    }

    private sealed class CustomMockBackend(RenderExecutionMode mode, int w, int h) : IRenderBackend
    {
        public string BackendName => $"MyCustomDx12Engine ({w}x{h})";
        public RenderExecutionMode ExecutionMode => mode;
        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor) { }
        public GpuCacheStats GetCacheStats() => default;
        public void Dispose() { }
    }

    private sealed class ThreadStrictOpenGlesProvider : INativeOpenGlesFramebufferProvider
    {
        public ulong FramebufferHandle => 0UL;
        public NativeSurfacePixelFormat SurfacePixelFormat => NativeSurfacePixelFormat.Rgba8888;
        public int BoundThreadId { get; private set; }
        public int ReleaseCurrentCount { get; private set; }

        public nint GetProcAddress(string procName)
        {
            _ = procName;
            return 0;
        }

        public bool MakeCurrent()
        {
            var currentId = Environment.CurrentManagedThreadId;
            if (BoundThreadId != 0 && BoundThreadId != currentId)
            {
                return false; // Simulates EGL_BAD_ACCESS when context is still current on another thread
            }

            BoundThreadId = currentId;
            return true;
        }

        public void ReleaseCurrent()
        {
            var currentId = Environment.CurrentManagedThreadId;
            if (BoundThreadId == currentId)
            {
                BoundThreadId = 0;
            }

            ReleaseCurrentCount++;
        }

        public void SwapBuffers() { }
        public void Dispose() => BoundThreadId = 0;
    }
}
