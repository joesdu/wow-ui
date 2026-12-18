using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using WowUI.Core;
using WowUI.DevTools.Protocol;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.DevTools;

/// <summary>
/// Theme update parameters dispatched to the host application via <see cref="DevToolsAgent.OnThemeUpdateRequested"/>.
/// </summary>
public readonly record struct DevToolsThemeUpdateRequest(
    string? Preset,
    string? PrimaryHex,
    bool? Motion);

/// <summary>
/// Chrome F12 style box-model &amp; boundary overlay renderer drawing directly into WowUI's DisplayList.
/// </summary>
public sealed class DevToolsOverlayRenderer
{
    private NodeId _selectedNode = NodeId.None;
    private NodeId _hoveredNode = NodeId.None;
    private NodeId _excludedSubtreeRoot = NodeId.None;
    private bool _showLayoutBounds;
    private bool _showRepaintBoundaries;
    private bool _isPickerActive;

    /// <summary>Raised whenever any overlay inspection option or target node changes.</summary>
    public event Action? Changed;

    /// <summary>Currently selected node highlighted by the F12 box-model overlay.</summary>
    public NodeId SelectedNode
    {
        get => _selectedNode;
        set
        {
            if (_selectedNode != value)
            {
                _selectedNode = value;
                Changed?.Invoke();
            }
        }
    }

    /// <summary>Currently hovered node highlighted with higher priority than <see cref="SelectedNode"/>.</summary>
    public NodeId HoveredNode
    {
        get => _hoveredNode;
        set
        {
            if (_hoveredNode != value)
            {
                _hoveredNode = value;
                Changed?.Invoke();
            }
        }
    }

    /// <summary>Optional subtree root (e.g. an in-app DevTools panel) excluded from debug outlines.</summary>
    public NodeId ExcludedSubtreeRoot
    {
        get => _excludedSubtreeRoot;
        set
        {
            if (_excludedSubtreeRoot != value)
            {
                _excludedSubtreeRoot = value;
                Changed?.Invoke();
            }
        }
    }

    /// <summary>When true, outlines every inspected node's computed border box.</summary>
    public bool ShowLayoutBounds
    {
        get => _showLayoutBounds;
        set
        {
            if (_showLayoutBounds != value)
            {
                _showLayoutBounds = value;
                Changed?.Invoke();
            }
        }
    }

    /// <summary>When true, outlines every <see cref="NodeBoundaryFlags.RepaintBoundary"/> node in magenta.</summary>
    public bool ShowRepaintBoundaries
    {
        get => _showRepaintBoundaries;
        set
        {
            if (_showRepaintBoundaries != value)
            {
                _showRepaintBoundaries = value;
                Changed?.Invoke();
            }
        }
    }

    /// <summary>
    /// When true (Chrome F12 Ctrl+Shift+C element picker mode), hovering highlights elements with a live
    /// inspector tooltip and clicking locks selection without triggering underlying app button clicks.
    /// </summary>
    public bool IsPickerActive
    {
        get => _isPickerActive;
        set
        {
            if (_isPickerActive != value)
            {
                _isPickerActive = value;
                Changed?.Invoke();
            }
        }
    }

    // Crisp Chrome F12 overlay colors (4-layer translucent bands + crisp strokes + floating inspect tooltip)
    private static readonly uint MarginFill = new ColorRgba(246, 178, 107, 56).Packed;
    private static readonly uint MarginStroke = new ColorRgba(246, 178, 107, 230).Packed;
    private static readonly uint BorderStroke = new ColorRgba(255, 229, 153, 235).Packed;
    private static readonly uint PaddingFill = new ColorRgba(147, 196, 125, 58).Packed;
    private static readonly uint PaddingStroke = new ColorRgba(147, 196, 125, 225).Packed;
    private static readonly uint ContentOverlay = new ColorRgba(111, 168, 220, 82).Packed;
    private static readonly uint ContentStroke = new ColorRgba(64, 150, 255, 240).Packed;
    private static readonly uint RulerGuideColor = new ColorRgba(64, 150, 255, 95).Packed;
    private static readonly uint LayoutGuideStroke = new ColorRgba(64, 150, 255, 90).Packed;
    private static readonly uint BoundaryStroke = new ColorRgba(255, 64, 129, 220).Packed;
    private static readonly uint TooltipBg = new ColorRgba(18, 22, 30, 242).Packed;
    private static readonly uint TooltipBorder = new ColorRgba(64, 150, 255, 235).Packed;
    private static readonly uint TooltipPickerBorder = new ColorRgba(54, 207, 201, 245).Packed;
    private static readonly uint TooltipText = new ColorRgba(236, 242, 252, 255).Packed;

    /// <summary>Appends F12 debug outlines and box-model overlays into <paramref name="displayList"/>.</summary>
    public void PaintOverlay(NodeArena arena, NodeId root, DisplayList displayList)
    {
        var inspectNode = !HoveredNode.IsNone ? HoveredNode : SelectedNode;
        var hasInspect = !inspectNode.IsNone && arena.IsAlive(inspectNode);
        var hasOutlines = ShowLayoutBounds || ShowRepaintBoundaries;
        if (!hasOutlines && !hasInspect)
        {
            return;
        }

        // Clip out any excluded in-app DevTools panel subtree so underlying LayoutBounds / highlights
        // never bleed visually on top of the F12 panel chrome.
        var clippedExcluded = false;
        if (!_excludedSubtreeRoot.IsNone && arena.IsAlive(_excludedSubtreeRoot))
        {
            var excludedRect = arena.GetBoxModel(_excludedSubtreeRoot).BorderBox;
            if (excludedRect.Width > 0f && excludedRect.Height > 0f)
            {
                displayList.PushClipRect(excludedRect, ClipOperation.Difference);
                clippedExcluded = true;
            }
        }

        try
        {
            if (hasOutlines)
            {
                PaintDebugOutlines(arena, root, displayList);
            }

            if (hasInspect)
            {
                var viewportRect = arena.IsAlive(root) ? arena.GetBoxModel(root).BorderBox : new LayoutRect(0f, 0f, 960f, 540f);
                PaintBoxModelHighlight(arena, inspectNode, viewportRect, displayList, IsPickerActive);
            }
        }
        finally
        {
            if (clippedExcluded)
            {
                displayList.PopClip();
            }
        }
    }

    private static void PaintBoxModelHighlight(
        NodeArena arena,
        NodeId node,
        LayoutRect viewport,
        DisplayList displayList,
        bool isPickerActive)
    {
        ref var box = ref arena.GetBoxModel(node);
        var b = box.BorderBox;
        var c = box.ContentBox;

        // 0. Chrome F12 full-viewport hairline alignment ruler guides along border edges
        if (viewport.Width > 0f && viewport.Height > 0f)
        {
            displayList.DrawRect(new LayoutRect(0f, b.Y, viewport.Width, 1f), RulerGuideColor);
            displayList.DrawRect(new LayoutRect(0f, b.Bottom, viewport.Width, 1f), RulerGuideColor);
            displayList.DrawRect(new LayoutRect(b.X, 0f, 1f, viewport.Height), RulerGuideColor);
            displayList.DrawRect(new LayoutRect(b.Right, 0f, 1f, viewport.Height), RulerGuideColor);
        }

        // 1. Margin 4-edge shaded strips + orange outline
        if (box.Margin.Horizontal > 0f || box.Margin.Vertical > 0f)
        {
            var marginRect = new LayoutRect(
                b.X - box.Margin.Left,
                b.Y - box.Margin.Top,
                b.Width + box.Margin.Horizontal,
                b.Height + box.Margin.Vertical);
            PaintRectRing(displayList, marginRect, b, MarginFill);
            displayList.DrawBorderRRect(marginRect, 2f, 1.5f, MarginStroke);
        }

        // 2. Border box outline (yellow)
        displayList.DrawBorderRRect(b, 2f, 1.5f, BorderStroke);

        // 3. Padding 4-edge shaded strips + green outline
        if (box.Padding.Horizontal > 0f || box.Padding.Vertical > 0f)
        {
            var paddingRect = new LayoutRect(
                b.X + box.Border.Left,
                b.Y + box.Border.Top,
                MathF.Max(0f, b.Width - box.Border.Horizontal),
                MathF.Max(0f, b.Height - box.Border.Vertical));
            PaintRectRing(displayList, paddingRect, c, PaddingFill);
            displayList.DrawBorderRRect(paddingRect, 2f, 1.5f, PaddingStroke);
        }

        // 4. Content box translucent blue fill + crisp outline
        displayList.DrawRect(c, ContentOverlay);
        displayList.DrawBorderRRect(c, 1f, 1.5f, ContentStroke);

        // 5. Chrome F12 floating dark annotation tooltip (<tag>.class | WxH | Bg)
        var tag = arena.GetTag(node).ToString().ToLowerInvariant();
        var atoms = arena.GetClassAtoms(node);
        var clsSuffix = string.Empty;
        foreach (var atom in atoms)
        {
            var name = CssAtomRegistry.GetName(atom);
            if (!string.IsNullOrEmpty(name))
            {
                clsSuffix = "." + name;
                break;
            }
        }
        var prefix = isPickerActive ? "PICK " : string.Empty;
        var visual = arena.GetVisualStyle(node);
        var bgHex = FormatRgba(visual.BackgroundRgba);
        var tip = FormattableString.Invariant($"{prefix}{tag}{clsSuffix}  {b.Width:F0}x{b.Height:F0}  {bgHex}");
        var tipW = Math.Clamp(tip.Length * 6.8f + 16f, 110f, 320f);
        const float tipH = 22f;
        var tipX = Math.Clamp(b.X, 4f, MathF.Max(4f, viewport.Width - tipW - 4f));
        var tipY = b.Y >= tipH + 6f ? b.Y - tipH - 4f : MathF.Min(viewport.Height - tipH - 4f, b.Bottom + 4f);
        if (tipY < 4f) tipY = 4f;
        var tipRect = new LayoutRect(tipX, tipY, tipW, tipH);
        displayList.DrawRRect(tipRect, 4f, TooltipBg);
        displayList.DrawBorderRRect(tipRect, 4f, 1.25f, isPickerActive ? TooltipPickerBorder : TooltipBorder);
        displayList.DrawText(new LayoutRect(tipX + 7f, tipY + 4f, tipW - 14f, tipH - 6f), tip, 11f, TooltipText);
    }

    private static void PaintRectRing(DisplayList displayList, LayoutRect outer, LayoutRect inner, uint fillRgba)
    {
        var topH = MathF.Max(0f, inner.Y - outer.Y);
        var botH = MathF.Max(0f, outer.Bottom - inner.Bottom);
        var leftW = MathF.Max(0f, inner.X - outer.X);
        var rightW = MathF.Max(0f, outer.Right - inner.Right);
        if (topH > 0f) displayList.DrawRect(new LayoutRect(outer.X, outer.Y, outer.Width, topH), fillRgba);
        if (botH > 0f) displayList.DrawRect(new LayoutRect(outer.X, inner.Bottom, outer.Width, botH), fillRgba);
        if (leftW > 0f && inner.Height > 0f) displayList.DrawRect(new LayoutRect(outer.X, inner.Y, leftW, inner.Height), fillRgba);
        if (rightW > 0f && inner.Height > 0f) displayList.DrawRect(new LayoutRect(inner.Right, inner.Y, rightW, inner.Height), fillRgba);
    }

    private static string FormatCssLength(CssLength length) => length.Unit switch
    {
        CssLengthUnit.Auto => "auto",
        CssLengthUnit.Px => FormattableString.Invariant($"{length.PxValue:0.##}px"),
        CssLengthUnit.Percent => FormattableString.Invariant($"{length.PercentValue:0.##}%"),
        CssLengthUnit.Em => FormattableString.Invariant($"{length.EmValue:0.##}em"),
        CssLengthUnit.Rem => FormattableString.Invariant($"{length.RemValue:0.##}rem"),
        _ => length.ToString()
    };

    private static string FormatJustifyContent(byte value) => value switch
    {
        1 => "center",
        2 => "flex-end",
        3 => "space-between",
        4 => "space-around",
        _ => "flex-start"
    };

    private static string FormatAlignItems(byte value) => value switch
    {
        1 => "flex-start",
        2 => "center",
        3 => "flex-end",
        _ => "stretch"
    };

    private static string FormatRgba(uint packed)
    {
        var a = (byte)(packed >> 24);
        var r = (byte)(packed >> 16);
        var g = (byte)(packed >> 8);
        var b = (byte)packed;
        return new ColorRgba(r, g, b, a).ToHex();
    }

    private void PaintDebugOutlines(NodeArena arena, NodeId node, DisplayList displayList)
    {
        if (!arena.IsAlive(node)) return;
        if (!_excludedSubtreeRoot.IsNone && node == _excludedSubtreeRoot) return;

        var box = arena.GetBoxModel(node);
        var boundaries = arena.GetBoundaries(node);

        if (ShowRepaintBoundaries && (boundaries & NodeBoundaryFlags.RepaintBoundary) != 0)
        {
            displayList.DrawBorderRRect(box.BorderBox, 0f, 2f, BoundaryStroke);
        }
        else if (ShowLayoutBounds)
        {
            displayList.DrawBorderRRect(box.BorderBox, 0f, 1f, LayoutGuideStroke);
        }

        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            PaintDebugOutlines(arena, child, displayList);
            child = arena.GetTopology(child).NextSibling;
        }
    }
}

/// <summary>
/// Runtime F12 DevTools Agent inspecting Element Tree, Layout BoxModel, Design Tokens, Frame Profiler,
/// Memory/GPU telemetry trend, and interactive remote/in-app inspection commands.
/// </summary>
public sealed class DevToolsAgent
{
    private static readonly TimeSpan DefaultCrossThreadTimeout = TimeSpan.FromSeconds(5);

    private readonly NodeArena _arena;
    private readonly RenderFramePipeline _pipeline;
    private readonly IRenderBackend _backend;
    private readonly ReactiveScheduler _reactive;
    private readonly StyleSheetCache _styleCache;
    private readonly Func<ResolvedTheme> _themeAccessor;
    private readonly TimeProvider _clock;
    private bool _overlayChangedHooked;
    private NodeId _excludedSubtreeRoot = NodeId.None;

    /// <summary>Live overlay renderer drawing selected/hovered box models and layout/repaint boundaries.</summary>
    public DevToolsOverlayRenderer Overlay { get; } = new();

    /// <summary>Fixed-size zero-allocation ring buffer of recent memory, GC, arena, and GPU texture samples.</summary>
    public MemoryTrendRingBuffer MemoryTrend { get; }

    /// <summary>Most recently attached inspection root node.</summary>
    public NodeId InspectedRoot { get; private set; } = NodeId.None;

    /// <summary>Underlying <see cref="NodeArena"/> inspected by this agent.</summary>
    public NodeArena Arena => _arena;

    /// <summary>Underlying <see cref="RenderFramePipeline"/> providing frame metrics and repaint triggers.</summary>
    public RenderFramePipeline Pipeline => _pipeline;

    /// <summary>Underlying <see cref="ReactiveScheduler"/> owning UI-thread marshalling.</summary>
    public ReactiveScheduler Reactive => _reactive;

    /// <summary>Optional subtree root (e.g. an in-app DevTools panel) excluded from Elements snapshots and debug outlines.</summary>
    public NodeId ExcludedSubtreeRoot
    {
        get => _excludedSubtreeRoot;
        set
        {
            _excludedSubtreeRoot = value;
            Overlay.ExcludedSubtreeRoot = value;
        }
    }

    /// <summary>
    /// Optional host callback invoked on the UI thread when an <c>updateTheme</c> command requests a preset,
    /// primary color, or motion change.
    /// </summary>
    public Action<DevToolsThemeUpdateRequest>? OnThemeUpdateRequested { get; set; }

    /// <summary>
    /// Optional thread-safe callback invoked after queueing UI-thread work via <see cref="ReactiveScheduler.PostToFrame"/>
    /// to wake an idle platform message loop (e.g. <c>window.PostWakeUp</c>).
    /// </summary>
    public Action? OnWakeRequested { get; set; }

    /// <summary>Optional notification raised on the UI thread whenever a DevTools command finishes executing.</summary>
    public Action<DevToolsCommandDto, DevToolsCommandResultDto>? OnCommandExecuted { get; set; }

    /// <summary>Creates a DevTools agent bound to the live runtime subsystems using the system clock.</summary>
    public DevToolsAgent(
        NodeArena arena,
        RenderFramePipeline pipeline,
        IRenderBackend backend,
        ReactiveScheduler reactive,
        StyleSheetCache styleCache,
        Func<ResolvedTheme> themeAccessor)
        : this(arena, pipeline, backend, reactive, styleCache, themeAccessor, clock: null, memoryTrendCapacity: 120)
    {
    }

    /// <summary>Creates a DevTools agent with an optional controllable <see cref="TimeProvider"/> and trend buffer capacity.</summary>
    public DevToolsAgent(
        NodeArena arena,
        RenderFramePipeline pipeline,
        IRenderBackend backend,
        ReactiveScheduler reactive,
        StyleSheetCache styleCache,
        Func<ResolvedTheme> themeAccessor,
        TimeProvider? clock,
        int memoryTrendCapacity = 120)
    {
        _arena = arena ?? throw new ArgumentNullException(nameof(arena));
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _reactive = reactive ?? throw new ArgumentNullException(nameof(reactive));
        _styleCache = styleCache ?? throw new ArgumentNullException(nameof(styleCache));
        _themeAccessor = themeAccessor ?? throw new ArgumentNullException(nameof(themeAccessor));
        _clock = clock ?? TimeProvider.System;
        MemoryTrend = new MemoryTrendRingBuffer(memoryTrendCapacity);
    }

    /// <summary>Attaches the F12 overlay renderer to <see cref="RenderFramePipeline.OverlayPaintHook"/>.</summary>
    public void AttachOverlay(NodeId root)
    {
        InspectedRoot = root;
        if (!_overlayChangedHooked)
        {
            Overlay.Changed += _pipeline.RequestFrame;
            _overlayChangedHooked = true;
        }
        _pipeline.OverlayPaintHook = dl => Overlay.PaintOverlay(_arena, root, dl);
        _pipeline.RequestFrame();
    }

    /// <summary>Detaches the F12 overlay renderer from <see cref="RenderFramePipeline.OverlayPaintHook"/>.</summary>
    public void DetachOverlay()
    {
        if (_overlayChangedHooked)
        {
            Overlay.Changed -= _pipeline.RequestFrame;
            _overlayChangedHooked = false;
        }
        _pipeline.OverlayPaintHook = null;
        InspectedRoot = NodeId.None;
        _pipeline.RequestFrame();
    }

    /// <summary>Returns true if <paramref name="node"/> is equal to or nested under <see cref="ExcludedSubtreeRoot"/>.</summary>
    public bool IsNodeExcluded(NodeId node)
    {
        var excluded = _excludedSubtreeRoot;
        if (excluded.IsNone || node.IsNone || !_arena.IsAlive(node))
        {
            return false;
        }

        var cursor = node;
        while (!cursor.IsNone && _arena.IsAlive(cursor))
        {
            if (cursor == excluded)
            {
                return true;
            }
            cursor = _arena.GetTopology(cursor).Parent;
        }
        return false;
    }

    /// <summary>Performs stacking-aware hit-testing at logical coordinates and selects the hit node in <see cref="Overlay"/>.</summary>
    public NodeId PickElementAt(NodeId root, float x, float y)
    {
        var hit = LayoutStacking.HitTest(_arena, root, x, y);
        if (!hit.IsNone && IsNodeExcluded(hit))
        {
            return Overlay.SelectedNode;
        }
        Overlay.SelectedNode = hit;
        return hit;
    }

    /// <summary>
    /// Captures a single memory/GC/arena/GPU sample and pushes it into <see cref="MemoryTrend"/> with zero heap allocation.
    /// </summary>
    public MemorySample RecordMemorySample()
    {
        var gpu = _backend.GetCacheStats();
        var sample = new MemorySample(
            TimestampUtc: _clock.GetUtcNow(),
            ManagedHeapBytes: GC.GetTotalMemory(forceFullCollection: false),
            Gen0Collections: GC.CollectionCount(0),
            Gen1Collections: GC.CollectionCount(1),
            Gen2Collections: GC.CollectionCount(2),
            ArenaActiveNodes: _arena.ActiveCount,
            GpuTextureMemoryBytes: gpu.TextureCacheBytes,
            EstimatedGpuMemoryBytes: gpu.EstimatedGpuMemoryBytes);
        MemoryTrend.Push(in sample);
        return sample;
    }

    /// <summary>Captures a full DevTools snapshot including element tree, active theme tokens, frame profiler, and memory trend.</summary>
    public DevToolsFullSnapshotDto CaptureFullSnapshot(NodeId root)
    {
        var nowUtc = _clock.GetUtcNow();
        var rootDto = _arena.IsAlive(root) && !IsNodeExcluded(root) ? SnapshotNode(root) : null;
        var theme = _themeAccessor();
        var themeDto = new ThemeTokenSnapshotDto(
            ThemeHash: theme.ThemeHash,
            Algorithms: theme.AlgorithmNames.ToArray(),
            IsDark: theme.Alias.Map.IsDark,
            IsCompact: theme.Alias.Map.IsCompact,
            ColorPrimary: theme.Alias.ColorPrimary.ToHex(),
            ColorBgContainer: theme.Alias.ColorBgContainer.ToHex(),
            ColorBgLayout: theme.Alias.ColorBgLayout.ToHex(),
            ColorText: theme.Alias.ColorText.ToHex(),
            ColorBorder: theme.Alias.ColorBorder.ToHex(),
            BorderRadius: theme.Alias.BorderRadius,
            ControlHeight: theme.Alias.ControlHeight,
            PaddingMD: theme.Alias.PaddingMD,
            Motion: theme.Alias.Map.Seed.Motion);

        var gpu = _backend.GetCacheStats();
        var heapBytes = GC.GetTotalMemory(forceFullCollection: false);
        var gen0 = GC.CollectionCount(0);
        var gen1 = GC.CollectionCount(1);
        var gen2 = GC.CollectionCount(2);
        var activeNodes = _arena.ActiveCount;

        var sample = new MemorySample(
            TimestampUtc: nowUtc,
            ManagedHeapBytes: heapBytes,
            Gen0Collections: gen0,
            Gen1Collections: gen1,
            Gen2Collections: gen2,
            ArenaActiveNodes: activeNodes,
            GpuTextureMemoryBytes: gpu.TextureCacheBytes,
            EstimatedGpuMemoryBytes: gpu.EstimatedGpuMemoryBytes);
        MemoryTrend.Push(in sample);

        var gcMemInfo = GC.GetGCMemoryInfo();
        var memLoadPct = gcMemInfo.HighMemoryLoadThresholdBytes > 0
            ? (int)Math.Clamp(gcMemInfo.MemoryLoadBytes * 100L / gcMemInfo.HighMemoryLoadThresholdBytes, 0L, 100L)
            : 0;

        var memoryDto = new MemoryTelemetryDto(
            ManagedHeapBytes: heapBytes,
            Gen0Collections: gen0,
            Gen1Collections: gen1,
            Gen2Collections: gen2,
            TotalAllocatedBytes: GC.GetTotalAllocatedBytes(precise: false),
            ArenaActiveNodes: activeNodes,
            ArenaCapacity: _arena.Capacity,
            ArenaFreeSlots: _arena.FreeSlotCount,
            CachedStyleSheets: _styleCache.CachedSheetCount,
            StyleCacheHits: _styleCache.CacheHits,
            StyleCacheMisses: _styleCache.CacheMisses,
            ActiveReactiveEffects: _reactive.ActiveEffectsCount,
            TotalReactiveNotifications: _reactive.TotalNotifications,
            GpuBackendName: gpu.BackendName,
            GpuCachedDisplayLists: gpu.CachedDisplayLists,
            GpuCachedParagraphs: gpu.CachedParagraphs,
            EstimatedGpuMemoryBytes: gpu.EstimatedGpuMemoryBytes,
            RepaintBoundaryCount: _pipeline.RepaintBoundaryCount,
            RepaintBoundaryCacheHits: _pipeline.RepaintBoundaryCacheHits,
            RepaintBoundaryCacheMisses: _pipeline.RepaintBoundaryCacheMisses,
            RepaintBoundaryHitRate: _pipeline.RepaintBoundaryHitRate,
            GpuDisplayListCacheHits: gpu.DisplayListCacheHits,
            GpuDisplayListCacheMisses: gpu.DisplayListCacheMisses,
            GpuCachedTextures: gpu.CachedTextures,
            GpuTextureMemoryBytes: gpu.TextureCacheBytes,
            GpuTextureCacheMaxBytes: gpu.TextureCacheMaxBytes,
            GpuTextureCacheHits: gpu.TextureCacheHits,
            GpuTextureCacheMisses: gpu.TextureCacheMisses,
            GpuTextureCacheEvictions: gpu.TextureCacheEvictions,
            ProcessWorkingSetBytes: Environment.WorkingSet,
            GcMemoryLoadPercent: memLoadPct);

        var rawFrames = _pipeline.MetricsHistory.Snapshot();
        var frameDtos = new FrameTelemetryDto[rawFrames.Length];
        for (var i = 0; i < rawFrames.Length; i++)
        {
            var f = rawFrames[i];
            frameDtos[i] = new FrameTelemetryDto(
                f.FrameNumber, f.TotalFrameMs, f.InputMs, f.ReactiveFlushMs, f.StyleMs, f.LayoutMs,
                f.PaintRecordMs, f.GpuSubmitMs, f.ActiveNodes, f.NodesLaidOut, f.DrawCommands, f.ManagedAllocatedBytesDelta);
        }

        var rootBox = _arena.IsAlive(root) ? _arena.GetBoxModel(root).BorderBox : default;
        return new DevToolsFullSnapshotDto(
            CapturedAtUtc: nowUtc,
            AverageFps: _pipeline.MetricsHistory.AverageFps(),
            RootElement: rootDto,
            Theme: themeDto,
            Memory: memoryDto,
            RecentFrames: frameDtos,
            MemoryTrend: MemoryTrend.SnapshotDtos(),
            SelectedNodeId: Overlay.SelectedNode.RawValue,
            ShowLayoutBounds: Overlay.ShowLayoutBounds,
            ShowRepaintBoundaries: Overlay.ShowRepaintBoundaries,
            PickerMode: Overlay.IsPickerActive,
            HoveredNodeId: Overlay.HoveredNode.RawValue,
            ViewportWidth: rootBox.Width,
            ViewportHeight: rootBox.Height);
    }

    /// <summary>Captures a full snapshot serialized through the zero-reflection source-generated JSON context.</summary>
    public string CaptureSnapshotJson(NodeId root)
        => JsonSerializer.Serialize(CaptureFullSnapshot(root), DevToolsJsonContext.Default.DevToolsFullSnapshotDto);

    /// <summary>
    /// Captures a snapshot safely from any thread. Always marshals off-thread calls onto the UI thread via
    /// <see cref="ReactiveScheduler.PostToFrame"/> so arena, style cache, and theme reads never race with UI mutations.
    /// </summary>
    public async Task<DevToolsFullSnapshotDto> CaptureFullSnapshotAsync(NodeId root, CancellationToken cancellationToken = default)
    {
        if (_reactive.CheckAccess())
        {
            return CaptureFullSnapshot(root);
        }

        var tcs = new TaskCompletionSource<DevToolsFullSnapshotDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        _reactive.PostToFrame(() =>
        {
            try
            {
                tcs.TrySetResult(CaptureFullSnapshot(root));
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        _pipeline.RequestFrame();
        OnWakeRequested?.Invoke();
        return await tcs.Task.WaitAsync(cancellationToken);
    }

    /// <summary>
    /// Executes an interactive DevTools command synchronously on the UI thread, or marshals it via
    /// <see cref="ReactiveScheduler.PostToFrame"/> when called from a background thread.
    /// </summary>
    public DevToolsCommandResultDto ExecuteCommand(DevToolsCommandDto command, NodeId root = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var effectiveRoot = !root.IsNone ? root : InspectedRoot;
        if (_reactive.CheckAccess())
        {
            return ExecuteCommandOnUiThread(command, effectiveRoot);
        }

        using var cts = new CancellationTokenSource(DefaultCrossThreadTimeout);
        return ExecuteCommandAsync(command, effectiveRoot, cts.Token).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Executes an interactive DevTools command, marshalling cleanly onto the UI thread via
    /// <see cref="ReactiveScheduler.PostToFrame"/> and waking the platform event loop when called off-thread.
    /// </summary>
    public async Task<DevToolsCommandResultDto> ExecuteCommandAsync(
        DevToolsCommandDto command,
        NodeId root = default,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var effectiveRoot = !root.IsNone ? root : InspectedRoot;

        if (_reactive.CheckAccess())
        {
            return ExecuteCommandOnUiThread(command, effectiveRoot);
        }

        var tcs = new TaskCompletionSource<DevToolsCommandResultDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        _reactive.PostToFrame(() =>
        {
            try
            {
                tcs.TrySetResult(ExecuteCommandOnUiThread(command, effectiveRoot));
            }
            catch (Exception ex)
            {
                tcs.TrySetResult(new DevToolsCommandResultDto(
                    Success: false,
                    Command: command.Command ?? string.Empty,
                    Message: ex.Message,
                    RequestId: command.RequestId,
                    SelectedNodeId: Overlay.SelectedNode.RawValue));
            }
        });

        _pipeline.RequestFrame();
        OnWakeRequested?.Invoke();

        return await tcs.Task.WaitAsync(cancellationToken);
    }

    private DevToolsCommandResultDto ExecuteCommandOnUiThread(DevToolsCommandDto command, NodeId root)
    {
        var rawCmd = (command.Command ?? string.Empty).Trim();
        DevToolsCommandResultDto result;

        if (rawCmd.Equals("selectNode", StringComparison.OrdinalIgnoreCase))
        {
            result = HandleSelectNode(command);
        }
        else if (rawCmd.Equals("hoverNode", StringComparison.OrdinalIgnoreCase))
        {
            result = HandleHoverNode(command);
        }
        else if (rawCmd.Equals("hoverAt", StringComparison.OrdinalIgnoreCase))
        {
            result = HandleHoverAt(command, root);
        }
        else if (rawCmd.Equals("pickAt", StringComparison.OrdinalIgnoreCase))
        {
            result = HandlePickAt(command, root);
        }
        else if (rawCmd.Equals("setPickerMode", StringComparison.OrdinalIgnoreCase))
        {
            result = HandleSetPickerMode(command);
        }
        else if (rawCmd.Equals("setInlineStyle", StringComparison.OrdinalIgnoreCase))
        {
            result = HandleSetInlineStyle(command);
        }
        else if (rawCmd.Equals("removeInlineProperty", StringComparison.OrdinalIgnoreCase))
        {
            result = HandleRemoveInlineProperty(command);
        }
        else if (rawCmd.Equals("clearInlineStyle", StringComparison.OrdinalIgnoreCase))
        {
            result = HandleClearInlineStyle(command);
        }
        else if (rawCmd.Equals("toggleState", StringComparison.OrdinalIgnoreCase))
        {
            result = HandleToggleState(command);
        }
        else if (rawCmd.Equals("toggleClass", StringComparison.OrdinalIgnoreCase))
        {
            result = HandleToggleClass(command);
        }
        else if (rawCmd.Equals("setText", StringComparison.OrdinalIgnoreCase))
        {
            result = HandleSetText(command);
        }
        else if (rawCmd.Equals("forceGc", StringComparison.OrdinalIgnoreCase))
        {
            result = HandleForceGc(command);
        }
        else if (rawCmd.Equals("updateTheme", StringComparison.OrdinalIgnoreCase))
        {
            result = HandleUpdateTheme(command);
        }
        else if (rawCmd.Equals("setOverlayFlags", StringComparison.OrdinalIgnoreCase))
        {
            result = HandleSetOverlayFlags(command);
        }
        else if (rawCmd.Equals("getSnapshot", StringComparison.OrdinalIgnoreCase))
        {
            result = new DevToolsCommandResultDto(
                Success: true,
                Command: rawCmd,
                Message: "Snapshot captured.",
                RequestId: command.RequestId,
                SelectedNodeId: Overlay.SelectedNode.RawValue);
        }
        else
        {
            result = new DevToolsCommandResultDto(
                Success: false,
                Command: rawCmd,
                Message: $"Unknown DevTools command '{rawCmd}'.",
                RequestId: command.RequestId,
                SelectedNodeId: Overlay.SelectedNode.RawValue);
        }

        OnCommandExecuted?.Invoke(command, result);
        return result;
    }

    private DevToolsCommandResultDto HandleSelectNode(DevToolsCommandDto command)
    {
        if (!command.NodeId.HasValue || command.NodeId.Value == 0u)
        {
            Overlay.SelectedNode = NodeId.None;
            Overlay.HoveredNode = NodeId.None;
            return new DevToolsCommandResultDto(
                Success: true,
                Command: "selectNode",
                Message: "Selection cleared.",
                RequestId: command.RequestId,
                SelectedNodeId: 0u);
        }

        var target = new NodeId(command.NodeId.Value);
        if (!_arena.IsAlive(target))
        {
            return new DevToolsCommandResultDto(
                Success: false,
                Command: "selectNode",
                Message: $"Node {command.NodeId.Value} is not alive.",
                RequestId: command.RequestId,
                SelectedNodeId: Overlay.SelectedNode.RawValue);
        }

        if (IsNodeExcluded(target))
        {
            return new DevToolsCommandResultDto(
                Success: false,
                Command: "selectNode",
                Message: $"Node {command.NodeId.Value} belongs to an excluded DevTools subtree.",
                RequestId: command.RequestId,
                SelectedNodeId: Overlay.SelectedNode.RawValue);
        }

        Overlay.HoveredNode = NodeId.None;
        Overlay.SelectedNode = target;
        _pipeline.RequestFrame();
        return new DevToolsCommandResultDto(
            Success: true,
            Command: "selectNode",
            Message: $"Selected {target}.",
            RequestId: command.RequestId,
            SelectedNodeId: target.RawValue);
    }

    private DevToolsCommandResultDto HandlePickAt(DevToolsCommandDto command, NodeId root)
    {
        if (!command.X.HasValue || !command.Y.HasValue || !float.IsFinite(command.X.Value) || !float.IsFinite(command.Y.Value))
        {
            return new DevToolsCommandResultDto(
                Success: false,
                Command: "pickAt",
                Message: "pickAt requires finite x and y coordinates.",
                RequestId: command.RequestId,
                SelectedNodeId: Overlay.SelectedNode.RawValue);
        }

        if (root.IsNone || !_arena.IsAlive(root))
        {
            return new DevToolsCommandResultDto(
                Success: false,
                Command: "pickAt",
                Message: "No alive root node available for hit-testing.",
                RequestId: command.RequestId,
                SelectedNodeId: Overlay.SelectedNode.RawValue);
        }

        var rawHit = LayoutStacking.HitTest(_arena, root, command.X.Value, command.Y.Value);
        if (!rawHit.IsNone && IsNodeExcluded(rawHit))
        {
            return new DevToolsCommandResultDto(
                Success: false,
                Command: "pickAt",
                Message: $"Point ({command.X.Value:F1}, {command.Y.Value:F1}) hit an excluded DevTools overlay node; selection unchanged.",
                RequestId: command.RequestId,
                SelectedNodeId: Overlay.SelectedNode.RawValue);
        }

        Overlay.HoveredNode = NodeId.None;
        Overlay.SelectedNode = rawHit;
        _pipeline.RequestFrame();
        return new DevToolsCommandResultDto(
            Success: true,
            Command: "pickAt",
            Message: rawHit.IsNone
                ? $"No element hit at ({command.X.Value:F1}, {command.Y.Value:F1})."
                : $"Picked {rawHit} at ({command.X.Value:F1}, {command.Y.Value:F1}).",
            RequestId: command.RequestId,
            SelectedNodeId: rawHit.RawValue);
    }

    private DevToolsCommandResultDto HandleSetInlineStyle(DevToolsCommandDto command)
    {
        if (!command.NodeId.HasValue || command.NodeId.Value == 0u)
        {
            return new DevToolsCommandResultDto(
                Success: false,
                Command: "setInlineStyle",
                Message: "setInlineStyle requires a valid nodeId.",
                RequestId: command.RequestId,
                SelectedNodeId: Overlay.SelectedNode.RawValue);
        }

        var target = new NodeId(command.NodeId.Value);
        if (!_arena.IsAlive(target))
        {
            return new DevToolsCommandResultDto(
                Success: false,
                Command: "setInlineStyle",
                Message: $"Node {command.NodeId.Value} is not alive.",
                RequestId: command.RequestId,
                SelectedNodeId: Overlay.SelectedNode.RawValue);
        }

        if (IsNodeExcluded(target))
        {
            return new DevToolsCommandResultDto(
                Success: false,
                Command: "setInlineStyle",
                Message: $"Node {command.NodeId.Value} belongs to an excluded DevTools subtree.",
                RequestId: command.RequestId,
                SelectedNodeId: Overlay.SelectedNode.RawValue);
        }

        var prop = (command.Property ?? string.Empty).Trim();
        var rawValue = (command.Value ?? string.Empty).Trim();
        if (prop.Length == 0)
        {
            return new DevToolsCommandResultDto(
                Success: false,
                Command: "setInlineStyle",
                Message: "setInlineStyle requires a non-empty property name.",
                RequestId: command.RequestId,
                SelectedNodeId: Overlay.SelectedNode.RawValue);
        }

        // Fast compositor properties write directly via StyleResolver.SetInlineTransform (zero StyleSheet cache touch).
        if (prop.Equals("opacity", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryParseNumber(rawValue, allowPxSuffix: false, out var opacity))
            {
                return InvalidStyleValue(command, prop, rawValue);
            }
            var clamped = Math.Clamp(opacity, 0f, 1f);
            var visual = _arena.GetVisualStyle(target);
            StyleResolver.SetInlineTransform(_arena, target, visual.TranslateX, visual.TranslateY, clamped);
            _pipeline.RequestFrame();
            return StyleApplied(command, target, prop, clamped.ToString("0.###", CultureInfo.InvariantCulture));
        }

        if (prop.Equals("translateX", StringComparison.OrdinalIgnoreCase)
            || prop.Equals("translate-x", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryParseNumber(rawValue, allowPxSuffix: true, out var tx))
            {
                return InvalidStyleValue(command, prop, rawValue);
            }
            var visual = _arena.GetVisualStyle(target);
            StyleResolver.SetInlineTransform(_arena, target, tx, visual.TranslateY, visual.Opacity);
            _pipeline.RequestFrame();
            return StyleApplied(command, target, prop, rawValue);
        }

        if (prop.Equals("translateY", StringComparison.OrdinalIgnoreCase)
            || prop.Equals("translate-y", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryParseNumber(rawValue, allowPxSuffix: true, out var ty))
            {
                return InvalidStyleValue(command, prop, rawValue);
            }
            var visual = _arena.GetVisualStyle(target);
            StyleResolver.SetInlineTransform(_arena, target, visual.TranslateX, ty, visual.Opacity);
            _pipeline.RequestFrame();
            return StyleApplied(command, target, prop, rawValue);
        }

        var decl = StyleResolver.GetInlineStyle(_arena, target) ?? new StyleDeclaration();

        if (prop.Equals("background", StringComparison.OrdinalIgnoreCase)
            || prop.Equals("background-color", StringComparison.OrdinalIgnoreCase)
            || prop.Equals("backgroundColor", StringComparison.OrdinalIgnoreCase))
        {
            if (!ColorRgba.TryParse(rawValue, out var color)) return InvalidStyleValue(command, prop, rawValue);
            decl.Background = color;
        }
        else if (prop.Equals("color", StringComparison.OrdinalIgnoreCase))
        {
            if (!ColorRgba.TryParse(rawValue, out var color)) return InvalidStyleValue(command, prop, rawValue);
            decl.Color = color;
        }
        else if (prop.Equals("borderColor", StringComparison.OrdinalIgnoreCase)
                 || prop.Equals("border-color", StringComparison.OrdinalIgnoreCase))
        {
            if (!ColorRgba.TryParse(rawValue, out var color)) return InvalidStyleValue(command, prop, rawValue);
            decl.BorderColor = color;
        }
        else if (prop.Equals("borderRadius", StringComparison.OrdinalIgnoreCase)
                 || prop.Equals("border-radius", StringComparison.OrdinalIgnoreCase))
        {
            if (TryParseNumber(rawValue, allowPxSuffix: true, out var px))
            {
                if (px < 0f) return InvalidStyleValue(command, prop, rawValue);
                decl.BorderRadius = px;
                decl.BorderRadiusLength = Optional<CssLength>.None;
            }
            else if (CssLength.TryParse(rawValue, out var len) && !len.IsAuto && IsNonNegativeLength(len))
            {
                decl.BorderRadiusLength = len;
                decl.BorderRadius = Optional<float>.None;
            }
            else
            {
                return InvalidStyleValue(command, prop, rawValue);
            }
        }
        else if (prop.Equals("fontSize", StringComparison.OrdinalIgnoreCase)
                 || prop.Equals("font-size", StringComparison.OrdinalIgnoreCase))
        {
            if (TryParseNumber(rawValue, allowPxSuffix: true, out var px))
            {
                if (px <= 0f) return InvalidStyleValue(command, prop, rawValue);
                decl.FontSize = px;
                decl.FontSizeLength = Optional<CssLength>.None;
            }
            else if (CssLength.TryParse(rawValue, out var len) && !len.IsAuto && IsPositiveLength(len))
            {
                decl.FontSizeLength = len;
                decl.FontSize = Optional<float>.None;
            }
            else
            {
                return InvalidStyleValue(command, prop, rawValue);
            }
        }
        else if (prop.Equals("width", StringComparison.OrdinalIgnoreCase))
        {
            if (TryParseNumber(rawValue, allowPxSuffix: true, out var px))
            {
                if (px < 0f) return InvalidStyleValue(command, prop, rawValue);
                decl.Width = px;
                decl.WidthLength = Optional<CssLength>.None;
            }
            else if (CssLength.TryParse(rawValue, out var len) && (len.IsAuto || IsNonNegativeLength(len)))
            {
                decl.WidthLength = len;
                decl.Width = Optional<float>.None;
            }
            else
            {
                return InvalidStyleValue(command, prop, rawValue);
            }
        }
        else if (prop.Equals("height", StringComparison.OrdinalIgnoreCase))
        {
            if (TryParseNumber(rawValue, allowPxSuffix: true, out var px))
            {
                if (px < 0f) return InvalidStyleValue(command, prop, rawValue);
                decl.Height = px;
                decl.HeightLength = Optional<CssLength>.None;
            }
            else if (CssLength.TryParse(rawValue, out var len) && (len.IsAuto || IsNonNegativeLength(len)))
            {
                decl.HeightLength = len;
                decl.Height = Optional<float>.None;
            }
            else
            {
                return InvalidStyleValue(command, prop, rawValue);
            }
        }
        else if (prop.Equals("padding", StringComparison.OrdinalIgnoreCase))
        {
            if (TryParseNumber(rawValue, allowPxSuffix: true, out var px))
            {
                if (px < 0f) return InvalidStyleValue(command, prop, rawValue);
                decl.Padding = EdgeInsets.All(px);
                decl.PaddingLength = Optional<CssEdgeInsets>.None;
            }
            else if (CssEdgeInsets.TryParse(rawValue, out var insets) && IsNonNegativeEdgeInsets(in insets))
            {
                decl.PaddingLength = insets;
                decl.Padding = Optional<EdgeInsets>.None;
            }
            else
            {
                return InvalidStyleValue(command, prop, rawValue);
            }
        }
        else if (prop.Equals("margin", StringComparison.OrdinalIgnoreCase))
        {
            if (TryParseNumber(rawValue, allowPxSuffix: true, out var px))
            {
                decl.Margin = EdgeInsets.All(px);
                decl.MarginLength = Optional<CssEdgeInsets>.None;
            }
            else if (CssEdgeInsets.TryParse(rawValue, out var insets))
            {
                decl.MarginLength = insets;
                decl.Margin = Optional<EdgeInsets>.None;
            }
            else
            {
                return InvalidStyleValue(command, prop, rawValue);
            }
        }
        else if (prop.Equals("borderWidth", StringComparison.OrdinalIgnoreCase)
                 || prop.Equals("border-width", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryParseNumber(rawValue, allowPxSuffix: true, out var px) || px < 0f)
                return InvalidStyleValue(command, prop, rawValue);
            decl.Border = EdgeInsets.All(px);
            decl.BorderLength = Optional<CssEdgeInsets>.None;
        }
        else if (prop.Equals("gap", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryParseNumber(rawValue, allowPxSuffix: true, out var px) || px < 0f)
                return InvalidStyleValue(command, prop, rawValue);
            decl.Gap = px;
            decl.GapLength = Optional<CssLength>.None;
        }
        else if (prop.Equals("fontWeight", StringComparison.OrdinalIgnoreCase)
                 || prop.Equals("font-weight", StringComparison.OrdinalIgnoreCase))
        {
            if (rawValue.Equals("bold", StringComparison.OrdinalIgnoreCase))
                decl.FontWeight = 700;
            else if (rawValue.Equals("normal", StringComparison.OrdinalIgnoreCase))
                decl.FontWeight = 400;
            else if (TryParseNumber(rawValue, allowPxSuffix: false, out var fw) && fw >= 100f && fw <= 900f)
                decl.FontWeight = (int)MathF.Round(fw);
            else
                return InvalidStyleValue(command, prop, rawValue);
        }
        else if (prop.Equals("flexDirection", StringComparison.OrdinalIgnoreCase)
                 || prop.Equals("flex-direction", StringComparison.OrdinalIgnoreCase))
        {
            if (rawValue.Equals("row", StringComparison.OrdinalIgnoreCase))
                decl.IsFlexRow = true;
            else if (rawValue.Equals("column", StringComparison.OrdinalIgnoreCase))
                decl.IsFlexRow = false;
            else
                return InvalidStyleValue(command, prop, rawValue);
        }
        else if (prop.Equals("justifyContent", StringComparison.OrdinalIgnoreCase)
                 || prop.Equals("justify-content", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryParseJustifyContent(rawValue, out var jc))
                return InvalidStyleValue(command, prop, rawValue);
            decl.JustifyContent = (byte)jc;
        }
        else if (prop.Equals("alignItems", StringComparison.OrdinalIgnoreCase)
                 || prop.Equals("align-items", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryParseAlignItems(rawValue, out var ai))
                return InvalidStyleValue(command, prop, rawValue);
            decl.AlignItems = (byte)ai;
        }
        else if (prop.Equals("scale", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryParseNumber(rawValue, allowPxSuffix: false, out var sc) || sc <= 0f || sc > 5f)
                return InvalidStyleValue(command, prop, rawValue);
            decl.ScaleX = sc;
            decl.ScaleY = sc;
        }
        else if (prop.Equals("scaleX", StringComparison.OrdinalIgnoreCase) || prop.Equals("scale-x", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryParseNumber(rawValue, allowPxSuffix: false, out var sc) || sc <= 0f || sc > 5f)
                return InvalidStyleValue(command, prop, rawValue);
            decl.ScaleX = sc;
        }
        else if (prop.Equals("scaleY", StringComparison.OrdinalIgnoreCase) || prop.Equals("scale-y", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryParseNumber(rawValue, allowPxSuffix: false, out var sc) || sc <= 0f || sc > 5f)
                return InvalidStyleValue(command, prop, rawValue);
            decl.ScaleY = sc;
        }
        else if (prop.Equals("rotate", StringComparison.OrdinalIgnoreCase) || prop.Equals("rotation", StringComparison.OrdinalIgnoreCase))
        {
            var degSpan = rawValue.AsSpan().Trim();
            if (degSpan.EndsWith("deg", StringComparison.OrdinalIgnoreCase)) degSpan = degSpan[..^3].Trim();
            if (!float.TryParse(degSpan, NumberStyles.Float, CultureInfo.InvariantCulture, out var deg) || !float.IsFinite(deg))
                return InvalidStyleValue(command, prop, rawValue);
            decl.RotationDeg = deg;
        }
        else if (prop.Equals("paddingTop", StringComparison.OrdinalIgnoreCase) || prop.Equals("padding-top", StringComparison.OrdinalIgnoreCase)
                 || prop.Equals("paddingRight", StringComparison.OrdinalIgnoreCase) || prop.Equals("padding-right", StringComparison.OrdinalIgnoreCase)
                 || prop.Equals("paddingBottom", StringComparison.OrdinalIgnoreCase) || prop.Equals("padding-bottom", StringComparison.OrdinalIgnoreCase)
                 || prop.Equals("paddingLeft", StringComparison.OrdinalIgnoreCase) || prop.Equals("padding-left", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryParseNumber(rawValue, allowPxSuffix: true, out var px) || px < 0f)
                return InvalidStyleValue(command, prop, rawValue);
            var cur = decl.Padding.HasValue ? decl.Padding.Value : _arena.GetBoxModel(target).Padding;
            decl.Padding = prop.Contains("Top", StringComparison.OrdinalIgnoreCase) ? cur with { Top = px }
                : prop.Contains("Right", StringComparison.OrdinalIgnoreCase) ? cur with { Right = px }
                : prop.Contains("Bottom", StringComparison.OrdinalIgnoreCase) ? cur with { Bottom = px }
                : cur with { Left = px };
            decl.PaddingLength = Optional<CssEdgeInsets>.None;
        }
        else if (prop.Equals("marginTop", StringComparison.OrdinalIgnoreCase) || prop.Equals("margin-top", StringComparison.OrdinalIgnoreCase)
                 || prop.Equals("marginRight", StringComparison.OrdinalIgnoreCase) || prop.Equals("margin-right", StringComparison.OrdinalIgnoreCase)
                 || prop.Equals("marginBottom", StringComparison.OrdinalIgnoreCase) || prop.Equals("margin-bottom", StringComparison.OrdinalIgnoreCase)
                 || prop.Equals("marginLeft", StringComparison.OrdinalIgnoreCase) || prop.Equals("margin-left", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryParseNumber(rawValue, allowPxSuffix: true, out var px))
                return InvalidStyleValue(command, prop, rawValue);
            var cur = decl.Margin.HasValue ? decl.Margin.Value : _arena.GetBoxModel(target).Margin;
            decl.Margin = prop.Contains("Top", StringComparison.OrdinalIgnoreCase) ? cur with { Top = px }
                : prop.Contains("Right", StringComparison.OrdinalIgnoreCase) ? cur with { Right = px }
                : prop.Contains("Bottom", StringComparison.OrdinalIgnoreCase) ? cur with { Bottom = px }
                : cur with { Left = px };
            decl.MarginLength = Optional<CssEdgeInsets>.None;
        }
        else
        {
            return new DevToolsCommandResultDto(
                Success: false,
                Command: "setInlineStyle",
                Message: $"Unsupported inline style property '{prop}'.",
                RequestId: command.RequestId,
                SelectedNodeId: Overlay.SelectedNode.RawValue);
        }

        StyleResolver.SetInlineStyle(_arena, target, decl);
        _pipeline.RequestFrame();
        return StyleApplied(command, target, prop, rawValue);
    }

    private DevToolsCommandResultDto HandleHoverNode(DevToolsCommandDto command)
    {
        if (!command.NodeId.HasValue || command.NodeId.Value == 0u)
        {
            Overlay.HoveredNode = NodeId.None;
            _pipeline.RequestFrame();
            return new DevToolsCommandResultDto(true, "hoverNode", "Hover cleared.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var target = new NodeId(command.NodeId.Value);
        if (!_arena.IsAlive(target) || IsNodeExcluded(target))
        {
            Overlay.HoveredNode = NodeId.None;
            return new DevToolsCommandResultDto(false, "hoverNode", $"Node {command.NodeId.Value} unavailable.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        Overlay.HoveredNode = target;
        _pipeline.RequestFrame();
        return new DevToolsCommandResultDto(true, "hoverNode", $"Hovered {target}.", command.RequestId, Overlay.SelectedNode.RawValue);
    }

    private DevToolsCommandResultDto HandleHoverAt(DevToolsCommandDto command, NodeId root)
    {
        if (!command.X.HasValue || !command.Y.HasValue || !float.IsFinite(command.X.Value) || !float.IsFinite(command.Y.Value) || root.IsNone || !_arena.IsAlive(root))
        {
            Overlay.HoveredNode = NodeId.None;
            return new DevToolsCommandResultDto(false, "hoverAt", "Invalid hoverAt coordinates.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var hit = LayoutStacking.HitTest(_arena, root, command.X.Value, command.Y.Value);
        Overlay.HoveredNode = !hit.IsNone && !IsNodeExcluded(hit) ? hit : NodeId.None;
        _pipeline.RequestFrame();
        return new DevToolsCommandResultDto(true, "hoverAt", $"Hovered {Overlay.HoveredNode}.", command.RequestId, Overlay.SelectedNode.RawValue);
    }

    private DevToolsCommandResultDto HandleSetPickerMode(DevToolsCommandDto command)
    {
        Overlay.IsPickerActive = command.PickerMode ?? !Overlay.IsPickerActive;
        if (!Overlay.IsPickerActive)
        {
            Overlay.HoveredNode = NodeId.None;
        }
        _pipeline.RequestFrame();
        return new DevToolsCommandResultDto(
            true,
            "setPickerMode",
            Overlay.IsPickerActive ? "Element Picker active — click any element to inspect." : "Element Picker off.",
            command.RequestId,
            Overlay.SelectedNode.RawValue);
    }

    private DevToolsCommandResultDto HandleRemoveInlineProperty(DevToolsCommandDto command)
    {
        if (!TryResolveTargetNode(command, "removeInlineProperty", out var target, out var err)) return err!;
        var prop = (command.Property ?? string.Empty).Trim();
        if (prop.Length == 0)
        {
            return new DevToolsCommandResultDto(false, "removeInlineProperty", "Property is required.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        if (prop.Equals("opacity", StringComparison.OrdinalIgnoreCase)
            || prop.Equals("translateX", StringComparison.OrdinalIgnoreCase) || prop.Equals("translate-x", StringComparison.OrdinalIgnoreCase)
            || prop.Equals("translateY", StringComparison.OrdinalIgnoreCase) || prop.Equals("translate-y", StringComparison.OrdinalIgnoreCase))
        {
            var visual = _arena.GetVisualStyle(target);
            var tx = prop.StartsWith("translateX", StringComparison.OrdinalIgnoreCase) || prop.Equals("translate-x", StringComparison.OrdinalIgnoreCase) ? 0f : visual.TranslateX;
            var ty = prop.StartsWith("translateY", StringComparison.OrdinalIgnoreCase) || prop.Equals("translate-y", StringComparison.OrdinalIgnoreCase) ? 0f : visual.TranslateY;
            var op = prop.Equals("opacity", StringComparison.OrdinalIgnoreCase) ? 1f : visual.Opacity;
            StyleResolver.SetInlineTransform(_arena, target, tx, ty, op);
        }

        var decl = StyleResolver.GetInlineStyle(_arena, target);
        if (decl is not null)
        {
            if (prop.Equals("background", StringComparison.OrdinalIgnoreCase) || prop.Equals("background-color", StringComparison.OrdinalIgnoreCase) || prop.Equals("backgroundColor", StringComparison.OrdinalIgnoreCase))
                decl.Background = Optional<ColorRgba>.None;
            else if (prop.Equals("color", StringComparison.OrdinalIgnoreCase))
                decl.Color = Optional<ColorRgba>.None;
            else if (prop.Equals("borderColor", StringComparison.OrdinalIgnoreCase) || prop.Equals("border-color", StringComparison.OrdinalIgnoreCase))
                decl.BorderColor = Optional<ColorRgba>.None;
            else if (prop.Equals("borderWidth", StringComparison.OrdinalIgnoreCase) || prop.Equals("border-width", StringComparison.OrdinalIgnoreCase))
            { decl.Border = Optional<EdgeInsets>.None; decl.BorderLength = Optional<CssEdgeInsets>.None; }
            else if (prop.Equals("borderRadius", StringComparison.OrdinalIgnoreCase) || prop.Equals("border-radius", StringComparison.OrdinalIgnoreCase))
            { decl.BorderRadius = Optional<float>.None; decl.BorderRadiusLength = Optional<CssLength>.None; }
            else if (prop.Equals("fontSize", StringComparison.OrdinalIgnoreCase) || prop.Equals("font-size", StringComparison.OrdinalIgnoreCase))
            { decl.FontSize = Optional<float>.None; decl.FontSizeLength = Optional<CssLength>.None; }
            else if (prop.Equals("fontWeight", StringComparison.OrdinalIgnoreCase) || prop.Equals("font-weight", StringComparison.OrdinalIgnoreCase))
                decl.FontWeight = Optional<int>.None;
            else if (prop.Equals("width", StringComparison.OrdinalIgnoreCase))
            { decl.Width = Optional<float>.None; decl.WidthLength = Optional<CssLength>.None; }
            else if (prop.Equals("height", StringComparison.OrdinalIgnoreCase))
            { decl.Height = Optional<float>.None; decl.HeightLength = Optional<CssLength>.None; }
            else if (prop.Equals("gap", StringComparison.OrdinalIgnoreCase))
            { decl.Gap = Optional<float>.None; decl.GapLength = Optional<CssLength>.None; }
            else if (prop.Equals("flexDirection", StringComparison.OrdinalIgnoreCase) || prop.Equals("flex-direction", StringComparison.OrdinalIgnoreCase))
                decl.IsFlexRow = Optional<bool>.None;
            else if (prop.Equals("justifyContent", StringComparison.OrdinalIgnoreCase) || prop.Equals("justify-content", StringComparison.OrdinalIgnoreCase))
                decl.JustifyContent = Optional<byte>.None;
            else if (prop.Equals("alignItems", StringComparison.OrdinalIgnoreCase) || prop.Equals("align-items", StringComparison.OrdinalIgnoreCase))
                decl.AlignItems = Optional<byte>.None;
            else if (prop.StartsWith("padding", StringComparison.OrdinalIgnoreCase))
            { decl.Padding = Optional<EdgeInsets>.None; decl.PaddingLength = Optional<CssEdgeInsets>.None; }
            else if (prop.StartsWith("margin", StringComparison.OrdinalIgnoreCase))
            { decl.Margin = Optional<EdgeInsets>.None; decl.MarginLength = Optional<CssEdgeInsets>.None; }
            else if (prop.Equals("scaleX", StringComparison.OrdinalIgnoreCase) || prop.Equals("scale-x", StringComparison.OrdinalIgnoreCase))
                decl.ScaleX = Optional<float>.None;
            else if (prop.Equals("scaleY", StringComparison.OrdinalIgnoreCase) || prop.Equals("scale-y", StringComparison.OrdinalIgnoreCase))
                decl.ScaleY = Optional<float>.None;
            else if (prop.Equals("scale", StringComparison.OrdinalIgnoreCase))
            { decl.ScaleX = Optional<float>.None; decl.ScaleY = Optional<float>.None; }
            else if (prop.StartsWith("rotat", StringComparison.OrdinalIgnoreCase))
                decl.RotationDeg = Optional<float>.None;

            StyleResolver.SetInlineStyle(_arena, target, decl);
        }

        StyleResolver.ResolveNode(_arena, target);
        _arena.MarkDirty(target, DirtyFlags.Style | DirtyFlags.Layout | DirtyFlags.Paint);
        _pipeline.RequestFrame();
        return new DevToolsCommandResultDto(true, "removeInlineProperty", $"Removed {prop} from {target}.", command.RequestId, Overlay.SelectedNode.RawValue);
    }

    private DevToolsCommandResultDto HandleToggleState(DevToolsCommandDto command)
    {
        if (!TryResolveTargetNode(command, "toggleState", out var target, out var err)) return err!;
        if (!TryParseStateFlag(command.StateName, out var flag))
        {
            return new DevToolsCommandResultDto(false, "toggleState", $"Unknown state '{command.StateName}'.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var current = (_arena.GetState(target) & flag) != 0;
        var next = command.Enabled ?? !current;
        _arena.SetStateFlag(target, flag, next);
        StyleResolver.ResolveNode(_arena, target);
        _arena.MarkDirty(target, DirtyFlags.Style | DirtyFlags.Paint);
        _pipeline.RequestFrame();
        return new DevToolsCommandResultDto(true, "toggleState", $"Set :{flag} = {next} on {target}.", command.RequestId, Overlay.SelectedNode.RawValue);
    }

    private DevToolsCommandResultDto HandleToggleClass(DevToolsCommandDto command)
    {
        if (!TryResolveTargetNode(command, "toggleClass", out var target, out var err)) return err!;
        var clsName = (command.ClassName ?? string.Empty).Trim().TrimStart('.');
        if (clsName.Length == 0)
        {
            return new DevToolsCommandResultDto(false, "toggleClass", "ClassName cannot be empty.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var atom = CssAtomRegistry.Intern(clsName);
        var hasClass = _arena.GetClassAtoms(target).Contains(atom);
        var next = command.Enabled ?? !hasClass;
        _arena.ToggleClass(target, atom, next);
        StyleResolver.ResolveNode(_arena, target);
        _arena.MarkDirty(target, DirtyFlags.Style | DirtyFlags.Layout | DirtyFlags.Paint);
        _pipeline.RequestFrame();
        return new DevToolsCommandResultDto(true, "toggleClass", $"Class '.{clsName}' {(next ? "added" : "removed")} on {target}.", command.RequestId, Overlay.SelectedNode.RawValue);
    }

    private DevToolsCommandResultDto HandleSetText(DevToolsCommandDto command)
    {
        if (!TryResolveTargetNode(command, "setText", out var target, out var err)) return err!;
        var nextText = command.Text ?? string.Empty;
        _arena.SetText(target, nextText);
        _arena.MarkDirty(target, DirtyFlags.Layout | DirtyFlags.Paint);
        _pipeline.RequestFrame();
        return new DevToolsCommandResultDto(true, "setText", $"Updated text on {target}.", command.RequestId, Overlay.SelectedNode.RawValue);
    }

    private DevToolsCommandResultDto HandleForceGc(DevToolsCommandDto command)
    {
        var beforeKb = GC.GetTotalMemory(forceFullCollection: false) / 1024.0;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        var sample = RecordMemorySample();
        var afterKb = sample.ManagedHeapBytes / 1024.0;
        _pipeline.RequestFrame();
        return new DevToolsCommandResultDto(
            true,
            "forceGc",
            FormattableString.Invariant($"GC complete: {beforeKb:F1} KB -> {afterKb:F1} KB (Gen2={sample.Gen2Collections})."),
            command.RequestId,
            Overlay.SelectedNode.RawValue);
    }

    private bool TryResolveTargetNode(DevToolsCommandDto command, string cmdName, out NodeId target, out DevToolsCommandResultDto? error)
    {
        target = NodeId.None;
        error = null;
        if (!command.NodeId.HasValue || command.NodeId.Value == 0u)
        {
            error = new DevToolsCommandResultDto(false, cmdName, $"{cmdName} requires a valid nodeId.", command.RequestId, Overlay.SelectedNode.RawValue);
            return false;
        }
        target = new NodeId(command.NodeId.Value);
        if (!_arena.IsAlive(target))
        {
            error = new DevToolsCommandResultDto(false, cmdName, $"Node {command.NodeId.Value} is not alive.", command.RequestId, Overlay.SelectedNode.RawValue);
            return false;
        }
        if (IsNodeExcluded(target))
        {
            error = new DevToolsCommandResultDto(false, cmdName, $"Node {command.NodeId.Value} belongs to an excluded DevTools subtree.", command.RequestId, Overlay.SelectedNode.RawValue);
            return false;
        }
        return true;
    }

    private static bool TryParseStateFlag(string? name, out ElementStateFlags flag)
    {
        flag = ElementStateFlags.None;
        if (string.IsNullOrWhiteSpace(name)) return false;
        var norm = name.Trim().TrimStart(':').ToLowerInvariant();
        flag = norm switch
        {
            "hover" => ElementStateFlags.Hover,
            "active" => ElementStateFlags.Active,
            "focus" => ElementStateFlags.Focus,
            "focus-visible" or "focusvisible" => ElementStateFlags.FocusVisible,
            "disabled" => ElementStateFlags.Disabled,
            "checked" => ElementStateFlags.Checked,
            "selected" => ElementStateFlags.Selected,
            "loading" => ElementStateFlags.Loading,
            _ => ElementStateFlags.None
        };
        return flag != ElementStateFlags.None;
    }

    private static bool TryParseJustifyContent(string raw, out JustifyContent jc)
    {
        jc = JustifyContent.Start;
        switch (raw.Trim().ToLowerInvariant())
        {
            case "start" or "flex-start": jc = JustifyContent.Start; return true;
            case "center": jc = JustifyContent.Center; return true;
            case "end" or "flex-end": jc = JustifyContent.End; return true;
            case "space-between": jc = JustifyContent.SpaceBetween; return true;
            case "space-around": jc = JustifyContent.SpaceAround; return true;
            case "space-evenly": jc = JustifyContent.SpaceEvenly; return true;
            default: return false;
        }
    }

    private static bool TryParseAlignItems(string raw, out AlignItems ai)
    {
        ai = AlignItems.Stretch;
        switch (raw.Trim().ToLowerInvariant())
        {
            case "stretch": ai = AlignItems.Stretch; return true;
            case "start" or "flex-start": ai = AlignItems.Start; return true;
            case "center": ai = AlignItems.Center; return true;
            case "end" or "flex-end": ai = AlignItems.End; return true;
            default: return false;
        }
    }

    private DevToolsCommandResultDto HandleClearInlineStyle(DevToolsCommandDto command)
    {
        if (!command.NodeId.HasValue || command.NodeId.Value == 0u)
        {
            return new DevToolsCommandResultDto(
                Success: false,
                Command: "clearInlineStyle",
                Message: "clearInlineStyle requires a valid nodeId.",
                RequestId: command.RequestId,
                SelectedNodeId: Overlay.SelectedNode.RawValue);
        }

        var target = new NodeId(command.NodeId.Value);
        if (!_arena.IsAlive(target))
        {
            return new DevToolsCommandResultDto(
                Success: false,
                Command: "clearInlineStyle",
                Message: $"Node {command.NodeId.Value} is not alive.",
                RequestId: command.RequestId,
                SelectedNodeId: Overlay.SelectedNode.RawValue);
        }

        if (IsNodeExcluded(target))
        {
            return new DevToolsCommandResultDto(
                Success: false,
                Command: "clearInlineStyle",
                Message: $"Node {command.NodeId.Value} belongs to an excluded DevTools subtree.",
                RequestId: command.RequestId,
                SelectedNodeId: Overlay.SelectedNode.RawValue);
        }

        StyleResolver.ClearInlineStyle(_arena, target);
        _pipeline.RequestFrame();
        return new DevToolsCommandResultDto(
            Success: true,
            Command: "clearInlineStyle",
            Message: $"Cleared inline style overrides on {target}.",
            RequestId: command.RequestId,
            SelectedNodeId: Overlay.SelectedNode.RawValue);
    }

    private DevToolsCommandResultDto HandleUpdateTheme(DevToolsCommandDto command)
    {
        string? normalizedPreset = null;
        if (!string.IsNullOrWhiteSpace(command.Preset))
        {
            var rawPreset = command.Preset.Trim();
            if (rawPreset.Equals("light", StringComparison.OrdinalIgnoreCase)
                || rawPreset.Equals("default", StringComparison.OrdinalIgnoreCase))
            {
                normalizedPreset = "light";
            }
            else if (rawPreset.Equals("dark", StringComparison.OrdinalIgnoreCase))
            {
                normalizedPreset = "dark";
            }
            else if (rawPreset.Equals("compact", StringComparison.OrdinalIgnoreCase)
                     || rawPreset.Equals("dark+compact", StringComparison.OrdinalIgnoreCase)
                     || rawPreset.Equals("dark-compact", StringComparison.OrdinalIgnoreCase))
            {
                normalizedPreset = "compact";
            }
            else
            {
                return new DevToolsCommandResultDto(
                    Success: false,
                    Command: "updateTheme",
                    Message: $"Unknown theme preset '{rawPreset}'. Expected light, dark, or compact.",
                    RequestId: command.RequestId,
                    SelectedNodeId: Overlay.SelectedNode.RawValue);
            }
        }

        string? normalizedPrimary = null;
        if (!string.IsNullOrWhiteSpace(command.PrimaryHex))
        {
            if (!ColorRgba.TryParse(command.PrimaryHex.Trim(), out var parsedPrimary))
            {
                return new DevToolsCommandResultDto(
                    Success: false,
                    Command: "updateTheme",
                    Message: $"Invalid primaryHex color '{command.PrimaryHex}'.",
                    RequestId: command.RequestId,
                    SelectedNodeId: Overlay.SelectedNode.RawValue);
            }
            normalizedPrimary = parsedPrimary.ToHex();
        }

        var handler = OnThemeUpdateRequested;
        if (handler is null)
        {
            return new DevToolsCommandResultDto(
                Success: false,
                Command: "updateTheme",
                Message: "Host did not register OnThemeUpdateRequested.",
                RequestId: command.RequestId,
                SelectedNodeId: Overlay.SelectedNode.RawValue);
        }

        handler(new DevToolsThemeUpdateRequest(normalizedPreset, normalizedPrimary, command.Motion));
        _pipeline.RequestFrame();
        return new DevToolsCommandResultDto(
            Success: true,
            Command: "updateTheme",
            Message: $"Theme updated (preset={normalizedPreset ?? "keep"}, primary={normalizedPrimary ?? "keep"}, motion={(command.Motion.HasValue ? command.Motion.Value.ToString() : "keep")}).",
            RequestId: command.RequestId,
            SelectedNodeId: Overlay.SelectedNode.RawValue);
    }

    private DevToolsCommandResultDto HandleSetOverlayFlags(DevToolsCommandDto command)
    {
        if (command.ShowLayoutBounds.HasValue)
        {
            Overlay.ShowLayoutBounds = command.ShowLayoutBounds.Value;
        }
        if (command.ShowRepaintBoundaries.HasValue)
        {
            Overlay.ShowRepaintBoundaries = command.ShowRepaintBoundaries.Value;
        }
        if (command.ClearSelection == true)
        {
            Overlay.SelectedNode = NodeId.None;
            Overlay.HoveredNode = NodeId.None;
        }

        _pipeline.RequestFrame();
        return new DevToolsCommandResultDto(
            Success: true,
            Command: "setOverlayFlags",
            Message: $"Overlay updated (bounds={Overlay.ShowLayoutBounds}, repaintBoundaries={Overlay.ShowRepaintBoundaries}).",
            RequestId: command.RequestId,
            SelectedNodeId: Overlay.SelectedNode.RawValue);
    }

    private DevToolsCommandResultDto InvalidStyleValue(DevToolsCommandDto command, string prop, string rawValue)
        => new(
            Success: false,
            Command: "setInlineStyle",
            Message: $"Invalid value '{rawValue}' for inline style property '{prop}'.",
            RequestId: command.RequestId,
            SelectedNodeId: Overlay.SelectedNode.RawValue);

    private DevToolsCommandResultDto StyleApplied(DevToolsCommandDto command, NodeId target, string prop, string value)
        => new(
            Success: true,
            Command: "setInlineStyle",
            Message: $"Applied {prop}={value} to {target}.",
            RequestId: command.RequestId,
            SelectedNodeId: Overlay.SelectedNode.RawValue);

    private static bool TryParseNumber(string raw, bool allowPxSuffix, out float value)
    {
        var span = raw.AsSpan().Trim();
        if (allowPxSuffix && span.EndsWith("px", StringComparison.OrdinalIgnoreCase))
        {
            span = span[..^2].Trim();
        }
        return float.TryParse(span, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && float.IsFinite(value);
    }

    private static bool IsNonNegativeLength(CssLength len) => len.Unit switch
    {
        CssLengthUnit.Px => len.PxValue >= 0f,
        CssLengthUnit.Percent => len.PercentValue >= 0f,
        CssLengthUnit.Em => len.EmValue >= 0f,
        CssLengthUnit.Rem => len.RemValue >= 0f,
        CssLengthUnit.Calc => len.PxValue >= 0f || len.PercentValue > 0f || len.EmValue > 0f || len.RemValue > 0f,
        _ => false
    };

    private static bool IsPositiveLength(CssLength len) => len.Unit switch
    {
        CssLengthUnit.Px => len.PxValue > 0f,
        CssLengthUnit.Percent => len.PercentValue > 0f,
        CssLengthUnit.Em => len.EmValue > 0f,
        CssLengthUnit.Rem => len.RemValue > 0f,
        CssLengthUnit.Calc => len.PxValue > 0f || len.PercentValue > 0f || len.EmValue > 0f || len.RemValue > 0f,
        _ => false
    };

    private static bool IsNonNegativeEdgeInsets(in CssEdgeInsets insets)
        => !insets.Top.IsAuto && IsNonNegativeLength(insets.Top)
        && !insets.Right.IsAuto && IsNonNegativeLength(insets.Right)
        && !insets.Bottom.IsAuto && IsNonNegativeLength(insets.Bottom)
        && !insets.Left.IsAuto && IsNonNegativeLength(insets.Left);

    private ElementNodeDto SnapshotNode(NodeId node)
    {
        var box = _arena.GetBoxModel(node);
        var visual = _arena.GetVisualStyle(node);
        var atoms = _arena.GetClassAtoms(node);
        var classes = new string[atoms.Count];
        var classIdx = 0;
        foreach (var atom in atoms)
        {
            classes[classIdx++] = CssAtomRegistry.GetName(atom) ?? $"#{atom}";
        }

        var children = new List<ElementNodeDto>();
        var child = _arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            if (!IsNodeExcluded(child))
            {
                children.Add(SnapshotNode(child));
            }
            child = _arena.GetTopology(child).NextSibling;
        }

        var spec = _arena.GetLayoutSpec(node);
        var computed = StyleResolver.GetComputedStyle(_arena, node);
        var transform = StyleResolver.GetCompositorTransform(_arena, node);
        var inlineOverrides = CollectInlineOverrides(node);
        var matchedRules = CollectMatchedRuleDtos(node);

        return new ElementNodeDto(
            NodeId: node.RawValue,
            Tag: _arena.GetTag(node).ToString(),
            Name: _arena.GetDebugName(node) ?? string.Empty,
            Text: _arena.GetText(node),
            Classes: classes,
            StateFlags: _arena.GetState(node).ToString(),
            BoundaryFlags: _arena.GetBoundaries(node).ToString(),
            BoxModel: new BoxModelDto(
                BorderBox: new RectDto(box.BorderBox.X, box.BorderBox.Y, box.BorderBox.Width, box.BorderBox.Height),
                ContentBox: new RectDto(box.ContentBox.X, box.ContentBox.Y, box.ContentBox.Width, box.ContentBox.Height),
                Margin: new InsetsDto(box.Margin.Top, box.Margin.Right, box.Margin.Bottom, box.Margin.Left),
                Border: new InsetsDto(box.Border.Top, box.Border.Right, box.Border.Bottom, box.Border.Left),
                Padding: new InsetsDto(box.Padding.Top, box.Padding.Right, box.Padding.Bottom, box.Padding.Left)),
            ComputedStyle: new ComputedStyleDto(
                BackgroundHex: FormatRgba(visual.BackgroundRgba),
                BorderColorHex: FormatRgba(visual.BorderColorRgba),
                TextColorHex: FormatRgba(visual.TextColorRgba),
                BorderRadius: visual.BorderRadius,
                FontSize: visual.FontSize,
                Opacity: visual.Opacity,
                TranslateX: visual.TranslateX,
                TranslateY: visual.TranslateY,
                ThemeHash: visual.ThemeHash,
                BorderWidth: box.Border.Top,
                Gap: spec.Gap,
                FlexDirection: spec.IsFlexRow ? "row" : "column",
                FontWeight: computed.FontWeight,
                ScaleX: transform.ScaleX,
                ScaleY: transform.ScaleY,
                RotationDeg: transform.RotationDeg),
            Children: children.ToArray(),
            InlineOverrides: inlineOverrides,
            MatchedRules: matchedRules);
    }

    private const uint PropFlexDirection = 1u << 0;
    private const uint PropWidth = 1u << 1;
    private const uint PropHeight = 1u << 2;
    private const uint PropGap = 1u << 3;
    private const uint PropFlexGrow = 1u << 4;
    private const uint PropPadding = 1u << 5;
    private const uint PropMargin = 1u << 6;
    private const uint PropBorderWidth = 1u << 7;
    private const uint PropJustifyContent = 1u << 8;
    private const uint PropAlignItems = 1u << 9;
    private const uint PropBackground = 1u << 10;
    private const uint PropBorderColor = 1u << 11;
    private const uint PropColor = 1u << 12;
    private const uint PropBorderRadius = 1u << 13;
    private const uint PropFontSize = 1u << 14;
    private const uint PropFontWeight = 1u << 15;
    private const uint PropLineHeight = 1u << 16;
    private const uint PropOpacity = 1u << 17;
    private const uint PropTranslateX = 1u << 18;
    private const uint PropTranslateY = 1u << 19;
    private const uint PropScaleX = 1u << 20;
    private const uint PropScaleY = 1u << 21;
    private const uint PropRotate = 1u << 22;
    private const uint PropBoxShadow = 1u << 23;
    private const uint PropTransition = 1u << 24;
    private const uint PropAnimation = 1u << 25;

    private static readonly string[] LogicalPropertyNames =
    [
        "flex-direction",
        "width",
        "height",
        "gap",
        "flex-grow",
        "padding",
        "margin",
        "border-width",
        "justify-content",
        "align-items",
        "background",
        "border-color",
        "color",
        "border-radius",
        "font-size",
        "font-weight",
        "line-height",
        "opacity",
        "translate-x",
        "translate-y",
        "scale-x",
        "scale-y",
        "rotate",
        "box-shadow",
        "transition",
        "animation"
    ];

    private StyleRuleMatchDto[]? CollectMatchedRuleDtos(NodeId node)
    {
        var matches = new List<StyleRuleMatch>(4);
        StyleResolver.CollectMatchedRules(_arena, node, matches);
        if (matches.Count == 0)
        {
            return null;
        }

        var inlineDecl = StyleResolver.GetInlineStyle(_arena, node);
        var higherPriorityMask = inlineDecl is not null ? GetLogicalPropertyMask(inlineDecl) : 0u;

        var dtos = new StyleRuleMatchDto[matches.Count];
        for (var i = matches.Count - 1; i >= 0; i--)
        {
            var match = matches[i];
            var rule = match.Rule;
            var decl = rule.Declarations;
            var ruleMask = GetLogicalPropertyMask(decl);
            var overriddenMask = ruleMask & higherPriorityMask;

            dtos[i] = new StyleRuleMatchDto(
                Selector: FormatSelector(rule.Selector),
                SourceFile: rule.SourceFile,
                SourceLine: rule.SourceLine,
                SourceOrder: rule.SourceOrder,
                IsScoped: match.IsScoped,
                Declarations: FormatDeclarations(decl),
                OverriddenProperties: overriddenMask != 0u ? FormatOverriddenPropertyNames(overriddenMask) : null);

            higherPriorityMask |= ruleMask;
        }

        return dtos;
    }

    private static uint GetLogicalPropertyMask(StyleDeclaration decl)
    {
        var mask = 0u;
        if (decl.IsFlexRow.HasValue) mask |= PropFlexDirection;
        if (decl.Width.HasValue || decl.WidthLength.HasValue) mask |= PropWidth;
        if (decl.Height.HasValue || decl.HeightLength.HasValue) mask |= PropHeight;
        if (decl.Gap.HasValue || decl.GapLength.HasValue) mask |= PropGap;
        if (decl.FlexGrow.HasValue) mask |= PropFlexGrow;
        if (decl.Padding.HasValue || decl.PaddingLength.HasValue) mask |= PropPadding;
        if (decl.Margin.HasValue || decl.MarginLength.HasValue) mask |= PropMargin;
        if (decl.Border.HasValue || decl.BorderLength.HasValue) mask |= PropBorderWidth;
        if (decl.JustifyContent.HasValue) mask |= PropJustifyContent;
        if (decl.AlignItems.HasValue) mask |= PropAlignItems;
        if (decl.Background.HasValue) mask |= PropBackground;
        if (decl.BorderColor.HasValue) mask |= PropBorderColor;
        if (decl.Color.HasValue) mask |= PropColor;
        if (decl.BorderRadius.HasValue || decl.BorderRadiusLength.HasValue) mask |= PropBorderRadius;
        if (decl.FontSize.HasValue || decl.FontSizeLength.HasValue) mask |= PropFontSize;
        if (decl.FontWeight.HasValue) mask |= PropFontWeight;
        if (decl.LineHeight.HasValue) mask |= PropLineHeight;
        if (decl.Opacity.HasValue) mask |= PropOpacity;
        if (decl.TranslateX.HasValue) mask |= PropTranslateX;
        if (decl.TranslateY.HasValue) mask |= PropTranslateY;
        if (decl.ScaleX.HasValue) mask |= PropScaleX;
        if (decl.ScaleY.HasValue) mask |= PropScaleY;
        if (decl.RotationDeg.HasValue) mask |= PropRotate;
        if (decl.BoxShadow.HasValue) mask |= PropBoxShadow;
        if (decl.Transitions is not null) mask |= PropTransition;
        if (decl.Animation.HasValue) mask |= PropAnimation;
        return mask;
    }

    private static string[] FormatOverriddenPropertyNames(uint overriddenMask)
    {
        var count = BitOperations.PopCount(overriddenMask);
        var names = new string[count];
        var idx = 0;
        for (var bit = 0; bit < LogicalPropertyNames.Length; bit++)
        {
            if ((overriddenMask & (1u << bit)) != 0u)
            {
                names[idx++] = LogicalPropertyNames[bit];
            }
        }
        return names;
    }

    private static string[] FormatDeclarations(StyleDeclaration decl)
    {
        var list = new List<string>(8);
        if (decl.IsFlexRow.HasValue)
            list.Add(decl.IsFlexRow.Value ? "flex-direction: row" : "flex-direction: column");
        if (decl.Width.HasValue)
            list.Add(FormattableString.Invariant($"width: {decl.Width.Value:0.##}px"));
        else if (decl.WidthLength.HasValue)
            list.Add($"width: {FormatCssLength(decl.WidthLength.Value)}");
        if (decl.Height.HasValue)
            list.Add(FormattableString.Invariant($"height: {decl.Height.Value:0.##}px"));
        else if (decl.HeightLength.HasValue)
            list.Add($"height: {FormatCssLength(decl.HeightLength.Value)}");
        if (decl.Gap.HasValue)
            list.Add(FormattableString.Invariant($"gap: {decl.Gap.Value:0.##}px"));
        else if (decl.GapLength.HasValue)
            list.Add($"gap: {FormatCssLength(decl.GapLength.Value)}");
        if (decl.FlexGrow.HasValue)
            list.Add(FormattableString.Invariant($"flex-grow: {decl.FlexGrow.Value:0.##}"));
        if (decl.Padding.HasValue)
            list.Add($"padding: {FormatEdgeInsets(decl.Padding.Value)}");
        else if (decl.PaddingLength.HasValue)
            list.Add($"padding: {FormatCssEdgeInsets(decl.PaddingLength.Value)}");
        if (decl.Margin.HasValue)
            list.Add($"margin: {FormatEdgeInsets(decl.Margin.Value)}");
        else if (decl.MarginLength.HasValue)
            list.Add($"margin: {FormatCssEdgeInsets(decl.MarginLength.Value)}");
        if (decl.Border.HasValue)
            list.Add($"border-width: {FormatEdgeInsets(decl.Border.Value)}");
        else if (decl.BorderLength.HasValue)
            list.Add($"border-width: {FormatCssEdgeInsets(decl.BorderLength.Value)}");
        if (decl.JustifyContent.HasValue)
            list.Add($"justify-content: {FormatJustifyContent(decl.JustifyContent.Value)}");
        if (decl.AlignItems.HasValue)
            list.Add($"align-items: {FormatAlignItems(decl.AlignItems.Value)}");
        if (decl.Background.HasValue)
            list.Add($"background: {decl.Background.Value.ToHex()}");
        if (decl.BorderColor.HasValue)
            list.Add($"border-color: {decl.BorderColor.Value.ToHex()}");
        if (decl.Color.HasValue)
            list.Add($"color: {decl.Color.Value.ToHex()}");
        if (decl.BorderRadius.HasValue)
            list.Add(FormattableString.Invariant($"border-radius: {decl.BorderRadius.Value:0.##}px"));
        else if (decl.BorderRadiusLength.HasValue)
            list.Add($"border-radius: {FormatCssLength(decl.BorderRadiusLength.Value)}");
        if (decl.FontSize.HasValue)
            list.Add(FormattableString.Invariant($"font-size: {decl.FontSize.Value:0.##}px"));
        else if (decl.FontSizeLength.HasValue)
            list.Add($"font-size: {FormatCssLength(decl.FontSizeLength.Value)}");
        if (decl.FontWeight.HasValue)
            list.Add(FormattableString.Invariant($"font-weight: {decl.FontWeight.Value}"));
        if (decl.LineHeight.HasValue)
            list.Add(FormattableString.Invariant($"line-height: {decl.LineHeight.Value:0.##}"));
        if (decl.Opacity.HasValue)
            list.Add(FormattableString.Invariant($"opacity: {decl.Opacity.Value:0.##}"));
        if (decl.TranslateX.HasValue)
            list.Add(FormattableString.Invariant($"translate-x: {decl.TranslateX.Value:0.##}px"));
        if (decl.TranslateY.HasValue)
            list.Add(FormattableString.Invariant($"translate-y: {decl.TranslateY.Value:0.##}px"));
        if (decl.ScaleX.HasValue)
            list.Add(FormattableString.Invariant($"scale-x: {decl.ScaleX.Value:0.##}"));
        if (decl.ScaleY.HasValue)
            list.Add(FormattableString.Invariant($"scale-y: {decl.ScaleY.Value:0.##}"));
        if (decl.RotationDeg.HasValue)
            list.Add(FormattableString.Invariant($"rotate: {decl.RotationDeg.Value:0.##}deg"));
        if (decl.BoxShadow.HasValue)
            list.Add($"box-shadow: {decl.BoxShadow.Value.ToCss()}");
        if (decl.Transitions is { } transitions)
            list.Add($"transition: {FormatTransitions(transitions)}");
        if (decl.Animation.HasValue)
        {
            var anim = decl.Animation.Value;
            list.Add(FormattableString.Invariant($"animation: {anim.Name} {anim.DurationMs:0.##}ms"));
        }

        return list.Count > 0 ? list.ToArray() : Array.Empty<string>();
    }

    private static string FormatEdgeInsets(EdgeInsets insets)
    {
        if (insets.Top == insets.Right && insets.Top == insets.Bottom && insets.Top == insets.Left)
        {
            return FormattableString.Invariant($"{insets.Top:0.##}px");
        }
        if (insets.Top == insets.Bottom && insets.Left == insets.Right)
        {
            return FormattableString.Invariant($"{insets.Top:0.##}px {insets.Right:0.##}px");
        }
        return FormattableString.Invariant($"{insets.Top:0.##}px {insets.Right:0.##}px {insets.Bottom:0.##}px {insets.Left:0.##}px");
    }

    private static string FormatCssEdgeInsets(CssEdgeInsets insets)
    {
        var top = FormatCssLength(insets.Top);
        var right = FormatCssLength(insets.Right);
        var bottom = FormatCssLength(insets.Bottom);
        var left = FormatCssLength(insets.Left);
        if (top == right && top == bottom && top == left)
        {
            return top;
        }
        if (top == bottom && left == right)
        {
            return $"{top} {right}";
        }
        return $"{top} {right} {bottom} {left}";
    }

    private static string FormatTransitions(IReadOnlyList<TransitionSpec> transitions)
    {
        if (transitions.Count == 0)
        {
            return "none";
        }
        var sb = new StringBuilder(32);
        for (var i = 0; i < transitions.Count; i++)
        {
            if (i > 0) sb.Append(", ");
            var t = transitions[i];
            sb.Append(t.Property.ToString().ToLowerInvariant());
            sb.Append(' ');
            sb.Append(FormattableString.Invariant($"{t.DurationMs:0.##}ms"));
            if (t.DelayMs != 0f)
            {
                sb.Append(' ');
                sb.Append(FormattableString.Invariant($"{t.DelayMs:0.##}ms"));
            }
        }
        return sb.ToString();
    }

    private static string FormatSelector(StyleSelector selector)
    {
        var segments = selector.Segments;
        var sb = new StringBuilder(32);
        for (var i = 0; i < segments.Count; i++)
        {
            var seg = segments[i];
            if (i > 0)
            {
                sb.Append(seg.CombinatorFromLeft == SelectorCombinator.Child ? " > " : " ");
            }

            var segStart = sb.Length;
            if (seg.Tag.HasValue)
            {
                sb.Append(FormatElementTag(seg.Tag.Value));
            }

            var classes = seg.ClassAtoms;
            for (var c = 0; c < classes.Count; c++)
            {
                var atom = classes[c];
                if (atom == 0) continue;
                sb.Append('.');
                sb.Append(CssAtomRegistry.GetName(atom) ?? FormattableString.Invariant($"#{atom}"));
            }

            var attrs = seg.Attributes;
            for (var a = 0; a < attrs.Count; a++)
            {
                var attr = attrs[a];
                sb.Append('[');
                sb.Append(CssAtomRegistry.GetName(attr.NameAtom) ?? FormattableString.Invariant($"#{attr.NameAtom}"));
                if (attr.MatchKind != AttributeMatchKind.Exists)
                {
                    sb.Append(attr.MatchKind switch
                    {
                        AttributeMatchKind.Equals => "=",
                        AttributeMatchKind.Prefix => "^=",
                        AttributeMatchKind.Suffix => "$=",
                        AttributeMatchKind.Substring => "*=",
                        AttributeMatchKind.IncludesWord => "~=",
                        AttributeMatchKind.DashMatch => "|=",
                        _ => "="
                    });
                    sb.Append('"');
                    AppendEscapedAttributeValue(sb, attr.Value);
                    sb.Append('"');
                }
                sb.Append(']');
            }

            var state = seg.RequiredState;
            if (state != ElementStateFlags.None)
            {
                if ((state & ElementStateFlags.Hover) != 0) sb.Append(":hover");
                if ((state & ElementStateFlags.Active) != 0) sb.Append(":active");
                if ((state & ElementStateFlags.Focus) != 0) sb.Append(":focus");
                if ((state & ElementStateFlags.FocusVisible) != 0) sb.Append(":focus-visible");
                if ((state & ElementStateFlags.Disabled) != 0) sb.Append(":disabled");
                if ((state & ElementStateFlags.Checked) != 0) sb.Append(":checked");
                if ((state & ElementStateFlags.Selected) != 0) sb.Append(":selected");
                if ((state & ElementStateFlags.Loading) != 0) sb.Append(":loading");
            }

            if (sb.Length == segStart)
            {
                sb.Append('*');
            }
        }
        return sb.ToString();
    }

    private static void AppendEscapedAttributeValue(StringBuilder sb, string? value)
    {
        if (string.IsNullOrEmpty(value)) return;
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (ch is '\\' or '"')
            {
                sb.Append('\\');
            }
            sb.Append(ch);
        }
    }

    private static string FormatElementTag(ElementTag tag) => tag switch
    {
        ElementTag.Root => "root",
        ElementTag.Div => "div",
        ElementTag.Span => "span",
        ElementTag.Text => "text",
        ElementTag.Button => "button",
        ElementTag.Input => "input",
        ElementTag.Image => "img",
        ElementTag.Path => "path",
        ElementTag.ScrollView => "scroll-view",
        ElementTag.VirtualList => "virtual-list",
        ElementTag.Portal => "portal",
        ElementTag.Overlay => "overlay",
        _ => tag.ToString().ToLowerInvariant()
    };

    private StyleOverrideDto[]? CollectInlineOverrides(NodeId node)
    {
        var decl = StyleResolver.GetInlineStyle(_arena, node);
        var visual = _arena.GetVisualStyle(node);
        var list = new List<StyleOverrideDto>(8);
        if (decl is not null)
        {
            if (decl.Background.HasValue) list.Add(new("background", decl.Background.Value.ToHex()));
            if (decl.Color.HasValue) list.Add(new("color", decl.Color.Value.ToHex()));
            if (decl.BorderColor.HasValue) list.Add(new("borderColor", decl.BorderColor.Value.ToHex()));
            if (decl.Border.HasValue) list.Add(new("borderWidth", FormattableString.Invariant($"{decl.Border.Value.Top:0.##}px")));
            else if (decl.BorderLength.HasValue) list.Add(new("borderWidth", FormatCssLength(decl.BorderLength.Value.Top)));
            if (decl.BorderRadius.HasValue) list.Add(new("borderRadius", FormattableString.Invariant($"{decl.BorderRadius.Value:0.##}px")));
            else if (decl.BorderRadiusLength.HasValue) list.Add(new("borderRadius", FormatCssLength(decl.BorderRadiusLength.Value)));
            if (decl.FontSize.HasValue) list.Add(new("fontSize", FormattableString.Invariant($"{decl.FontSize.Value:0.##}px")));
            else if (decl.FontSizeLength.HasValue) list.Add(new("fontSize", FormatCssLength(decl.FontSizeLength.Value)));
            if (decl.FontWeight.HasValue) list.Add(new("fontWeight", decl.FontWeight.Value.ToString(CultureInfo.InvariantCulture)));
            if (decl.LineHeight.HasValue) list.Add(new("lineHeight", FormattableString.Invariant($"{decl.LineHeight.Value:0.##}")));
            if (decl.Width.HasValue) list.Add(new("width", FormattableString.Invariant($"{decl.Width.Value:0.##}px")));
            else if (decl.WidthLength.HasValue) list.Add(new("width", FormatCssLength(decl.WidthLength.Value)));
            if (decl.Height.HasValue) list.Add(new("height", FormattableString.Invariant($"{decl.Height.Value:0.##}px")));
            else if (decl.HeightLength.HasValue) list.Add(new("height", FormatCssLength(decl.HeightLength.Value)));
            if (decl.Gap.HasValue) list.Add(new("gap", FormattableString.Invariant($"{decl.Gap.Value:0.##}px")));
            else if (decl.GapLength.HasValue) list.Add(new("gap", FormatCssLength(decl.GapLength.Value)));
            if (decl.IsFlexRow.HasValue) list.Add(new("flexDirection", decl.IsFlexRow.Value ? "row" : "column"));
            if (decl.JustifyContent.HasValue) list.Add(new("justifyContent", FormatJustifyContent(decl.JustifyContent.Value)));
            if (decl.AlignItems.HasValue) list.Add(new("alignItems", FormatAlignItems(decl.AlignItems.Value)));
            if (decl.Padding.HasValue)
            {
                var p = decl.Padding.Value;
                list.Add(new("padding", FormattableString.Invariant($"{p.Top:0.##}px {p.Right:0.##}px {p.Bottom:0.##}px {p.Left:0.##}px")));
            }
            else if (decl.PaddingLength.HasValue)
            {
                var p = decl.PaddingLength.Value;
                list.Add(new("padding", $"{FormatCssLength(p.Top)} {FormatCssLength(p.Right)} {FormatCssLength(p.Bottom)} {FormatCssLength(p.Left)}"));
            }
            if (decl.Margin.HasValue)
            {
                var m = decl.Margin.Value;
                list.Add(new("margin", FormattableString.Invariant($"{m.Top:0.##}px {m.Right:0.##}px {m.Bottom:0.##}px {m.Left:0.##}px")));
            }
            else if (decl.MarginLength.HasValue)
            {
                var m = decl.MarginLength.Value;
                list.Add(new("margin", $"{FormatCssLength(m.Top)} {FormatCssLength(m.Right)} {FormatCssLength(m.Bottom)} {FormatCssLength(m.Left)}"));
            }
            if (decl.ScaleX.HasValue) list.Add(new("scaleX", FormattableString.Invariant($"{decl.ScaleX.Value:0.##}")));
            if (decl.ScaleY.HasValue) list.Add(new("scaleY", FormattableString.Invariant($"{decl.ScaleY.Value:0.##}")));
            if (decl.RotationDeg.HasValue) list.Add(new("rotate", FormattableString.Invariant($"{decl.RotationDeg.Value:0.##}deg")));
        }
        if (MathF.Abs(visual.Opacity - 1f) > 0.001f) list.Add(new("opacity", FormattableString.Invariant($"{visual.Opacity:0.##}")));
        if (MathF.Abs(visual.TranslateX) > 0.01f) list.Add(new("translateX", FormattableString.Invariant($"{visual.TranslateX:0.##}px")));
        if (MathF.Abs(visual.TranslateY) > 0.01f) list.Add(new("translateY", FormattableString.Invariant($"{visual.TranslateY:0.##}px")));
        return list.Count > 0 ? list.ToArray() : null;
    }

    private static string FormatCssLength(CssLength length) => length.Unit switch
    {
        CssLengthUnit.Auto => "auto",
        CssLengthUnit.Px => FormattableString.Invariant($"{length.PxValue:0.##}px"),
        CssLengthUnit.Percent => FormattableString.Invariant($"{length.PercentValue:0.##}%"),
        CssLengthUnit.Em => FormattableString.Invariant($"{length.EmValue:0.##}em"),
        CssLengthUnit.Rem => FormattableString.Invariant($"{length.RemValue:0.##}rem"),
        _ => length.ToString()
    };

    private static string FormatJustifyContent(byte value) => value switch
    {
        1 => "center",
        2 => "flex-end",
        3 => "space-between",
        4 => "space-around",
        _ => "flex-start"
    };

    private static string FormatAlignItems(byte value) => value switch
    {
        1 => "flex-start",
        2 => "center",
        3 => "flex-end",
        _ => "stretch"
    };

    private static string FormatRgba(uint packed)
    {
        var a = (byte)(packed >> 24);
        var r = (byte)(packed >> 16);
        var g = (byte)(packed >> 8);
        var b = (byte)packed;
        return new ColorRgba(r, g, b, a).ToHex();
    }
}
