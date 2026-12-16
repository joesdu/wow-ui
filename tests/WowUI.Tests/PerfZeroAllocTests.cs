using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;
using Xunit;
using Xunit.Abstractions;

namespace WowUI.Tests;

/// <summary>Collection counts are process-wide, so other test collections must not overlap these samples.</summary>
[CollectionDefinition(nameof(AllocationTestGroup), DisableParallelization = true)]
public sealed class AllocationTestGroup { }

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

        var submissions = backend.Submissions;
        var commands = backend.Commands;
        var skipped = 0;
        var laidOut = 0;
        long peakFrameBytes = 0;
        long frameBytes = 0;
        var before = Counters.Read();
        for (var i = 0; i < Frames; i++)
        {
            if (repaint) pipeline.RequestFrame();
            var frame = pipeline.TickFrame(root, 800, 600);
            skipped += frame.Skipped ? 1 : 0;
            laidOut += frame.NodesLaidOut;
            peakFrameBytes = Math.Max(peakFrameBytes, frame.ManagedAllocatedBytesDelta);
            frameBytes += frame.ManagedAllocatedBytesDelta;
        }
        var after = Counters.Read();

        output.WriteLine(FormattableString.Invariant(
            $"FrameMetrics: total={frameBytes} B, mean={(double)frameBytes / Frames:R} B/frame, peak={peakFrameBytes} B/frame"));
        AssertSteady(repaint ? "Static repaint" : "Idle", Frames, before, after);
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

        var processed = 0;
        var before = Counters.Read();
        for (var i = 1; i <= Updates; i++)
        {
            signal.Value = Warmup + i;
            processed += scheduler.FlushFrame();
        }
        var after = Counters.Read();

        AssertSteady("Signal + FlushFrame", Updates, before, after);
        Assert.Equal(Updates, processed);
        Assert.Equal(Warmup + Updates, observed);
        Assert.Equal(1, signal.SubscriberCount);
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
        var before = Counters.Read();
        for (var i = 0; i < Frames; i++)
        {
            impact |= StyleResolver.ResolveTree(arena, root);
        }
        var between = Counters.Read();
        for (var i = 0; i < Frames; i++)
        {
            laidOut += layout.ComputeLayout(arena, root, 800, 600).NodesLaidOut;
        }
        var after = Counters.Read();

        AssertSteady("ResolveTree", Frames, before, between);
        AssertSteady("ComputeLayout", Frames, between, after);
        Assert.Equal(StyleChangeImpact.None, impact);
        Assert.Equal(0, laidOut);
        Assert.Equal(DirtyFlags.None, arena.GetDirty(root));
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

    private readonly record struct Counters(long Bytes, int Gen0, int Gen1, int Gen2)
    {
        internal static Counters Read() => new(GC.GetAllocatedBytesForCurrentThread(),
            GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
    }

    private void AssertSteady(string path, int iterations, Counters before, Counters after)
    {
        var bytes = after.Bytes - before.Bytes;
        var gen0 = after.Gen0 - before.Gen0;
        var gen1 = after.Gen1 - before.Gen1;
        var gen2 = after.Gen2 - before.Gen2;
        output.WriteLine(FormattableString.Invariant(
            $"{path}: iterations={iterations}, total={bytes} B, mean={(double)bytes / iterations:R} B/op, Gen0={gen0}, Gen1={gen1}, Gen2={gen2}"));
        Assert.Equal(0L, bytes);
        Assert.Equal(0, gen0);
        Assert.Equal(0, gen1);
        Assert.Equal(0, gen2);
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
