using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Item descriptor rendered inside <see cref="ArcReorderableList"/>.</summary>
public sealed record ArcReorderableItem(
    string Key,
    string Label,
    string? Description = null,
    ArcIconName Icon = ArcIconName.None,
    bool Disabled = false);

/// <summary>
/// Interactive reorderable list (<c>ArcReorderableList.wowui</c> + <c>ArcReorderableList.wowui.cs</c>)
/// supporting Move Up/Down buttons, keyboard Alt+Up/Alt+Down shortcuts, pointer drag reordering,
/// and deterministic index-based <see cref="MoveItem"/> API.
/// </summary>
public partial class ArcReorderableList
{
    internal sealed record DisplayEntry(
        ArcReorderableItem Item,
        int Index,
        bool CanMoveUp,
        bool CanMoveDown,
        bool IsDragging);

    private readonly ArcScopedState<ArcReorderableItem[]> _localItems = new(Array.Empty<ArcReorderableItem>());
    private readonly ArcScopedState<int> _draggingIndex = new(-1);
    private IReadOnlyList<ArcReorderableItem>? _lastSyncedItems;
    private NodeId _listNode = NodeId.None;
    private int _capturedPointerId = -1;
    private float _dragStartY;

    /// <summary>Current ordered snapshot of items.</summary>
    public IReadOnlyList<ArcReorderableItem> CurrentItems => _localItems.Value;

    /// <summary>Index of the item currently being dragged, or <c>-1</c> when idle.</summary>
    public int DraggingIndex => _draggingIndex.Value;

    internal IReadOnlyList<DisplayEntry> DisplayEntries
    {
        get
        {
            var items = _localItems.Value;
            var dragIdx = _draggingIndex.Value;
            var result = new DisplayEntry[items.Length];
            for (var i = 0; i < items.Length; i++)
            {
                result[i] = new DisplayEntry(
                    items[i],
                    i,
                    CanMoveUp: i > 0,
                    CanMoveDown: i < items.Length - 1,
                    IsDragging: i == dragIdx);
            }
            return result;
        }
    }

    /// <summary>Moves the item at <paramref name="fromIndex"/> to <paramref name="toIndex"/> and fires <see cref="OnReorder"/>.</summary>
    public bool MoveItem(int fromIndex, int toIndex)
    {
        if (Disabled) return false;
        var current = _localItems.Peek();
        if ((uint)fromIndex >= (uint)current.Length || (uint)toIndex >= (uint)current.Length)
        {
            return false;
        }
        if (fromIndex == toIndex || current[fromIndex].Disabled)
        {
            return false;
        }

        var next = new ArcReorderableItem[current.Length];
        Array.Copy(current, next, current.Length);
        var moved = next[fromIndex];
        if (fromIndex < toIndex)
        {
            Array.Copy(next, fromIndex + 1, next, fromIndex, toIndex - fromIndex);
        }
        else
        {
            Array.Copy(next, toIndex, next, toIndex + 1, fromIndex - toIndex);
        }
        next[toIndex] = moved;

        _localItems.Value = next;
        OnReorder?.Invoke(next, fromIndex, toIndex);
        return true;
    }

    /// <summary>Begins pointer drag-reorder for <paramref name="index"/> at logical Y coordinate <paramref name="pointerY"/>.</summary>
    public bool BeginDrag(int index, float pointerY)
    {
        if (Disabled) return false;
        var current = _localItems.Peek();
        if ((uint)index >= (uint)current.Length || current[index].Disabled) return false;
        _draggingIndex.Value = index;
        _dragStartY = pointerY;
        return true;
    }

    /// <summary>Updates active pointer drag-reorder using logical Y coordinate <paramref name="pointerY"/>.</summary>
    public void UpdateDrag(float pointerY)
    {
        var currentIndex = _draggingIndex.Peek();
        if (currentIndex < 0 || Disabled) return;

        var rowHeight = Compact ? 34f : 44f;
        var delta = pointerY - _dragStartY;
        var step = (int)MathF.Truncate(delta / rowHeight);
        if (step == 0) return;

        var count = _localItems.Peek().Length;
        var targetIndex = Math.Clamp(currentIndex + step, 0, Math.Max(0, count - 1));
        if (targetIndex != currentIndex && MoveItem(currentIndex, targetIndex))
        {
            _draggingIndex.Value = targetIndex;
            _dragStartY += (targetIndex - currentIndex) * rowHeight;
        }
    }

    /// <summary>Ends any active pointer drag-reorder gesture.</summary>
    public void EndDrag()
    {
        if (_capturedPointerId >= 0 && MountedArena is { } arena && !_listNode.IsNone && arena.IsAlive(_listNode))
        {
            arena.ReleasePointerCapture(_listNode, _capturedPointerId);
            _capturedPointerId = -1;
        }
        if (_draggingIndex.Peek() >= 0)
        {
            _draggingIndex.Value = -1;
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _lastSyncedItems = Items;
        _localItems.Value = Items is not null ? [.. Items] : Array.Empty<ArcReorderableItem>();
        _localItems.Attach(ref disposables);
        _draggingIndex.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            var next = Items;
            if (!ReferenceEquals(next, _lastSyncedItems))
            {
                _lastSyncedItems = next;
                _localItems.Value = next is not null ? [.. next] : Array.Empty<ArcReorderableItem>();
            }
        }, scheduler));

        if (!_listNode.IsNone && arena.IsAlive(_listNode))
        {
            var listNode = _listNode;
            void OnLostCapture(RoutedEvent _) => EndDrag();
            arena.AddEventListener(listNode, EventKind.LostPointerCapture, OnLostCapture);
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(listNode))
                {
                    arena.RemoveEventListener(listNode, EventKind.LostPointerCapture, OnLostCapture);
                }
            }));
        }

        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.List, name: "Reorderable List", isEnabled: !Disabled);
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcTableToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    private void HandleGripPointerDown(RoutedEvent evt, int index)
    {
        evt.StopPropagation();
        if (BeginDrag(index, evt.PointerY) && MountedArena is { } arena && !_listNode.IsNone && arena.IsAlive(_listNode))
        {
            _capturedPointerId = evt.PointerId;
            arena.SetPointerCapture(_listNode, evt.PointerId);
        }
    }

    private void HandlePointerMove(RoutedEvent evt)
    {
        if (_draggingIndex.Peek() >= 0)
        {
            UpdateDrag(evt.PointerY);
        }
    }

    private void HandlePointerUp(RoutedEvent _) => EndDrag();

    private void HandlePointerCancel(RoutedEvent _) => EndDrag();

    private void HandleRowKeyDown(RoutedEvent evt, int index)
    {
        if (Disabled || (evt.Modifiers & KeyModifiers.Alt) == 0) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Up && MoveItem(index, index - 1))
        {
            evt.PreventDefault();
        }
        else if (key == VirtualKey.Down && MoveItem(index, index + 1))
        {
            evt.PreventDefault();
        }
    }
}
