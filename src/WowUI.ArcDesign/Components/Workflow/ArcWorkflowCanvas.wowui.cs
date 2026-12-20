using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Interactive GPU node-graph workflow canvas (<c>ArcWorkflowCanvas.wowui</c> + <c>ArcWorkflowCanvas.wowui.cs</c>)
/// rendering a zoomed dot grid, cubic Bezier directed edges with arrowheads, and connector ports via
/// <see cref="VectorPathTable"/> alongside positioned interactive node cards with drag, pan, zoom,
/// layered DAG auto-arrange, and Undo/Redo history.
/// </summary>
public partial class ArcWorkflowCanvas
{
    private const int MaxHistoryDepth = 64;

    /// <summary>MIME format key for dragging palette nodes onto <see cref="ArcWorkflowCanvas"/>.</summary>
    public const string WorkflowNodeDragFormat = "application/x-wowui-workflow-node";

    private static long s_nextDroppedNodeSeq;

    internal sealed record ProjectedNode(
        ArcWorkflowNode Node,
        float ScreenX,
        float ScreenY,
        float ScreenWidth,
        float ScreenHeight,
        bool IsSelected,
        ColorRgba AccentColor);

    private readonly List<ArcWorkflowNode[]> _undoHistory = new(16);
    private readonly List<ArcWorkflowNode[]> _redoHistory = new(16);
    private readonly ArcScopedState<int> _historyRevision = new(0);
    private readonly ArcScopedState<int> _themeRevision = new(0);
    private readonly ArcScopedState<bool> _isDragOver = new(false);

    private NodeId _viewportNode = NodeId.None;
    private NodeId _canvasPathNode = NodeId.None;
    private uint _lastThemeHash;

    // Interactive drag / pan state
    private string? _draggingNodeId;
    private bool _isPanning;
    private bool _dragMoved;
    private float _pointerStartX;
    private float _pointerStartY;
    private float _originNodeX;
    private float _originNodeY;
    private float _originPanX;
    private float _originPanY;
    private ArcWorkflowNode[]? _dragStartSnapshot;

    /// <summary>Mounted outer viewport node.</summary>
    public NodeId ViewportNode => _viewportNode;

    /// <summary>Mounted GPU <see cref="VectorPathTable"/> node rendering dot grid, cubic Bezier edges, and ports.</summary>
    public NodeId CanvasPathNode => _canvasPathNode;

    /// <summary>True while a palette node or external OS file drag is hovering over this workflow canvas.</summary>
    public bool IsDragOver => _isDragOver.Value;

    /// <summary>Optional custom drop callback invoked with <c>(data, worldX, worldY)</c> before default node creation.</summary>
    public Action<DragDataTransfer, float, float>? OnExternalDrop { get; set; }

    /// <summary>True when at least one previous graph state can be restored via <see cref="Undo"/>.</summary>
    public bool CanUndo => _historyRevision.Value >= 0 && _undoHistory.Count > 0;

    /// <summary>True when at least one undone graph state can be reapplied via <see cref="Redo"/>.</summary>
    public bool CanRedo => _historyRevision.Value >= 0 && _redoHistory.Count > 0;

    /// <summary>Current workflow nodes snapshot.</summary>
    public IReadOnlyList<ArcWorkflowNode> CurrentNodes => Nodes ?? Array.Empty<ArcWorkflowNode>();

    /// <summary>Current workflow edges snapshot.</summary>
    public IReadOnlyList<ArcWorkflowEdge> CurrentEdges => Edges ?? Array.Empty<ArcWorkflowEdge>();

    private float ResolvedWidth => ArcWorkflowVectorHelper.SanitizeDimension(WidthPx, 720f, 120f);
    private float ResolvedHeight => ArcWorkflowVectorHelper.SanitizeDimension(HeightPx, 440f, 100f);
    private float ResolvedZoom => ArcWorkflowVectorHelper.SanitizeZoom(Zoom);

    internal ProjectedNode[] ProjectedNodes
    {
        get
        {
            _ = _themeRevision.Value;
            var list = Nodes;
            if (list is null || list.Count == 0) return Array.Empty<ProjectedNode>();

            var token = ResolveCurrentToken();
            var zoom = ResolvedZoom;
            var panX = ArcWorkflowVectorHelper.SanitizeCoordinate(PanX);
            var panY = ArcWorkflowVectorHelper.SanitizeCoordinate(PanY);
            var selected = SelectedNodeId;

            var result = new ProjectedNode[list.Count];
            for (var i = 0; i < list.Count; i++)
            {
                var n = list[i];
                var nx = ArcWorkflowVectorHelper.SanitizeCoordinate(n.X);
                var ny = ArcWorkflowVectorHelper.SanitizeCoordinate(n.Y);
                var nw = ArcWorkflowVectorHelper.ResolveNodeWidth(n);
                var nh = ArcWorkflowVectorHelper.ResolveNodeHeight(n);
                result[i] = new ProjectedNode(
                    Node: n,
                    ScreenX: nx * zoom + panX,
                    ScreenY: ny * zoom + panY,
                    ScreenWidth: nw * zoom,
                    ScreenHeight: nh * zoom,
                    IsSelected: string.Equals(n.Id, selected, StringComparison.Ordinal),
                    AccentColor: ArcWorkflowVectorHelper.ResolveNodeAccent(n, in token));
            }
            return result;
        }
    }

    /// <summary>Selects the node matching <paramref name="id"/> (or clears selection when <see langword="null"/>).</summary>
    public void SelectNode(string? id)
    {
        var prev = SelectedNodeId;
        SelectedNodeId = id;
        if (!string.Equals(prev, id, StringComparison.Ordinal))
        {
            OnNodeSelect?.Invoke(id);
        }
    }

    /// <summary>Appends <paramref name="node"/> to the workflow graph, records an undo entry, selects it, and invokes <see cref="OnGraphChanged"/>.</summary>
    public bool AddNode(ArcWorkflowNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        var list = Nodes ?? Array.Empty<ArcWorkflowNode>();
        PushUndoSnapshot(CopyNodes(list));
        var next = new ArcWorkflowNode[list.Count + 1];
        for (var i = 0; i < list.Count; i++) next[i] = list[i];
        next[list.Count] = node;
        Nodes = next;
        SelectNode(node.Id);
        NotifyGraphChanged(next);
        return true;
    }

    /// <summary>Converts window logical pointer coordinates into workflow canvas world coordinates.</summary>
    public (float WorldX, float WorldY) ScreenToWorld(float pointerX, float pointerY)
    {
        var localX = pointerX;
        var localY = pointerY;
        if (MountedArena is { } arena && !_viewportNode.IsNone && arena.IsAlive(_viewportNode))
        {
            var box = OverlayPositioner.ComputeNodeViewportRect(arena, _viewportNode);
            localX -= box.X;
            localY -= box.Y;
        }
        var zoom = ResolvedZoom;
        var panX = ArcWorkflowVectorHelper.SanitizeCoordinate(PanX);
        var panY = ArcWorkflowVectorHelper.SanitizeCoordinate(PanY);
        return ((localX - panX) / zoom, (localY - panY) / zoom);
    }

    /// <summary>
    /// Moves the node identified by <paramref name="id"/> to world coordinates (<paramref name="x"/>, <paramref name="y"/>),
    /// records an undo entry, and invokes <see cref="OnGraphChanged"/>.
    /// </summary>
    public bool MoveNode(string id, float x, float y)
    {
        if (string.IsNullOrEmpty(id) || !float.IsFinite(x) || !float.IsFinite(y)) return false;
        var list = Nodes;
        if (list is null || list.Count == 0) return false;

        var targetIndex = FindNodeIndex(list, id);
        if (targetIndex < 0) return false;

        PushUndoSnapshot(CopyNodes(list));
        var next = CopyNodes(list);
        next[targetIndex] = next[targetIndex] with { X = x, Y = y };
        Nodes = next;
        NotifyGraphChanged(next);
        return true;
    }

    /// <summary>
    /// Automatically arranges all nodes into a clean left-to-right layered DAG layout, records an undo entry,
    /// and invokes <see cref="OnGraphChanged"/>.
    /// </summary>
    public void AutoArrange()
    {
        var list = Nodes;
        if (list is null || list.Count == 0) return;

        PushUndoSnapshot(CopyNodes(list));
        var arranged = ArcWorkflowVectorHelper.AutoArrangeNodes(list, Edges);
        Nodes = arranged;
        NotifyGraphChanged(arranged);
    }

    /// <summary>Restores the previous graph node arrangement from the undo stack.</summary>
    public bool Undo()
    {
        if (_undoHistory.Count == 0) return false;
        var current = CopyNodes(Nodes ?? Array.Empty<ArcWorkflowNode>());
        _redoHistory.Add(current);

        var lastIdx = _undoHistory.Count - 1;
        var restored = _undoHistory[lastIdx];
        _undoHistory.RemoveAt(lastIdx);
        BumpHistoryRevision();

        Nodes = restored;
        NotifyGraphChanged(restored);
        return true;
    }

    /// <summary>Reapplies a previously undone graph node arrangement from the redo stack.</summary>
    public bool Redo()
    {
        if (_redoHistory.Count == 0) return false;
        var current = CopyNodes(Nodes ?? Array.Empty<ArcWorkflowNode>());
        _undoHistory.Add(current);

        var lastIdx = _redoHistory.Count - 1;
        var restored = _redoHistory[lastIdx];
        _redoHistory.RemoveAt(lastIdx);
        BumpHistoryRevision();

        Nodes = restored;
        NotifyGraphChanged(restored);
        return true;
    }

    /// <summary>Sets canvas zoom level clamped to <c>[0.25, 2.5]</c>.</summary>
    public void SetZoom(float z)
    {
        Zoom = ArcWorkflowVectorHelper.SanitizeZoom(z);
    }

    /// <summary>Translates the canvas viewport offset by (<paramref name="dx"/>, <paramref name="dy"/>) logical pixels.</summary>
    public void PanBy(float dx, float dy)
    {
        if (!float.IsFinite(dx) || !float.IsFinite(dy)) return;
        PanX = ArcWorkflowVectorHelper.SanitizeCoordinate(PanX) + dx;
        PanY = ArcWorkflowVectorHelper.SanitizeCoordinate(PanY) + dy;
    }

    /// <summary>Resets canvas pan to <c>(0, 0)</c> and zoom to <c>1.0</c>.</summary>
    public void ResetView()
    {
        PanX = 0f;
        PanY = 0f;
        Zoom = 1.0f;
    }

    /// <summary>Fits and centers all workflow nodes inside the viewport bounds with <paramref name="padding"/> pixels margin.</summary>
    public void FitView(float padding = 36f)
    {
        var list = Nodes;
        if (list is null || list.Count == 0)
        {
            ResetView();
            return;
        }

        var minX = float.PositiveInfinity;
        var minY = float.PositiveInfinity;
        var maxX = float.NegativeInfinity;
        var maxY = float.NegativeInfinity;

        for (var i = 0; i < list.Count; i++)
        {
            var n = list[i];
            var nx = ArcWorkflowVectorHelper.SanitizeCoordinate(n.X);
            var ny = ArcWorkflowVectorHelper.SanitizeCoordinate(n.Y);
            var nw = ArcWorkflowVectorHelper.ResolveNodeWidth(n);
            var nh = ArcWorkflowVectorHelper.ResolveNodeHeight(n);
            if (nx < minX) minX = nx;
            if (ny < minY) minY = ny;
            if (nx + nw > maxX) maxX = nx + nw;
            if (ny + nh > maxY) maxY = ny + nh;
        }

        var w = ResolvedWidth;
        var h = ResolvedHeight;
        var safePad = Math.Clamp(padding, 8f, MathF.Min(w, h) * 0.25f);
        var contentW = MathF.Max(1f, maxX - minX);
        var contentH = MathF.Max(1f, maxY - minY);

        var scaleX = (w - safePad * 2f) / contentW;
        var scaleY = (h - safePad * 2f) / contentH;
        var nextZoom = ArcWorkflowVectorHelper.SanitizeZoom(MathF.Min(1.25f, MathF.Min(scaleX, scaleY)));

        var cx = (minX + maxX) * 0.5f;
        var cy = (minY + maxY) * 0.5f;
        Zoom = nextZoom;
        PanX = w * 0.5f - cx * nextZoom;
        PanY = h * 0.5f - cy * nextZoom;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _historyRevision.Attach(ref disposables);
        _themeRevision.Attach(ref disposables);
        _isDragOver.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var pathNode = _canvasPathNode;
        var scheduler = ReactiveScheduler.Current;

        var vpNode = _viewportNode;
        if (!vpNode.IsNone && arena.IsAlive(vpNode))
        {
            void OnLostCapture(RoutedEvent _) => CancelActivePointerGesture();
            arena.AddEventListener(vpNode, EventKind.LostPointerCapture, OnLostCapture);
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(vpNode)) arena.RemoveEventListener(vpNode, EventKind.LostPointerCapture, OnLostCapture);
            }));
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Nodes;
            _ = Edges;
            _ = SelectedNodeId;
            _ = PanX;
            _ = PanY;
            _ = Zoom;
            _ = WidthPx;
            _ = HeightPx;
            _ = ShowGrid;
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
            _draggingNodeId = null;
            _isPanning = false;
            _dragStartSnapshot = null;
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
        var nodeCount = Nodes?.Count ?? 0;
        var edgeCount = Edges?.Count ?? 0;
        var value = string.Format(CultureInfo.InvariantCulture, "{0} nodes, {1} edges", nodeCount, edgeCount);
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Workflow canvas", value: value, isFocusable: true);
    }

    private void SyncVector(NodeArena arena)
    {
        if (_canvasPathNode.IsNone || !arena.IsAlive(_canvasPathNode)) return;

        var w = ResolvedWidth;
        var h = ResolvedHeight;
        var zoom = ResolvedZoom;
        var panX = ArcWorkflowVectorHelper.SanitizeCoordinate(PanX);
        var panY = ArcWorkflowVectorHelper.SanitizeCoordinate(PanY);
        var token = ResolveCurrentToken();

        var layers = new List<VectorPathLayer>(8);

        // 1. GPU Dot Grid
        if (ShowGrid)
        {
            var step = MathF.Max(6f, token.GridSpacing * zoom);
            while (step < 14f) step *= 2f;

            var startX = ((panX % step) + step) % step;
            var startY = ((panY % step) + step) % step;
            var cols = (int)((w - startX) / step) + 1;
            var rows = (int)((h - startY) / step) + 1;
            var dotRadius = Math.Clamp(1.25f * zoom, 0.9f, 2.0f);

            var gridBuilder = new VectorPathBuilder(Math.Min(cols * rows * 5, 16384));
            for (var gy = startY; gy <= h; gy += step)
            {
                for (var gx = startX; gx <= w; gx += step)
                {
                    ArcWorkflowVectorHelper.AppendCircle(gridBuilder, gx, gy, dotRadius);
                }
            }
            var gridPath = gridBuilder.Build();
            if (gridPath.VerbCount > 0)
            {
                layers.Add(ArcWorkflowVectorHelper.CreateFillLayer(gridPath, w, h, token.GridDotColor));
            }
        }

        // 2. GPU Cubic Bezier Directed Edges + Arrowheads + Connector Ports
        var nodes = Nodes;
        var edges = Edges;
        if (nodes is { Count: > 0 } && edges is { Count: > 0 })
        {
            var lookup = new Dictionary<string, ArcWorkflowNode>(nodes.Count, StringComparer.Ordinal);
            for (var i = 0; i < nodes.Count; i++)
            {
                if (!string.IsNullOrEmpty(nodes[i].Id) && !lookup.ContainsKey(nodes[i].Id))
                {
                    lookup[nodes[i].Id] = nodes[i];
                }
            }

            var selectedId = SelectedNodeId;
            var arrowSize = Math.Clamp(7.5f * zoom, 5f, 11f);
            var portRadius = Math.Clamp(3.5f * zoom, 2.5f, 5.5f);
            var baseStroke = Math.Clamp(token.EdgeStrokeWidth * zoom, 1.25f, 3.5f);

            var normalCurves = new VectorPathBuilder(edges.Count * 2);
            var normalArrows = new VectorPathBuilder(edges.Count * 4);
            var selectedCurves = new VectorPathBuilder(8);
            var selectedArrows = new VectorPathBuilder(16);
            var portsBuilder = new VectorPathBuilder(edges.Count * 10);
            var customLayers = new List<VectorPathLayer>(4);

            for (var i = 0; i < edges.Count; i++)
            {
                var edge = edges[i];
                if (!lookup.TryGetValue(edge.SourceNodeId, out var src)
                    || !lookup.TryGetValue(edge.TargetNodeId, out var dst))
                {
                    continue;
                }

                var sx = (ArcWorkflowVectorHelper.SanitizeCoordinate(src.X) + ArcWorkflowVectorHelper.ResolveNodeWidth(src)) * zoom + panX;
                var sy = (ArcWorkflowVectorHelper.SanitizeCoordinate(src.Y) + ArcWorkflowVectorHelper.ResolveNodeHeight(src) * 0.5f) * zoom + panY;
                var tx = ArcWorkflowVectorHelper.SanitizeCoordinate(dst.X) * zoom + panX;
                var ty = (ArcWorkflowVectorHelper.SanitizeCoordinate(dst.Y) + ArcWorkflowVectorHelper.ResolveNodeHeight(dst) * 0.5f) * zoom + panY;

                var ctrl = MathF.Max(42f * zoom, MathF.Min(160f * zoom, MathF.Abs(tx - sx) * 0.48f));
                var c1x = sx + ctrl;
                var c1y = sy;
                var c2x = tx - ctrl;
                var c2y = ty;

                var isSelectedEdge = !string.IsNullOrEmpty(selectedId)
                    && (string.Equals(edge.SourceNodeId, selectedId, StringComparison.Ordinal)
                        || string.Equals(edge.TargetNodeId, selectedId, StringComparison.Ordinal));

                if (edge.Color.HasValue && !isSelectedEdge)
                {
                    var customCurve = new VectorPathBuilder(4);
                    customCurve.MoveTo(sx, sy).CubicTo(c1x, c1y, c2x, c2y, tx, ty);
                    customLayers.Add(ArcWorkflowVectorHelper.CreateStrokeLayer(customCurve.Build(), w, h, edge.Color.Value, baseStroke));

                    var customArrow = new VectorPathBuilder(4);
                    ArcWorkflowVectorHelper.AppendArrowHead(customArrow, tx, ty, tx - c2x, ty - c2y, arrowSize);
                    customLayers.Add(ArcWorkflowVectorHelper.CreateFillLayer(customArrow.Build(), w, h, edge.Color.Value));
                }
                else if (isSelectedEdge)
                {
                    selectedCurves.MoveTo(sx, sy).CubicTo(c1x, c1y, c2x, c2y, tx, ty);
                    ArcWorkflowVectorHelper.AppendArrowHead(selectedArrows, tx, ty, tx - c2x, ty - c2y, arrowSize * 1.1f);
                }
                else
                {
                    normalCurves.MoveTo(sx, sy).CubicTo(c1x, c1y, c2x, c2y, tx, ty);
                    ArcWorkflowVectorHelper.AppendArrowHead(normalArrows, tx, ty, tx - c2x, ty - c2y, arrowSize);
                }

                ArcWorkflowVectorHelper.AppendCircle(portsBuilder, sx, sy, portRadius);
                ArcWorkflowVectorHelper.AppendCircle(portsBuilder, tx, ty, portRadius);
            }

            var normalPath = normalCurves.Build();
            if (normalPath.VerbCount > 0)
            {
                layers.Add(ArcWorkflowVectorHelper.CreateStrokeLayer(normalPath, w, h, token.EdgeColor, baseStroke));
                layers.Add(ArcWorkflowVectorHelper.CreateFillLayer(normalArrows.Build(), w, h, token.EdgeColor));
            }

            for (var i = 0; i < customLayers.Count; i++)
            {
                layers.Add(customLayers[i]);
            }

            var selPath = selectedCurves.Build();
            if (selPath.VerbCount > 0)
            {
                layers.Add(ArcWorkflowVectorHelper.CreateStrokeLayer(selPath, w, h, token.EdgeSelectedColor, baseStroke + 0.75f));
                layers.Add(ArcWorkflowVectorHelper.CreateFillLayer(selectedArrows.Build(), w, h, token.EdgeSelectedColor));
            }

            var portsPath = portsBuilder.Build();
            if (portsPath.VerbCount > 0)
            {
                layers.Add(ArcWorkflowVectorHelper.CreateFillLayer(
                    portsPath,
                    w,
                    h,
                    token.PortFillColor,
                    strokeColor: token.PortStrokeColor,
                    strokeWidth: 1.5f));
            }
        }

        VectorPathTable.For(arena).Set(arena, _canvasPathNode, new NodeVectorPathSpec(layers.ToArray()));
    }

    private static void HandleOverlaySlotPointerDown(RoutedEvent evt) => evt.StopPropagation();

    private void HandleCanvasPointerDown(RoutedEvent evt)
    {
        if (evt.PointerButton != 0) return;
        SelectNode(null);
        _draggingNodeId = null;
        _isPanning = true;
        _pointerStartX = evt.PointerX;
        _pointerStartY = evt.PointerY;
        _originPanX = ArcWorkflowVectorHelper.SanitizeCoordinate(PanX);
        _originPanY = ArcWorkflowVectorHelper.SanitizeCoordinate(PanY);
        if (MountedArena is { } arena && !_viewportNode.IsNone && arena.IsAlive(_viewportNode))
        {
            arena.SetPointerCapture(_viewportNode, evt.PointerId);
        }
    }

    private void HandleNodePointerDown(RoutedEvent evt, string nodeId)
    {
        evt.StopPropagation();
        SelectNode(nodeId);
        if (evt.PointerButton != 0) return;

        var list = Nodes;
        if (list is null) return;
        var idx = FindNodeIndex(list, nodeId);
        if (idx < 0) return;

        _isPanning = false;
        _draggingNodeId = nodeId;
        _dragMoved = false;
        _pointerStartX = evt.PointerX;
        _pointerStartY = evt.PointerY;
        _originNodeX = ArcWorkflowVectorHelper.SanitizeCoordinate(list[idx].X);
        _originNodeY = ArcWorkflowVectorHelper.SanitizeCoordinate(list[idx].Y);
        _dragStartSnapshot = CopyNodes(list);
        if (MountedArena is { } arena && !_viewportNode.IsNone && arena.IsAlive(_viewportNode))
        {
            arena.SetPointerCapture(_viewportNode, evt.PointerId);
        }
    }

    private void HandleNodeClick(RoutedEvent evt, string nodeId)
    {
        evt.StopPropagation();
        SelectNode(nodeId);
    }

    private void HandleCanvasPointerMove(RoutedEvent evt)
    {
        if (_draggingNodeId is { } nodeId)
        {
            var list = Nodes;
            if (list is null) return;
            var idx = FindNodeIndex(list, nodeId);
            if (idx < 0) return;

            var zoom = ResolvedZoom;
            var nextX = _originNodeX + (evt.PointerX - _pointerStartX) / zoom;
            var nextY = _originNodeY + (evt.PointerY - _pointerStartY) / zoom;
            if (MathF.Abs(nextX - list[idx].X) > 0.25f || MathF.Abs(nextY - list[idx].Y) > 0.25f)
            {
                _dragMoved = true;
                var next = CopyNodes(list);
                next[idx] = next[idx] with { X = nextX, Y = nextY };
                Nodes = next;
            }
        }
        else if (_isPanning)
        {
            PanX = _originPanX + (evt.PointerX - _pointerStartX);
            PanY = _originPanY + (evt.PointerY - _pointerStartY);
        }
    }

    private void HandleCanvasPointerUp(RoutedEvent evt)
    {
        if (MountedArena is { } arena && !_viewportNode.IsNone && arena.IsAlive(_viewportNode))
        {
            arena.ReleasePointerCapture(_viewportNode, evt.PointerId);
        }
        if (_draggingNodeId is not null)
        {
            if (_dragMoved && _dragStartSnapshot is not null)
            {
                PushUndoSnapshot(_dragStartSnapshot);
                NotifyGraphChanged(Nodes ?? Array.Empty<ArcWorkflowNode>());
            }
            _draggingNodeId = null;
            _dragMoved = false;
            _dragStartSnapshot = null;
        }
        _isPanning = false;
    }

    private void HandleCanvasPointerCancel(RoutedEvent _) => CancelActivePointerGesture();

    private void CancelActivePointerGesture()
    {
        _draggingNodeId = null;
        _dragMoved = false;
        _dragStartSnapshot = null;
        _isPanning = false;
    }

    private static bool CanAcceptDrop(DragDataTransfer? dt)
        => dt is not null
            && (dt.LocalPayload is ArcWorkflowNode
                || dt.HasFormat(WorkflowNodeDragFormat)
                || dt.HasFiles
                || dt.HasFormat(DragDataTransfer.TextPlainFormat));

    private void HandleCanvasDragEnter(RoutedEvent evt)
    {
        if (!CanAcceptDrop(evt.DataTransfer)) return;
        _isDragOver.Value = true;
        evt.DataTransfer!.DropEffect = DragDropEffect.Copy;
        evt.PreventDefault();
    }

    private void HandleCanvasDragOver(RoutedEvent evt)
    {
        if (!CanAcceptDrop(evt.DataTransfer))
        {
            _isDragOver.Value = false;
            return;
        }
        _isDragOver.Value = true;
        evt.DataTransfer!.DropEffect = DragDropEffect.Copy;
        evt.PreventDefault();
        evt.StopPropagation();
    }

    private void HandleCanvasDragLeave(RoutedEvent _) => _isDragOver.Value = false;

    private void HandleCanvasDrop(RoutedEvent evt)
    {
        _isDragOver.Value = false;
        if (!CanAcceptDrop(evt.DataTransfer)) return;
        var dt = evt.DataTransfer!;
        var (worldX, worldY) = ScreenToWorld(evt.PointerX, evt.PointerY);

        OnExternalDrop?.Invoke(dt, worldX, worldY);

        var created = new List<ArcWorkflowNode>(4);
        if (dt.LocalPayload is ArcWorkflowNode templateNode)
        {
            var id = string.IsNullOrWhiteSpace(templateNode.Id) || FindNodeIndex(CurrentNodes, templateNode.Id) >= 0
                ? $"wf-drop-{Interlocked.Increment(ref s_nextDroppedNodeSeq)}"
                : templateNode.Id;
            created.Add(templateNode with { Id = id, X = worldX, Y = worldY });
        }
        else if (dt.TryGetData(WorkflowNodeDragFormat, out var nodeTitle) && !string.IsNullOrWhiteSpace(nodeTitle))
        {
            var id = $"wf-drop-{Interlocked.Increment(ref s_nextDroppedNodeSeq)}";
            created.Add(new ArcWorkflowNode(id, nodeTitle.Trim(), worldX, worldY, Kind: ArcWorkflowNodeKind.Action, Badge: "Dropped"));
        }
        else if (dt.HasFiles)
        {
            for (var i = 0; i < dt.Files.Count; i++)
            {
                var file = dt.Files[i];
                var id = $"wf-file-{Interlocked.Increment(ref s_nextDroppedNodeSeq)}";
                var title = !string.IsNullOrWhiteSpace(file.Name) ? file.Name : file.Path;
                created.Add(new ArcWorkflowNode(
                    Id: id,
                    Title: title,
                    X: worldX + i * 24f,
                    Y: worldY + i * 24f,
                    Subtitle: file.Path,
                    Icon: ArcIconName.FileText,
                    Kind: ArcWorkflowNodeKind.Trigger,
                    Badge: "File"));
            }
        }
        else if (dt.TryGetData(DragDataTransfer.TextPlainFormat, out var text) && !string.IsNullOrWhiteSpace(text))
        {
            var id = $"wf-text-{Interlocked.Increment(ref s_nextDroppedNodeSeq)}";
            created.Add(new ArcWorkflowNode(id, text.Trim(), worldX, worldY, Kind: ArcWorkflowNodeKind.Action));
        }

        if (created.Count > 0)
        {
            var list = Nodes ?? Array.Empty<ArcWorkflowNode>();
            PushUndoSnapshot(CopyNodes(list));
            var next = new ArcWorkflowNode[list.Count + created.Count];
            for (var i = 0; i < list.Count; i++) next[i] = list[i];
            for (var i = 0; i < created.Count; i++) next[list.Count + i] = created[i];
            Nodes = next;
            SelectNode(created[0].Id);
            NotifyGraphChanged(next);
        }

        dt.DropEffect = DragDropEffect.Copy;
        evt.PreventDefault();
        evt.StopPropagation();
    }

    private void HandleCanvasScroll(RoutedEvent evt)
    {
        var delta = evt.DeltaY < 0f ? 0.1f : -0.1f;
        SetZoom(ResolvedZoom + delta);
        evt.PreventDefault();
        evt.StopPropagation();
    }

    private void HandleCanvasKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        var ctrl = (evt.Modifiers & KeyModifiers.Control) != 0;
        var shift = (evt.Modifiers & KeyModifiers.Shift) != 0;

        if (ctrl && key == VirtualKey.Z)
        {
            if (shift) Redo();
            else Undo();
            evt.PreventDefault();
            evt.StopPropagation();
            return;
        }

        if (ctrl && key == VirtualKey.Y)
        {
            Redo();
            evt.PreventDefault();
            evt.StopPropagation();
            return;
        }

        if (ctrl && key == VirtualKey.D0)
        {
            ResetView();
            evt.PreventDefault();
            evt.StopPropagation();
            return;
        }

        if (!string.IsNullOrEmpty(SelectedNodeId) && Nodes is { Count: > 0 } list)
        {
            var idx = FindNodeIndex(list, SelectedNodeId);
            if (idx >= 0)
            {
                var step = shift ? 24f : 8f;
                var cur = list[idx];
                switch (key)
                {
                    case VirtualKey.Left:
                        MoveNode(cur.Id, cur.X - step, cur.Y);
                        evt.PreventDefault();
                        evt.StopPropagation();
                        break;
                    case VirtualKey.Right:
                        MoveNode(cur.Id, cur.X + step, cur.Y);
                        evt.PreventDefault();
                        evt.StopPropagation();
                        break;
                    case VirtualKey.Up:
                        MoveNode(cur.Id, cur.X, cur.Y - step);
                        evt.PreventDefault();
                        evt.StopPropagation();
                        break;
                    case VirtualKey.Down:
                        MoveNode(cur.Id, cur.X, cur.Y + step);
                        evt.PreventDefault();
                        evt.StopPropagation();
                        break;
                }
            }
        }
    }

    private void PushUndoSnapshot(ArcWorkflowNode[] snapshot)
    {
        if (_undoHistory.Count >= MaxHistoryDepth)
        {
            _undoHistory.RemoveAt(0);
        }
        _undoHistory.Add(snapshot);
        _redoHistory.Clear();
        BumpHistoryRevision();
    }

    private void BumpHistoryRevision() => _historyRevision.Value = _historyRevision.Peek() + 1;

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

    private void NotifyGraphChanged(IReadOnlyList<ArcWorkflowNode> nodes)
        => OnGraphChanged?.Invoke(nodes, Edges ?? Array.Empty<ArcWorkflowEdge>());

    private static int FindNodeIndex(IReadOnlyList<ArcWorkflowNode> list, string id)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].Id, id, StringComparison.Ordinal)) return i;
        }
        return -1;
    }

    private static ArcWorkflowNode[] CopyNodes(IReadOnlyList<ArcWorkflowNode> src)
    {
        var copy = new ArcWorkflowNode[src.Count];
        for (var i = 0; i < src.Count; i++) copy[i] = src[i];
        return copy;
    }
}
