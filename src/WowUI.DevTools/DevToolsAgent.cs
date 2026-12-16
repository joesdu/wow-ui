using System.Net;
using System.Text;
using System.Text.Json;
using WowUI.Core;
using WowUI.DevTools.Protocol;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.DevTools;

/// <summary>
/// Chrome F12 style box-model &amp; boundary overlay renderer drawing directly into WowUI's DisplayList.
/// </summary>
public sealed class DevToolsOverlayRenderer
{
    private NodeId _selectedNode = NodeId.None;
    private NodeId _hoveredNode = NodeId.None;
    private bool _showLayoutBounds;
    private bool _showRepaintBoundaries;

    /// <summary>Raised whenever any overlay inspection option or target node changes.</summary>
    public event Action? Changed;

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

    public void PaintOverlay(NodeArena arena, NodeId root, DisplayList displayList)
    {
        if (ShowLayoutBounds || ShowRepaintBoundaries)
        {
            PaintDebugOutlines(arena, root, displayList);
        }

        var inspectNode = !HoveredNode.IsNone ? HoveredNode : SelectedNode;
        if (!inspectNode.IsNone && arena.IsAlive(inspectNode))
        {
            PaintBoxModelHighlight(arena, inspectNode, displayList);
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
/// Runtime F12 DevTools Agent inspecting Element Tree, Layout BoxModel, Design Tokens, Frame Profiler, and Memory/GPU telemetry.
/// </summary>
public sealed class DevToolsAgent
{
    private readonly NodeArena _arena;
    private readonly RenderFramePipeline _pipeline;
    private readonly IRenderBackend _backend;
    private readonly ReactiveScheduler _reactive;
    private readonly StyleSheetCache _styleCache;
    private Func<ResolvedTheme> _themeAccessor;
    private bool _overlayChangedHooked;

    public DevToolsOverlayRenderer Overlay { get; } = new();

    public DevToolsAgent(
        NodeArena arena,
        RenderFramePipeline pipeline,
        IRenderBackend backend,
        ReactiveScheduler reactive,
        StyleSheetCache styleCache,
        Func<ResolvedTheme> themeAccessor)
    {
        _arena = arena;
        _pipeline = pipeline;
        _backend = backend;
        _reactive = reactive;
        _styleCache = styleCache;
        _themeAccessor = themeAccessor;
    }

    public void AttachOverlay(NodeId root)
    {
        if (!_overlayChangedHooked)
        {
            Overlay.Changed += _pipeline.RequestFrame;
            _overlayChangedHooked = true;
        }
        _pipeline.OverlayPaintHook = dl => Overlay.PaintOverlay(_arena, root, dl);
        _pipeline.RequestFrame();
    }

    public NodeId PickElementAt(NodeId root, float x, float y)
    {
        var hit = _arena.HitTest(root, x, y);
        Overlay.SelectedNode = hit;
        return hit;
    }

    public DevToolsFullSnapshotDto CaptureFullSnapshot(NodeId root)
    {
        var rootDto = _arena.IsAlive(root) ? SnapshotNode(root) : null;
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
            PaddingMD: theme.Alias.PaddingMD);

        var gpu = _backend.GetCacheStats();
        var memoryDto = new MemoryTelemetryDto(
            ManagedHeapBytes: GC.GetTotalMemory(forceFullCollection: false),
            Gen0Collections: GC.CollectionCount(0),
            Gen1Collections: GC.CollectionCount(1),
            Gen2Collections: GC.CollectionCount(2),
            TotalAllocatedBytes: GC.GetTotalAllocatedBytes(precise: false),
            ArenaActiveNodes: _arena.ActiveCount,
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
            CapturedAtUtc: DateTimeOffset.UtcNow,
            AverageFps: _pipeline.MetricsHistory.AverageFps(),
            RootElement: rootDto,
            Theme: themeDto,
            Memory: memoryDto,
            RecentFrames: frameDtos);
    }

    public string CaptureSnapshotJson(NodeId root)
        => JsonSerializer.Serialize(CaptureFullSnapshot(root), DevToolsJsonContext.Default.DevToolsFullSnapshotDto);

    private ElementNodeDto SnapshotNode(NodeId node)
    {
        var box = _arena.GetBoxModel(node);
        var visual = _arena.GetVisualStyle(node);
        var classes = _arena.GetClassAtoms(node)
            .Select(a => CssAtomRegistry.GetName(a) ?? $"#{a}")
            .ToArray();

        var children = new List<ElementNodeDto>();
        var child = _arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            children.Add(SnapshotNode(child));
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

/// <summary>
/// Optional local HTTP/JSON bridge enabling remote F12 inspection across Desktop, Android (adb forward), iOS, and WASM.
/// </summary>
public sealed class DevToolsRemoteServer : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly DevToolsAgent _agent;
    private readonly Func<NodeId> _rootProvider;
    private CancellationTokenSource? _cts;

    public string EndpointUrl { get; }

    public DevToolsRemoteServer(DevToolsAgent agent, Func<NodeId> rootProvider, int port = 9229)
    {
        _agent = agent;
        _rootProvider = rootProvider;
        EndpointUrl = $"http://127.0.0.1:{port}/";
        _listener.Prefixes.Add(EndpointUrl);
    }

    public void Start()
    {
        _cts = new CancellationTokenSource();
        _listener.Start();
        _ = Task.Run(() => ListenLoopAsync(_cts.Token));
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener.IsListening)
        {
            try
            {
                var ctx = await _listener.GetContextAsync().WaitAsync(ct);
                var path = ctx.Request.Url?.AbsolutePath ?? "/";
                if (path == "/api/snapshot")
                {
                    var json = _agent.CaptureSnapshotJson(_rootProvider());
                    var bytes = Encoding.UTF8.GetBytes(json);
                    ctx.Response.ContentType = "application/json; charset=utf-8";
                    ctx.Response.ContentLength64 = bytes.Length;
                    await ctx.Response.OutputStream.WriteAsync(bytes, ct);
                }
                else
                {
                    var html = Encoding.UTF8.GetBytes(InspectorHtml);
                    ctx.Response.ContentType = "text/html; charset=utf-8";
                    ctx.Response.ContentLength64 = html.Length;
                    await ctx.Response.OutputStream.WriteAsync(html, ct);
                }
                ctx.Response.Close();
            }
            catch (OperationCanceledException) { break; }
            catch { /* Ignore transient disconnect */ }
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        if (_listener.IsListening) _listener.Stop();
        _listener.Close();
        _cts?.Dispose();
    }

    private const string InspectorHtml = """
<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8" />
<title>WowUI F12 DevTools</title>
<style>
  body { margin:0; font-family: ui-monospace, SFMono-Regular, Consolas, monospace; background:#141414; color:#e5e5e5; }
  header { padding:10px 16px; background:#1f1f1f; border-bottom:1px solid #303030; display:flex; justify-content:space-between; }
  main { display:grid; grid-template-columns: 1fr 1fr; gap:12px; padding:12px; }
  section { background:#1c1c1c; border:1px solid #303030; border-radius:8px; padding:12px; overflow:auto; max-height:42vh; }
  h3 { margin:0 0 8px 0; color:#4096ff; font-size:13px; }
  pre { margin:0; font-size:12px; white-space:pre-wrap; }
</style>
</head>
<body>
  <header><strong>WowUI F12 DevTools (Remote Inspector)</strong><span id="fps">FPS: --</span></header>
  <main>
    <section><h3>Elements &amp; Layout BoxModel</h3><pre id="elements">Loading...</pre></section>
    <section><h3>Design Tokens &amp; Theme</h3><pre id="theme">Loading...</pre></section>
    <section><h3>Performance &amp; 6-Stage Frame Profiler</h3><pre id="perf">Loading...</pre></section>
    <section><h3>Memory, GC, NodeArena &amp; GPU Cache</h3><pre id="mem">Loading...</pre></section>
  </main>
  <script>
    async function refresh() {
      const res = await fetch('/api/snapshot');
      const d = await res.json();
      document.getElementById('fps').textContent =
        'Avg FPS: ' + d.averageFps.toFixed(1) +
        ' | RB Hit Rate: ' + (d.memory.repaintBoundaryHitRate * 100).toFixed(1) + '%' +
        ' | GPU Textures: ' + d.memory.gpuCachedTextures + ' (' + (d.memory.gpuTextureMemoryBytes / 1024).toFixed(1) + ' KB)';
      document.getElementById('elements').textContent = JSON.stringify(d.rootElement, null, 2);
      document.getElementById('theme').textContent = JSON.stringify(d.theme, null, 2);
      document.getElementById('perf').textContent = JSON.stringify(d.recentFrames.slice(-5), null, 2);
      document.getElementById('mem').textContent = JSON.stringify(d.memory, null, 2);
    }
    refresh(); setInterval(refresh, 1000);
  </script>
</body>
</html>
""";
}
