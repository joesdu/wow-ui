using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>UIKit <c>UIAccessibilityTraits</c> bitmask values matching <c>UIKit/UIAccessibilityConstants.h</c>.</summary>
[Flags]
public enum IosAccessibilityTraits : ulong
{
    None = 0,
    Button = 1UL << 0,
    Link = 1UL << 1,
    Image = 1UL << 2,
    Selected = 1UL << 3,
    PlaysSound = 1UL << 4,
    KeyboardKey = 1UL << 5,
    StaticText = 1UL << 6,
    SummaryElement = 1UL << 7,
    NotEnabled = 1UL << 8,
    UpdatesFrequently = 1UL << 9,
    SearchField = 1UL << 10,
    StartsMediaSession = 1UL << 11,
    Adjustable = 1UL << 12,
    AllowsDirectInteraction = 1UL << 13,
    CausesPageTurn = 1UL << 14,
    TabBar = 1UL << 15,
    Header = 1UL << 16
}

/// <summary>
/// Managed projection of UIKit's <c>UIAccessibilityElement</c> built from a WowUI <see cref="SemanticsSnapshotNode"/>.
/// Bounds are expressed in UIKit logical points matching <c>accessibilityFrame</c>.
/// </summary>
public readonly record struct IosAccessibilityElement(
    NodeId NodeId,
    string AccessibilityIdentifier,
    string AccessibilityLabel,
    string? AccessibilityValue,
    string? AccessibilityHint,
    IosAccessibilityTraits Traits,
    LayoutRect AccessibilityFramePoints,
    bool IsAccessibilityElement,
    NodeId ParentNodeId,
    NodeId[] ChildNodeIds);

/// <summary>
/// iOS VoiceOver / <c>UIAccessibility</c> bridge projecting WowUI's <see cref="SemanticsTree"/> into
/// <see cref="IosAccessibilityElement"/> descriptors. Performs zero snapshot work while VoiceOver is inactive.
/// </summary>
public sealed class IosAccessibilityBridge : IAccessibilityBridge
{
    private readonly List<NodeId> _focusHistory = new();
    private readonly List<AccessibilityPropertyChange> _propertyChanges = new();
    private readonly List<string> _announcements = new();
    private NodeArena? _arena;
    private NodeId _root = NodeId.None;
    private Func<NodeId, LayoutRect>? _screenBoundsMapper;
    private SemanticsSnapshot? _snapshot;
    private bool _snapshotDirty = true;
    private bool _clientActive;
    private bool _disposed;

    /// <summary>True while attached to a live <see cref="NodeArena"/> root.</summary>
    public bool IsAttached => _arena is not null && !_root.IsNone;

    /// <inheritdoc />
    public bool IsClientActive => _clientActive;

    /// <summary>Number of times a <see cref="SemanticsSnapshot"/> was built (verifies lazy 0-work inactive behavior).</summary>
    public int SnapshotBuildCount { get; private set; }

    /// <summary>Number of <c>UIAccessibilityLayoutChangedNotification</c> notifications posted while VoiceOver was active.</summary>
    public int LayoutChangedNotificationCount { get; private set; }

    /// <summary>Number of <c>UIAccessibilityScreenChangedNotification</c> notifications posted while VoiceOver was active.</summary>
    public int ScreenChangedNotificationCount { get; private set; }

    /// <summary>Most recently announced VoiceOver focus target.</summary>
    public IReadOnlyList<NodeId> FocusHistory => _focusHistory;

    /// <summary>Chronological record of property-change notifications while VoiceOver is active.</summary>
    public IReadOnlyList<AccessibilityPropertyChange> PropertyChanges => _propertyChanges;

    /// <summary>VoiceOver speech announcements posted via <see cref="PostAnnouncement"/>.</summary>
    public IReadOnlyList<string> Announcements => _announcements;

    /// <summary>Maps a WowUI <see cref="SemanticsNodeData"/> onto UIKit <see cref="IosAccessibilityTraits"/>.</summary>
    public static IosAccessibilityTraits MapTraits(in SemanticsNodeData data)
    {
        var traits = data.Role switch
        {
            SemanticsRole.Button => IosAccessibilityTraits.Button,
            SemanticsRole.Text => IosAccessibilityTraits.StaticText,
            SemanticsRole.TextBox => IosAccessibilityTraits.AllowsDirectInteraction,
            SemanticsRole.CheckBox => IosAccessibilityTraits.Button,
            SemanticsRole.RadioButton => IosAccessibilityTraits.Button,
            SemanticsRole.Tab => IosAccessibilityTraits.TabBar,
            SemanticsRole.TabItem => IosAccessibilityTraits.Button,
            SemanticsRole.Dialog => IosAccessibilityTraits.Header,
            _ => IosAccessibilityTraits.None
        };

        if (!data.IsEnabled)
        {
            traits |= IosAccessibilityTraits.NotEnabled;
        }

        if (data.IsChecked == true)
        {
            traits |= IosAccessibilityTraits.Selected;
        }

        return traits;
    }

    /// <summary>Enables or disables VoiceOver client active mode (<c>UIAccessibilityIsVoiceOverRunning</c>).</summary>
    public void SetClientActive(bool active)
    {
        _clientActive = active;
        if (active)
        {
            _snapshotDirty = true;
        }
    }

    /// <inheritdoc />
    public void Attach(NodeArena arena, NodeId root, Func<NodeId, LayoutRect>? screenBoundsMapper = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ObjectDisposedException.ThrowIf(_disposed, this);

        _arena = arena;
        _root = root;
        _screenBoundsMapper = screenBoundsMapper;
        _snapshot = null;
        _snapshotDirty = true;
    }

    /// <inheritdoc />
    public void Detach()
    {
        _arena = null;
        _root = NodeId.None;
        _screenBoundsMapper = null;
        _snapshot = null;
        _snapshotDirty = true;
    }

    /// <inheritdoc />
    public void NotifyTreeChanged()
    {
        if (_disposed || !IsAttached)
        {
            return;
        }

        _snapshotDirty = true;
        if (_clientActive)
        {
            LayoutChangedNotificationCount++;
        }
    }

    /// <inheritdoc />
    public void NotifyFocusChanged(NodeId focusedNode)
    {
        if (_disposed || !IsAttached || !_clientActive)
        {
            return;
        }

        _focusHistory.Add(focusedNode);
        _snapshotDirty = true;
    }

    /// <inheritdoc />
    public void NotifyPropertyChanged(
        NodeId node,
        AccessibilityPropertyKind property,
        string? oldValue = null,
        string? newValue = null)
    {
        if (_disposed || !IsAttached || !_clientActive)
        {
            return;
        }

        _propertyChanges.Add(new AccessibilityPropertyChange(node, property, oldValue, newValue));
        _snapshotDirty = true;
    }

    /// <summary>Posts <c>UIAccessibilityAnnouncementNotification</c> when VoiceOver is active.</summary>
    public void PostAnnouncement(string announcement)
    {
        ArgumentNullException.ThrowIfNull(announcement);
        if (_disposed || !_clientActive || string.IsNullOrWhiteSpace(announcement))
        {
            return;
        }

        _announcements.Add(announcement);
    }

    /// <summary>Posts <c>UIAccessibilityScreenChangedNotification</c> when transitioning screens/dialogs.</summary>
    public void PostScreenChanged(NodeId focusTarget = default)
    {
        if (_disposed || !_clientActive)
        {
            return;
        }

        ScreenChangedNotificationCount++;
        if (!focusTarget.IsNone)
        {
            _focusHistory.Add(focusTarget);
        }
    }

    /// <summary>Projects the live semantic tree into <see cref="IosAccessibilityElement"/> instances.</summary>
    public IReadOnlyList<IosAccessibilityElement> BuildAccessibilityElements(string? rootDefaultName = null)
    {
        if (_disposed || !IsAttached || _arena is null)
        {
            return [];
        }

        var snapshot = EnsureSnapshot(rootDefaultName);
        if (snapshot.Count == 0)
        {
            return [];
        }

        var elements = new IosAccessibilityElement[snapshot.Count];
        for (var i = 0; i < snapshot.Count; i++)
        {
            var node = snapshot[i];
            var data = node.Data;
            var frame = _screenBoundsMapper is not null
                ? _screenBoundsMapper(node.NodeId)
                : node.LocalBounds;

            var parentId = node.ParentIndex >= 0 ? snapshot[node.ParentIndex].NodeId : NodeId.None;
            var children = node.ChildCount > 0 ? new NodeId[node.ChildCount] : [];
            var childIdx = node.FirstChildIndex;
            var outIdx = 0;
            while (childIdx >= 0 && outIdx < children.Length)
            {
                children[outIdx++] = snapshot[childIdx].NodeId;
                childIdx = snapshot[childIdx].NextSiblingIndex;
            }

            var isLeafElement = data.Role is SemanticsRole.Button
                or SemanticsRole.Text
                or SemanticsRole.TextBox
                or SemanticsRole.CheckBox
                or SemanticsRole.RadioButton
                or SemanticsRole.TabItem;

            var valueText = data.Value;
            if (valueText is null && data.IsChecked.HasValue)
            {
                valueText = data.IsChecked.Value ? "1" : "0";
            }

            elements[i] = new IosAccessibilityElement(
                NodeId: node.NodeId,
                AccessibilityIdentifier: $"wowui-node-{node.NodeId.RawValue}",
                AccessibilityLabel: data.Name,
                AccessibilityValue: valueText,
                AccessibilityHint: data.HelpText,
                Traits: MapTraits(in data),
                AccessibilityFramePoints: frame,
                IsAccessibilityElement: isLeafElement,
                ParentNodeId: parentId,
                ChildNodeIds: children);
        }

        return elements;
    }

    /// <summary>Handles VoiceOver double-tap activation (<c>accessibilityActivate</c>) on <paramref name="node"/>.</summary>
    public bool AccessibilityActivate(NodeId node)
    {
        if (_disposed || !IsAttached || _arena is null || !_arena.IsAlive(node))
        {
            return false;
        }

        var data = SemanticsTree.ResolveNode(_arena, node);
        if (!data.IsEnabled || data.IsHidden || data.Role is not (SemanticsRole.Button or SemanticsRole.CheckBox or SemanticsRole.RadioButton or SemanticsRole.TabItem))
        {
            return false;
        }

        _ = _arena.DispatchEvent(node, EventKind.Click);
        _snapshotDirty = true;
        return true;
    }

    private SemanticsSnapshot EnsureSnapshot(string? rootDefaultName)
    {
        if (_snapshot is null || _snapshotDirty)
        {
            _snapshot = SemanticsTree.BuildSnapshot(_arena!, _root, rootDefaultName);
            _snapshotDirty = false;
            SnapshotBuildCount++;
        }

        return _snapshot;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Detach();
        _focusHistory.Clear();
        _propertyChanges.Clear();
        _announcements.Clear();
    }
}
