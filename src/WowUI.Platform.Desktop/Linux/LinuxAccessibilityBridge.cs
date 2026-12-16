using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop.Linux;

/// <summary>AT-SPI2 role identifiers matching <c>atspi-constants.h</c> (<c>AtspiRole</c>).</summary>
public enum AtspiRole : uint
{
    Invalid = 0,
    CheckBox = 7,
    Dialog = 16,
    Frame = 23,
    Label = 29,
    List = 31,
    ListItem = 32,
    PageTab = 37,
    PageTabList = 38,
    Panel = 39,
    PushButton = 43,
    RadioButton = 44,
    Text = 60,
    Unknown = 67
}

/// <summary>AT-SPI2 state bit flags projected from <see cref="SemanticsNodeData"/>.</summary>
[Flags]
public enum AtspiStates : uint
{
    None = 0,
    Enabled = 1u << 0,
    Sensitive = 1u << 1,
    Focusable = 1u << 2,
    Focused = 1u << 3,
    Checked = 1u << 4,
    Visible = 1u << 5,
    Showing = 1u << 6
}

/// <summary>Projected Linux AT-SPI2 accessible node descriptor derived from a WowUI <see cref="SemanticsSnapshotNode"/>.</summary>
public readonly record struct LinuxAtspiNode(
    NodeId NodeId,
    string ObjectPath,
    AtspiRole Role,
    string Name,
    string? Description,
    string? TextValue,
    AtspiStates States,
    LayoutRect ScreenBounds,
    int ParentIndex,
    int ChildCount);

/// <summary>
/// Linux AT-SPI2 accessibility bridge projecting WowUI's <see cref="SemanticsTree"/> onto AT-SPI2
/// roles, states, D-Bus object paths, bounding boxes, and <c>org.a11y.atspi.Action</c> invocation.
/// Incurs zero snapshot work while no Orca / AT-SPI2 assistive client is active.
/// </summary>
public sealed class LinuxAccessibilityBridge : IAccessibilityBridge
{
    private readonly List<NodeId> _focusNotifications = new();
    private readonly List<AccessibilityPropertyChange> _propertyNotifications = new();
    private NodeArena? _arena;
    private NodeId _root = NodeId.None;
    private Func<NodeId, LayoutRect>? _screenBoundsMapper;
    private SemanticsSnapshot? _snapshot;
    private LinuxAtspiNode[]? _projected;
    private bool _dirty = true;
    private bool _clientActive;
    private bool _disposed;

    public bool IsAttached => _arena is not null && !_root.IsNone;
    public bool IsClientActive => _clientActive;
    public int SnapshotBuildCount { get; private set; }
    public int TreeChangeCount { get; private set; }
    public IReadOnlyList<NodeId> FocusNotifications => _focusNotifications;
    public IReadOnlyList<AccessibilityPropertyChange> PropertyNotifications => _propertyNotifications;

    /// <summary>Maps a WowUI <see cref="SemanticsRole"/> to its canonical AT-SPI2 <see cref="AtspiRole"/>.</summary>
    public static AtspiRole MapRole(SemanticsRole role) => role switch
    {
        SemanticsRole.Window => AtspiRole.Frame,
        SemanticsRole.Group => AtspiRole.Panel,
        SemanticsRole.Button => AtspiRole.PushButton,
        SemanticsRole.Text => AtspiRole.Label,
        SemanticsRole.TextBox => AtspiRole.Text,
        SemanticsRole.CheckBox => AtspiRole.CheckBox,
        SemanticsRole.RadioButton => AtspiRole.RadioButton,
        SemanticsRole.Tab => AtspiRole.PageTabList,
        SemanticsRole.TabItem => AtspiRole.PageTab,
        SemanticsRole.List => AtspiRole.List,
        SemanticsRole.ListItem => AtspiRole.ListItem,
        SemanticsRole.Dialog => AtspiRole.Dialog,
        _ => AtspiRole.Unknown
    };

    /// <summary>Computes the AT-SPI2 state bitmask for a resolved <see cref="SemanticsNodeData"/>.</summary>
    public static AtspiStates MapStates(in SemanticsNodeData data)
    {
        var states = AtspiStates.None;
        if (!data.IsHidden) states |= AtspiStates.Visible | AtspiStates.Showing;
        if (data.IsEnabled) states |= AtspiStates.Enabled | AtspiStates.Sensitive;
        if (data.IsFocusable) states |= AtspiStates.Focusable;
        if (data.IsFocused) states |= AtspiStates.Focused;
        if (data.IsChecked == true) states |= AtspiStates.Checked;
        return states;
    }

    /// <summary>Formats the deterministic AT-SPI2 D-Bus object path for a WowUI <see cref="NodeId"/>.</summary>
    public static string FormatObjectPath(NodeId nodeId)
        => $"/org/a11y/atspi/accessible/{nodeId.Index}_{nodeId.Generation}";

    /// <summary>Activates or deactivates AT-SPI2 projection (e.g. when Orca or a D-Bus client queries the root).</summary>
    public void SetClientActive(bool active)
    {
        _clientActive = active;
        if (active)
        {
            _dirty = true;
        }
    }

    public void Attach(NodeArena arena, NodeId root, Func<NodeId, LayoutRect>? screenBoundsMapper = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ObjectDisposedException.ThrowIf(_disposed, this);

        _arena = arena;
        _root = root;
        _screenBoundsMapper = screenBoundsMapper;
        _snapshot = null;
        _projected = null;
        _dirty = true;
    }

    public void Detach()
    {
        _arena = null;
        _root = NodeId.None;
        _screenBoundsMapper = null;
        _snapshot = null;
        _projected = null;
        _dirty = true;
    }

    public void NotifyTreeChanged()
    {
        if (_disposed || !IsAttached) return;
        _dirty = true;
        if (_clientActive)
        {
            TreeChangeCount++;
        }
    }

    public void NotifyFocusChanged(NodeId focusedNode)
    {
        if (_disposed || !IsAttached || !_clientActive) return;
        _focusNotifications.Add(focusedNode);
        _dirty = true;
    }

    public void NotifyPropertyChanged(
        NodeId node,
        AccessibilityPropertyKind property,
        string? oldValue = null,
        string? newValue = null)
    {
        if (_disposed || !IsAttached || !_clientActive) return;
        _propertyNotifications.Add(new AccessibilityPropertyChange(node, property, oldValue, newValue));
        _dirty = true;
    }

    /// <summary>Lazily builds and returns the projected Linux AT-SPI2 accessible tree.</summary>
    public IReadOnlyList<LinuxAtspiNode> ProjectTree(string? rootDefaultName = null)
    {
        if (_disposed || !IsAttached || _arena is null)
        {
            return [];
        }

        if (!_dirty && _projected is not null)
        {
            return _projected;
        }

        _snapshot = SemanticsTree.BuildSnapshot(_arena, _root, rootDefaultName);
        SnapshotBuildCount++;

        var nodes = _snapshot.Nodes;
        var result = new LinuxAtspiNode[nodes.Count];
        for (var i = 0; i < nodes.Count; i++)
        {
            var entry = nodes[i];
            var screenBounds = _screenBoundsMapper is not null
                ? _screenBoundsMapper(entry.NodeId)
                : entry.LocalBounds;

            result[i] = new LinuxAtspiNode(
                NodeId: entry.NodeId,
                ObjectPath: FormatObjectPath(entry.NodeId),
                Role: MapRole(entry.Data.Role),
                Name: entry.Data.Name,
                Description: entry.Data.HelpText,
                TextValue: entry.Data.Value,
                States: MapStates(entry.Data),
                ScreenBounds: screenBounds,
                ParentIndex: entry.ParentIndex,
                ChildCount: entry.ChildCount);
        }

        _projected = result;
        _dirty = false;
        return result;
    }

    /// <summary>Performs AT-SPI2 <c>org.a11y.atspi.Action.DoAction(0)</c> (<c>"click"</c>) on an enabled button node.</summary>
    public bool TryDoAction(NodeId node, int actionIndex = 0)
    {
        if (_disposed || actionIndex != 0 || _arena is null || !_arena.IsAlive(node)) return false;

        var data = SemanticsTree.ResolveNode(_arena, node);
        if (data.Role != SemanticsRole.Button || !data.IsEnabled || data.IsHidden)
        {
            return false;
        }

        _ = _arena.DispatchEvent(node, EventKind.Click);
        _dirty = true;
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Detach();
        _focusNotifications.Clear();
        _propertyNotifications.Clear();
    }
}
