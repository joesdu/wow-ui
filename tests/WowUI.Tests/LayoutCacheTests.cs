using System.Diagnostics;
using WowUI.Core;
using WowUI.Layout;
using Xunit;
using Xunit.Abstractions;

namespace WowUI.Tests;

/// <summary>
/// M3-04 test suite verifying the per-node 9-slot measurement cache (collapsing O(2^n) nested flex
/// re-measurement blowup into O(n)), cache invalidation/parity, true RelayoutBoundary incremental
/// relayout cutoff (zero outside nodes laid out), and reproducible deep/large-tree benchmarks.
/// </summary>
[Collection(nameof(AllocationTestGroup))]
public sealed class LayoutCacheTests(ITestOutputHelper output)
{
    private sealed class CountingFixedTextMeasurer(float charWidth) : ITextMeasurer
    {
        public int MeasureCalls { get; private set; }
        public Dictionary<string, int> CallsByText { get; } = new(StringComparer.Ordinal);
        public bool IsNativeBacked => false;

        public int GetCallsFor(string text) => CallsByText.TryGetValue(text, out var count) ? count : 0;

        public TextMetrics Measure(in TextMeasureRequest request)
        {
            MeasureCalls++;
            CallsByText[request.Text] = GetCallsFor(request.Text) + 1;
            var fontSize = request.FontSize > 0f ? request.FontSize : 14f;
            var lineH = fontSize * 1.5f;
            var singleW = request.Text.Length * charWidth;
            if (float.IsFinite(request.MaxWidth) && request.MaxWidth > 0f && singleW > request.MaxWidth)
            {
                var charsPerLine = Math.Max(1, (int)MathF.Floor(request.MaxWidth / charWidth));
                var lines = (request.Text.Length + charsPerLine - 1) / charsPerLine;
                return new TextMetrics(MathF.Min(singleW, charsPerLine * charWidth), lines * lineH, fontSize * 0.8f, lines, charWidth, singleW);
            }
            return new TextMetrics(singleW, lineH, fontSize * 0.8f, 1, charWidth, singleW);
        }
    }

    /// <summary>
    /// Builds a deep alternating Row/Column auto-sized flex chain of <paramref name="depth"/> levels
    /// where every container uses non-stretch alignment and wrapping so naive Flexbox triggers
    /// both Step-3 main and Step-6 cross measurements at every level (O(2^depth) uncached).
    /// </summary>
    private static (NodeArena Arena, NodeId Root, NodeId Leaf, List<NodeId> AllNodes) BuildDeepNestedFlexTree(int depth)
    {
        var arena = new NodeArena(depth * 2 + 16);
        var allNodes = new List<NodeId>(depth * 2 + 2);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        arena.GetLayoutSpec(root) = new NodeLayoutSpec
        {
            IsFlexRow = true,
            AlignItems = (byte)AlignItems.Start,
            Padding = EdgeInsets.All(4f),
            FlexShrink = 1f
        };
        allNodes.Add(root);

        var current = root;
        for (var i = 0; i < depth; i++)
        {
            var container = arena.CreateNode(ElementTag.Div, $"Level_{i}");
            arena.GetLayoutSpec(container) = new NodeLayoutSpec
            {
                IsFlexRow = (i % 2) == 0,
                AlignItems = (byte)AlignItems.Start,
                Padding = EdgeInsets.All(2f),
                Gap = 2f,
                FlexShrink = 1f
            };
            LayoutStyleTable.Edit(arena, container).FlexWrap = FlexWrap.Wrap;
            arena.AppendChild(current, container);
            allNodes.Add(container);

            // Add a small sibling at every level to exercise multi-child line sizing
            var badge = arena.CreateNode(ElementTag.Div, $"Badge_{i}");
            arena.GetLayoutSpec(badge) = new NodeLayoutSpec
            {
                HasExplicitWidth = true,
                HasExplicitHeight = true,
                Width = 10f,
                Height = 10f,
                FlexShrink = 0f
            };
            arena.AppendChild(container, badge);
            allNodes.Add(badge);

            current = container;
        }

        var leaf = arena.CreateNode(ElementTag.Text, "DeepLeaf");
        arena.GetVisualStyle(leaf).FontSize = 14f;
        arena.SetText(leaf, "DeepLeafText");
        arena.AppendChild(current, leaf);
        allNodes.Add(leaf);

        return (arena, root, leaf, allNodes);
    }

    [Fact]
    public void MeasureCache_EliminatesExponentialBlowup_AndMatchesUncachedGeometryExactly()
    {
        const int parityDepth = 14;

        // 1. Uncached run at depth 14 (exponential O(2^n))
        var (uncachedArena, uncachedRoot, _, uncachedNodes) = BuildDeepNestedFlexTree(parityDepth);
        var uncachedMeasurer = new CountingFixedTextMeasurer(10f);
        var uncachedEngine = new FlexLayoutEngine(uncachedMeasurer) { EnableMeasureCache = false };

        var swUncached = Stopwatch.StartNew();
        var uncachedPass = uncachedEngine.ComputeLayout(uncachedArena, uncachedRoot, 1600f, 1200f);
        swUncached.Stop();
        var uncachedStats = uncachedEngine.LastPassCacheStats;

        // 2. Cached run on identical tree at depth 14 (linear O(n))
        var (cachedArena, cachedRoot, _, cachedNodes) = BuildDeepNestedFlexTree(parityDepth);
        var cachedMeasurer = new CountingFixedTextMeasurer(10f);
        var cachedEngine = new FlexLayoutEngine(cachedMeasurer) { EnableMeasureCache = true };

        var swCached = Stopwatch.StartNew();
        var cachedPass = cachedEngine.ComputeLayout(cachedArena, cachedRoot, 1600f, 1200f);
        swCached.Stop();
        var cachedStats = cachedEngine.LastPassCacheStats;

        // Geometry parity: EVERY SINGLE NODE must match bit-for-bit within float tolerance
        Assert.Equal(uncachedNodes.Count, cachedNodes.Count);
        Assert.Equal(uncachedPass.NodesLaidOut, cachedPass.NodesLaidOut);
        for (var i = 0; i < uncachedNodes.Count; i++)
        {
            var expected = uncachedArena.GetBoxModel(uncachedNodes[i]).BorderBox;
            var actual = cachedArena.GetBoxModel(cachedNodes[i]).BorderBox;
            Assert.Equal(expected.X, actual.X, precision: 3);
            Assert.Equal(expected.Y, actual.Y, precision: 3);
            Assert.Equal(expected.Width, actual.Width, precision: 3);
            Assert.Equal(expected.Height, actual.Height, precision: 3);
        }

        // Exponential vs Linear verification: depth 14 uncached explodes (> 10,000 misses),
        // while cached stays strictly linear (< 100 misses).
        Assert.Equal(0, uncachedStats.MeasureHits);
        Assert.True(uncachedStats.MeasureMisses > 10_000,
            $"Expected exponential uncached measure misses (>10,000), got {uncachedStats.MeasureMisses}.");
        Assert.True(cachedStats.MeasureMisses < parityDepth * 5,
            $"Expected linear cached measure misses (<{parityDepth * 5}), got {cachedStats.MeasureMisses}.");
        Assert.True(cachedStats.MeasureHits > 0, "Expected non-zero intra-pass 9-slot measure cache hits.");
        Assert.True(uncachedMeasurer.MeasureCalls > 5_000);
        Assert.True(cachedMeasurer.MeasureCalls <= 4);

        // 3. Depth-50 deep tree (2^50 ~= 1.1e15 uncached would be impossible; cached completes in milliseconds)
        const int deepDepth = 50;
        var (deepArena, deepRoot, deepLeaf, deepNodes) = BuildDeepNestedFlexTree(deepDepth);
        var deepMeasurer = new CountingFixedTextMeasurer(10f);
        var deepEngine = new FlexLayoutEngine(deepMeasurer) { EnableMeasureCache = true };

        var swDeep = Stopwatch.StartNew();
        var deepPass = deepEngine.ComputeLayout(deepArena, deepRoot, 2000f, 2000f);
        swDeep.Stop();
        var deepStats = deepEngine.LastPassCacheStats;

        Assert.Equal(deepNodes.Count, deepPass.NodesLaidOut);
        Assert.True(deepStats.MeasureMisses < deepDepth * 5,
            $"Expected linear measure misses at depth {deepDepth}, got {deepStats.MeasureMisses}.");
        Assert.True(deepStats.MeasureHits >= deepDepth - 2);
        Assert.True(deepMeasurer.MeasureCalls <= 4);
        Assert.Equal(120f, deepArena.GetBoxModel(deepLeaf).BorderBox.Width, precision: 2);

        output.WriteLine(FormattableString.Invariant(
            $"[Benchmark DeepTree Depth={parityDepth}] Uncached: {uncachedStats.MeasureMisses} measure misses, {uncachedMeasurer.MeasureCalls} text measures, {swUncached.Elapsed.TotalMilliseconds:F3} ms | Cached: {cachedStats.MeasureMisses} misses, {cachedStats.MeasureHits} hits, {cachedMeasurer.MeasureCalls} text measures, {swCached.Elapsed.TotalMilliseconds:F3} ms"));
        output.WriteLine(FormattableString.Invariant(
            $"[Benchmark DeepTree Depth={deepDepth}] Cached: {deepPass.NodesLaidOut} nodes, {deepStats.MeasureMisses} misses, {deepStats.MeasureHits} hits, {deepMeasurer.MeasureCalls} text measures, {swDeep.Elapsed.TotalMilliseconds:F3} ms"));
    }

    [Fact]
    public void MeasureCache_ReusesCleanSubtreeAcrossFrames_AndInvalidatesOnDirtyMeasurerOrGenerationReuse()
    {
        var arena = new NodeArena();
        var measurer10 = new CountingFixedTextMeasurer(10f);
        var engine = new FlexLayoutEngine(measurer10);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        arena.GetLayoutSpec(root) = new NodeLayoutSpec { IsFlexRow = true, AlignItems = (byte)AlignItems.Start, Gap = 10f };

        var panelA = arena.CreateNode(ElementTag.Div, "PanelA");
        arena.GetLayoutSpec(panelA) = new NodeLayoutSpec { Padding = EdgeInsets.All(4f) };
        arena.AppendChild(root, panelA);

        var textA = arena.CreateNode(ElementTag.Text, "TextA");
        arena.SetText(textA, "ABCD"); // 40px + 8 = 48px
        arena.AppendChild(panelA, textA);

        var panelB = arena.CreateNode(ElementTag.Div, "PanelB");
        arena.GetLayoutSpec(panelB) = new NodeLayoutSpec { Padding = EdgeInsets.All(4f) };
        arena.AppendChild(root, panelB);

        var textB = arena.CreateNode(ElementTag.Text, "TextB");
        arena.SetText(textB, "HelloWorld"); // 100px + 8 = 108px
        arena.AppendChild(panelB, textB);

        // Frame 1: initial layout populates cache for both PanelA and PanelB
        engine.ComputeLayout(arena, root, 500f, 200f);
        Assert.Equal(48f, arena.GetBoxModel(panelA).BorderBox.Width);
        Assert.Equal(108f, arena.GetBoxModel(panelB).BorderBox.Width);
        Assert.Equal(58f, arena.GetBoxModel(panelB).BorderBox.X);

        // Frame 2: mutate ONLY textA -> PanelA invalidates & recomputes, while clean PanelB hits measure cache!
        var textBMeasuresBefore = measurer10.GetCallsFor("HelloWorld");
        arena.SetText(textA, "ABCDEFGH"); // 80px + 8 = 88px
        engine.ComputeLayout(arena, root, 500f, 200f);

        Assert.Equal(88f, arena.GetBoxModel(panelA).BorderBox.Width);
        Assert.Equal(98f, arena.GetBoxModel(panelB).BorderBox.X);
        Assert.Equal(108f, arena.GetBoxModel(panelB).BorderBox.Width);
        Assert.True(engine.LastPassCacheStats.MeasureHits >= 1, "Expected clean sibling PanelB to hit cross-frame measure cache.");
        // Clean sibling TextB must NOT be re-measured at all!
        Assert.Equal(textBMeasuresBefore, measurer10.GetCallsFor("HelloWorld"));
        Assert.True(measurer10.GetCallsFor("ABCDEFGH") >= 1);

        // Frame 3: swapping TextMeasurer bumps measurer epoch and invalidates cached measurements
        var measurer20 = new CountingFixedTextMeasurer(20f);
        engine.TextMeasurer = measurer20;
        arena.MarkDirty(root, DirtyFlags.Layout);
        engine.ComputeLayout(arena, root, 500f, 200f);
        Assert.Equal(168f, arena.GetBoxModel(panelA).BorderBox.Width); // 8 * 20 + 8
        Assert.Equal(208f, arena.GetBoxModel(panelB).BorderBox.Width); // 10 * 20 + 8

        // Frame 4: destroying and recycling a node slot with a new generation never returns old cached size
        var oldIdx = textB.Index;
        arena.DestroySubtree(textB);
        var recycledText = arena.CreateNode(ElementTag.Text, "RecycledText");
        Assert.Equal(oldIdx, recycledText.Index);
        Assert.NotEqual(textB.Generation, recycledText.Generation);
        arena.SetText(recycledText, "Hi"); // 2 * 20 = 40px + 8 = 48px
        arena.AppendChild(panelB, recycledText);

        engine.ComputeLayout(arena, root, 500f, 200f);
        Assert.Equal(48f, arena.GetBoxModel(panelB).BorderBox.Width);
    }

    [Fact]
    public void RelayoutBoundary_InternalMutation_NeverLaysOutOutsideNodes()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine(DeterministicGridTextMeasurer.Instance);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        arena.GetLayoutSpec(root) = new NodeLayoutSpec { Gap = 8f, Padding = EdgeInsets.All(10f) };

        // 20 outside cards (each with 2 child labels = 60 outside nodes)
        for (var i = 0; i < 20; i++)
        {
            var card = arena.CreateNode(ElementTag.Div, $"OutsideCard_{i}");
            arena.GetLayoutSpec(card) = new NodeLayoutSpec { HasExplicitHeight = true, Height = 30f };
            arena.AppendChild(root, card);

            var c1 = arena.CreateNode(ElementTag.Text, $"OutsideTitle_{i}");
            arena.SetText(c1, $"Item {i}");
            arena.AppendChild(card, c1);

            var c2 = arena.CreateNode(ElementTag.Text, $"OutsideSub_{i}");
            arena.SetText(c2, "Subtitle");
            arena.AppendChild(card, c2);
        }

        // Fixed-size RelayoutBoundary panel with a clean sibling + dynamic text child
        var boundary = arena.CreateNode(ElementTag.Div, "BoundedPanel");
        arena.SetBoundaries(boundary, NodeBoundaryFlags.RelayoutBoundary);
        arena.GetLayoutSpec(boundary) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 300f,
            Height = 200f,
            Padding = EdgeInsets.All(10f),
            Gap = 8f
        };
        arena.AppendChild(root, boundary);

        var cleanHeader = arena.CreateNode(ElementTag.Div, "CleanHeader");
        arena.GetLayoutSpec(cleanHeader) = new NodeLayoutSpec { HasExplicitHeight = true, Height = 32f };
        arena.AppendChild(boundary, cleanHeader);

        var dynamicText = arena.CreateNode(ElementTag.Text, "DynamicText");
        arena.GetVisualStyle(dynamicText).FontSize = 16f;
        arena.SetText(dynamicText, "Short"); // 50px -> 1 line = 24px
        arena.AppendChild(boundary, dynamicText);

        // Frame 1: initial full layout (1 root + 60 outside + 1 boundary + 2 inside = 64 nodes)
        var initial = engine.ComputeLayout(arena, root, 800f, 1200f);
        Assert.Equal(64, initial.NodesLaidOut);
        Assert.Equal(1, initial.RelayoutBoundariesHit);
        var boundaryRectBefore = arena.GetBoxModel(boundary).BorderBox;
        Assert.Equal(24f, arena.GetBoxModel(dynamicText).BorderBox.Height);

        // Frame 2: mutate text INSIDE RelayoutBoundary -> MUST NOT lay out Root, any outside node, or CleanHeader!
        arena.SetText(dynamicText, "012345678901234567890123456789012345678901234567890123456789"); // 60 chars = 600px -> 3 lines @ 280px = 72px
        Assert.Equal(DirtyFlags.SubtreeDirty, arena.GetDirty(root) & (DirtyFlags.Layout | DirtyFlags.SubtreeDirty));
        Assert.Equal(DirtyFlags.Layout | DirtyFlags.SubtreeDirty, arena.GetDirty(boundary) & (DirtyFlags.Layout | DirtyFlags.SubtreeDirty));

        var incremental = engine.ComputeLayout(arena, root, 800f, 1200f);
        Assert.Equal(2, incremental.NodesLaidOut); // ONLY BoundedPanel + DynamicText!
        Assert.Equal(1, incremental.RelayoutBoundariesHit);
        Assert.Equal(1, engine.LastPassCacheStats.RelayoutBoundaryCutoffs);
        Assert.Equal(boundaryRectBefore, arena.GetBoxModel(boundary).BorderBox);
        Assert.Equal(72f, arena.GetBoxModel(dynamicText).BorderBox.Height);

        // Frame 3: clean repass lays out 0 nodes
        var clean = engine.ComputeLayout(arena, root, 800f, 1200f);
        Assert.Equal(0, clean.NodesLaidOut);
    }

    [Fact]
    public void RelayoutBoundary_NestedBoundaries_StopsAtInnermostBoundary()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine(DeterministicGridTextMeasurer.Instance);

        var root = arena.CreateNode(ElementTag.Root, "Root");

        var outerBoundary = arena.CreateNode(ElementTag.Div, "OuterBoundary");
        arena.SetBoundaries(outerBoundary, NodeBoundaryFlags.RelayoutBoundary);
        arena.GetLayoutSpec(outerBoundary) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 500f, Height = 400f, Gap = 10f };
        arena.AppendChild(root, outerBoundary);

        var outerSibling = arena.CreateNode(ElementTag.Div, "OuterSibling");
        arena.GetLayoutSpec(outerSibling) = new NodeLayoutSpec { HasExplicitHeight = true, Height = 40f };
        arena.AppendChild(outerBoundary, outerSibling);

        var innerBoundary = arena.CreateNode(ElementTag.Div, "InnerBoundary");
        arena.SetBoundaries(innerBoundary, NodeBoundaryFlags.RelayoutBoundary);
        arena.GetLayoutSpec(innerBoundary) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 240f, Height = 120f };
        arena.AppendChild(outerBoundary, innerBoundary);

        var innerText = arena.CreateNode(ElementTag.Text, "InnerText");
        arena.GetVisualStyle(innerText).FontSize = 16f;
        arena.SetText(innerText, "Init");
        arena.AppendChild(innerBoundary, innerText);

        var frame1 = engine.ComputeLayout(arena, root, 800f, 600f);
        Assert.Equal(5, frame1.NodesLaidOut);
        Assert.Equal(2, frame1.RelayoutBoundariesHit);

        // Mutate inside InnerBoundary -> neither Root nor OuterBoundary nor OuterSibling may re-layout!
        arena.SetText(innerText, "Updated inner text string long enough to wrap");
        var frame2 = engine.ComputeLayout(arena, root, 800f, 600f);

        Assert.Equal(2, frame2.NodesLaidOut); // ONLY InnerBoundary + InnerText
        Assert.Equal(1, frame2.RelayoutBoundariesHit);
        Assert.Equal(1, engine.LastPassCacheStats.RelayoutBoundaryCutoffs);
        Assert.Equal(48f, arena.GetBoxModel(innerText).BorderBox.Height); // 45 chars = 450px -> 2 lines @ 240px = 48px
    }

    [Fact]
    public void RelayoutBoundary_MultipleBoundariesAndEscapeOnOwnSizeChange_WorkCorrectly()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine(DeterministicGridTextMeasurer.Instance);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var panels = new NodeId[6];
        var labels = new NodeId[6];

        for (var i = 0; i < 6; i++)
        {
            var panel = arena.CreateNode(ElementTag.Div, $"Panel_{i}");
            arena.SetBoundaries(panel, NodeBoundaryFlags.RelayoutBoundary);
            arena.GetLayoutSpec(panel) = new NodeLayoutSpec { HasExplicitHeight = true, Height = 80f };
            arena.AppendChild(root, panel);
            panels[i] = panel;

            var label = arena.CreateNode(ElementTag.Text, $"Label_{i}");
            arena.SetText(label, $"Row {i}");
            arena.AppendChild(panel, label);
            labels[i] = label;
        }

        // Frame 1: initial layout (1 root + 6 panels + 6 labels = 13)
        var initial = engine.ComputeLayout(arena, root, 400f, 600f);
        Assert.Equal(13, initial.NodesLaidOut);

        // Frame 2: mutate labels inside Panel 1 and Panel 4 -> only 4 nodes laid out (2 boundaries + 2 labels)
        arena.SetText(labels[1], "Row 1 Updated");
        arena.SetText(labels[4], "Row 4 Updated");
        var twoDirty = engine.ComputeLayout(arena, root, 400f, 600f);
        Assert.Equal(4, twoDirty.NodesLaidOut);
        Assert.Equal(2, engine.LastPassCacheStats.RelayoutBoundaryCutoffs);

        // Frame 3: Paint-only dirty inside Panel 2 -> ZERO nodes laid out
        arena.MarkDirty(labels[2], DirtyFlags.Paint);
        var paintOnly = engine.ComputeLayout(arena, root, 400f, 600f);
        Assert.Equal(0, paintOnly.NodesLaidOut);

        // Frame 4: resizing Panel 1 itself escapes its boundary and shifts Panel 2..5 down cleanly
        arena.GetLayoutSpec(panels[1]).Height = 140f;
        arena.MarkDirty(panels[1], DirtyFlags.Layout);
        var escaped = engine.ComputeLayout(arena, root, 400f, 600f);
        Assert.True(escaped.NodesLaidOut > 2);
        Assert.Equal(140f, arena.GetBoxModel(panels[1]).BorderBox.Height);
        Assert.Equal(220f, arena.GetBoxModel(panels[2]).BorderBox.Y); // 80 + 140
    }

    [Fact]
    public void RelayoutBoundary_Benchmark_Large1000NodeTreeIncrementalCutoff()
    {
        const int sectionCount = 50;
        const int childrenPerSection = 19; // 50 * (1 + 19) + 1 root = 1001 nodes

        var arena = new NodeArena(1024);
        var engine = new FlexLayoutEngine(DeterministicGridTextMeasurer.Instance);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        arena.GetLayoutSpec(root) = new NodeLayoutSpec { Gap = 4f, Padding = EdgeInsets.All(8f) };

        var targetText = NodeId.None;
        for (var s = 0; s < sectionCount; s++)
        {
            var section = arena.CreateNode(ElementTag.Div, $"Section_{s}");
            arena.SetBoundaries(section, NodeBoundaryFlags.RelayoutBoundary);
            arena.GetLayoutSpec(section) = new NodeLayoutSpec
            {
                IsFlexRow = true,
                HasExplicitHeight = true,
                Height = 44f,
                Gap = 4f,
                Padding = EdgeInsets.All(4f)
            };
            arena.AppendChild(root, section);

            for (var c = 0; c < childrenPerSection; c++)
            {
                var item = arena.CreateNode(ElementTag.Text, $"Item_{s}_{c}");
                arena.SetText(item, $"Cell {s}:{c}");
                arena.AppendChild(section, item);
                if (s == 25 && c == 10)
                {
                    targetText = item;
                }
            }
        }

        // Full layout benchmark
        var swFull = Stopwatch.StartNew();
        var fullStats = engine.ComputeLayout(arena, root, 1280f, 3000f);
        swFull.Stop();
        Assert.Equal(1001, fullStats.NodesLaidOut);

        // Incremental single-boundary update benchmark (20 iterations averaged)
        const int iterations = 20;
        var totalIncrementalNodes = 0;
        var swInc = Stopwatch.StartNew();
        for (var i = 0; i < iterations; i++)
        {
            arena.SetText(targetText, i % 2 == 0 ? "UpdatedCellText_Longer" : "Cell 25:10");
            var inc = engine.ComputeLayout(arena, root, 1280f, 3000f);
            totalIncrementalNodes += inc.NodesLaidOut;
            Assert.True(inc.NodesLaidOut <= childrenPerSection + 1,
                $"Expected only nodes within the single dirty RelayoutBoundary (<= {childrenPerSection + 1}), got {inc.NodesLaidOut}.");
            Assert.Equal(1, engine.LastPassCacheStats.RelayoutBoundaryCutoffs);
        }
        swInc.Stop();

        var avgNodes = (double)totalIncrementalNodes / iterations;
        var avgIncMs = swInc.Elapsed.TotalMilliseconds / iterations;
        Assert.True(avgNodes <= 20.0);

        output.WriteLine(FormattableString.Invariant(
            $"[Benchmark 1001-Node Tree] Full layout: {fullStats.NodesLaidOut} nodes in {swFull.Elapsed.TotalMilliseconds:F3} ms | RelayoutBoundary incremental update (avg over {iterations} runs): {avgNodes:F1} nodes ({avgNodes / fullStats.NodesLaidOut * 100.0:F2}% of tree) in {avgIncMs:F4} ms"));
    }
}
