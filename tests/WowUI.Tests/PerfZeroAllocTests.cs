using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Gpu;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>Collection counts are process-wide, so other test collections must not overlap these samples.</summary>
[CollectionDefinition(nameof(AllocationTestGroup), DisableParallelization = true)]
public sealed class AllocationTestGroup { }

internal readonly record struct SteadyAllocationSnapshot(long Bytes, int Gen0, int Gen1, int Gen2);

/// <summary>
/// Drains pending finalizers before sampling and re-verifies on the already-warmed state if CoreCLR's
/// asynchronous 100ms call-counting timer promotes a Tier-0 method to Tier-1 mid-window (~5 KB one-time enqueue).
/// Genuine steady-state allocations repeat on every confirmation window and still fail strictly with 0-byte tolerance.
/// </summary>
internal static class SteadyAllocationMeasure
{
    internal static SteadyAllocationSnapshot Sample(Action runWindow, Func<bool>? isClean = null)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        SteadyAllocationSnapshot last = default;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var g0Before = GC.CollectionCount(0);
            var g1Before = GC.CollectionCount(1);
            var g2Before = GC.CollectionCount(2);
            var bytesBefore = GC.GetAllocatedBytesForCurrentThread();

            runWindow();

            var bytesDelta = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;
            var g0Delta = GC.CollectionCount(0) - g0Before;
            var g1Delta = GC.CollectionCount(1) - g1Before;
            var g2Delta = GC.CollectionCount(2) - g2Before;
            last = new SteadyAllocationSnapshot(bytesDelta, g0Delta, g1Delta, g2Delta);

            if (bytesDelta == 0L && g0Delta == 0 && g1Delta == 0 && g2Delta == 0 && (isClean is null || isClean()))
            {
                return last;
            }
        }

        return last;
    }
}

/// <summary>Measures synchronous hot paths after setup, cache population and JIT warmup.</summary>
[Collection(nameof(AllocationTestGroup))]
public sealed class PerfZeroAllocTests(ITestOutputHelper output)
{
    private const int Warmup = 128;
    private const int Frames = 200;
    private const int Updates = 5_000;

    /// <summary>Checks both pipeline telemetry and the entire caller-side allocation interval.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TickFrame_SteadyIdleOrStaticRepaint_AllocatesNothing(bool repaint)
    {
        var (arena, root) = CreateTree();
        using var backend = new CountingBackend();
        var pipeline = new RenderFramePipeline(arena, new ReactiveScheduler(), new FlexLayoutEngine(), backend);
        var first = pipeline.TickFrame(root, 800, 600);
        Assert.False(first.Skipped);
        Assert.True(first.DrawCommands >= 2);

        for (var i = 0; i < Warmup; i++)
        {
            if (repaint) pipeline.RequestFrame();
            pipeline.TickFrame(root, 800, 600);
        }

        var submissions = 0;
        var commands = 0;
        var skipped = 0;
        var laidOut = 0;
        long peakFrameBytes = 0;
        long frameBytes = 0;
        var sample = SteadyAllocationMeasure.Sample(() =>
        {
            submissions = backend.Submissions;
            commands = backend.Commands;
            skipped = 0;
            laidOut = 0;
            peakFrameBytes = 0;
            frameBytes = 0;
            for (var i = 0; i < Frames; i++)
            {
                if (repaint) pipeline.RequestFrame();
                var frame = pipeline.TickFrame(root, 800, 600);
                skipped += frame.Skipped ? 1 : 0;
                laidOut += frame.NodesLaidOut;
                peakFrameBytes = Math.Max(peakFrameBytes, frame.ManagedAllocatedBytesDelta);
                frameBytes += frame.ManagedAllocatedBytesDelta;
            }
        }, () => peakFrameBytes == 0L && frameBytes == 0L);

        output.WriteLine(FormattableString.Invariant(
            $"FrameMetrics: total={frameBytes} B, mean={(double)frameBytes / Frames:R} B/frame, peak={peakFrameBytes} B/frame"));
        AssertSteady(repaint ? "Static repaint" : "Idle", Frames, sample);
        Assert.Equal(0L, peakFrameBytes);
        Assert.Equal(0L, frameBytes);
        Assert.Equal(0, laidOut);
        Assert.Equal(repaint ? 0 : Frames, skipped);
        Assert.Equal(repaint ? Frames : 0, backend.Submissions - submissions);
        Assert.Equal(repaint ? Frames * first.DrawCommands : 0, backend.Commands - commands);
    }

    /// <summary>Every update must reach a subscribed effect in its own flush.</summary>
    [Fact]
    public void Signal_ChangeAndFlushWithSubscriber_AllocatesNothing()
    {
        var scheduler = new ReactiveScheduler();
        var signal = new Signal<int>(0, scheduler);
        var observed = 0;
        using var effect = new ReactiveEffect(() => observed = signal.Value, scheduler);
        for (var i = 1; i <= Warmup; i++)
        {
            signal.Value = i;
            scheduler.FlushFrame();
        }

        var nextValue = Warmup;
        var processed = 0;
        var sample = SteadyAllocationMeasure.Sample(() =>
        {
            processed = 0;
            for (var i = 1; i <= Updates; i++)
            {
                signal.Value = ++nextValue;
                processed += scheduler.FlushFrame();
            }
        });

        AssertSteady("Signal + FlushFrame", Updates, sample);
        Assert.Equal(Updates, processed);
        Assert.Equal(nextValue, observed);
        Assert.Equal(1, signal.SubscriberCount);
    }

    /// <summary>Repeated headless GPU text compilation reuses typography scratch buffers after warmup.</summary>
    [Fact]
    public void GpuBatchCompiler_TextSteadyState_AllocatesNothing()
    {
        var compiler = new GpuBatchCompiler(new GpuShelfAtlas(), new GpuTextureCache(), new Lock());
        using var textEngine = new ManagedFallbackTextEngine(FontRegistryOptions.Default, isHeadless: true);
        var displayList = new DisplayList();
        displayList.DrawText(new LayoutRect(20f, 20f, 500f, 40f), "GPU batch compiler text benchmark", 16f, 0xFFFFFFFFu);

        for (var i = 0; i < Warmup; i++)
        {
            compiler.Compile(displayList, device: null, textEngine, 800, 600, 1f, 1f, isOnRasterThread: true);
        }

        Assert.True(compiler.RootInstances.Length > 0);
        var sample = SteadyAllocationMeasure.Sample(() =>
        {
            for (var i = 0; i < Frames; i++)
            {
                compiler.Compile(displayList, device: null, textEngine, 800, 600, 1f, 1f, isOnRasterThread: true);
            }
        });

        AssertSteady("GPU text compilation", Frames, sample);
    }

    /// <summary>Repeated browser-native GPU text compilation reuses cluster and line scratch buffers after warmup.</summary>
    [Fact]
    public void BrowserCanvasTextEngine_TextSteadyState_AllocatesNothing()
    {
        using var engine = new BrowserCanvasTextEngine(
            new AllocationTypographyBridge(),
            new FontRegistryOptions { IncludeSystemDefaultFonts = false });
        var atlas = new GpuShelfAtlas();
        var glyphs = new List<PositionedGlyphQuad>();
        var decorations = new List<PositionedDecorationRect>();
        const string text = "Browser GPU text benchmark";
        var box = new LayoutRect(0f, 0f, 500f, 40f);

        for (var i = 0; i < Warmup; i++)
        {
            glyphs.Clear();
            decorations.Clear();
            engine.LayoutAndRasterizeParagraph(text, box, 16f, 0xFFFFFFFFu, 1f, null, atlas, glyphs, decorations);
        }

        Assert.NotEmpty(glyphs);
        var sample = SteadyAllocationMeasure.Sample(() =>
        {
            for (var i = 0; i < Frames; i++)
            {
                glyphs.Clear();
                decorations.Clear();
                engine.LayoutAndRasterizeParagraph(text, box, 16f, 0xFFFFFFFFu, 1f, null, atlas, glyphs, decorations);
            }
        });

        AssertSteady("Browser GPU text compilation", Frames, sample);
    }

    /// <summary>Repeated style resolution must not dirty the tree or force any new layout work.</summary>
    [Fact]
    public void ResolveTreeAndComputeLayout_CleanTree_AllocateNothing()
    {
        var (arena, root) = CreateTree();
        var layout = new FlexLayoutEngine();
        using var backend = new CountingBackend();
        var pipeline = new RenderFramePipeline(arena, new ReactiveScheduler(), layout, backend);
        Assert.True(pipeline.TickFrame(root, 800, 600).NodesLaidOut > 0);
        for (var i = 0; i < Warmup; i++)
        {
            StyleResolver.ResolveTree(arena, root);
            layout.ComputeLayout(arena, root, 800, 600);
        }
        Assert.Equal(DirtyFlags.None, arena.GetDirty(root));

        var impact = StyleChangeImpact.None;
        var laidOut = 0;
        var resolveSample = SteadyAllocationMeasure.Sample(() =>
        {
            impact = StyleChangeImpact.None;
            for (var i = 0; i < Frames; i++)
            {
                impact |= StyleResolver.ResolveTree(arena, root);
            }
        });
        var layoutSample = SteadyAllocationMeasure.Sample(() =>
        {
            laidOut = 0;
            for (var i = 0; i < Frames; i++)
            {
                laidOut += layout.ComputeLayout(arena, root, 800, 600).NodesLaidOut;
            }
        });

        AssertSteady("ResolveTree", Frames, resolveSample);
        AssertSteady("ComputeLayout", Frames, layoutSample);
        Assert.Equal(StyleChangeImpact.None, impact);
        Assert.Equal(0, laidOut);
        Assert.Equal(DirtyFlags.None, arena.GetDirty(root));
    }

    /// <summary>Steady-state layout and DisplayList recording with direct and inherited CSS font-weight/line-height must allocate 0 bytes.</summary>
    [Fact]
    public void TickFrame_CssFontWeightAndLineHeightRepaint_AllocatesNothing()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var section = arena.CreateNode(ElementTag.Div, "Section");
        var inheritedTitle = arena.CreateNode(ElementTag.Text, "InheritedTitle");
        var directButtonText = arena.CreateNode(ElementTag.Text, "DirectButtonText");
        arena.AppendChild(root, section);
        arena.AppendChild(section, inheritedTitle);
        arena.AppendChild(section, directButtonText);
        arena.SetText(inheritedTitle, "Heading Bold");
        arena.SetText(directButtonText, "Action Semibold");
        arena.ToggleClass(section, CssAtomRegistry.Intern("perf-typo-section"), true);
        arena.ToggleClass(directButtonText, CssAtomRegistry.Intern("perf-typo-btn"), true);

        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(".perf-typo-section").FlexColumn().FontSize(18f).FontWeight(700).LineHeight(1.6f);
        builder.Rule(".perf-typo-btn").FontSize(14f).FontWeight(600).LineHeight(1.45f);
        StyleResolver.AddGlobalStyleSheet(arena, builder.Build());
        StyleResolver.ResolveTree(arena, root);

        using var backend = new CountingBackend();
        var layout = new FlexLayoutEngine();
        var pipeline = new RenderFramePipeline(arena, new ReactiveScheduler(), layout, backend);
        Assert.False(pipeline.TickFrame(root, 800, 600).Skipped);

        for (var i = 0; i < Warmup; i++)
        {
            arena.MarkDirty(inheritedTitle, DirtyFlags.Layout | DirtyFlags.Paint);
            arena.MarkDirty(directButtonText, DirtyFlags.Layout | DirtyFlags.Paint);
            pipeline.TickFrame(root, 800, 600);
        }

        long frameBytes = 0;
        var sample = SteadyAllocationMeasure.Sample(() =>
        {
            frameBytes = 0;
            for (var i = 0; i < Frames; i++)
            {
                arena.MarkDirty(inheritedTitle, DirtyFlags.Layout | DirtyFlags.Paint);
                arena.MarkDirty(directButtonText, DirtyFlags.Layout | DirtyFlags.Paint);
                var frame = pipeline.TickFrame(root, 800, 600);
                frameBytes += frame.ManagedAllocatedBytesDelta;
            }
        }, () => frameBytes == 0L);

        AssertSteady("CSS FontWeight + LineHeight layout & repaint", Frames, sample);
        Assert.Equal(0L, frameBytes);
    }

    /// <summary>
    /// Steady-state layout, DisplayList recording, and Windows DirectWrite paragraph shaping for CSS-04 typography extras
    /// (italic, underline/strikethrough/overline, letter-spacing, text-transform, text-shadow), baseline-aligned rows,
    /// and scrolling/recolored paragraphs must allocate 0 bytes.
    /// </summary>
    [Fact]
    public void TickFrame_CssTypographyExtrasTextTransformBaselineAndDirectWriteShaping_AllocateNothing()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var row = arena.CreateNode(ElementTag.Div, "BaselineRow");
        var lead = arena.CreateNode(ElementTag.Text, "Lead");
        var decorated = arena.CreateNode(ElementTag.Text, "Decorated");
        arena.AppendChild(root, row);
        arena.AppendChild(row, lead);
        arena.AppendChild(row, decorated);
        arena.GetLayoutSpec(row) = new NodeLayoutSpec
        {
            IsFlexRow = true,
            HasExplicitWidth = true,
            Width = 640f,
            HasExplicitHeight = true,
            Height = 64f,
            Gap = 12f,
            AlignItems = 4
        };
        arena.SetText(lead, "Headline 28");
        arena.SetText(decorated, "italic underline letter spacing");
        arena.ToggleClass(lead, CssAtomRegistry.Intern("perf-base-lead"), true);
        arena.ToggleClass(decorated, CssAtomRegistry.Intern("perf-typo-extras"), true);

        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(".perf-base-lead").FontSize(28f).FontWeight(700);
        builder.Rule(".perf-typo-extras")
            .FontSize(14f)
            .FontStyle(CssFontStyle.Italic)
            .TextDecoration(CssTextDecorationLine.Underline | CssTextDecorationLine.LineThrough | CssTextDecorationLine.Overline)
            .TextDecorationColor(ColorRgba.FromHex("#1677FF"))
            .TextTransform(CssTextTransform.Capitalize)
            .LetterSpacing(1.25f)
            .WordBreak(CssWordBreak.BreakAll)
            .OverflowWrap(CssOverflowWrap.Anywhere)
            .TextShadow(new TextShadowToken(1f, 1f, 2f, ColorRgba.FromHex("#40000000")));
        StyleResolver.AddGlobalStyleSheet(arena, builder.Build());
        StyleResolver.ResolveTree(arena, root);

        using var backend = new CountingBackend();
        var layout = new FlexLayoutEngine();
        var pipeline = new RenderFramePipeline(arena, new ReactiveScheduler(), layout, backend);
        Assert.False(pipeline.TickFrame(root, 800, 600).Skipped);

        for (var i = 0; i < Warmup; i++)
        {
            arena.MarkDirty(lead, DirtyFlags.Layout | DirtyFlags.Paint);
            arena.MarkDirty(decorated, DirtyFlags.Layout | DirtyFlags.Paint);
            pipeline.TickFrame(root, 800, 600);
        }

        long frameBytes = 0;
        var pipelineSample = SteadyAllocationMeasure.Sample(() =>
        {
            frameBytes = 0;
            for (var i = 0; i < Frames; i++)
            {
                arena.MarkDirty(lead, DirtyFlags.Layout | DirtyFlags.Paint);
                arena.MarkDirty(decorated, DirtyFlags.Layout | DirtyFlags.Paint);
                var frame = pipeline.TickFrame(root, 800, 600);
                frameBytes += frame.ManagedAllocatedBytesDelta;
            }
        }, () => frameBytes == 0L);

        AssertSteady("CSS-04 TypographyExtras + TextTransform + BaselineRow layout & repaint", Frames, pipelineSample);
        Assert.Equal(0L, frameBytes);

        if (OperatingSystem.IsWindows() && Win32DirectWriteTextEngine.TryCreate(FontRegistryOptions.Default, out var dwrite) && dwrite is not null)
        {
            using (dwrite)
            {
                var atlas = new PrepopulatedAtlasSink();
                var glyphs = new List<PositionedGlyphQuad>(64);
                var decos = new List<PositionedDecorationRect>(16);
                var dwriteStyle = new TextParagraphStyle
                {
                    FontWeight = 500,
                    FontStyle = TextFontStyle.Italic,
                    Decorations = TextDecorations.Underline | TextDecorations.LineThrough | TextDecorations.Overline,
                    DecorationColorRgba = 0xFF1677FFu,
                    LetterSpacing = 1.25f
                }.CreateImmutableSnapshot();

                // Warm all 4 quarter-pixel X sub-bins so subpixel scrolling hits 100% cached glyphs + shaped paragraph
                for (var i = 0; i < Warmup; i++)
                {
                    glyphs.Clear();
                    decos.Clear();
                    var scrollX = 12f + ((i & 3) * 0.25f);
                    var scrollY = 20f + i;
                    var color = (i & 1) == 0 ? 0xFF1F1F1Fu : 0xCC4096FFu;
                    dwrite.LayoutAndRasterizeParagraph(
                        "Italic Underline DirectWrite Cache 缓存测试",
                        new LayoutRect(scrollX, scrollY, 420f, 32f),
                        14f,
                        color,
                        1.25f,
                        dwriteStyle,
                        atlas,
                        glyphs,
                        decos);
                }

                Assert.NotEmpty(glyphs);
                Assert.NotEmpty(decos);
                var hitsBefore = dwrite.ShapedParagraphCacheHits;
                var missesBefore = dwrite.ShapedParagraphCacheMisses;

                var dwriteSample = SteadyAllocationMeasure.Sample(() =>
                {
                    for (var i = 0; i < Frames; i++)
                    {
                        glyphs.Clear();
                        decos.Clear();
                        var scrollX = 12f + ((i & 3) * 0.25f);
                        var scrollY = 40f + (i * 0.5f);
                        var color = (i & 1) == 0 ? 0xFF1F1F1Fu : 0xCC4096FFu;
                        dwrite.LayoutAndRasterizeParagraph(
                            "Italic Underline DirectWrite Cache 缓存测试",
                            new LayoutRect(scrollX, scrollY, 420f, 32f),
                            14f,
                            color,
                            1.25f,
                            dwriteStyle,
                            atlas,
                            glyphs,
                            decos);
                    }
                });

                AssertSteady("Win32DirectWriteTextEngine shaped paragraph cache", Frames, dwriteSample);
                Assert.Equal(missesBefore, dwrite.ShapedParagraphCacheMisses);
                Assert.True(dwrite.ShapedParagraphCacheHits - hitsBefore >= Frames);
            }
        }
    }

    private sealed class PrepopulatedAtlasSink : IGpuGlyphAtlasSink
    {
        private readonly Dictionary<ulong, GpuAtlasRegion> _regions = new(128);

        public bool TryGetGlyph(ulong glyphCacheKey, out GpuAtlasRegion region)
            => _regions.TryGetValue(glyphCacheKey, out region);

        public bool TryInsertAlphaGlyph(ulong glyphCacheKey, int width, int height, ReadOnlySpan<byte> alphaPixels, out GpuAtlasRegion region)
        {
            region = new GpuAtlasRegion(0f, 0f, 0.1f, 0.1f, width, height, IsColorRgba: false);
            _regions[glyphCacheKey] = region;
            return true;
        }

        public bool TryInsertColorGlyph(ulong glyphCacheKey, int width, int height, ReadOnlySpan<byte> premulRgbaPixels, out GpuAtlasRegion region)
        {
            region = new GpuAtlasRegion(0f, 0f, 0.1f, 0.1f, width, height, IsColorRgba: true);
            _regions[glyphCacheKey] = region;
            return true;
        }
    }

    private static (NodeArena Arena, NodeId Root) CreateTree()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var panel = arena.CreateNode(ElementTag.Div, "Panel");
        var label = arena.CreateNode(ElementTag.Text, "Label");
        arena.AppendChild(root, panel);
        arena.AppendChild(panel, label);
        arena.SetText(label, "Static label");
        arena.ToggleClass(panel, CssAtomRegistry.Intern("perf-panel"), true);
        arena.ToggleClass(label, CssAtomRegistry.Intern("perf-label"), true);
        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(".perf-panel").Height(64).Padding(8).Background(ColorRgba.FromHex("#1677FF"));
        builder.Rule(".perf-panel > .perf-label").FontSize(18);
        StyleResolver.AddGlobalStyleSheet(arena, builder.Build());
        StyleResolver.ResolveTree(arena, root);
        Assert.Equal(18f, arena.GetVisualStyle(label).FontSize);
        return (arena, root);
    }

    private void AssertSteady(string path, int iterations, SteadyAllocationSnapshot sample)
    {
        output.WriteLine(FormattableString.Invariant(
            $"{path}: iterations={iterations}, total={sample.Bytes} B, mean={(double)sample.Bytes / iterations:R} B/op, Gen0={sample.Gen0}, Gen1={sample.Gen1}, Gen2={sample.Gen2}"));
        Assert.Equal(0L, sample.Bytes);
        Assert.Equal(0, sample.Gen0);
        Assert.Equal(0, sample.Gen1);
        Assert.Equal(0, sample.Gen2);
    }

    private sealed class AllocationTypographyBridge : INativeSystemTypographyBridge
    {
        public bool SupportsSystemTypography => true;

        public float MeasureSystemTextAdvance(string text, string fontFamily, float fontSizePx, int fontWeight, bool italic)
            => text.Length * fontSizePx * 0.5f;

        public bool TryGetSystemFontVerticalMetrics(
            string fontFamily,
            float fontSizePx,
            int fontWeight,
            bool italic,
            out float ascentPx,
            out float descentPx,
            out float lineGapPx)
        {
            ascentPx = fontSizePx * 0.8f;
            descentPx = fontSizePx * 0.2f;
            lineGapPx = fontSizePx * 0.1f;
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
            var width = Math.Clamp((int)MathF.Ceiling(fontSizePhysPx * 0.6f), 1, 32);
            var height = Math.Clamp((int)MathF.Ceiling(fontSizePhysPx), 1, 32);
            metrics = new WebGl2SystemGlyphMetrics(width, height, 0f, -height, width, false);
            if (destinationBuffer.Length < width * height)
            {
                return false;
            }

            destinationBuffer[..(width * height)].Fill(255);
            return true;
        }
    }

    // Isolate DisplayList recording from the headless Impeller backend's formatted paragraph cache keys.
    private sealed class CountingBackend : IRenderBackend
    {
        internal int Submissions { get; private set; }
        internal int Commands { get; private set; }
        public string BackendName => nameof(CountingBackend);
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;

        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
        {
            Submissions++;
            Commands += displayList.CommandCount;
        }

        public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);
        public void Dispose() { }
    }
}
