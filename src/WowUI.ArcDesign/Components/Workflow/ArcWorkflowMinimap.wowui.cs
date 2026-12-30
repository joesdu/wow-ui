using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Scaled bird's-eye overview minimap (<c>ArcWorkflowMinimap.wowui</c> + <c>ArcWorkflowMinimap.wowui.cs</c>)
/// rendering GPU <see cref="VectorPath"/> node rectangles and the active viewport frame via <see cref="VectorPathTable"/>,
/// with click/drag navigation back into <see cref="ArcWorkflowCanvas"/>.
/// </summary>
public partial class ArcWorkflowMinimap
{
    private const float InnerPadding = 8f;

    private readonly ArcScopedState<int> _themeRevision = new(0);
    private readonly ArcScopedState<string?> _selectedNodeId = new(null);
    private NodeId _hostNode = NodeId.None;
    private uint _lastThemeHash;
    private bool _isDragging;
    private int _capturedPointerId = -1;

    /// <summary>Optional highlighted node ID rendered in accent color on the minimap.</summary>
    public string? SelectedNodeId
    {
        get => _selectedNodeId.Value;
        set => _selectedNodeId.Value = value;
    }

    /// <summary>Mounted GPU <see cref="VectorPathTable"/> node rendering minimap geometry.</summary>
    public NodeId MinimapPathNode { get; private set; } = NodeId.None;

    private float ResolvedWidth => ArcWorkflowVectorHelper.SanitizeDimension(WidthPx, 180f, 64f);
    private float ResolvedHeight => ArcWorkflowVectorHelper.SanitizeDimension(HeightPx, 110f, 48f);
    private float ResolvedCanvasWidth => ArcWorkflowVectorHelper.SanitizeDimension(CanvasWidth, 720f, 64f);
    private float ResolvedCanvasHeight => ArcWorkflowVectorHelper.SanitizeDimension(CanvasHeight, 440f, 64f);
    private float ResolvedZoom => ArcWorkflowVectorHelper.SanitizeZoom(Zoom);

    /// <summary>
    /// Converts minimap-local coordinates (<paramref name="localX"/>, <paramref name="localY"/>) into
    /// target canvas pan offsets centering the viewport on that world location and invokes <see cref="OnNavigate"/>.
    /// </summary>
    public (float PanX, float PanY) NavigateToLocalPoint(float localX, float localY)
    {
        var map = ComputeTransform();
        var worldX = map.MinX + ((localX - map.OffsetX) / map.Scale);
        var worldY = map.MinY + ((localY - map.OffsetY) / map.Scale);

        var zoom = ResolvedZoom;
        var nextPanX = (ResolvedCanvasWidth * 0.5f) - (worldX * zoom);
        var nextPanY = (ResolvedCanvasHeight * 0.5f) - (worldY * zoom);

        OnNavigate?.Invoke(nextPanX, nextPanY);
        return (nextPanX, nextPanY);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _themeRevision.Attach(ref disposables);
        _selectedNodeId.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var pathNode = MinimapPathNode;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Nodes;
            _ = CanvasWidth;
            _ = CanvasHeight;
            _ = PanX;
            _ = PanY;
            _ = Zoom;
            _ = WidthPx;
            _ = HeightPx;
            _ = _selectedNodeId.Value;
            _ = _themeRevision.Value;
            SyncVector(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            BumpThemeRevision(nextTheme.ThemeHash);
            SyncVector(arena);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!pathNode.IsNone && arena.IsAlive(pathNode))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, pathNode);
            }
            _isDragging = false;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcWorkflowToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        BumpThemeRevision(theme.ThemeHash);
        SyncVector(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var count = Nodes?.Count ?? 0;
        var value = string.Format(CultureInfo.InvariantCulture, "{0} nodes", count);
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Workflow minimap", value: value);
    }

    private void SyncVector(NodeArena arena)
    {
        if (MinimapPathNode.IsNone || !arena.IsAlive(MinimapPathNode)) return;

        var w = ResolvedWidth;
        var h = ResolvedHeight;
        var token = ResolveCurrentToken();
        var map = ComputeTransform();

        var layers = new List<VectorPathLayer>(4);
        var nodes = Nodes;
        if (nodes is { Count: > 0 })
        {
            var normalNodes = new VectorPathBuilder(nodes.Count * 6);
            var selectedNodes = new VectorPathBuilder(12);
            var selectedId = SelectedNodeId;

            for (var i = 0; i < nodes.Count; i++)
            {
                var n = nodes[i];
                var rx = map.OffsetX + ((ArcWorkflowVectorHelper.SanitizeCoordinate(n.X) - map.MinX) * map.Scale);
                var ry = map.OffsetY + ((ArcWorkflowVectorHelper.SanitizeCoordinate(n.Y) - map.MinY) * map.Scale);
                var rw = MathF.Max(4f, ArcWorkflowVectorHelper.ResolveNodeWidth(n) * map.Scale);
                var rh = MathF.Max(3f, ArcWorkflowVectorHelper.ResolveNodeHeight(n) * map.Scale);

                if (!string.IsNullOrEmpty(selectedId) && string.Equals(n.Id, selectedId, StringComparison.Ordinal))
                {
                    ArcWorkflowVectorHelper.AppendRoundedRect(selectedNodes, rx, ry, rw, rh, 2f);
                }
                else
                {
                    ArcWorkflowVectorHelper.AppendRoundedRect(normalNodes, rx, ry, rw, rh, 2f);
                }
            }

            var normalPath = normalNodes.Build();
            if (normalPath.VerbCount > 0)
            {
                layers.Add(ArcWorkflowVectorHelper.CreateFillLayer(normalPath, w, h, token.MinimapNodeFill));
            }

            var selPath = selectedNodes.Build();
            if (selPath.VerbCount > 0)
            {
                layers.Add(ArcWorkflowVectorHelper.CreateFillLayer(selPath, w, h, token.MinimapNodeSelectedFill));
            }
        }

        // Viewport frame rectangle
        var zoom = ResolvedZoom;
        var panX = ArcWorkflowVectorHelper.SanitizeCoordinate(PanX);
        var panY = ArcWorkflowVectorHelper.SanitizeCoordinate(PanY);
        var vpWorldX = -panX / zoom;
        var vpWorldY = -panY / zoom;
        var vpWorldW = ResolvedCanvasWidth / zoom;
        var vpWorldH = ResolvedCanvasHeight / zoom;

        var vx = map.OffsetX + ((vpWorldX - map.MinX) * map.Scale);
        var vy = map.OffsetY + ((vpWorldY - map.MinY) * map.Scale);
        var vw = MathF.Max(8f, vpWorldW * map.Scale);
        var vh = MathF.Max(6f, vpWorldH * map.Scale);

        var vpBuilder = new VectorPathBuilder(12);
        ArcWorkflowVectorHelper.AppendRoundedRect(vpBuilder, vx, vy, vw, vh, 2f);
        layers.Add(ArcWorkflowVectorHelper.CreateFillLayer(
            vpBuilder.Build(),
            w,
            h,
            token.MinimapViewportFill,
            strokeColor: token.MinimapViewportStroke,
            strokeWidth: 1.5f));

        VectorPathTable.For(arena).Set(arena, MinimapPathNode, new NodeVectorPathSpec(layers.ToArray()));
    }

    private (float MinX, float MinY, float Scale, float OffsetX, float OffsetY) ComputeTransform()
    {
        var w = ResolvedWidth;
        var h = ResolvedHeight;
        var cw = ResolvedCanvasWidth;
        var ch = ResolvedCanvasHeight;
        var panX = ArcWorkflowVectorHelper.SanitizeCoordinate(PanX);
        var panY = ArcWorkflowVectorHelper.SanitizeCoordinate(PanY);
        var zoom = ResolvedZoom;

        var (minX, minY, maxX, maxY) = ArcWorkflowVectorHelper.ComputeWorldBounds(Nodes, cw, ch, panX, panY, zoom);
        var worldW = MathF.Max(1f, maxX - minX);
        var worldH = MathF.Max(1f, maxY - minY);
        var availW = MathF.Max(1f, w - (InnerPadding * 2f));
        var availH = MathF.Max(1f, h - (InnerPadding * 2f));
        var scale = MathF.Min(availW / worldW, availH / worldH);
        var offsetX = InnerPadding + ((availW - (worldW * scale)) * 0.5f);
        var offsetY = InnerPadding + ((availH - (worldH * scale)) * 0.5f);

        return (minX, minY, scale, offsetX, offsetY);
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        evt.StopPropagation();
        _isDragging = true;
        if (MountedArena is { } arena && !_hostNode.IsNone && arena.IsAlive(_hostNode))
        {
            _capturedPointerId = evt.PointerId;
            arena.SetPointerCapture(_hostNode, evt.PointerId);
        }
        NavigateFromEvent(evt);
    }

    private void HandlePointerMove(RoutedEvent evt)
    {
        if (!_isDragging) return;
        evt.StopPropagation();
        NavigateFromEvent(evt);
    }

    private void HandlePointerUp(RoutedEvent _) => EndDrag();

    private void HandlePointerCancel(RoutedEvent _) => EndDrag();

    private void EndDrag()
    {
        if (_capturedPointerId >= 0 && MountedArena is { } arena && !_hostNode.IsNone && arena.IsAlive(_hostNode))
        {
            arena.ReleasePointerCapture(_hostNode, _capturedPointerId);
        }
        _capturedPointerId = -1;
        _isDragging = false;
    }

    private void NavigateFromEvent(RoutedEvent evt)
    {
        var localX = evt.PointerX;
        var localY = evt.PointerY;
        if (MountedArena is { } arena && !_hostNode.IsNone && arena.IsAlive(_hostNode))
        {
            var box = OverlayPositioner.ComputeNodeViewportRect(arena, _hostNode);
            localX -= box.X;
            localY -= box.Y;
        }
        _ = NavigateToLocalPoint(localX, localY);
    }

    private void BumpThemeRevision(uint themeHash)
    {
        if (_lastThemeHash != themeHash)
        {
            _lastThemeHash = themeHash;
            _themeRevision.Value = _themeRevision.Peek() + 1;
        }
    }

    private ArcWorkflowToken ResolveCurrentToken()
    {
        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        return ArcWorkflowToken.FromTheme(in theme, cfg, out _);
    }
}
