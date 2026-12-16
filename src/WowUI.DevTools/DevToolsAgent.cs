using System.Globalization;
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

    // Crisp Chrome F12 overlay colors (subtle alpha + clear border strokes, never muddying the whole screen)
    private static readonly uint MarginStroke = new ColorRgba(246, 178, 107, 220).Packed;
    private static readonly uint BorderStroke = new ColorRgba(255, 229, 153, 230).Packed;
    private static readonly uint PaddingStroke = new ColorRgba(147, 196, 125, 220).Packed;
    private static readonly uint ContentOverlay = new ColorRgba(111, 168, 220, 75).Packed;
    private static readonly uint ContentStroke = new ColorRgba(64, 150, 255, 230).Packed;
    private static readonly uint LayoutGuideStroke = new ColorRgba(64, 150, 255, 90).Packed;
    private static readonly uint BoundaryStroke = new ColorRgba(255, 64, 129, 220).Packed;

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
                PaintBoxModelHighlight(arena, inspectNode, displayList);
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

    private static void PaintBoxModelHighlight(NodeArena arena, NodeId node, DisplayList displayList)
    {
        ref var box = ref arena.GetBoxModel(node);
        var b = box.BorderBox;

        // 1. Margin guide outline (orange) if non-zero
        if (box.Margin.Horizontal > 0f || box.Margin.Vertical > 0f)
        {
            var marginRect = new LayoutRect(
                b.X - box.Margin.Left,
                b.Y - box.Margin.Top,
                b.Width + box.Margin.Horizontal,
                b.Height + box.Margin.Vertical);
            displayList.DrawBorderRRect(marginRect, 2f, 2f, MarginStroke);
        }

        // 2. Border box outline (yellow)
        displayList.DrawBorderRRect(b, 2f, 2f, BorderStroke);

        // 3. Padding box outline (green) if padding exists
        if (box.Padding.Horizontal > 0f || box.Padding.Vertical > 0f)
        {
            var paddingRect = new LayoutRect(
                b.X + box.Border.Left,
                b.Y + box.Border.Top,
                MathF.Max(0, b.Width - box.Border.Horizontal),
                MathF.Max(0, b.Height - box.Border.Vertical));
            displayList.DrawBorderRRect(paddingRect, 2f, 1.5f, PaddingStroke);
        }

        // 4. Content box subtle blue tint + crisp outline
        displayList.DrawRect(box.ContentBox, ContentOverlay);
        displayList.DrawBorderRRect(box.ContentBox, 1f, 1.5f, ContentStroke);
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
            GpuTextureCacheEvictions: gpu.TextureCacheEvictions);

        var rawFrames = _pipeline.MetricsHistory.Snapshot();
        var frameDtos = new FrameTelemetryDto[rawFrames.Length];
        for (var i = 0; i < rawFrames.Length; i++)
        {
            var f = rawFrames[i];
            frameDtos[i] = new FrameTelemetryDto(
                f.FrameNumber, f.TotalFrameMs, f.InputMs, f.ReactiveFlushMs, f.StyleMs, f.LayoutMs,
                f.PaintRecordMs, f.GpuSubmitMs, f.ActiveNodes, f.NodesLaidOut, f.DrawCommands, f.ManagedAllocatedBytesDelta);
        }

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
            ShowRepaintBoundaries: Overlay.ShowRepaintBoundaries);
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
        else if (rawCmd.Equals("pickAt", StringComparison.OrdinalIgnoreCase))
        {
            result = HandlePickAt(command, root);
        }
        else if (rawCmd.Equals("setInlineStyle", StringComparison.OrdinalIgnoreCase))
        {
            result = HandleSetInlineStyle(command);
        }
        else if (rawCmd.Equals("clearInlineStyle", StringComparison.OrdinalIgnoreCase))
        {
            result = HandleClearInlineStyle(command);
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
                ThemeHash: visual.ThemeHash),
            Children: children.ToArray());
    }

    private static string FormatRgba(uint packed)
    {
        var a = (byte)(packed >> 24);
        var r = (byte)(packed >> 16);
        var g = (byte)(packed >> 8);
        var b = (byte)packed;
        return new ColorRgba(r, g, b, a).ToHex();
    }
}
