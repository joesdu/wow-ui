using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop.MacOs;

/// <summary>Projected macOS <c>NSAccessibility</c> element descriptor derived from a WowUI <see cref="SemanticsSnapshotNode"/>.</summary>
public readonly record struct MacOsAccessibilityElement(
    NodeId NodeId,
    string AccessibilityRole,
    string? AccessibilitySubrole,
    string Title,
    string? Value,
    string? Help,
    bool IsEnabled,
    bool IsFocused,
    bool? IsChecked,
    CGRect AccessibilityFrame,
    int ParentIndex,
    int ChildCount);

/// <summary>
/// macOS <c>NSAccessibility</c> bridge projecting WowUI's <see cref="SemanticsTree"/> onto AppKit accessibility
/// roles, subroles, bounds, values, focus/property notifications, and <c>NSAccessibilityPressAction</c>.
/// Incurs zero snapshot work while no VoiceOver / assistive client is active.
/// </summary>
public sealed class MacOsAccessibilityBridge : IAccessibilityBridge
{
    private readonly List<NodeId> _focusNotifications = new();
    private readonly List<AccessibilityPropertyChange> _propertyNotifications = new();
    private NodeArena? _arena;
    private NodeId _root = NodeId.None;
    private Func<NodeId, LayoutRect>? _screenBoundsMapper;
    private double _primaryScreenHeight = 1080.0;
    private SemanticsSnapshot? _snapshot;
    private MacOsAccessibilityElement[]? _projected;
    private bool _dirty = true;
    private bool _clientActive;
    private bool _disposed;

    public bool IsAttached => _arena is not null && !_root.IsNone;
    public bool IsClientActive => _clientActive;
    public int SnapshotBuildCount { get; private set; }
    public int TreeChangeCount { get; private set; }
    public IReadOnlyList<NodeId> FocusNotifications => _focusNotifications;
    public IReadOnlyList<AccessibilityPropertyChange> PropertyNotifications => _propertyNotifications;

    /// <summary>Primary display height in points used to flip top-left bounds into Cocoa bottom-left screen coordinates.</summary>
    public double PrimaryScreenHeight
    {
        get => _primaryScreenHeight;
        set => _primaryScreenHeight = Math.Max(1.0, value);
    }

    /// <summary>Maps a WowUI <see cref="SemanticsRole"/> to its canonical macOS <c>NSAccessibilityRole</c> string.</summary>
    public static string MapRole(SemanticsRole role) => role switch
    {
        SemanticsRole.Window => "AXWindow",
        SemanticsRole.Group => "AXGroup",
        SemanticsRole.Button => "AXButton",
        SemanticsRole.Text => "AXStaticText",
        SemanticsRole.TextBox => "AXTextField",
        SemanticsRole.CheckBox => "AXCheckBox",
        SemanticsRole.RadioButton => "AXRadioButton",
        SemanticsRole.Tab => "AXTabGroup",
        SemanticsRole.TabItem => "AXRadioButton",
        SemanticsRole.List => "AXList",
        SemanticsRole.ListItem => "AXRow",
        SemanticsRole.Dialog => "AXWindow",
        _ => "AXUnknown"
    };

    /// <summary>Returns the optional macOS <c>NSAccessibilitySubrole</c> for specialized roles (e.g. tabs and dialogs).</summary>
    public static string? MapSubrole(SemanticsRole role) => role switch
    {
        SemanticsRole.TabItem => "AXTabButton",
        SemanticsRole.Dialog => "AXDialog",
        _ => null
    };

    /// <summary>Converts a top-left screen rectangle into a Cocoa bottom-left <see cref="CGRect"/>.</summary>
    public static CGRect ConvertBoundsToCocoaScreen(LayoutRect topLeftScreenBounds, double primaryScreenHeight)
    {
        var cocoaY = primaryScreenHeight - (topLeftScreenBounds.Y + topLeftScreenBounds.Height);
        return new CGRect(topLeftScreenBounds.X, cocoaY, topLeftScreenBounds.Width, topLeftScreenBounds.Height);
    }

    /// <summary>Activates or deactivates client projection (invoked when VoiceOver or an accessibility test client connects).</summary>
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

    /// <summary>Lazily builds and returns the projected macOS <c>NSAccessibility</c> element tree.</summary>
    public IReadOnlyList<MacOsAccessibilityElement> ProjectTree(string? rootDefaultName = null)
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
        var result = new MacOsAccessibilityElement[nodes.Count];
        for (var i = 0; i < nodes.Count; i++)
        {
            var entry = nodes[i];
            var screenBounds = _screenBoundsMapper is not null
                ? _screenBoundsMapper(entry.NodeId)
                : entry.LocalBounds;
            var cocoaFrame = ConvertBoundsToCocoaScreen(screenBounds, _primaryScreenHeight);

            result[i] = new MacOsAccessibilityElement(
                NodeId: entry.NodeId,
                AccessibilityRole: MapRole(entry.Data.Role),
                AccessibilitySubrole: MapSubrole(entry.Data.Role),
                Title: entry.Data.Name,
                Value: entry.Data.Value,
                Help: entry.Data.HelpText,
                IsEnabled: entry.Data.IsEnabled,
                IsFocused: entry.Data.IsFocused,
                IsChecked: entry.Data.IsChecked,
                AccessibilityFrame: cocoaFrame,
                ParentIndex: entry.ParentIndex,
                ChildCount: entry.ChildCount);
        }

        _projected = result;
        _dirty = false;
        return result;
    }

    /// <summary>Performs <c>NSAccessibilityPressAction</c> on an enabled semantic button node.</summary>
    public bool TryPerformPressAction(NodeId node)
    {
        if (_disposed || _arena is null || !_arena.IsAlive(node)) return false;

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
