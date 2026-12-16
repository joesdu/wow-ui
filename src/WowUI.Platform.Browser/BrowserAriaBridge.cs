using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Browser;

/// <summary>
/// Accessibility-only browser ARIA DOM projection bridge implementing <see cref="IAccessibilityBridge"/>.
/// Projects <see cref="SemanticsTree"/> snapshots into minimal incremental <see cref="BrowserAriaPatch"/>
/// (<c>Add</c>/<c>Update</c>/<c>Remove</c>) batches with WAI-ARIA roles, labels, states, tabindex, and bounding rects —
/// incurring zero DOM visual layout/paint overhead and zero work when inactive.
/// </summary>
public sealed class BrowserAriaBridge : IAccessibilityBridge
{
    private readonly record struct ProjectedNode(
        uint ParentNodeId,
        string Role,
        string Label,
        string? Value,
        bool? Checked,
        bool Disabled,
        int TabIndex,
        LayoutRect Bounds);

    private readonly IBrowserJsHost _jsHost;
    private readonly Dictionary<uint, ProjectedNode> _projected = new();
    private readonly List<uint> _removalScratch = new();
    private readonly List<BrowserAriaPatch> _patchScratch = new();

    private NodeArena? _arena;
    private NodeId _root = NodeId.None;
    private Func<NodeId, LayoutRect>? _boundsMapper;
    private bool _clientActive;
    private bool _dirty = true;
    private bool _disposed;

    /// <summary>Creates a browser ARIA projection bridge targeting <paramref name="jsHost"/>.</summary>
    public BrowserAriaBridge(IBrowserJsHost jsHost)
    {
        ArgumentNullException.ThrowIfNull(jsHost);
        _jsHost = jsHost;
    }

    /// <inheritdoc />
    public bool IsClientActive => _clientActive;

    /// <summary>True while attached to a live <see cref="NodeArena"/> root.</summary>
    public bool IsAttached => _arena is not null && !_root.IsNone;

    /// <summary>Number of ARIA mirror nodes currently synchronized to the browser DOM.</summary>
    public int ProjectedNodeCount => _projected.Count;

    /// <summary>Total number of incremental sync passes that emitted at least one patch.</summary>
    public int SyncCount { get; private set; }

    /// <summary>Most recently focused <see cref="NodeId"/> reported to the ARIA mirror.</summary>
    public NodeId LastFocusedNode { get; private set; } = NodeId.None;

    /// <summary>Enables or disables accessibility projection (zero per-frame work while false).</summary>
    public void SetClientActive(bool active)
    {
        if (_clientActive == active) return;
        _clientActive = active;
        if (active)
        {
            _dirty = true;
        }
        else if (_projected.Count > 0)
        {
            ClearProjectedDom();
        }
    }

    /// <inheritdoc />
    public void Attach(NodeArena arena, NodeId root, Func<NodeId, LayoutRect>? screenBoundsMapper = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ObjectDisposedException.ThrowIf(_disposed, this);

        _arena = arena;
        _root = root;
        _boundsMapper = screenBoundsMapper;
        _dirty = true;
    }

    /// <inheritdoc />
    public void Detach()
    {
        ClearProjectedDom();
        _arena = null;
        _root = NodeId.None;
        _boundsMapper = null;
        _dirty = true;
    }

    /// <inheritdoc />
    public void NotifyTreeChanged()
    {
        if (_disposed || !IsAttached) return;
        _dirty = true;
    }

    /// <inheritdoc />
    public void NotifyFocusChanged(NodeId focusedNode)
    {
        if (_disposed || !IsAttached || !_clientActive) return;
        LastFocusedNode = focusedNode;
        _dirty = true;
        if (!focusedNode.IsNone)
        {
            _jsHost.FocusAriaNode(focusedNode.RawValue);
        }
    }

    /// <inheritdoc />
    public void NotifyPropertyChanged(
        NodeId node,
        AccessibilityPropertyKind property,
        string? oldValue = null,
        string? newValue = null)
    {
        if (_disposed || !IsAttached || !_clientActive) return;
        _dirty = true;
    }

    /// <summary>
    /// Computes the minimal incremental <see cref="BrowserAriaPatch"/> diff from the current <see cref="SemanticsTree"/>
    /// and forwards non-empty patches to <see cref="IBrowserJsHost.ApplyAriaPatches"/>.
    /// Returns an empty list when inactive, detached, or unchanged.
    /// </summary>
    public IReadOnlyList<BrowserAriaPatch> SyncSemantics(string? rootDefaultName = null, bool force = false)
    {
        if (_disposed || !IsAttached || _arena is null || !_clientActive)
        {
            return [];
        }

        if (!force && !_dirty)
        {
            return [];
        }

        _dirty = false;
        var snapshot = SemanticsTree.BuildSnapshot(_arena, _root, rootDefaultName);
        _patchScratch.Clear();

        var seen = new HashSet<uint>(snapshot.Count);
        for (var i = 0; i < snapshot.Count; i++)
        {
            var node = snapshot[i];
            var rawId = node.NodeId.RawValue;
            seen.Add(rawId);

            var parentRawId = node.ParentIndex >= 0 ? snapshot[node.ParentIndex].NodeId.RawValue : 0u;
            var bounds = _boundsMapper is not null ? _boundsMapper(node.NodeId) : node.LocalBounds;
            var nextState = new ProjectedNode(
                ParentNodeId: parentRawId,
                Role: MapAriaRole(node.Data.Role),
                Label: node.Data.Name,
                Value: node.Data.Value,
                Checked: node.Data.IsChecked,
                Disabled: !node.Data.IsEnabled,
                TabIndex: node.Data.IsFocusable ? 0 : -1,
                Bounds: bounds);

            if (!_projected.TryGetValue(rawId, out var prevState))
            {
                _projected[rawId] = nextState;
                _patchScratch.Add(CreatePatch(BrowserAriaPatchKind.Add, rawId, in nextState));
            }
            else if (prevState != nextState)
            {
                _projected[rawId] = nextState;
                _patchScratch.Add(CreatePatch(BrowserAriaPatchKind.Update, rawId, in nextState));
            }
        }

        _removalScratch.Clear();
        foreach (var existingId in _projected.Keys)
        {
            if (!seen.Contains(existingId))
            {
                _removalScratch.Add(existingId);
            }
        }

        for (var i = 0; i < _removalScratch.Count; i++)
        {
            var removedId = _removalScratch[i];
            _projected.Remove(removedId);
            _patchScratch.Add(new BrowserAriaPatch(
                BrowserAriaPatchKind.Remove,
                removedId,
                0u,
                string.Empty,
                string.Empty,
                null,
                null,
                false,
                -1,
                0f,
                0f,
                0f,
                0f));
        }

        if (_patchScratch.Count == 0)
        {
            return [];
        }

        var result = _patchScratch.ToArray();
        SyncCount++;
        _jsHost.ApplyAriaPatches(result);
        return result;
    }

    /// <summary>Invokes an accessible click action originating from a screen reader or keyboard activation on the ARIA mirror element.</summary>
    public bool TryInvokeNode(uint nodeRawId)
    {
        if (_disposed || _arena is null) return false;
        var node = new NodeId(nodeRawId);
        if (!_arena.IsAlive(node)) return false;

        var data = SemanticsTree.ResolveNode(_arena, node);
        if (!data.IsEnabled || data.IsHidden) return false;
        if (data.Role is not (SemanticsRole.Button or SemanticsRole.CheckBox or SemanticsRole.RadioButton or SemanticsRole.TabItem))
        {
            return false;
        }

        _ = _arena.DispatchEvent(node, EventKind.Click);
        _dirty = true;
        return true;
    }

    /// <summary>Maps a WowUI <see cref="SemanticsRole"/> to its standard WAI-ARIA role attribute value.</summary>
    public static string MapAriaRole(SemanticsRole role) => role switch
    {
        SemanticsRole.Window => "application",
        SemanticsRole.Group => "group",
        SemanticsRole.Button => "button",
        SemanticsRole.Text => "text",
        SemanticsRole.TextBox => "textbox",
        SemanticsRole.CheckBox => "checkbox",
        SemanticsRole.RadioButton => "radio",
        SemanticsRole.Tab => "tablist",
        SemanticsRole.TabItem => "tab",
        SemanticsRole.List => "list",
        SemanticsRole.ListItem => "listitem",
        SemanticsRole.Dialog => "dialog",
        _ => "presentation"
    };

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Detach();
    }

    private void ClearProjectedDom()
    {
        if (_projected.Count == 0) return;

        var removals = new BrowserAriaPatch[_projected.Count];
        var idx = 0;
        foreach (var rawId in _projected.Keys)
        {
            removals[idx++] = new BrowserAriaPatch(
                BrowserAriaPatchKind.Remove,
                rawId,
                0u,
                string.Empty,
                string.Empty,
                null,
                null,
                false,
                -1,
                0f,
                0f,
                0f,
                0f);
        }
        _projected.Clear();
        _jsHost.ApplyAriaPatches(removals);
    }

    private static BrowserAriaPatch CreatePatch(BrowserAriaPatchKind kind, uint rawId, in ProjectedNode state) => new(
        Kind: kind,
        NodeId: rawId,
        ParentNodeId: state.ParentNodeId,
        Role: state.Role,
        Label: state.Label,
        Value: state.Value,
        Checked: state.Checked,
        Disabled: state.Disabled,
        TabIndex: state.TabIndex,
        X: state.Bounds.X,
        Y: state.Bounds.Y,
        Width: state.Bounds.Width,
        Height: state.Bounds.Height);
}
