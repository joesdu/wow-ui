using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Edge-collapsed IDE auto-hide tool strip (<c>ArcDockAutoHide.wowui</c> + <c>ArcDockAutoHide.wowui.cs</c>)
/// supporting Left, Right, and Bottom workspace edges with expandable flyout pane preview and pin restoration.
/// </summary>
public partial class ArcDockAutoHide
{
    internal sealed record IndexedAutoHidePane(int Index, bool IsExpanded, ArcDockPaneModel Pane);

    private readonly ArcScopedState<string?> _uncontrolledExpandedId = new(null);
    private NodeId _flyoutHostNode = NodeId.None;
    private AnchorSlot? _flyoutContentSlot;

    /// <summary>Optional callback invoked when the user clicks the pin icon inside the expanded flyout.</summary>
    public Action<string>? OnPinPane { get; set; }

    /// <summary>Resolved expanded pane identifier, or <see langword="null"/> when collapsed.</summary>
    public string? EffectiveExpandedPaneId => ResolveExpandedId(Panes, ExpandedPaneId ?? _uncontrolledExpandedId.Value);

    /// <summary>Currently expanded <see cref="ArcDockPaneModel"/>, or <see langword="null"/>.</summary>
    public ArcDockPaneModel? ExpandedPane
    {
        get
        {
            var panes = Panes;
            var id = EffectiveExpandedPaneId;
            if (panes is null || string.IsNullOrEmpty(id)) return null;
            for (var i = 0; i < panes.Count; i++)
            {
                if (string.Equals(panes[i].PaneId, id, StringComparison.Ordinal))
                {
                    return panes[i];
                }
            }
            return null;
        }
    }

    internal IndexedAutoHidePane[] IndexedPanes
    {
        get
        {
            var src = Panes;
            if (src is null || src.Count == 0) return [];
            var expanded = EffectiveExpandedPaneId;
            var arr = new IndexedAutoHidePane[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                var p = src[i];
                arr[i] = new IndexedAutoHidePane(i, string.Equals(p.PaneId, expanded, StringComparison.Ordinal), p);
            }
            return arr;
        }
    }

    /// <summary>Toggles expansion of <paramref name="paneId"/> and invokes <see cref="OnTogglePane"/>.</summary>
    public void TogglePane(string paneId)
    {
        if (string.IsNullOrEmpty(paneId)) return;
        var current = EffectiveExpandedPaneId;
        var next = string.Equals(current, paneId, StringComparison.Ordinal) ? null : paneId;
        if (ExpandedPaneId is null)
        {
            _uncontrolledExpandedId.Value = next;
        }
        else
        {
            ExpandedPaneId = next;
        }
        OnTogglePane?.Invoke(next);
    }

    /// <summary>Collapses any expanded auto-hide flyout pane.</summary>
    public void Collapse()
    {
        var current = EffectiveExpandedPaneId;
        if (current is null) return;
        _uncontrolledExpandedId.Value = null;
        if (ExpandedPaneId is not null)
        {
            ExpandedPaneId = null;
        }
        OnTogglePane?.Invoke(null);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledExpandedId.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        WowSlot? mountedSlot = null;
        disposables.Add(new ReactiveEffect(() =>
        {
            var pane = ExpandedPane;
            if (!arena.IsAlive(rootNode)) return;

            SyncSemantics(arena, rootNode);

            var nextSlot = pane?.Content;
            if (ReferenceEquals(mountedSlot, nextSlot))
            {
                return;
            }

            _flyoutContentSlot?.Dispose();
            _flyoutContentSlot = null;
            mountedSlot = nextSlot;

            if (nextSlot is { } slot && !_flyoutHostNode.IsNone && arena.IsAlive(_flyoutHostNode))
            {
                _ = ReactiveScheduler.RunUntracked(() =>
                {
                    var anchor = new AnchorSlot(arena, _flyoutHostNode);
                    anchor.Mount(slot);
                    _flyoutContentSlot = anchor;
                    StyleResolver.ResolveTree(arena, _flyoutHostNode);
                    return (byte)0;
                });
            }
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            mountedSlot = null;
            _flyoutContentSlot?.Dispose();
            _flyoutContentSlot = null;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcDockToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var edgeName = Edge switch
        {
            ArcDockAutoHideEdge.Right => "Right auto-hide strip",
            ArcDockAutoHideEdge.Bottom => "Bottom auto-hide strip",
            _ => "Left auto-hide strip"
        };
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: edgeName, value: EffectiveExpandedPaneId ?? "collapsed");
    }

    private void HandlePinExpanded()
    {
        if (ExpandedPane is { CanPin: true } pane)
        {
            Collapse();
            OnPinPane?.Invoke(pane.PaneId);
        }
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if ((VirtualKey)evt.KeyCode == VirtualKey.Escape && EffectiveExpandedPaneId is not null)
        {
            Collapse();
            evt.PreventDefault();
            evt.StopPropagation();
        }
    }

    private static string? ResolveExpandedId(IReadOnlyList<ArcDockPaneModel>? panes, string? candidate)
    {
        if (panes is null || panes.Count == 0 || string.IsNullOrEmpty(candidate)) return null;
        for (var i = 0; i < panes.Count; i++)
        {
            if (string.Equals(panes[i].PaneId, candidate, StringComparison.Ordinal))
            {
                return candidate;
            }
        }
        return null;
    }
}
