using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// iOS-style vertical wheel selector (<c>ArcMobileWheelPicker.wowui</c> + <c>ArcMobileWheelPicker.wowui.cs</c>)
/// centered on the selected option with stepped opacity bands, touch drag/scroll wheel stepping,
/// keyboard navigation, and programmatic <see cref="SelectNext"/>, <see cref="SelectPrevious"/>,
/// and <see cref="SelectIndex"/> methods.
/// </summary>
public partial class ArcMobileWheelPicker
{
    private const float DragStepPx = 28f;

    internal sealed record WheelSlotRow(int SlotKey, int OptionIndex, string Label, int Distance, bool IsValid);

    private NodeId _viewportNode = NodeId.None;
    private bool _dragging;
    private bool _didDrag;
    private int _activePointerId = -1;
    private float _dragAnchorY;

    /// <summary>Effective odd visible row count clamped to <c>[1, 9]</c>.</summary>
    public int EffectiveVisibleRows
    {
        get
        {
            var clamped = Math.Clamp(VisibleRows, 1, 9);
            return clamped % 2 == 0 ? clamped + 1 : clamped;
        }
    }

    /// <summary>Clamped active option index, or <c>-1</c> when <see cref="Options"/> is empty.</summary>
    public int EffectiveSelectedIndex
    {
        get
        {
            var opts = Options;
            if (opts is null || opts.Count == 0) return -1;
            return Math.Clamp(SelectedIndex, 0, opts.Count - 1);
        }
    }

    /// <summary>Currently selected option text, or <see langword="null"/> when no options exist.</summary>
    public string? SelectedOption
    {
        get
        {
            var opts = Options;
            var idx = EffectiveSelectedIndex;
            return opts is not null && idx >= 0 && idx < opts.Count ? opts[idx] : null;
        }
    }

    private bool CanSelectPrevious => Options is { Count: > 0 } && EffectiveSelectedIndex > 0;
    private bool CanSelectNext => Options is { Count: > 0 } opts && EffectiveSelectedIndex < opts.Count - 1;

    internal WheelSlotRow[] VisibleSlots
    {
        get
        {
            var rows = EffectiveVisibleRows;
            var half = rows / 2;
            var opts = Options;
            var count = opts?.Count ?? 0;
            var center = count > 0 ? Math.Clamp(SelectedIndex, 0, count - 1) : 0;
            var result = new WheelSlotRow[rows];

            for (var slot = 0; slot < rows; slot++)
            {
                var offset = slot - half;
                var optIdx = center + offset;
                var valid = opts is not null && optIdx >= 0 && optIdx < count;
                result[slot] = new WheelSlotRow(
                    slot,
                    optIdx,
                    valid ? opts![optIdx] : string.Empty,
                    Math.Abs(offset),
                    valid);
            }

            return result;
        }
    }

    /// <summary>Advances selection to the next option when available.</summary>
    public void SelectNext()
    {
        var opts = Options;
        if (opts is null || opts.Count == 0) return;
        SelectIndex(EffectiveSelectedIndex + 1);
    }

    /// <summary>Moves selection to the previous option when available.</summary>
    public void SelectPrevious()
    {
        var opts = Options;
        if (opts is null || opts.Count == 0) return;
        SelectIndex(EffectiveSelectedIndex - 1);
    }

    /// <summary>Selects the option at <paramref name="index"/> (clamped to valid range) and raises <see cref="OnChange"/>.</summary>
    public void SelectIndex(int index)
    {
        var opts = Options;
        if (opts is null || opts.Count == 0) return;

        var prev = EffectiveSelectedIndex;
        var clamped = Math.Clamp(index, 0, opts.Count - 1);
        SelectedIndex = clamped;
        if (prev != clamped)
        {
            OnChange?.Invoke(clamped);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Title;
            _ = Options;
            _ = SelectedIndex;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        var vp = _viewportNode;
        if (!vp.IsNone && arena.IsAlive(vp))
        {
            void OnLostCapture(RoutedEvent _) => _dragging = false;
            arena.AddEventListener(vp, EventKind.LostPointerCapture, OnLostCapture);
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(vp))
                {
                    arena.RemoveEventListener(vp, EventKind.LostPointerCapture, OnLostCapture);
                }
            }));
        }

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcMobileToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: !string.IsNullOrEmpty(Title) ? Title : "Wheel picker",
            value: SelectedOption,
            isEnabled: true,
            isFocusable: true);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var opts = Options;
        if (opts is null || opts.Count == 0) return;

        var key = (VirtualKey)evt.KeyCode;
        switch (key)
        {
            case VirtualKey.Up:
            case VirtualKey.Left:
                evt.PreventDefault();
                SelectPrevious();
                break;
            case VirtualKey.Down:
            case VirtualKey.Right:
                evt.PreventDefault();
                SelectNext();
                break;
            case VirtualKey.Home:
                evt.PreventDefault();
                SelectIndex(0);
                break;
            case VirtualKey.End:
                evt.PreventDefault();
                SelectIndex(opts.Count - 1);
                break;
        }
    }

    private void HandleScroll(RoutedEvent evt)
    {
        if (evt.DeltaY > 0f)
        {
            SelectNext();
            evt.StopPropagation();
        }
        else if (evt.DeltaY < 0f)
        {
            SelectPrevious();
            evt.StopPropagation();
        }
    }

    private void HandleRowClick(int optionIndex)
    {
        if (_didDrag)
        {
            _didDrag = false;
            return;
        }
        SelectIndex(optionIndex);
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (evt.PointerButton != 0) return;
        _dragging = true;
        _didDrag = false;
        _activePointerId = evt.PointerId;
        _dragAnchorY = evt.PointerY;
        if (MountedArena is { } arena && !_viewportNode.IsNone && arena.IsAlive(_viewportNode))
        {
            arena.SetPointerCapture(_viewportNode, evt.PointerId);
        }
    }

    private void HandlePointerMove(RoutedEvent evt)
    {
        if (!_dragging || evt.PointerId != _activePointerId) return;
        var deltaY = evt.PointerY - _dragAnchorY;
        if (deltaY <= -DragStepPx)
        {
            _dragAnchorY = evt.PointerY;
            _didDrag = true;
            SelectNext();
        }
        else if (deltaY >= DragStepPx)
        {
            _dragAnchorY = evt.PointerY;
            _didDrag = true;
            SelectPrevious();
        }
    }

    private void HandlePointerUp(RoutedEvent evt)
    {
        if (!_dragging || evt.PointerId != _activePointerId) return;
        _dragging = false;
        if (MountedArena is { } arena && !_viewportNode.IsNone && arena.IsAlive(_viewportNode))
        {
            arena.ReleasePointerCapture(_viewportNode, evt.PointerId);
        }
    }

    private void HandlePointerCancel()
    {
        _dragging = false;
        _didDrag = false;
    }
}
