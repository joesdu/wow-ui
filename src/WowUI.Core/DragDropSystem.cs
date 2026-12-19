using System.Buffers;

namespace WowUI.Core;

/// <summary>Permitted or negotiated drag-and-drop transfer effects (aligned with Win32 OLE, Cocoa, Wayland, and HTML5 DnD).</summary>
[Flags]
public enum DragDropEffect : byte
{
    None = 0,
    Copy = 1 << 0,
    Move = 1 << 1,
    Link = 1 << 2,
    All = Copy | Move | Link
}

/// <summary>Origin of an active drag-and-drop operation.</summary>
public enum DragDropOrigin : byte
{
    /// <summary>Initiated inside this WowUI window via pointer drag on a draggable node.</summary>
    Internal = 0,
    /// <summary>Initiated outside this window by the OS desktop shell or browser.</summary>
    ExternalOs = 1
}

/// <summary>Immutable descriptor for a file dropped from the OS shell or browser into a WowUI window.</summary>
public sealed record DroppedFile(
    string Path,
    string Name,
    long SizeBytes = 0,
    string? ContentType = null,
    byte[]? ContentBytes = null)
{
    /// <summary>Builds a <see cref="DroppedFile"/> from a local filesystem path, probing file length safely when accessible.</summary>
    public static DroppedFile FromLocalPath(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var trimmed = filePath.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
        var name = System.IO.Path.GetFileName(trimmed);
        long size = 0;
        try
        {
            var info = new FileInfo(filePath);
            if (info.Exists)
            {
                size = info.Length;
            }
        }
        catch
        {
            // Ignore inaccessible filesystem metadata; path remains valid.
        }

        return new DroppedFile(filePath, string.IsNullOrEmpty(name) ? filePath : name, size);
    }
}

/// <summary>
/// Zero-reflection drag-and-drop payload bag attached to <see cref="RoutedEvent.DataTransfer"/>, supporting
/// MIME-keyed string data, typed in-process <see cref="LocalPayload"/> objects, and OS/Browser <see cref="Files"/>.
/// </summary>
public sealed class DragDataTransfer
{
    public const string TextPlainFormat = "text/plain";
    public const string UriListFormat = "text/uri-list";

    private Dictionary<string, string>? _data;

    public DragDataTransfer(
        DragDropOrigin origin,
        NodeId sourceNode = default,
        DragDropEffect allowedEffects = DragDropEffect.All,
        IReadOnlyList<DroppedFile>? files = null)
    {
        Origin = origin;
        SourceNode = sourceNode;
        AllowedEffects = allowedEffects;
        Files = files is { Count: > 0 } ? files : Array.Empty<DroppedFile>();
    }

    /// <summary>Whether this drag originated inside the current WowUI tree or from the OS/Browser.</summary>
    public DragDropOrigin Origin { get; }

    /// <summary>Source node that started an internal drag, or <see cref="NodeId.None"/> for external OS drops.</summary>
    public NodeId SourceNode { get; }

    /// <summary>Effects permitted by the drag source.</summary>
    public DragDropEffect AllowedEffects { get; set; }

    /// <summary>Effect negotiated by the current drop target during <see cref="EventKind.DragOver"/> or <see cref="EventKind.Drop"/>.</summary>
    public DragDropEffect DropEffect { get; set; }

    /// <summary>External files carried by this drag operation (empty for in-app drags unless explicitly populated).</summary>
    public IReadOnlyList<DroppedFile> Files { get; }

    /// <summary>True when at least one external file is present in <see cref="Files"/>.</summary>
    public bool HasFiles => Files.Count > 0;

    /// <summary>Optional zero-reflection typed C# payload for rich in-process drags (e.g. dock pane, workflow node, grid column).</summary>
    public object? LocalPayload { get; set; }

    /// <summary>Optional human-readable drag badge text set by the source during <see cref="EventKind.DragStart"/>.</summary>
    public string? DragPreviewText { get; set; }

    /// <summary>Registered string data formats.</summary>
    public IReadOnlyCollection<string> Formats => _data is not null ? _data.Keys : Array.Empty<string>();

    /// <summary>Stores a string payload under <paramref name="format"/> (case-insensitive MIME or custom key).</summary>
    public void SetData(string format, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(format);
        ArgumentNullException.ThrowIfNull(value);
        _data ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        _data[format] = value;
    }

    /// <summary>Attempts to retrieve the string payload registered under <paramref name="format"/>.</summary>
    public bool TryGetData(string format, out string value)
    {
        if (!string.IsNullOrEmpty(format) && _data is not null && _data.TryGetValue(format, out var found))
        {
            value = found;
            return true;
        }
        value = string.Empty;
        return false;
    }

    /// <summary>Returns the string payload registered under <paramref name="format"/>, or empty string when absent.</summary>
    public string GetData(string format) => TryGetData(format, out var value) ? value : string.Empty;

    /// <summary>Returns <see langword="true"/> if string data exists for <paramref name="format"/>.</summary>
    public bool HasFormat(string format)
        => !string.IsNullOrEmpty(format) && _data is not null && _data.ContainsKey(format);

    /// <summary>Clears all stored string format entries.</summary>
    public void ClearData() => _data?.Clear();

    /// <summary>Creates a <see cref="DragDataTransfer"/> for an in-app drag initiated by <paramref name="sourceNode"/>.</summary>
    public static DragDataTransfer CreateInternal(
        NodeId sourceNode,
        string? format = null,
        string? data = null,
        object? localPayload = null,
        DragDropEffect allowedEffects = DragDropEffect.Move)
    {
        var dt = new DragDataTransfer(DragDropOrigin.Internal, sourceNode, allowedEffects)
        {
            LocalPayload = localPayload
        };
        if (!string.IsNullOrWhiteSpace(format) && data is not null)
        {
            dt.SetData(format, data);
        }
        return dt;
    }

    /// <summary>Creates a <see cref="DragDataTransfer"/> carrying OS or Browser dropped files.</summary>
    public static DragDataTransfer CreateExternalFiles(
        IReadOnlyList<DroppedFile> files,
        DragDropEffect allowedEffects = DragDropEffect.Copy)
    {
        ArgumentNullException.ThrowIfNull(files);
        return new DragDataTransfer(DragDropOrigin.ExternalOs, NodeId.None, allowedEffects, files);
    }

    /// <summary>Creates a <see cref="DragDataTransfer"/> carrying external plain Unicode text.</summary>
    public static DragDataTransfer CreateExternalText(
        string text,
        DragDropEffect allowedEffects = DragDropEffect.Copy)
    {
        ArgumentNullException.ThrowIfNull(text);
        var dt = new DragDataTransfer(DragDropOrigin.ExternalOs, NodeId.None, allowedEffects);
        dt.SetData(TextPlainFormat, text);
        return dt;
    }

    /// <summary>
    /// Computes the negotiated <see cref="DragDropEffect"/> from <see cref="DropEffect"/>,
    /// <see cref="AllowedEffects"/>, and whether the drop target called <see cref="RoutedEvent.PreventDefault"/>.
    /// </summary>
    internal DragDropEffect ResolveEffectiveEffect(bool defaultPrevented)
    {
        var requested = DropEffect;
        if (requested != DragDropEffect.None)
        {
            var masked = AllowedEffects != DragDropEffect.None ? (requested & AllowedEffects) : requested;
            if (masked != DragDropEffect.None)
            {
                return PickSingleEffect(masked, Origin);
            }
            return DragDropEffect.None;
        }

        if (!defaultPrevented)
        {
            return DragDropEffect.None;
        }

        return PickSingleEffect(AllowedEffects == DragDropEffect.None ? DragDropEffect.Copy : AllowedEffects, Origin);
    }

    private static DragDropEffect PickSingleEffect(DragDropEffect mask, DragDropOrigin origin)
    {
        if (origin == DragDropOrigin.Internal)
        {
            if ((mask & DragDropEffect.Move) != 0) return DragDropEffect.Move;
            if ((mask & DragDropEffect.Copy) != 0) return DragDropEffect.Copy;
            if ((mask & DragDropEffect.Link) != 0) return DragDropEffect.Link;
        }
        else
        {
            if ((mask & DragDropEffect.Copy) != 0) return DragDropEffect.Copy;
            if ((mask & DragDropEffect.Move) != 0) return DragDropEffect.Move;
            if ((mask & DragDropEffect.Link) != 0) return DragDropEffect.Link;
        }
        return DragDropEffect.None;
    }
}

/// <summary>Pure zero-reflection helpers for drag-and-drop list/tab/column reordering.</summary>
public static class DragDropReorder
{
    /// <summary>Returns a new array with the item at <paramref name="fromIndex"/> moved to <paramref name="toIndex"/>.</summary>
    public static T[] MoveItem<T>(IReadOnlyList<T> items, int fromIndex, int toIndex)
    {
        ArgumentNullException.ThrowIfNull(items);
        var count = items.Count;
        if (count == 0) return Array.Empty<T>();

        var src = Math.Clamp(fromIndex, 0, count - 1);
        var dst = Math.Clamp(toIndex, 0, count - 1);
        var result = new T[count];
        if (src == dst)
        {
            for (var i = 0; i < count; i++) result[i] = items[i];
            return result;
        }

        var item = items[src];
        if (src < dst)
        {
            for (var i = 0; i < src; i++) result[i] = items[i];
            for (var i = src; i < dst; i++) result[i] = items[i + 1];
            result[dst] = item;
            for (var i = dst + 1; i < count; i++) result[i] = items[i];
        }
        else
        {
            for (var i = 0; i < dst; i++) result[i] = items[i];
            result[dst] = item;
            for (var i = dst + 1; i <= src; i++) result[i] = items[i - 1];
            for (var i = src + 1; i < count; i++) result[i] = items[i];
        }
        return result;
    }

    /// <summary>
    /// Computes the target insertion index when dropping onto the item at <paramref name="targetIndex"/>
    /// whose layout bounds are <paramref name="targetBox"/> (before midpoint =&gt; <paramref name="targetIndex"/>,
    /// after midpoint =&gt; <paramref name="targetIndex"/> + 1, clamped to <c>[0, itemCount]</c>).
    /// </summary>
    public static int ComputeInsertionIndex(
        LayoutRect targetBox,
        float pointerX,
        float pointerY,
        bool horizontal,
        int targetIndex,
        int itemCount)
    {
        if (itemCount <= 0) return 0;
        var clampedTarget = Math.Clamp(targetIndex, 0, itemCount - 1);
        var midpoint = horizontal
            ? targetBox.X + targetBox.Width * 0.5f
            : targetBox.Y + targetBox.Height * 0.5f;
        var coord = horizontal ? pointerX : pointerY;
        var raw = coord >= midpoint ? clampedTarget + 1 : clampedTarget;
        return Math.Clamp(raw, 0, itemCount);
    }
}

/// <summary>
/// Per-window coordinator orchestrating both pointer-initiated cross-node drag-and-drop and OS/Browser external
/// drag-and-drop through WowUI's 3-phase <see cref="RoutedEvent"/> pipeline with flicker-free ancestor-diff
/// <see cref="ElementStateFlags.DragOver"/> tracking.
/// </summary>
public sealed class DragDropCoordinator
{
    private readonly NodeArena _arena;
    private readonly Func<float, float, NodeId> _hitTest;
    private readonly NodeId _root;
    private readonly List<NodeId> _dragOverChain = new(16);

    private NodeId _pendingSource = NodeId.None;
    private float _pendingStartX;
    private float _pendingStartY;

    private bool _isDragging;
    private bool _isExternalDrag;
    private NodeId _dragSource = NodeId.None;
    private NodeId _currentDropTarget = NodeId.None;
    private DragDataTransfer? _activeData;
    private DragDropEffect _currentEffect = DragDropEffect.None;

    public DragDropCoordinator(
        NodeArena arena,
        Func<float, float, NodeId> hitTest,
        NodeId root,
        float dragThresholdPx = 5f)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(hitTest);
        _arena = arena;
        _hitTest = hitTest;
        _root = root;
        DragThresholdPx = MathF.Max(1f, dragThresholdPx);
    }

    /// <summary>Minimum logical pointer displacement required to initiate an internal drag gesture.</summary>
    public float DragThresholdPx { get; set; }

    /// <summary>True while either an internal node drag or external OS drag session is active.</summary>
    public bool IsDragging => _isDragging;

    /// <summary>True when the active drag session originated from an external OS/Browser drag source.</summary>
    public bool IsExternalDrag => _isDragging && _isExternalDrag;

    /// <summary>True when a draggable node is armed on pointer-down and waiting to exceed <see cref="DragThresholdPx"/>.</summary>
    public bool HasPendingDrag => !_pendingSource.IsNone;

    /// <summary>Active internal drag source node, or <see cref="NodeId.None"/>.</summary>
    public NodeId DragSourceNode => _dragSource;

    /// <summary>Most recently hit node under the drag cursor.</summary>
    public NodeId CurrentDropTarget => _currentDropTarget;

    /// <summary>Active <see cref="DragDataTransfer"/> payload while <see cref="IsDragging"/> is true.</summary>
    public DragDataTransfer? ActiveData => _activeData;

    /// <summary>Most recently negotiated <see cref="DragDropEffect"/> from the hovered drop target.</summary>
    public DragDropEffect CurrentEffect => _currentEffect;

    /// <summary>Arms a potential internal drag when pressing a draggable node or ancestor with a <see cref="EventKind.DragStart"/> listener.</summary>
    public void OnPointerDown(NodeId hitNode, float x, float y, KeyModifiers modifiers = KeyModifiers.None)
    {
        _ = modifiers;
        if (_isDragging) return;

        var candidate = FindDraggableAncestor(hitNode);
        _pendingSource = candidate;
        _pendingStartX = x;
        _pendingStartY = y;
    }

    /// <summary>
    /// Advances an armed or active internal drag on pointer movement.
    /// Returns <see langword="true"/> when an internal drag session is active and handled this move.
    /// </summary>
    public bool OnPointerMove(NodeId hitNode, float x, float y, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (_isDragging && !_isExternalDrag)
        {
            StepActiveDrag(hitNode, x, y, modifiers);
            return true;
        }

        if (_pendingSource.IsNone) return false;
        if (!_arena.IsAlive(_pendingSource))
        {
            _pendingSource = NodeId.None;
            return false;
        }

        var dx = x - _pendingStartX;
        var dy = y - _pendingStartY;
        var threshold = DragThresholdPx;
        if (dx * dx + dy * dy < threshold * threshold)
        {
            return false;
        }

        var source = _pendingSource;
        _pendingSource = NodeId.None;

        var data = new DragDataTransfer(DragDropOrigin.Internal, source, DragDropEffect.Move);
        var startEvt = new RoutedEvent(EventKind.DragStart, source, bubbles: true, cancelable: true)
        {
            PointerX = _pendingStartX,
            PointerY = _pendingStartY,
            Modifiers = modifiers,
            DataTransfer = data
        };
        _ = _arena.DispatchEvent(startEvt);
        if (startEvt.IsDefaultPrevented || !_arena.IsAlive(source))
        {
            return false;
        }

        _isDragging = true;
        _isExternalDrag = false;
        _dragSource = source;
        _activeData = data;
        _currentEffect = DragDropEffect.None;
        _arena.SetStateFlag(source, ElementStateFlags.Dragging, true);

        StepActiveDrag(hitNode, x, y, modifiers);
        return true;
    }

    /// <summary>
    /// Completes an active internal drag on pointer release, dispatching <see cref="EventKind.Drop"/> (when accepted)
    /// followed by <see cref="EventKind.DragEnd"/>. Returns <see langword="true"/> when a drag session ended so
    /// callers can suppress synthetic <see cref="EventKind.Click"/> generation.
    /// </summary>
    public bool OnPointerUp(NodeId hitNode, float x, float y, KeyModifiers modifiers = KeyModifiers.None)
    {
        _pendingSource = NodeId.None;
        if (!_isDragging || _isExternalDrag) return false;

        var source = _dragSource;
        var data = _activeData!;
        var target = ResolveTargetNode(hitNode);

        // Run a final DragOver evaluation at release coordinates so fast drags that jump straight onto a target succeed.
        UpdateDragOverChain(target, x, y, modifiers, data);
        var effect = EvaluateDragOver(target, x, y, modifiers, data);
        _currentEffect = effect;
        data.DropEffect = effect;

        if (effect != DragDropEffect.None && !target.IsNone && _arena.IsAlive(target))
        {
            var dropEvt = new RoutedEvent(EventKind.Drop, target, bubbles: true, cancelable: true)
            {
                PointerX = x,
                PointerY = y,
                Modifiers = modifiers,
                DataTransfer = data
            };
            _ = _arena.DispatchEvent(dropEvt);
            effect = data.ResolveEffectiveEffect(dropEvt.IsDefaultPrevented || dropEvt.Handled || effect != DragDropEffect.None);
            data.DropEffect = effect;
        }
        else
        {
            data.DropEffect = DragDropEffect.None;
        }

        ClearDragOverFlags(dispatchLeave: false, x, y, modifiers, data);
        FinishInternalDrag(source, x, y, modifiers, data);
        return true;
    }

    /// <summary>Cancels any active internal or external drag session (e.g. on Escape key or lost pointer capture).</summary>
    public bool CancelActiveDrag()
    {
        _pendingSource = NodeId.None;
        if (!_isDragging) return false;

        var wasExternal = _isExternalDrag;
        var source = _dragSource;
        var data = _activeData;
        if (data is not null)
        {
            data.DropEffect = DragDropEffect.None;
        }

        ClearDragOverFlags(dispatchLeave: true, 0f, 0f, KeyModifiers.None, data);
        if (wasExternal)
        {
            ResetSessionState();
        }
        else
        {
            FinishInternalDrag(source, 0f, 0f, KeyModifiers.None, data);
        }
        return true;
    }

    /// <summary>Handles an external OS/Browser drag entering the window at logical coordinates (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public DragDropEffect HandleExternalDragEnter(float x, float y, DragDataTransfer data, KeyModifiers modifiers = KeyModifiers.None)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (_isDragging && !_isExternalDrag)
        {
            _ = CancelActiveDrag();
        }

        _isDragging = true;
        _isExternalDrag = true;
        _dragSource = NodeId.None;
        _activeData = data;
        return StepExternalDrag(x, y, data, modifiers);
    }

    /// <summary>Handles an external OS/Browser drag moving over the window at logical coordinates (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public DragDropEffect HandleExternalDragOver(float x, float y, DragDataTransfer data, KeyModifiers modifiers = KeyModifiers.None)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!_isDragging || !_isExternalDrag)
        {
            return HandleExternalDragEnter(x, y, data, modifiers);
        }

        _activeData = data;
        return StepExternalDrag(x, y, data, modifiers);
    }

    /// <summary>Handles an external OS/Browser drag leaving the window without dropping.</summary>
    public void HandleExternalDragLeave()
    {
        if (!_isDragging || !_isExternalDrag) return;
        var data = _activeData;
        if (data is not null)
        {
            data.DropEffect = DragDropEffect.None;
        }
        ClearDragOverFlags(dispatchLeave: true, 0f, 0f, KeyModifiers.None, data);
        ResetSessionState();
    }

    /// <summary>Handles an external OS/Browser drop at logical coordinates (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public DragDropEffect HandleExternalDrop(float x, float y, DragDataTransfer data, KeyModifiers modifiers = KeyModifiers.None)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!_isDragging || !_isExternalDrag)
        {
            _isDragging = true;
            _isExternalDrag = true;
            _dragSource = NodeId.None;
        }

        _activeData = data;
        var hit = _hitTest(x, y);
        var target = ResolveTargetNode(hit);
        UpdateDragOverChain(target, x, y, modifiers, data);
        var overEffect = EvaluateDragOver(target, x, y, modifiers, data);

        var finalEffect = DragDropEffect.None;
        if (!target.IsNone && _arena.IsAlive(target))
        {
            data.DropEffect = overEffect;
            var dropEvt = new RoutedEvent(EventKind.Drop, target, bubbles: true, cancelable: true)
            {
                PointerX = x,
                PointerY = y,
                Modifiers = modifiers,
                DataTransfer = data
            };
            _ = _arena.DispatchEvent(dropEvt);
            finalEffect = data.ResolveEffectiveEffect(dropEvt.IsDefaultPrevented || dropEvt.Handled || overEffect != DragDropEffect.None);
            data.DropEffect = finalEffect;
        }

        ClearDragOverFlags(dispatchLeave: false, x, y, modifiers, data);
        ResetSessionState();
        return finalEffect;
    }

    private void StepActiveDrag(NodeId hitNode, float x, float y, KeyModifiers modifiers)
    {
        var data = _activeData!;
        var target = ResolveTargetNode(hitNode);

        if (!_dragSource.IsNone && _arena.IsAlive(_dragSource))
        {
            var moveEvt = new RoutedEvent(EventKind.DragMove, _dragSource, bubbles: true, cancelable: false)
            {
                PointerX = x,
                PointerY = y,
                Modifiers = modifiers,
                DataTransfer = data
            };
            _ = _arena.DispatchEvent(moveEvt);
        }

        UpdateDragOverChain(target, x, y, modifiers, data);
        _currentEffect = EvaluateDragOver(target, x, y, modifiers, data);
        data.DropEffect = _currentEffect;
    }

    private DragDropEffect StepExternalDrag(float x, float y, DragDataTransfer data, KeyModifiers modifiers)
    {
        var hit = _hitTest(x, y);
        var target = ResolveTargetNode(hit);
        UpdateDragOverChain(target, x, y, modifiers, data);
        _currentEffect = EvaluateDragOver(target, x, y, modifiers, data);
        data.DropEffect = _currentEffect;
        return _currentEffect;
    }

    private DragDropEffect EvaluateDragOver(NodeId target, float x, float y, KeyModifiers modifiers, DragDataTransfer data)
    {
        if (target.IsNone || !_arena.IsAlive(target))
        {
            return DragDropEffect.None;
        }

        data.DropEffect = DragDropEffect.None;
        var overEvt = new RoutedEvent(EventKind.DragOver, target, bubbles: true, cancelable: true)
        {
            PointerX = x,
            PointerY = y,
            Modifiers = modifiers,
            DataTransfer = data
        };
        _ = _arena.DispatchEvent(overEvt);
        return data.ResolveEffectiveEffect(overEvt.IsDefaultPrevented);
    }

    private void UpdateDragOverChain(NodeId nextTarget, float x, float y, KeyModifiers modifiers, DragDataTransfer data)
    {
        if (nextTarget == _currentDropTarget) return;

        var previousTarget = _currentDropTarget;
        Span<NodeId> stackNext = stackalloc NodeId[64];
        NodeId[]? rentedNext = null;
        try
        {
            var nextCount = CollectChain(nextTarget, stackNext, out rentedNext);
            var nextSpan = rentedNext is not null ? rentedNext.AsSpan(0, nextCount) : stackNext[..nextCount];

            // Find deepest common ancestor suffix (chains are stored target -> root).
            var oldIdx = _dragOverChain.Count - 1;
            var newIdx = nextCount - 1;
            while (oldIdx >= 0 && newIdx >= 0 && _dragOverChain[oldIdx] == nextSpan[newIdx])
            {
                oldIdx--;
                newIdx--;
            }

            // Leave exited nodes (bottom-up: deepest to highest).
            for (var i = 0; i <= oldIdx; i++)
            {
                var exited = _dragOverChain[i];
                if (_arena.IsAlive(exited))
                {
                    _arena.SetStateFlag(exited, ElementStateFlags.DragOver, false);
                    var leaveEvt = new RoutedEvent(EventKind.DragLeave, exited, bubbles: false, cancelable: false)
                    {
                        RelatedTarget = nextTarget,
                        PointerX = x,
                        PointerY = y,
                        Modifiers = modifiers,
                        DataTransfer = data
                    };
                    _ = _arena.DispatchEvent(leaveEvt);
                }
            }

            _dragOverChain.Clear();
            for (var i = 0; i < nextCount; i++)
            {
                _dragOverChain.Add(nextSpan[i]);
            }
            _currentDropTarget = nextTarget;

            // Enter newly entered nodes (top-down: highest to deepest).
            for (var i = newIdx; i >= 0; i--)
            {
                var entered = nextSpan[i];
                if (_arena.IsAlive(entered))
                {
                    _arena.SetStateFlag(entered, ElementStateFlags.DragOver, true);
                    var enterEvt = new RoutedEvent(EventKind.DragEnter, entered, bubbles: false, cancelable: true)
                    {
                        RelatedTarget = previousTarget,
                        PointerX = x,
                        PointerY = y,
                        Modifiers = modifiers,
                        DataTransfer = data
                    };
                    _ = _arena.DispatchEvent(enterEvt);
                }
            }
        }
        finally
        {
            if (rentedNext is not null)
            {
                ArrayPool<NodeId>.Shared.Return(rentedNext);
            }
        }
    }

    private void ClearDragOverFlags(bool dispatchLeave, float x, float y, KeyModifiers modifiers, DragDataTransfer? data)
    {
        for (var i = 0; i < _dragOverChain.Count; i++)
        {
            var node = _dragOverChain[i];
            if (_arena.IsAlive(node))
            {
                _arena.SetStateFlag(node, ElementStateFlags.DragOver, false);
                if (dispatchLeave)
                {
                    var leaveEvt = new RoutedEvent(EventKind.DragLeave, node, bubbles: false, cancelable: false)
                    {
                        PointerX = x,
                        PointerY = y,
                        Modifiers = modifiers,
                        DataTransfer = data
                    };
                    _ = _arena.DispatchEvent(leaveEvt);
                }
            }
        }
        _dragOverChain.Clear();
        _currentDropTarget = NodeId.None;
    }

    private void FinishInternalDrag(NodeId source, float x, float y, KeyModifiers modifiers, DragDataTransfer? data)
    {
        ResetSessionState();
        if (!source.IsNone && _arena.IsAlive(source))
        {
            _arena.SetStateFlag(source, ElementStateFlags.Dragging, false);
            var endEvt = new RoutedEvent(EventKind.DragEnd, source, bubbles: true, cancelable: false)
            {
                PointerX = x,
                PointerY = y,
                Modifiers = modifiers,
                DataTransfer = data
            };
            _ = _arena.DispatchEvent(endEvt);
        }
    }

    private void ResetSessionState()
    {
        _isDragging = false;
        _isExternalDrag = false;
        _dragSource = NodeId.None;
        _currentDropTarget = NodeId.None;
        _activeData = null;
        _currentEffect = DragDropEffect.None;
    }

    private NodeId FindDraggableAncestor(NodeId start)
    {
        var cur = start;
        while (!cur.IsNone && _arena.IsAlive(cur))
        {
            if (_arena.IsDraggable(cur) || _arena.HasEventListener(cur, EventKind.DragStart))
            {
                return cur;
            }
            cur = _arena.GetTopology(cur).Parent;
        }
        return NodeId.None;
    }

    private NodeId ResolveTargetNode(NodeId hit)
    {
        if (!hit.IsNone && _arena.IsAlive(hit))
        {
            return hit;
        }
        return !_root.IsNone && _arena.IsAlive(_root) ? _root : NodeId.None;
    }

    private int CollectChain(NodeId node, Span<NodeId> stackBuffer, out NodeId[]? rented)
    {
        rented = null;
        if (node.IsNone || !_arena.IsAlive(node)) return 0;

        var count = 0;
        var cur = node;
        while (!cur.IsNone && _arena.IsAlive(cur))
        {
            if (rented is null)
            {
                if (count < stackBuffer.Length)
                {
                    stackBuffer[count++] = cur;
                }
                else
                {
                    rented = ArrayPool<NodeId>.Shared.Rent(stackBuffer.Length * 2);
                    stackBuffer.CopyTo(rented);
                    rented[count++] = cur;
                }
            }
            else
            {
                if (count == rented.Length)
                {
                    var grown = ArrayPool<NodeId>.Shared.Rent(rented.Length * 2);
                    rented.AsSpan(0, count).CopyTo(grown);
                    ArrayPool<NodeId>.Shared.Return(rented);
                    rented = grown;
                }
                rented[count++] = cur;
            }
            cur = _arena.GetTopology(cur).Parent;
        }
        return count;
    }
}
