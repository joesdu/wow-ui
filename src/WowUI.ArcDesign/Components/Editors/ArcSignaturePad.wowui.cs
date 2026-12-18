using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Single 2D point in canvas-local logical pixels within an <see cref="ArcSignatureStroke"/>.</summary>
public readonly record struct ArcStrokePoint(float X, float Y);

/// <summary>Single continuous freehand stroke captured by <see cref="ArcSignaturePad"/>.</summary>
public sealed record ArcSignatureStroke(IReadOnlyList<ArcStrokePoint> Points);

/// <summary>
/// Interactive freehand signature capture pad (<c>ArcSignaturePad.wowui</c> + <c>ArcSignaturePad.wowui.cs</c>)
/// rendering live GPU <see cref="VectorPath"/> strokes via <see cref="VectorPathTable"/> with undo, clear,
/// pointer capture, and dark/light ink theme synchronization.
/// </summary>
public partial class ArcSignaturePad
{
    private readonly List<ArcSignatureStroke> _strokes = new();
    private readonly List<ArcStrokePoint> _activePoints = new();
    private readonly ArcScopedState<int> _strokeRevision = new(0);
    private IReadOnlyList<ArcSignatureStroke>? _lastSyncedStrokes;
    private NodeId _canvasNode = NodeId.None;
    private bool _isDrawing;
    private int _capturedPointerId = -1;

    /// <summary>Underlying <see cref="ElementTag.Path"/> canvas node hosting rendered GPU vector strokes.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Snapshot of all committed strokes.</summary>
    public IReadOnlyList<ArcSignatureStroke> CurrentStrokes
    {
        get
        {
            _ = _strokeRevision.Value;
            return _strokes.ToArray();
        }
    }

    /// <summary>True when no strokes (committed or in-progress) exist on the canvas.</summary>
    public bool IsEmpty
    {
        get
        {
            _ = _strokeRevision.Value;
            return _strokes.Count == 0 && _activePoints.Count == 0;
        }
    }

    internal float EffectiveWidthPx => float.IsFinite(WidthPx) && WidthPx > 32f ? WidthPx : 420f;
    internal float EffectiveHeightPx => float.IsFinite(HeightPx) && HeightPx > 32f ? HeightPx : 180f;

    internal string StrokeSummary
    {
        get
        {
            _ = _strokeRevision.Value;
            var count = _strokes.Count + (_activePoints.Count > 0 ? 1 : 0);
            if (count == 0) return "No strokes";
            return count == 1
                ? "1 stroke"
                : string.Create(CultureInfo.InvariantCulture, $"{count} strokes");
        }
    }

    /// <summary>Begins a new freehand stroke at canvas-local coordinates (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public void BeginStroke(float x, float y)
    {
        if (Disabled) return;
        _activePoints.Clear();
        _activePoints.Add(ClampPoint(x, y));
        _isDrawing = true;
        _strokeRevision.Value = _strokeRevision.Peek() + 1;
        SyncVectorCanvas();
    }

    /// <summary>Appends a canvas-local point to the currently active stroke.</summary>
    public void ExtendStroke(float x, float y)
    {
        if (!_isDrawing || Disabled) return;
        var pt = ClampPoint(x, y);
        if (_activePoints.Count > 0)
        {
            var prev = _activePoints[^1];
            var dx = pt.X - prev.X;
            var dy = pt.Y - prev.Y;
            if (dx * dx + dy * dy < 1f) return;
        }
        _activePoints.Add(pt);
        _strokeRevision.Value = _strokeRevision.Peek() + 1;
        SyncVectorCanvas();
    }

    /// <summary>Commits the currently active stroke and invokes <see cref="OnStrokesChanged"/>.</summary>
    public void EndStroke()
    {
        ReleaseCaptureIfNeeded();
        if (!_isDrawing) return;
        _isDrawing = false;

        if (_activePoints.Count > 0)
        {
            _strokes.Add(new ArcSignatureStroke(_activePoints.ToArray()));
            _activePoints.Clear();
            _strokeRevision.Value = _strokeRevision.Peek() + 1;
            SyncVectorCanvas();
            OnStrokesChanged?.Invoke(_strokes.ToArray());
        }
    }

    /// <summary>Appends a complete stroke programmatically and updates GPU vector geometry.</summary>
    public void AddStroke(ArcSignatureStroke stroke)
    {
        ArgumentNullException.ThrowIfNull(stroke);
        if (Disabled || stroke.Points.Count == 0) return;
        _strokes.Add(stroke);
        _strokeRevision.Value = _strokeRevision.Peek() + 1;
        SyncVectorCanvas();
        OnStrokesChanged?.Invoke(_strokes.ToArray());
    }

    /// <summary>Removes the most recently committed stroke and notifies listeners.</summary>
    public void Undo()
    {
        if (Disabled || _strokes.Count == 0) return;
        _strokes.RemoveAt(_strokes.Count - 1);
        _strokeRevision.Value = _strokeRevision.Peek() + 1;
        SyncVectorCanvas();
        OnStrokesChanged?.Invoke(_strokes.ToArray());
    }

    /// <summary>Clears all captured strokes and notifies listeners.</summary>
    public void Clear()
    {
        if (Disabled || (_strokes.Count == 0 && _activePoints.Count == 0)) return;
        _isDrawing = false;
        _activePoints.Clear();
        _strokes.Clear();
        _strokeRevision.Value = _strokeRevision.Peek() + 1;
        SyncVectorCanvas();
        OnStrokesChanged?.Invoke(Array.Empty<ArcSignatureStroke>());
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        SyncStrokesFromProp(Strokes);
        _strokeRevision.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            var next = Strokes;
            if (!ReferenceEquals(next, _lastSyncedStrokes))
            {
                SyncStrokesFromProp(next);
                _strokeRevision.Value = _strokeRevision.Peek() + 1;
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = _strokeRevision.Value;
            _ = StrokeWidth;
            _ = WidthPx;
            _ = HeightPx;
            SyncVectorCanvas();
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, theme =>
        {
            RecordTheme(in theme);
            SyncVectorCanvas();
        }));

        if (!_canvasNode.IsNone && arena.IsAlive(_canvasNode))
        {
            var canvas = _canvasNode;
            void OnLostCapture(RoutedEvent _) => EndStroke();
            arena.AddEventListener(canvas, EventKind.LostPointerCapture, OnLostCapture);
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(canvas))
                {
                    arena.RemoveEventListener(canvas, EventKind.LostPointerCapture, OnLostCapture);
                    VectorPathTable.TryGetFor(arena)?.Clear(arena, canvas);
                }
            }));
        }

        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Signature Pad", isEnabled: !Disabled);
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcEditorToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        SyncVectorCanvas();
    }

    private void SyncStrokesFromProp(IReadOnlyList<ArcSignatureStroke>? strokes)
    {
        _lastSyncedStrokes = strokes;
        _strokes.Clear();
        _activePoints.Clear();
        _isDrawing = false;
        if (strokes is not null)
        {
            for (var i = 0; i < strokes.Count; i++)
            {
                if (strokes[i] is { Points.Count: > 0 } s)
                {
                    _strokes.Add(s);
                }
            }
        }
    }

    private void SyncVectorCanvas()
    {
        if (MountedArena is not { } arena || _canvasNode.IsNone || !arena.IsAlive(_canvasNode))
        {
            return;
        }

        var path = BuildCombinedVectorPath();
        if (path.VerbCount == 0)
        {
            VectorPathTable.TryGetFor(arena)?.Clear(arena, _canvasNode);
            return;
        }

        var w = EffectiveWidthPx;
        var h = EffectiveHeightPx;
        var strokeW = float.IsFinite(StrokeWidth) && StrokeWidth > 0.25f ? StrokeWidth : 2.5f;
        var editorToken = ArcEditorToken.FromGlobal(CurrentArcToken);
        var layer = new VectorPathLayer(
            path,
            ViewBoxWidth: w,
            ViewBoxHeight: h,
            FillRgba: 0u,
            UseCurrentColorForFill: false,
            StrokeRgba: editorToken.InkColor.Packed,
            UseCurrentColorForStroke: false,
            StrokeWidth: strokeW,
            FillRule: VectorFillRule.NonZero,
            StrokeCap: VectorStrokeCap.Round,
            StrokeJoin: VectorStrokeJoin.Round);

        VectorPathTable.For(arena).SetLayer(arena, _canvasNode, in layer);
    }

    private VectorPath BuildCombinedVectorPath()
    {
        var totalPoints = _activePoints.Count;
        for (var i = 0; i < _strokes.Count; i++)
        {
            totalPoints += _strokes[i].Points.Count;
        }
        if (totalPoints == 0)
        {
            return VectorPath.Empty;
        }

        var builder = VectorPath.CreateBuilder(Math.Max(16, totalPoints));
        for (var i = 0; i < _strokes.Count; i++)
        {
            AppendStrokeToBuilder(builder, _strokes[i].Points);
        }
        if (_activePoints.Count > 0)
        {
            AppendStrokeToBuilder(builder, _activePoints);
        }
        return builder.Build();
    }

    private static void AppendStrokeToBuilder(VectorPathBuilder builder, IReadOnlyList<ArcStrokePoint> pts)
    {
        if (pts.Count == 0) return;
        var first = pts[0];
        builder.MoveTo(first.X, first.Y);
        if (pts.Count == 1)
        {
            builder.LineTo(first.X + 0.5f, first.Y + 0.5f);
            return;
        }
        if (pts.Count == 2)
        {
            builder.LineTo(pts[1].X, pts[1].Y);
            return;
        }

        for (var i = 1; i < pts.Count - 1; i++)
        {
            var cur = pts[i];
            var next = pts[i + 1];
            var midX = (cur.X + next.X) * 0.5f;
            var midY = (cur.Y + next.Y) * 0.5f;
            builder.QuadTo(cur.X, cur.Y, midX, midY);
        }
        var last = pts[^1];
        builder.LineTo(last.X, last.Y);
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var (lx, ly) = ToCanvasLocal(evt.PointerX, evt.PointerY);
        BeginStroke(lx, ly);
        if (MountedArena is { } arena && !_canvasNode.IsNone && arena.IsAlive(_canvasNode))
        {
            _capturedPointerId = evt.PointerId;
            arena.SetPointerCapture(_canvasNode, evt.PointerId);
        }
    }

    private void HandlePointerMove(RoutedEvent evt)
    {
        if (!_isDrawing || Disabled) return;
        var (lx, ly) = ToCanvasLocal(evt.PointerX, evt.PointerY);
        ExtendStroke(lx, ly);
    }

    private void HandlePointerUp(RoutedEvent _) => EndStroke();
    private void HandlePointerCancel(RoutedEvent _) => EndStroke();

    private void ReleaseCaptureIfNeeded()
    {
        if (_capturedPointerId >= 0 && MountedArena is { } arena && !_canvasNode.IsNone && arena.IsAlive(_canvasNode))
        {
            arena.ReleasePointerCapture(_canvasNode, _capturedPointerId);
            _capturedPointerId = -1;
        }
    }

    private (float X, float Y) ToCanvasLocal(float windowX, float windowY)
    {
        if (MountedArena is { } arena && !_canvasNode.IsNone && arena.IsAlive(_canvasNode))
        {
            var rect = OverlayPositioner.ComputeNodeViewportRect(arena, _canvasNode);
            return (windowX - rect.X, windowY - rect.Y);
        }
        return (windowX, windowY);
    }

    private ArcStrokePoint ClampPoint(float x, float y)
        => new(
            Math.Clamp(float.IsFinite(x) ? x : 0f, 0f, EffectiveWidthPx),
            Math.Clamp(float.IsFinite(y) ? y : 0f, 0f, EffectiveHeightPx));
}
