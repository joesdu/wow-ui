using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Android;

/// <summary>Standard Android <c>AccessibilityNodeInfo.ACTION_*</c> identifiers supported by <see cref="AndroidAccessibilityBridge"/>.</summary>
public enum AndroidAccessibilityAction
{
    Focus = 1,
    ClearFocus = 2,
    Click = 16,
    LongClick = 32,
    AccessibilityFocus = 64,
    ClearAccessibilityFocus = 128
}

/// <summary>
/// Managed projection of Android's <c>android.view.accessibility.AccessibilityNodeInfo</c>
/// built from a WowUI <see cref="SemanticsSnapshotNode"/> for TalkBack and Android Accessibility Services.
/// </summary>
public readonly record struct AndroidAccessibilityNodeInfo(
    int VirtualViewId,
    NodeId NodeId,
    string ClassName,
    string? Text,
    string? ContentDescription,
    string? HintText,
    LayoutRect BoundsInScreenPx,
    bool IsEnabled,
    bool IsFocusable,
    bool IsFocused,
    bool IsClickable,
    bool IsCheckable,
    bool IsChecked,
    int ParentVirtualViewId,
    int[] ChildVirtualViewIds);

/// <summary>
/// Android TalkBack / <c>AccessibilityNodeProvider</c> bridge projecting WowUI's <see cref="SemanticsTree"/>
/// into <see cref="AndroidAccessibilityNodeInfo"/> entries. Incurs zero per-frame work when no assistive
/// service is active (<see cref="IsClientActive"/> is false).
/// </summary>
public sealed class AndroidAccessibilityBridge : IAccessibilityBridge
{
    public const int HostVirtualViewId = -1;

    private readonly Func<float> _scaleFactorProvider;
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

    public AndroidAccessibilityBridge(Func<float>? scaleFactorProvider = null)
    {
        _scaleFactorProvider = scaleFactorProvider ?? (() => 1f);
    }

    /// <summary>True while attached to a live <see cref="NodeArena"/> root.</summary>
    public bool IsAttached => _arena is not null && !_root.IsNone;

    /// <inheritdoc />
    public bool IsClientActive => _clientActive;

    /// <summary>Number of times a <see cref="SemanticsSnapshot"/> was rebuilt (verifies lazy 0-work inactive behavior).</summary>
    public int SnapshotBuildCount { get; private set; }

    /// <summary>Number of tree structure invalidations reported while a client was active.</summary>
    public int TreeInvalidationCount { get; private set; }

    /// <summary>Current TalkBack accessibility-focused virtual view ID, or <see cref="HostVirtualViewId"/> when none.</summary>
    public int AccessibilityFocusedVirtualViewId { get; private set; } = HostVirtualViewId;

    /// <summary>Chronological record of focus notifications while TalkBack is active.</summary>
    public IReadOnlyList<NodeId> FocusHistory => _focusHistory;

    /// <summary>Chronological record of property-change notifications while TalkBack is active.</summary>
    public IReadOnlyList<AccessibilityPropertyChange> PropertyChanges => _propertyChanges;

    /// <summary>Accessibility announcements posted via <see cref="AnnounceForAccessibility"/>.</summary>
    public IReadOnlyList<string> Announcements => _announcements;

    /// <summary>Maps a WowUI <see cref="SemanticsRole"/> to its standard Android widget accessibility class name.</summary>
    public static string MapAndroidClassName(SemanticsRole role) => role switch
    {
        SemanticsRole.Button => "android.widget.Button",
        SemanticsRole.Text => "android.widget.TextView",
        SemanticsRole.TextBox => "android.widget.EditText",
        SemanticsRole.CheckBox => "android.widget.CheckBox",
        SemanticsRole.RadioButton => "android.widget.RadioButton",
        SemanticsRole.Tab => "android.widget.TabWidget",
        SemanticsRole.TabItem => "android.widget.Button",
        SemanticsRole.List => "android.widget.ListView",
        SemanticsRole.ListItem => "android.view.ViewGroup",
        SemanticsRole.Dialog => "android.app.Dialog",
        SemanticsRole.Window => "android.view.ViewGroup",
        _ => "android.view.ViewGroup"
    };

    /// <summary>Converts a <see cref="NodeId"/> into a stable positive Android virtual view ID.</summary>
    public static int ToVirtualViewId(NodeId nodeId)
        => nodeId.IsNone ? HostVirtualViewId : unchecked((int)(nodeId.RawValue & 0x7FFF_FFFFu));

    /// <summary>Enables or disables active assistive-technology client mode (e.g. TalkBack enabled).</summary>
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
        AccessibilityFocusedVirtualViewId = HostVirtualViewId;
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
            TreeInvalidationCount++;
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

    /// <summary>Posts a spoken TalkBack announcement (<c>View.announceForAccessibility</c>).</summary>
    public void AnnounceForAccessibility(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (_disposed || !_clientActive || string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        _announcements.Add(message);
    }

    /// <summary>Projects the live semantic tree into Android <see cref="AndroidAccessibilityNodeInfo"/> records.</summary>
    public IReadOnlyList<AndroidAccessibilityNodeInfo> BuildNodeInfos(string? rootDefaultName = null)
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

        var scale = MathF.Max(0.5f, _scaleFactorProvider());
        var result = new AndroidAccessibilityNodeInfo[snapshot.Count];
        for (var i = 0; i < snapshot.Count; i++)
        {
            result[i] = ProjectNode(snapshot, i, scale);
        }

        return result;
    }

    /// <summary>Looks up a single projected <see cref="AndroidAccessibilityNodeInfo"/> by <paramref name="virtualViewId"/>.</summary>
    public bool TryCreateAccessibilityNodeInfo(int virtualViewId, out AndroidAccessibilityNodeInfo info)
    {
        if (_disposed || !IsAttached || _arena is null)
        {
            info = default;
            return false;
        }

        var snapshot = EnsureSnapshot(rootDefaultName: null);
        var scale = MathF.Max(0.5f, _scaleFactorProvider());

        if (virtualViewId == HostVirtualViewId && snapshot.Count > 0)
        {
            info = ProjectNode(snapshot, 0, scale);
            return true;
        }

        for (var i = 0; i < snapshot.Count; i++)
        {
            if (ToVirtualViewId(snapshot[i].NodeId) == virtualViewId)
            {
                info = ProjectNode(snapshot, i, scale);
                return true;
            }
        }

        info = default;
        return false;
    }

    /// <summary>Executes an Android TalkBack action (<c>AccessibilityNodeProvider.performAction</c>) on <paramref name="virtualViewId"/>.</summary>
    public bool PerformAction(int virtualViewId, AndroidAccessibilityAction action)
    {
        if (_disposed || !IsAttached || _arena is null)
        {
            return false;
        }

        var snapshot = EnsureSnapshot(rootDefaultName: null);
        var targetIndex = -1;
        for (var i = 0; i < snapshot.Count; i++)
        {
            if (ToVirtualViewId(snapshot[i].NodeId) == virtualViewId)
            {
                targetIndex = i;
                break;
            }
        }

        if (targetIndex < 0)
        {
            return false;
        }

        var entry = snapshot[targetIndex];
        if (!_arena.IsAlive(entry.NodeId) || entry.Data.IsHidden)
        {
            return false;
        }

        switch (action)
        {
            case AndroidAccessibilityAction.Click:
                if (!entry.Data.IsEnabled || entry.Data.Role is not (SemanticsRole.Button or SemanticsRole.CheckBox or SemanticsRole.RadioButton or SemanticsRole.TabItem))
                {
                    return false;
                }

                _ = _arena.DispatchEvent(entry.NodeId, EventKind.Click);
                _snapshotDirty = true;
                return true;

            case AndroidAccessibilityAction.AccessibilityFocus:
                AccessibilityFocusedVirtualViewId = virtualViewId;
                return true;

            case AndroidAccessibilityAction.ClearAccessibilityFocus:
                if (AccessibilityFocusedVirtualViewId == virtualViewId)
                {
                    AccessibilityFocusedVirtualViewId = HostVirtualViewId;
                }
                return true;

            case AndroidAccessibilityAction.Focus:
                if (!entry.Data.IsEnabled || !entry.Data.IsFocusable)
                {
                    return false;
                }

                _arena.SetStateFlag(entry.NodeId, ElementStateFlags.Focus, true);
                NotifyFocusChanged(entry.NodeId);
                return true;

            case AndroidAccessibilityAction.ClearFocus:
                _arena.SetStateFlag(entry.NodeId, ElementStateFlags.Focus, false);
                _snapshotDirty = true;
                return true;

            default:
                return false;
        }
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

    private AndroidAccessibilityNodeInfo ProjectNode(SemanticsSnapshot snapshot, int index, float scale)
    {
        var node = snapshot[index];
        var data = node.Data;

        var rawBounds = _screenBoundsMapper is not null
            ? _screenBoundsMapper(node.NodeId)
            : new LayoutRect(
                node.LocalBounds.X * scale,
                node.LocalBounds.Y * scale,
                node.LocalBounds.Width * scale,
                node.LocalBounds.Height * scale);

        var parentId = node.ParentIndex >= 0
            ? ToVirtualViewId(snapshot[node.ParentIndex].NodeId)
            : HostVirtualViewId;

        var children = node.ChildCount > 0 ? new int[node.ChildCount] : [];
        var childIdx = node.FirstChildIndex;
        var outIdx = 0;
        while (childIdx >= 0 && outIdx < children.Length)
        {
            children[outIdx++] = ToVirtualViewId(snapshot[childIdx].NodeId);
            childIdx = snapshot[childIdx].NextSiblingIndex;
        }

        var isClickable = data.IsEnabled && data.Role is SemanticsRole.Button or SemanticsRole.CheckBox or SemanticsRole.RadioButton or SemanticsRole.TabItem;
        var isCheckable = data.IsChecked.HasValue || data.Role is SemanticsRole.CheckBox or SemanticsRole.RadioButton;
        var text = data.Role == SemanticsRole.TextBox ? data.Value : data.Name;
        var contentDescription = data.Role == SemanticsRole.TextBox && !string.IsNullOrEmpty(data.Name) ? data.Name : null;

        return new AndroidAccessibilityNodeInfo(
            VirtualViewId: ToVirtualViewId(node.NodeId),
            NodeId: node.NodeId,
            ClassName: MapAndroidClassName(data.Role),
            Text: text,
            ContentDescription: contentDescription,
            HintText: data.HelpText,
            BoundsInScreenPx: rawBounds,
            IsEnabled: data.IsEnabled,
            IsFocusable: data.IsFocusable,
            IsFocused: data.IsFocused,
            IsClickable: isClickable,
            IsCheckable: isCheckable,
            IsChecked: data.IsChecked == true,
            ParentVirtualViewId: parentId,
            ChildVirtualViewIds: children);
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
