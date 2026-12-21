using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using Xunit;

namespace WowUI.Tests;

public sealed class RenderTypographyTests
{
    private sealed class RecordingRenderBackend : IRenderBackend, IRichTextMeasurer
    {
        public List<DisplayListCommand> LastCommands { get; } = new();
        public string BackendName => "RecordingTestBackend";
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
        public ITextMeasurer TextMeasurer => EstimatedTextMeasurer.Instance;
        public IRichTextMeasurer RichTextMeasurer => this;

        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
        {
            LastCommands.Clear();
            for (var i = 0; i < displayList.Commands.Count; i++)
            {
                LastCommands.Add(displayList.Commands[i]);
            }
        }

        public RichTextMetrics MeasureRichText(string? plainText, float defaultFontSize, float maxWidth, TextParagraphStyle? style)
            => TextBaselineAligner.EstimateRichText(plainText, defaultFontSize, maxWidth, style, EstimatedTextMeasurer.Instance);

        public GpuCacheStats GetCacheStats() => new(BackendName, 1, 0, 0, 0);
        public void Dispose() { }
    }

    [Fact]
    public void TextBaselineAligner_ComputesSharedBaselineAndAlignedDrawY()
    {
        Span<TextMetrics> rowItems =
        [
            new TextMetrics(80f, 44.8f, AlphabeticBaseline: 25.6f, LineCount: 1, 20f, 80f), // 32px
            new TextMetrics(60f, 19.6f, AlphabeticBaseline: 11.2f, LineCount: 1, 14f, 60f), // 14px
            new TextMetrics(70f, 28.0f, AlphabeticBaseline: 16.0f, LineCount: 1, 20f, 70f)  // 20px
        ];

        var shared = TextBaselineAligner.ComputeSharedAlphabeticBaseline(rowItems);
        Assert.Equal(25.6f, shared, precision: 3);
        Assert.Equal(0f, TextBaselineAligner.ComputeBaselineOffsetY(shared, rowItems[0].AlphabeticBaseline), precision: 3);
        Assert.Equal(14.4f, TextBaselineAligner.ComputeBaselineOffsetY(shared, rowItems[1].AlphabeticBaseline), precision: 3);
        Assert.Equal(9.6f, TextBaselineAligner.ComputeBaselineOffsetY(shared, rowItems[2].AlphabeticBaseline), precision: 3);

        // Explicit alphabetic baseline target puts paragraph baseline at rectY + targetOffset
        var yAlpha = TextBaselineAligner.ComputeParagraphDrawY(
            rectY: 100f,
            rectHeight: 50f,
            TextBaselineAlignment.Alphabetic,
            targetBaselineOffset: 30f,
            paragraphHeight: 20f,
            alphabeticBaseline: 14f,
            ideographicBaseline: 18f);
        Assert.Equal(116f, yAlpha, precision: 3);
        Assert.Equal(130f, yAlpha + 14f, precision: 3);

        // Explicit ideographic baseline target
        var yIdeo = TextBaselineAligner.ComputeParagraphDrawY(
            rectY: 100f,
            rectHeight: 50f,
            TextBaselineAlignment.Ideographic,
            targetBaselineOffset: 30f,
            paragraphHeight: 20f,
            alphabeticBaseline: 14f,
            ideographicBaseline: 18f);
        Assert.Equal(112f, yIdeo, precision: 3);
        Assert.Equal(130f, yIdeo + 18f, precision: 3);

        // Middle alignment vertically centers paragraph inside box
        var yMid = TextBaselineAligner.ComputeParagraphDrawY(
            rectY: 100f,
            rectHeight: 50f,
            TextBaselineAlignment.Middle,
            targetBaselineOffset: float.NaN,
            paragraphHeight: 20f,
            alphabeticBaseline: 14f,
            ideographicBaseline: 18f);
        Assert.Equal(115f, yMid, precision: 3);

        // Top alignment leaves rectY untouched
        var yTop = TextBaselineAligner.ComputeParagraphDrawY(
            rectY: 100f,
            rectHeight: 50f,
            TextBaselineAlignment.Top,
            targetBaselineOffset: 30f,
            paragraphHeight: 20f,
            alphabeticBaseline: 14f,
            ideographicBaseline: 18f);
        Assert.Equal(100f, yTop, precision: 3);
    }

    [Fact]
    public void FontFallbackResolver_DetectsCjkNormalizesFamiliesAndSegmentsMixedText()
    {
        // Pure Latin + em-dash must NOT falsely trigger CJK lazy loading
        Assert.False(FontFallbackResolver.ContainsCjkOrWideGlyph("WowUI Native GPU Window — .NET 11 (Vulkan)".AsSpan()));
        Assert.True(FontFallbackResolver.ContainsCjkOrWideGlyph("WowUI 中文排版 123".AsSpan()));
        Assert.True(FontFallbackResolver.ContainsCjkOrWideGlyph("日本語テスト".AsSpan()));
        Assert.True(FontFallbackResolver.ContainsCjkOrWideGlyph("한국어".AsSpan()));

        // CSS comma-separated family list normalization & deduplication
        var chain = FontFallbackResolver.BuildFallbackChain(
            "'Segoe UI', \"Microsoft YaHei\", monospace, sans-serif",
            explicitFallbackChain: ["BrandFont", "WowUICjk"],
            defaultFallbackChain: FontRegistryOptions.Default.DefaultFallbackChain);
        Assert.Equal(["WowUISans", "WowUICjk", "WowUIMono", "BrandFont", "WowUIEmoji"], chain);

        static FontScriptCoverage Coverage(string family) => family switch
        {
            "WowUISans" => FontScriptCoverage.Latin,
            "WowUIMono" => FontScriptCoverage.Monospace | FontScriptCoverage.Latin,
            "WowUICjk" => FontScriptCoverage.Cjk | FontScriptCoverage.Latin,
            _ => FontScriptCoverage.None
        };

        // Mixed Latin + CJK segments cleanly across WowUISans and WowUICjk
        var runs = new List<ScriptFontRun>();
        FontFallbackResolver.SegmentTextByScript(
            "WowUI 中文排版 123".AsSpan(),
            FontRegistryOptions.Default.DefaultFallbackChain,
            Coverage,
            runs);

        Assert.Equal(3, runs.Count);
        Assert.Equal(new ScriptFontRun(0, 6, "WowUISans", RequiresCjk: false), runs[0]);
        Assert.Equal(new ScriptFontRun(6, 4, "WowUICjk", RequiresCjk: true), runs[1]);
        Assert.Equal(new ScriptFontRun(10, 4, "WowUISans", RequiresCjk: false), runs[2]);

        // Monospace code with CJK comment preserves WowUIMono for code and falls back to WowUICjk for CJK
        var monoChain = FontFallbackResolver.BuildFallbackChain("monospace", null, FontRegistryOptions.Default.DefaultFallbackChain);
        runs.Clear();
        FontFallbackResolver.SegmentTextByScript("var x = 1; // 中文".AsSpan(), monoChain, Coverage, runs);
        Assert.Equal(2, runs.Count);
        Assert.Equal("WowUIMono", runs[0].FontFamily);
        Assert.Equal("WowUICjk", runs[1].FontFamily);
    }

    [Fact]
    public void ImpellerRenderBackend_LazyCjkRegistrationDefersUntilCjkTextAndSupportsCustomFonts()
    {
        // Default configuration defers CJK loading until CJK text is actually measured or drawn
        using var lazyBackend = new ImpellerRenderBackend(
            ImpellerGraphicsApi.Vulkan,
            RenderExecutionMode.SingleThreaded,
            FontRegistryOptions.Default);

        Assert.False(lazyBackend.IsCjkFontLoaded);
        Assert.True(lazyBackend.DeferredFontCount >= 1);

        // Latin measurement & frame submission must NOT trigger lazy CJK load
        _ = lazyBackend.TextMeasurer.Measure(new TextMeasureRequest("Hello WowUI — .NET 11", 16f));
        var latinList = new DisplayList();
        latinList.DrawText(new LayoutRect(0, 0, 300, 30), "Pure Latin UI", 16f, 0xFFFFFFFFu);
        lazyBackend.SubmitFrame(latinList, 400f, 200f, 1f);
        Assert.False(lazyBackend.IsCjkFontLoaded);

        // Measuring or drawing CJK text triggers lazy on-demand registration automatically
        _ = lazyBackend.TextMeasurer.Measure(new TextMeasureRequest("中英混排 Typography", 16f));
        Assert.True(lazyBackend.IsCjkFontLoaded);

        // Eager configuration loads CJK immediately
        using var eagerBackend = new ImpellerRenderBackend(
            ImpellerGraphicsApi.Vulkan,
            RenderExecutionMode.SingleThreaded,
            FontRegistryOptions.EagerSystemFonts);
        Assert.True(eagerBackend.IsCjkFontLoaded);

        // Custom configurable fonts (both eager and lazy in-memory buffers)
        var customEager = new FontRegistration("BrandDisplay", FontData: new byte[] { 1, 2, 3, 4 }, LazyLoad: false, ScriptCoverage: FontScriptCoverage.Latin);
        var customLazy = new FontRegistration("CustomCjk", FontData: new byte[] { 5, 6, 7, 8, 9 }, LazyLoad: true, ScriptCoverage: FontScriptCoverage.Cjk);
        using var customBackend = new ImpellerRenderBackend(
            ImpellerGraphicsApi.Vulkan,
            RenderExecutionMode.SingleThreaded,
            new FontRegistryOptions
            {
                PrimaryFamily = "BrandDisplay",
                IncludeSystemDefaultFonts = false,
                DefaultFallbackChain = ["BrandDisplay", "CustomCjk"],
                CustomFonts = [customEager, customLazy]
            });

        Assert.Equal(1, customBackend.RegisteredFontCount);
        Assert.Equal(1, customBackend.DeferredFontCount);
        Assert.False(customBackend.IsCjkFontLoaded);
        Assert.Contains("BrandDisplay", customBackend.RegisteredFontFamilies);

        // Trigger custom lazy CJK font via DrawRichText span
        var richList = new DisplayList();
        richList.DrawRichText(
            new LayoutRect(0, 0, 320, 40),
            [new TextSpanRun("Hello ", 0xFFFFFFFFu, 16f), new TextSpanRun("你好", 0xFF4096FFu, 16f)],
            defaultFontSize: 16f,
            defaultColorRgba: 0xFFFFFFFFu);
        customBackend.SubmitFrame(richList, 400f, 200f, 1f);

        Assert.True(customBackend.IsCjkFontLoaded);
        Assert.Equal(2, customBackend.RegisteredFontCount);
        Assert.Equal(0, customBackend.DeferredFontCount);
        Assert.Equal(5L, customBackend.LazyFontBytesLoaded);
    }

    [Fact]
    public void RichTextStyle_SupportsMultiStyleSpansMaxLinesAndEllipsisMetrics()
    {
        var spans = new TextSpanRun[]
        {
            new("WowUI ", ColorRgba: 0xFF4096FFu, FontSize: 24f, FontWeight: 700),
            new("多样式富文本 ", ColorRgba: 0xFFFFFFFFu, FontSize: 16f, FontWeight: 400),
            new("Italic Run", ColorRgba: 0xFFFAAD14u, FontSize: 16f, FontWeight: 400, FontStyle: TextFontStyle.Italic)
        };

        var plain = TextParagraphStyle.ConcatenateSpans(spans);
        Assert.Equal("WowUI 多样式富文本 Italic Run", plain);

        var style = new TextParagraphStyle
        {
            MaxLines = 1,
            Ellipsis = "...",
            Spans = spans
        };

        using var backend = new ImpellerRenderBackend(ImpellerGraphicsApi.Vulkan, RenderExecutionMode.SingleThreaded);
        var unconstrained = backend.MeasureRichText(null, 16f, float.PositiveInfinity, new TextParagraphStyle { Spans = spans });
        var clamped = backend.MeasureRichText(null, 16f, 90f, style);

        Assert.Equal(1, clamped.LineCount);
        Assert.True(clamped.DidExceedMaxLines);
        Assert.True(clamped.Width <= 90.01f);
        Assert.True(unconstrained.Width > clamped.Width);
        Assert.True(unconstrained.AlphabeticBaseline > 14f); // driven by 24px span
    }

    [Fact]
    public void RenderFramePipeline_EmitsRichTextAndBaselineAlignedFlexRowTransforms()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new RecordingRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var row = arena.CreateNode(ElementTag.Div, "BaselineRow");
        arena.GetLayoutSpec(row) = new NodeLayoutSpec
        {
            IsFlexRow = true,
            HasExplicitHeight = true,
            Height = 60f,
            Gap = 12f,
            AlignItems = 4 // Baseline
        };
        arena.AppendChild(root, row);

        var big = arena.CreateNode(ElementTag.Text, "BigLatin");
        arena.GetVisualStyle(big).FontSize = 32f;
        arena.SetText(big, "WowUI");
        arena.AppendChild(row, big);

        var smallCjk = arena.CreateNode(ElementTag.Text, "SmallCjk");
        arena.GetVisualStyle(smallCjk).FontSize = 14f;
        arena.SetText(smallCjk, "中英文基线对齐");
        arena.AppendChild(row, smallCjk);

        var rich = arena.CreateNode(ElementTag.Text, "RichNode");
        arena.GetVisualStyle(rich).FontSize = 16f;
        pipeline.SetNodeTextStyle(rich, new TextParagraphStyle
        {
            MaxLines = 2,
            Ellipsis = "...",
            Spans =
            [
                new TextSpanRun("Bold ", ColorRgba: 0xFF4096FFu, FontSize: 18f, FontWeight: 700),
                new TextSpanRun("中文片段", ColorRgba: 0xFFFFFFFFu, FontSize: 16f, FontStyle: TextFontStyle.Italic)
            ]
        });
        arena.AppendChild(root, rich);

        var metrics = pipeline.TickFrame(root, 600f, 300f);
        Assert.False(metrics.Skipped);

        // Verify big (32px -> baseline 25.6) has 0 shift, while smallCjk (14px -> baseline 11.2) is shifted by +14.4px
        var drawTexts = backend.LastCommands.Where(c => c.Kind == DisplayListCommandKind.DrawText).ToList();
        Assert.Equal(3, drawTexts.Count);

        var bigCmd = drawTexts[0];
        var smallCmd = drawTexts[1];
        var richCmd = drawTexts[2];

        Assert.Equal("WowUI", bigCmd.Text);
        Assert.Equal(TextBaselineAlignment.Alphabetic, bigCmd.TextStyle!.BaselineAlignment);
        Assert.Equal("中英文基线对齐", smallCmd.Text);
        Assert.Equal(TextBaselineAlignment.Alphabetic, smallCmd.TextStyle!.BaselineAlignment);

        // Track active Y transform at each DrawText command to confirm identical final baseline Y
        float activeTranslateY = 0f;
        float? bigBaselineY = null;
        float? smallBaselineY = null;
        for (var i = 0; i < backend.LastCommands.Count; i++)
        {
            var cmd = backend.LastCommands[i];
            if (cmd.Kind == DisplayListCommandKind.PushTransform) activeTranslateY += cmd.Rect.Y;
            else if (cmd.Kind == DisplayListCommandKind.PopTransform) activeTranslateY = 0f;
            else if (cmd.Kind == DisplayListCommandKind.DrawText && cmd.Text == "WowUI")
                bigBaselineY = activeTranslateY + cmd.Rect.Y + cmd.TextStyle!.TargetBaselineOffset;
            else if (cmd.Kind == DisplayListCommandKind.DrawText && cmd.Text == "中英文基线对齐")
                smallBaselineY = activeTranslateY + cmd.Rect.Y + cmd.TextStyle!.TargetBaselineOffset;
        }

        Assert.NotNull(bigBaselineY);
        Assert.NotNull(smallBaselineY);
        Assert.Equal(bigBaselineY!.Value, smallBaselineY!.Value, precision: 3);

        // Rich node preserves spans, maxLines, and ellipsis
        Assert.Equal("Bold 中文片段", richCmd.Text);
        Assert.Equal(2u, richCmd.TextStyle!.MaxLines);
        Assert.Equal("...", richCmd.TextStyle.Ellipsis);
        Assert.Equal(2, richCmd.TextStyle.Spans!.Count);

        // Destroying rich node prunes its typography metadata cleanly
        arena.DestroySubtree(rich);
        Assert.False(pipeline.TickFrame(root, 600f, 300f).Skipped);
        Assert.Null(pipeline.GetNodeTextStyle(rich));
    }

    [Fact]
    public void ImpellerFontRegistry_WindowsDirectWriteSystemFamilyDetection_MatchesSystemFontsOnly()
    {
        const string winFontsDir = @"C:\Windows\Fonts";

        Assert.True(ImpellerFontRegistry.TryResolveWindowsDirectWriteSystemFamily(
            new FontRegistration(FontRegistryOptions.DefaultSansFamily, Path.Combine(winFontsDir, "segoeui.ttf")),
            winFontsDir,
            out var sans));
        Assert.Equal("Segoe UI", sans);

        Assert.True(ImpellerFontRegistry.TryResolveWindowsDirectWriteSystemFamily(
            new FontRegistration(FontRegistryOptions.DefaultMonoFamily, Path.Combine(winFontsDir, "consola.ttf")),
            winFontsDir,
            out var mono));
        Assert.Equal("Consolas", mono);

        Assert.True(ImpellerFontRegistry.TryResolveWindowsDirectWriteSystemFamily(
            new FontRegistration(FontRegistryOptions.DefaultCjkFamily, Path.Combine(winFontsDir, "msyh.ttc")),
            winFontsDir,
            out var cjk));
        Assert.Equal("Microsoft YaHei", cjk);

        Assert.True(ImpellerFontRegistry.TryResolveWindowsDirectWriteSystemFamily(
            new FontRegistration(FontRegistryOptions.DefaultEmojiFamily, Path.Combine(winFontsDir, "seguiemj.ttf")),
            winFontsDir,
            out var emoji));
        Assert.Equal("Segoe UI Emoji", emoji);

        // User-supplied font outside %WINDIR%\Fonts must NOT be redirected to DirectWrite even with the same filename
        Assert.False(ImpellerFontRegistry.TryResolveWindowsDirectWriteSystemFamily(
            new FontRegistration("AppMono", Path.Combine(@"C:\App\Assets\Fonts", "consola.ttf")),
            winFontsDir,
            out _));

        // In-memory custom font bytes must NOT be redirected to DirectWrite
        Assert.False(ImpellerFontRegistry.TryResolveWindowsDirectWriteSystemFamily(
            new FontRegistration(FontRegistryOptions.DefaultSansFamily, Path.Combine(winFontsDir, "segoeui.ttf"), FontData: new byte[] { 1, 2, 3 }),
            winFontsDir,
            out _));
    }

    [Fact]
    public void ImpellerRenderBackend_PixelSnapAndTextStyleReuse_KeepTextSharpAndZeroAlloc()
    {
        // Fractional logical coordinates must snap onto exact integer physical pixels at all DPI scales
        foreach (var scale in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f })
        {
            foreach (var (coord, tx) in new[] { (10.5f, 0f), (13.5f, 0f), (100.5f, 12.25f), (18.3f, 5.7f) })
            {
                var snapped = ImpellerRenderBackend.SnapLogicalToPhysicalPixel(coord, tx, scale);
                var phys = (tx + snapped) * scale;
                Assert.True(MathF.Abs(phys - MathF.Round(phys)) < 1e-3f,
                    $"Expected integer physical pixel at scale={scale} for coord={coord}, tx={tx}; got phys={phys}");
            }
        }

        // Frozen TextParagraphStyle.WithBaselineAlignment preserves frozen flag so CreateImmutableSnapshot allocates zero
        var frozen = new TextParagraphStyle { FontWeight = 600, Ellipsis = "..." }.CreateImmutableSnapshot();
        var aligned = frozen.WithBaselineAlignment(TextBaselineAlignment.Alphabetic, 14f);
        Assert.Same(aligned, aligned.CreateImmutableSnapshot());

        // Zero-alloc BuildFallbackChain overload matches allocating overload
        var scratch = new List<string>(6);
        FontFallbackResolver.BuildFallbackChain(
            "Consolas, Microsoft YaHei",
            null,
            FontRegistryOptions.Default.DefaultFallbackChain,
            scratch);
        var expected = FontFallbackResolver.BuildFallbackChain(
            "Consolas, Microsoft YaHei",
            null,
            FontRegistryOptions.Default.DefaultFallbackChain);
        Assert.Equal(expected, scratch);

        // TrimMemory cleanly clears headless caches and remains usable for subsequent frames
        using var backend = new ImpellerRenderBackend(ImpellerGraphicsApi.Vulkan, RenderExecutionMode.SingleThreaded);
        var dl = new DisplayList();
        dl.DrawText(new LayoutRect(10.5f, 12.5f, 200f, 24f), "Trim Test", 14f, 0xFF1F1F1Fu, frozen);
        backend.SubmitFrame(dl, 400f, 200f, 1.5f);
        Assert.True(backend.GetCacheStats().CachedParagraphs >= 1);
        backend.TrimMemory(clearDisplayListCaches: true);
        Assert.Equal(0, backend.GetCacheStats().CachedParagraphs);
        backend.SubmitFrame(dl, 400f, 200f, 1.5f);
        Assert.True(backend.GetCacheStats().CachedParagraphs >= 1);
    }

    private sealed class CapturingTextMeasurer : ITextMeasurer
    {
        public List<int> ObservedWeights { get; } = new();
        public bool IsNativeBacked => false;

        public TextMetrics Measure(in TextMeasureRequest request)
        {
            ObservedWeights.Add(request.FontWeight);
            return EstimatedTextMeasurer.Instance.Measure(in request);
        }
    }

    [Fact]
    public void DefaultFontWeight_IsCssNormal400AcrossLayoutStyleAndTypography()
    {
        Assert.Equal(400, WowUI.Style.ComputedStyle.DefaultFontWeight);
        Assert.Equal(400, new TextMeasureRequest("Hello", 14f).FontWeight);
        Assert.Equal(400, new TextParagraphStyle().FontWeight);
        Assert.Equal(400, new TextParagraphStyle { Alignment = TextAlignment.Center }.CreateImmutableSnapshot().FontWeight);

        var spy = new CapturingTextMeasurer();
        _ = TextBaselineAligner.EstimateRichText("Default Weight", 14f, float.PositiveInfinity, style: null, spy);
        _ = EstimatedTextCaretMeasurer.MeasureCaret("Default Weight", 3, 14f, float.PositiveInfinity, style: null, spy);
        Span<LayoutRect> sel = stackalloc LayoutRect[4];
        _ = EstimatedTextCaretMeasurer.MeasureSelectionRects("Default Weight", 0, 7, 14f, float.PositiveInfinity, style: null, sel, spy);
        _ = EstimatedTextCaretMeasurer.HitTestCaretIndex("Default Weight", 12f, 4f, 14f, float.PositiveInfinity, style: null, spy);

        Assert.NotEmpty(spy.ObservedWeights);
        Assert.All(spy.ObservedWeights, static w => Assert.Equal(400, w));
    }
}

[Collection(nameof(AllocationTestGroup))]
public sealed class RenderTypographyZeroAllocTests
{
    [Fact]
    public void MeasureTextCached_AndBuildFallbackChainScratch_AllocateZeroBytesInSteadyState()
    {
        using var backend = new ImpellerRenderBackend(
            ImpellerGraphicsApi.Vulkan,
            RenderExecutionMode.SingleThreaded,
            FontRegistryOptions.EagerSystemFonts);
        var req = new TextMeasureRequest("Zero-Alloc Measure Check", 14f, float.PositiveInfinity, 400, 1.4f, null);
        var reqCustom = new TextMeasureRequest("Mono Check", 14f, 200f, 400, 1.4f, "Consolas");
        var scratch = new List<string>(6);

        // Warm up
        for (var i = 0; i < 16; i++)
        {
            _ = backend.MeasureTextCached(in req);
            _ = backend.MeasureTextCached(in reqCustom);
            FontFallbackResolver.BuildFallbackChain("Consolas", null, FontRegistryOptions.Default.DefaultFallbackChain, scratch);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 200; i++)
        {
            _ = backend.MeasureTextCached(in req);
            _ = backend.MeasureTextCached(in reqCustom);
            FontFallbackResolver.BuildFallbackChain("Consolas", null, FontRegistryOptions.Default.DefaultFallbackChain, scratch);
        }
        var delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }
}
