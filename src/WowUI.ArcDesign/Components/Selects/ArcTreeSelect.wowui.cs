using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Hierarchical tree node descriptor for <see cref="ArcTreeSelect"/>.</summary>
public sealed record ArcTreeSelectNode(
    string Key,
    string Label,
    IReadOnlyList<ArcTreeSelectNode>? Children = null,
    ArcIconName Icon = ArcIconName.None,
    bool Disabled = false);

/// <summary>
/// Hierarchical expandable tree dropdown picker (<c>ArcTreeSelect.wowui</c> + <c>ArcTreeSelect.wowui.cs</c>)
/// supporting single or multi-check selection, branch expansion, and live search with ancestor auto-expansion.
/// </summary>
public partial class ArcTreeSelect
{
    internal sealed record TreeSelectRow(
        ArcTreeSelectNode Node,
        float IndentPx,
        bool HasChildren,
        bool IsExpanded,
        bool IsSelected);

    private readonly ArcScopedState<int> _expandVersion = new(0);
    private readonly HashSet<string> _expandedKeys = [with(StringComparer.Ordinal)];
    private readonly ArcPopupPortalHost _popupHost = new("ArcTreeSelectPopup")
    {
        MatchAnchorWidth = true,
        MinPopupWidth = 220f,
        EstimatedWidth = 260f,
        EstimatedHeight = 240f
    };
    private NodeId _popupNode = NodeId.None;

    /// <summary>Optional external <see cref="PortalOverlayManager"/>; automatically discovers ambient manager when unset.</summary>
    public PortalOverlayManager? OverlayManager
    {
        get => _popupHost.ExplicitManager;
        set => _popupHost.ExplicitManager = value;
    }

    /// <summary>Preferred anchor placement for the tree dropdown popup (default <see cref="OverlayPlacement.BottomLeft"/>).</summary>
    public OverlayPlacement Placement
    {
        get => _popupHost.Placement;
        set => _popupHost.Placement = value;
    }

    /// <summary>Optional explicit viewport bounds used for anchor flip/shift calculations.</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Active portal overlay entry while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay => _popupHost.ActiveOverlay;

    /// <summary>Placeholder text displayed when no keys are selected.</summary>
    public string Placeholder { get; set; } = "Select node...";

    /// <summary>When true, displays a clear button on the trigger when selection is non-empty.</summary>
    public bool AllowClear { get; set; } = true;

    /// <summary>Callback invoked when the tree dropdown opens or closes.</summary>
    public Action<bool>? OnOpenChange { get; set; }

    /// <summary>Trigger node in <see cref="NodeArena"/>.</summary>
    public NodeId TriggerNode { get; private set; } = NodeId.None;

    /// <summary>True when one or more keys are selected.</summary>
    public bool HasSelection => SelectedKeys is { Count: > 0 };

    private string LiveSearchQuery
    {
        get => SearchQuery;
        set => SearchQuery = value ?? string.Empty;
    }

    /// <summary>Formatted summary of selected node labels, or <see cref="Placeholder"/>.</summary>
    public string DisplayText
    {
        get
        {
            var keys = SelectedKeys;
            if (keys is null || keys.Count == 0) return Placeholder;
            var lookup = new Dictionary<string, string>(StringComparer.Ordinal);
            IndexLabels(Nodes, lookup);
            var labels = new List<string>(keys.Count);
            for (var i = 0; i < keys.Count; i++)
            {
                labels.Add(lookup.TryGetValue(keys[i], out var lbl) ? lbl : keys[i]);
            }
            return string.Join(", ", labels);
        }
    }

    internal IReadOnlyList<TreeSelectRow> VisibleRows
    {
        get
        {
            _ = _expandVersion.Value;
            var roots = Nodes;
            if (roots is null || roots.Count == 0) return [];
            var query = SearchQuery.Trim();
            var hasQuery = query.Length > 0;
            var selectedSet = new HashSet<string>(SelectedKeys ?? [], StringComparer.Ordinal);
            var rows = new List<TreeSelectRow>();
            FlattenNodes(roots, depth: 0, query, hasQuery, selectedSet, rows);
            return rows;
        }
    }

    /// <summary>Expands or collapses the branch identified by <paramref name="key"/>.</summary>
    public void ToggleExpand(string key)
    {
        if (string.IsNullOrEmpty(key)) return;
        if (!_expandedKeys.Add(key))
        {
            _expandedKeys.Remove(key);
        }
        _expandVersion.Value = _expandVersion.Peek() + 1;
    }

    /// <summary>Expands all parent nodes in <see cref="Nodes"/>.</summary>
    public void ExpandAll()
    {
        CollectBranchKeys(Nodes, _expandedKeys);
        _expandVersion.Value = _expandVersion.Peek() + 1;
    }

    /// <summary>Collapses all expanded branches.</summary>
    public void CollapseAll()
    {
        _expandedKeys.Clear();
        _expandVersion.Value = _expandVersion.Peek() + 1;
    }

    /// <summary>Selects or toggles <paramref name="key"/> depending on <see cref="Checkable"/>.</summary>
    public void ToggleSelect(string key)
    {
        if (Disabled || string.IsNullOrEmpty(key) || IsNodeDisabled(Nodes, key)) return;
        if (!Checkable)
        {
            var single = new[] { key };
            SelectedKeys = single;
            Open = false;
            OnOpenChange?.Invoke(false);
            OnChange?.Invoke(single);
            return;
        }

        var existing = SelectedKeys;
        var next = new List<string>();
        var removed = false;
        if (existing is not null)
        {
            for (var i = 0; i < existing.Count; i++)
            {
                if (string.Equals(existing[i], key, StringComparison.Ordinal))
                {
                    removed = true;
                }
                else
                {
                    next.Add(existing[i]);
                }
            }
        }
        if (!removed)
        {
            next.Add(key);
        }

        SelectedKeys = next;
        OnChange?.Invoke(next);
    }

    /// <summary>Clears all selected keys.</summary>
    public void Clear()
    {
        if (Disabled) return;
        SelectedKeys = [];
        OnChange?.Invoke([]);
    }

    private void HandleTriggerClick(RoutedEvent evt)
    {
        if (Disabled) return;
        evt.StopPropagation();
        var next = !Open;
        Open = next;
        OnOpenChange?.Invoke(next);
    }

    private void HandleClearClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        Clear();
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        if ((VirtualKey)evt.KeyCode == VirtualKey.Escape && Open)
        {
            Open = false;
            OnOpenChange?.Invoke(false);
            evt.PreventDefault();
        }
    }

    private void FlattenNodes(
        IReadOnlyList<ArcTreeSelectNode> nodes,
        int depth,
        string query,
        bool hasQuery,
        HashSet<string> selectedSet,
        List<TreeSelectRow> sink)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            var hasChildren = node.Children is { Count: > 0 };
            if (hasQuery && !SubtreeMatches(node, query))
            {
                continue;
            }

            var isExpanded = hasChildren && (hasQuery || _expandedKeys.Contains(node.Key));
            sink.Add(new TreeSelectRow(
                node,
                IndentPx: depth * 16f,
                HasChildren: hasChildren,
                IsExpanded: isExpanded,
                IsSelected: selectedSet.Contains(node.Key)));

            if (isExpanded && node.Children is not null)
            {
                FlattenNodes(node.Children, depth + 1, query, hasQuery, selectedSet, sink);
            }
        }
    }

    private static bool SubtreeMatches(ArcTreeSelectNode node, string query)
    {
        if (node.Label.Contains(query, StringComparison.OrdinalIgnoreCase)
            || node.Key.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (node.Children is not null)
        {
            for (var i = 0; i < node.Children.Count; i++)
            {
                if (SubtreeMatches(node.Children[i], query)) return true;
            }
        }
        return false;
    }

    private static bool IsNodeDisabled(IReadOnlyList<ArcTreeSelectNode>? nodes, string key)
    {
        if (nodes is null) return false;
        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (string.Equals(n.Key, key, StringComparison.Ordinal)) return n.Disabled;
            if (n.Children is not null && IsNodeDisabled(n.Children, key)) return true;
        }
        return false;
    }

    private static void IndexLabels(IReadOnlyList<ArcTreeSelectNode>? nodes, Dictionary<string, string> lookup)
    {
        if (nodes is null) return;
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            lookup[node.Key] = node.Label;
            if (node.Children is not null) IndexLabels(node.Children, lookup);
        }
    }

    private static void CollectBranchKeys(IReadOnlyList<ArcTreeSelectNode>? nodes, HashSet<string> keys)
    {
        if (nodes is null) return;
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (node.Children is { Count: > 0 })
            {
                keys.Add(node.Key);
                CollectBranchKeys(node.Children, keys);
            }
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _expandVersion.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        _popupHost.Attach(
            arena,
            rootNode,
            ref disposables,
            isOpen: () => Open,
            getPopupNode: () => _popupNode,
            getAnchorNode: () => TriggerNode,
            getViewportRect: () => ResolveViewportRect(ViewportRect),
            refreshPopup: (a, popup) =>
            {
                var theme = CurrentTheme;
                var globalToken = ResolveArcToken(in theme, ResolveActiveConfigProvider(), out _);
                var token = ArcSelectToken.FromGlobal(in globalToken);
                ApplyExtendedLayoutTree(a, popup, in token);
                StyleResolver.ResolveTree(a, popup);
            },
            onDismissed: () =>
            {
                if (Open)
                {
                    Open = false;
                    OnOpenChange?.Invoke(false);
                }
            },
            isBlocked: () => Disabled || AmbientDisabled);

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Button,
                name: Placeholder,
                value: HasSelection ? DisplayText : string.Empty,
                isEnabled: !Disabled,
                isFocusable: !Disabled);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var globalToken = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcSelectToken.FromGlobal(in globalToken);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        _popupHost.RefreshTheme(arena, (a, popup) =>
        {
            ApplyExtendedLayoutTree(a, popup, in token);
            StyleResolver.ResolveTree(a, popup);
        });
    }
}
