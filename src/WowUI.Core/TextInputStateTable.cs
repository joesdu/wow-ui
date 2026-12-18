using System.Runtime.CompilerServices;

namespace WowUI.Core;

/// <summary>
/// Per-node text input presentation metadata consumed by the render pipeline to draw the blinking insertion caret
/// and active text selection highlight without coupling components directly to <c>RenderFramePipeline</c>.
/// </summary>
public readonly record struct NodeTextInputState(
    int CaretIndex = -1,
    int SelectionStart = 0,
    int SelectionEnd = 0,
    bool IsShowingPlaceholder = false,
    bool IsReadOnly = false,
    bool HideCaret = false,
    bool CenterWhenEmpty = false,
    uint CaretColorRgba = 0u,
    uint SelectionColorRgba = 0u,
    int ActivityVersion = 0)
{
    /// <summary>Default caret state with <see cref="CaretIndex"/> set to <c>-1</c> (end of text).</summary>
    public static NodeTextInputState Default => new(CaretIndex: -1);
}

/// <summary>
/// Per-<see cref="NodeArena"/> zero-allocation-read table storing caret/selection visual state for editable
/// <see cref="ElementTag.Input"/> nodes and custom caret hosts (such as OTP digit cells).
/// </summary>
public sealed class TextInputStateTable
{
    private static readonly ConditionalWeakTable<NodeArena, TextInputStateTable> Tables = new();

    private readonly Dictionary<int, (byte Generation, NodeTextInputState State)> _entries = new();
    private NodeId _customCaretHost = NodeId.None;

    /// <summary>Gets or creates the <see cref="TextInputStateTable"/> associated with <paramref name="arena"/>.</summary>
    public static TextInputStateTable For(NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        return Tables.GetValue(arena, static _ => new TextInputStateTable());
    }

    /// <summary>Returns the existing <see cref="TextInputStateTable"/> for <paramref name="arena"/> without allocating if none was created.</summary>
    public static TextInputStateTable? TryGetFor(NodeArena arena)
        => Tables.TryGetValue(arena, out var table) ? table : null;

    /// <summary>Number of stored slot entries.</summary>
    public int Count => _entries.Count;

    /// <summary>
    /// Attaches or updates text input presentation metadata for <paramref name="node"/>.
    /// When <paramref name="bumpActivity"/> is true and state changed (or forced), <see cref="NodeTextInputState.ActivityVersion"/>
    /// increments so the caret blink timer resets to solid visible immediately.
    /// </summary>
    public void Set(NodeArena arena, NodeId node, in NodeTextInputState state, bool bumpActivity = true, bool markDirty = true)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (node.IsNone || !arena.IsAlive(node)) return;

        var hasPrev = _entries.TryGetValue(node.Index, out var prev) && prev.Generation == node.Generation;
        var prevVersion = hasPrev ? prev.State.ActivityVersion : 0;
        var nextVersion = bumpActivity
            ? (state.ActivityVersion > prevVersion ? state.ActivityVersion : prevVersion + 1)
            : (state.ActivityVersion != 0 ? state.ActivityVersion : prevVersion);

        var nextState = state with { ActivityVersion = nextVersion };
        if (hasPrev && prev.State == nextState)
        {
            return;
        }

        _entries[node.Index] = (node.Generation, nextState);
        if (markDirty)
        {
            arena.MarkDirty(node, DirtyFlags.Paint);
        }
    }

    /// <summary>
    /// Updates caret offset, selection range, placeholder flag, and read-only flag for a text-edit-backed node,
    /// preserving any custom colors and bumping <see cref="NodeTextInputState.ActivityVersion"/> only when
    /// caret/selection/placeholder/visibility state actually changes.
    /// </summary>
    public void UpdateCaretAndSelection(
        NodeArena arena,
        NodeId node,
        int caretIndex,
        int selectionStart,
        int selectionEnd,
        bool isShowingPlaceholder,
        bool isReadOnly = false,
        bool hideCaret = false,
        bool forceActivityBump = false)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (node.IsNone || !arena.IsAlive(node)) return;

        var hasPrev = _entries.TryGetValue(node.Index, out var prev) && prev.Generation == node.Generation;
        var baseState = hasPrev ? prev.State : default;
        var normStart = Math.Max(0, Math.Min(selectionStart, selectionEnd));
        var normEnd = Math.Max(normStart, Math.Max(selectionStart, selectionEnd));

        var visualChanged = !hasPrev
            || baseState.CaretIndex != caretIndex
            || baseState.SelectionStart != normStart
            || baseState.SelectionEnd != normEnd
            || baseState.IsShowingPlaceholder != isShowingPlaceholder
            || baseState.IsReadOnly != isReadOnly
            || baseState.HideCaret != hideCaret;

        if (!visualChanged && !forceActivityBump)
        {
            return;
        }

        var nextState = baseState with
        {
            CaretIndex = caretIndex,
            SelectionStart = normStart,
            SelectionEnd = normEnd,
            IsShowingPlaceholder = isShowingPlaceholder,
            IsReadOnly = isReadOnly,
            HideCaret = hideCaret,
            ActivityVersion = baseState.ActivityVersion + 1
        };

        _entries[node.Index] = (node.Generation, nextState);
        arena.MarkDirty(node, DirtyFlags.Paint);
    }

    /// <summary>
    /// Updates placeholder and read-only metadata for simple <see cref="ElementTag.Input"/> controls that keep the caret
    /// at the end of their actual text (<see cref="NodeTextInputState.CaretIndex"/> = <c>-1</c>).
    /// </summary>
    public void SetPlaceholderState(
        NodeArena arena,
        NodeId node,
        bool isShowingPlaceholder,
        bool isReadOnly = false,
        bool bumpActivity = false)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (node.IsNone || !arena.IsAlive(node)) return;

        var hasPrev = _entries.TryGetValue(node.Index, out var prev) && prev.Generation == node.Generation;
        var baseState = hasPrev ? prev.State : default;

        var visualChanged = !hasPrev
            || baseState.IsShowingPlaceholder != isShowingPlaceholder
            || baseState.IsReadOnly != isReadOnly
            || baseState.CaretIndex != -1
            || baseState.SelectionStart != 0
            || baseState.SelectionEnd != 0;

        if (!visualChanged && !bumpActivity)
        {
            return;
        }

        var nextState = baseState with
        {
            CaretIndex = -1,
            SelectionStart = 0,
            SelectionEnd = 0,
            IsShowingPlaceholder = isShowingPlaceholder,
            IsReadOnly = isReadOnly,
            ActivityVersion = (visualChanged || bumpActivity) ? baseState.ActivityVersion + 1 : baseState.ActivityVersion
        };

        _entries[node.Index] = (node.Generation, nextState);
        arena.MarkDirty(node, DirtyFlags.Paint);
    }

    /// <summary>Bumps the activity version on <paramref name="node"/> to reset caret blink solid-visible immediately.</summary>
    public void NotifyCaretActivity(NodeArena arena, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (node.IsNone || !arena.IsAlive(node)) return;

        var hasPrev = _entries.TryGetValue(node.Index, out var prev) && prev.Generation == node.Generation;
        var baseState = hasPrev ? prev.State : NodeTextInputState.Default;
        _entries[node.Index] = (node.Generation, baseState with { ActivityVersion = baseState.ActivityVersion + 1 });
        arena.MarkDirty(node, DirtyFlags.Paint);
    }

    /// <summary>
    /// Registers a non-<see cref="ElementTag.Input"/> node (such as an active OTP digit cell) as the current custom caret host.
    /// </summary>
    public void SetCustomCaretHost(NodeArena arena, NodeId node, in NodeTextInputState state)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (!_customCaretHost.IsNone && _customCaretHost != node && arena.IsAlive(_customCaretHost))
        {
            arena.MarkDirty(_customCaretHost, DirtyFlags.Paint);
        }

        if (node.IsNone || !arena.IsAlive(node))
        {
            _customCaretHost = NodeId.None;
            return;
        }

        _customCaretHost = node;
        Set(arena, node, in state, bumpActivity: true, markDirty: true);
    }

    /// <summary>Clears the active custom caret host if it matches <paramref name="expectedNode"/> (or unconditionally when <see cref="NodeId.None"/>).</summary>
    public void ClearCustomCaretHost(NodeArena arena, NodeId expectedNode = default)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (_customCaretHost.IsNone) return;
        if (!expectedNode.IsNone && _customCaretHost != expectedNode) return;

        var prev = _customCaretHost;
        _customCaretHost = NodeId.None;
        if (arena.IsAlive(prev))
        {
            arena.MarkDirty(prev, DirtyFlags.Paint);
        }
    }

    /// <summary>Returns the live, non-disabled custom caret host node, or <see cref="NodeId.None"/>.</summary>
    public NodeId GetActiveCustomCaretHost(NodeArena arena)
    {
        if (_customCaretHost.IsNone) return NodeId.None;
        if (!arena.IsAlive(_customCaretHost) || (arena.GetState(_customCaretHost) & ElementStateFlags.Disabled) != 0)
        {
            _customCaretHost = NodeId.None;
            return NodeId.None;
        }

        if (TryGet(arena, _customCaretHost, out var st) && st.HideCaret)
        {
            return NodeId.None;
        }

        return _customCaretHost;
    }

    /// <summary>Removes stored metadata for <paramref name="node"/>.</summary>
    public void Clear(NodeArena arena, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (node.IsNone) return;

        if (_customCaretHost == node)
        {
            _customCaretHost = NodeId.None;
        }

        if (_entries.TryGetValue(node.Index, out var existing)
            && existing.Generation == node.Generation
            && _entries.Remove(node.Index)
            && arena.IsAlive(node))
        {
            arena.MarkDirty(node, DirtyFlags.Paint);
        }
    }

    /// <summary>Zero-allocation lookup returning live text input metadata for <paramref name="node"/>.</summary>
    public bool TryGet(NodeArena arena, NodeId node, out NodeTextInputState state)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (!node.IsNone
            && arena.IsAlive(node)
            && _entries.TryGetValue(node.Index, out var entry)
            && entry.Generation == node.Generation)
        {
            state = entry.State;
            return true;
        }
        state = default;
        return false;
    }
}
