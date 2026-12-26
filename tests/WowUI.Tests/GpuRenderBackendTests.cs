using System.Numerics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Hosting;
using WowUI.Layout;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Gpu;
using WowUI.Rendering.Impeller;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Verification suite for <c>WowUI.Rendering.Gpu</c> (<c>MEM-04</c>/<c>MEM-05</c>): default pluggable engine selection,
/// <c>UseGpuRenderer()</c> / <c>UseImpeller()</c> / custom <c>UseRenderBackend(...)</c> switching, analytical SVG vector
/// coverage rasterization, dynamic R8/RGBA8 shelf atlas packing, and compilation of all 19 <see cref="DisplayListCommandKind"/> commands.
/// </summary>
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
        Assert.Equal((byte)255, evenOddBuf[4 * 24 + 12]);   // Outer ring band = solid
        Assert.Equal((byte)0, evenOddBuf[12 * 24 + 12]);    // Center hole = knocked out by EvenOdd!

        var nonZeroBuf = new byte[24 * 24];
        var okNonZero = GpuAnalyticPathRasterizer.RasterizeFill(
            ringPath, 24, 24, 1f, 1f, 0f, 0f, VectorFillRule.NonZero, nonZeroBuf);
        Assert.True(okNonZero);
        Assert.Equal((byte)255, nonZeroBuf[12 * 24 + 12]);  // Center filled under NonZero same-winding!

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

    private sealed class CustomMockBackend(RenderExecutionMode mode, int w, int h) : IRenderBackend
    {
        public string BackendName => $"MyCustomDx12Engine ({w}x{h})";
        public RenderExecutionMode ExecutionMode => mode;
        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor) { }
        public GpuCacheStats GetCacheStats() => default;
        public void Dispose() { }
    }
}
