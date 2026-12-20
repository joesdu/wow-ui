using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Horizontal slide-across-track confirmation control (<c>ArcSlideToConfirm.wowui</c> + <c>ArcSlideToConfirm.wowui.cs</c>)
/// with pointer capture dragging, dynamic track fill, threshold auto-confirmation, keyboard stepping, and danger styling.
/// </summary>
public partial class ArcSlideToConfirm
{
    private const float DefaultTrackWidthPx = 248f;
    private const float ThumbSizePx = 34f;
    private const float TrackPadPx = 3f;
    private const float ConfirmThreshold = 0.92f;

    private readonly ArcScopedState<bool> _dragging = new(false);
    private NodeId _trackNode = NodeId.None;
    private NodeId _fillNode = NodeId.None;
    private int _capturedPointerId = -1;

    /// <summary>True while the slider handle is actively being dragged.</summary>
    public bool IsDragging => _dragging.Value;

    /// <summary>Normalized slide completion ratio clamped to <c>[0, 1]</c>.</summary>
    public float ClampedProgress => Confirmed ? 1f : ArcSpecialVectorHelper.Clamp01(Progress);

    /// <summary>Active label displayed inside the slide track.</summary>
    public string ActiveLabel => Confirmed ? ConfirmedLabel : Label;

    private float ThumbTranslateX
    {
        get
        {
            var travel = ComputeMaxTravelPx();
            return ClampedProgress * travel;
        }
    }

    /// <summary>Updates slide <see cref="Progress"/> clamped to <c>[0, 1]</c>, auto-confirming when reaching the threshold.</summary>
    public void SetProgress(float progress)
    {
        if (Confirmed) return;
        var clamped = ArcSpecialVectorHelper.Clamp01(progress);
        Progress = clamped;
        if (clamped >= ConfirmThreshold)
        {
            Confirm();
        }
    }

    /// <summary>Immediately completes confirmation, sets <see cref="Progress"/> to <c>1</c>, and invokes <see cref="OnConfirmed"/>.</summary>
    public void Confirm()
    {
        ReleaseCaptureIfHeld();
        _dragging.Value = false;
        Progress = 1f;
        if (Confirmed) return;
        Confirmed = true;
        OnConfirmed?.Invoke();
    }

    /// <summary>Resets <see cref="Confirmed"/> and <see cref="Progress"/> back to idle (<c>0</c>).</summary>
    public void Reset()
    {
        ReleaseCaptureIfHeld();
        _dragging.Value = false;
        Confirmed = false;
        Progress = 0f;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _dragging.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var track = _trackNode;
        var scheduler = ReactiveScheduler.Current;

        if (!track.IsNone && arena.IsAlive(track))
        {
            void OnLostCapture(RoutedEvent _)
            {
                _capturedPointerId = -1;
                if (_dragging.Peek() && !Confirmed)
                {
                    _dragging.Value = false;
                    Progress = 0f;
                }
            }
            arena.AddEventListener(track, EventKind.LostPointerCapture, OnLostCapture);
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(track)) arena.RemoveEventListener(track, EventKind.LostPointerCapture, OnLostCapture);
            }));
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Progress;
            _ = Confirmed;
            _ = Danger;
            _ = _dragging.Value;
            _ = Label;
            _ = ConfirmedLabel;
            SyncFillWidth(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            ReleaseCaptureIfHeld();
            _trackNode = NodeId.None;
            _fillNode = NodeId.None;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcSpecialToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        SyncFillWidth(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var pct = MathF.Round(ClampedProgress * 100f);
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Button,
            name: ActiveLabel,
            value: string.Create(CultureInfo.InvariantCulture, $"{pct:0}%"),
            isEnabled: true,
            isFocusable: true);
    }

    private float ComputeMaxTravelPx()
    {
        var width = DefaultTrackWidthPx;
        if (MountedArena is { } arena && !_trackNode.IsNone && arena.IsAlive(_trackNode))
        {
            var box = arena.GetBoxModel(_trackNode).BorderBox;
            if (box.Width > ThumbSizePx + TrackPadPx * 2f)
            {
                width = box.Width;
            }
        }
        return MathF.Max(1f, width - ThumbSizePx - TrackPadPx * 2f);
    }

    private float RatioFromPointer(RoutedEvent evt)
    {
        if (MountedArena is not { } arena || _trackNode.IsNone || !arena.IsAlive(_trackNode)) return 0f;
        var box = OverlayPositioner.ComputeNodeViewportRect(arena, _trackNode);
        var travel = MathF.Max(1f, (box.Width > ThumbSizePx ? box.Width : DefaultTrackWidthPx) - ThumbSizePx - TrackPadPx * 2f);
        var offset = evt.PointerX - (box.X + TrackPadPx + ThumbSizePx * 0.5f);
        return Math.Clamp(offset / travel, 0f, 1f);
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (Confirmed || evt.PointerButton != 0) return;
        // Require starting the drag on/near the thumb rather than single-clicking the far right end.
        if (MountedArena is { } arena && !_trackNode.IsNone && arena.IsAlive(_trackNode))
        {
            var box = OverlayPositioner.ComputeNodeViewportRect(arena, _trackNode);
            var thumbLeft = box.X + TrackPadPx + ThumbTranslateX;
            if (box.Width > ThumbSizePx && (evt.PointerX < thumbLeft - 12f || evt.PointerX > thumbLeft + ThumbSizePx + 18f))
            {
                return;
            }
            _dragging.Value = true;
            _capturedPointerId = evt.PointerId;
            arena.SetPointerCapture(_trackNode, evt.PointerId);
        }
        else
        {
            _dragging.Value = true;
        }
    }

    private void HandlePointerMove(RoutedEvent evt)
    {
        if (Confirmed || !_dragging.Peek()) return;
        SetProgress(RatioFromPointer(evt));
    }

    private void HandlePointerUp()
    {
        ReleaseCaptureIfHeld();
        if (!_dragging.Peek()) return;
        _dragging.Value = false;
        if (!Confirmed)
        {
            if (Progress >= ConfirmThreshold)
            {
                Confirm();
            }
            else
            {
                Progress = 0f;
            }
        }
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Escape)
        {
            evt.PreventDefault();
            Reset();
            return;
        }
        if (Confirmed) return;

        if (key == VirtualKey.Right)
        {
            evt.PreventDefault();
            SetProgress(ClampedProgress + 0.25f);
        }
        else if (key == VirtualKey.Left)
        {
            evt.PreventDefault();
            Progress = MathF.Max(0f, ClampedProgress - 0.25f);
        }
        else if (key == VirtualKey.End || key == VirtualKey.Enter)
        {
            evt.PreventDefault();
            Confirm();
        }
    }

    private void ReleaseCaptureIfHeld()
    {
        if (_capturedPointerId >= 0 && MountedArena is { } arena && !_trackNode.IsNone && arena.IsAlive(_trackNode))
        {
            arena.ReleasePointerCapture(_trackNode, _capturedPointerId);
        }
        _capturedPointerId = -1;
    }

    private void SyncFillWidth(NodeArena arena)
    {
        if (_fillNode.IsNone || !arena.IsAlive(_fillNode)) return;
        var pct = ClampedProgress * 100f;
        LayoutStyleTable.Edit(arena, _fillNode).Width = LayoutLength.Percent(pct);
        arena.MarkDirty(_fillNode, DirtyFlags.Layout | DirtyFlags.Paint);
    }
}
