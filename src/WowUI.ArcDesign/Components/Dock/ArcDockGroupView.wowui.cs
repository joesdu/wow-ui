using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Tabbed IDE dock pane container (<c>ArcDockGroupView.wowui</c> + <c>ArcDockGroupView.wowui.cs</c>)
/// combining a keyboard-navigable <see cref="ArcDockTab"/> strip, pin/split/close chrome actions,
/// active pane host slot mounting, and focused-group accent highlighting.
/// </summary>
public partial class ArcDockGroupView
{
    internal sealed record IndexedPane(int Index, bool IsActive, ArcDockPaneModel Pane);

    private readonly ArcScopedState<string?> _uncontrolledActivePaneId = new(null);
    private readonly ArcScopedState<bool> _isGroupDragOver = new(false);
    private NodeId _tabStripNode = NodeId.None;
    private NodeId _bodyHostNode = NodeId.None;
    private AnchorSlot? _activeContentSlot;

    /// <summary>Optional callback invoked when the user clicks the split-group toolbar action.</summary>
    public Action<string>? OnSplitGroup { get; set; }

    /// <summary>Optional callback invoked when pointer interaction focuses this dock group.</summary>
    public Action<string>? OnFocusGroup { get; set; }

    /// <summary>Optional callback invoked when a dock pane tab is dragged onto this group or reordered (paneId, targetGroupId, targetIndex).</summary>
    public Action<string, string, int?>? OnMovePane { get; set; }

    /// <summary>True while a dragged dock pane is hovering over this group container.</summary>
    public bool IsGroupDragOver => _isGroupDragOver.Value;

    /// <summary>Resolved active pane identifier within this group, or <see langword="null"/> when empty.</summary>
    public string? EffectiveActivePaneId => ResolveActivePaneId(Panes, ActivePaneId ?? _uncontrolledActivePaneId.Value);

    /// <summary>Currently active <see cref="ArcDockPaneModel"/> in this group, or <see langword="null"/>.</summary>
    public ArcDockPaneModel? ActivePane
    {
        get
        {
            var panes = Panes;
            var activeId = EffectiveActivePaneId;
            if (panes is null || string.IsNullOrEmpty(activeId)) return null;
            for (var i = 0; i < panes.Count; i++)
            {
                if (string.Equals(panes[i].PaneId, activeId, StringComparison.Ordinal))
                {
                    return panes[i];
                }
            }
            return null;
        }
    }

    private bool CanSplit => OnSplitGroup is not null && Panes is { Count: > 0 };

    internal IndexedPane[] IndexedPanes
    {
        get
        {
            var src = Panes;
            if (src is null || src.Count == 0) return [];
            var active = EffectiveActivePaneId;
            var result = new IndexedPane[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                var pane = src[i];
                result[i] = new IndexedPane(i, string.Equals(pane.PaneId, active, StringComparison.Ordinal), pane);
            }
            return result;
        }
    }

    /// <summary>Activates the pane identified by <paramref name="paneId"/> and invokes <see cref="OnSelectPane"/>.</summary>
    public void SelectPane(string paneId)
    {
        if (string.IsNullOrEmpty(paneId) || !ContainsPane(Panes, paneId)) return;
        if (ActivePaneId is null)
        {
            _uncontrolledActivePaneId.Value = paneId;
        }
        else
        {
            ActivePaneId = paneId;
        }
        OnFocusGroup?.Invoke(GroupId);
        OnSelectPane?.Invoke(paneId);
    }

    /// <summary>Requests closing the pane identified by <paramref name="paneId"/>.</summary>
    public void ClosePane(string paneId)
    {
        if (string.IsNullOrEmpty(paneId)) return;
        OnClosePane?.Invoke(paneId);
    }

    /// <summary>Requests toggling pin state on the pane identified by <paramref name="paneId"/>.</summary>
    public void PinPane(string paneId)
    {
        if (string.IsNullOrEmpty(paneId)) return;
        OnPinPane?.Invoke(paneId);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledActivePaneId.Attach(ref disposables);
        _isGroupDragOver.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        if (!_tabStripNode.IsNone && arena.IsAlive(_tabStripNode))
        {
            SemanticsTree.SetSemantics(arena, _tabStripNode, role: SemanticsRole.Tab, name: "Dock tabs");
        }

        WowSlot? mountedSlot = null;
        disposables.Add(new ReactiveEffect(() =>
        {
            var active = ActivePane;
            if (!arena.IsAlive(rootNode)) return;

            SyncSemantics(arena, rootNode);

            var nextSlot = active?.Content;
            if (ReferenceEquals(mountedSlot, nextSlot))
            {
                return;
            }

            _activeContentSlot?.Dispose();
            _activeContentSlot = null;
            mountedSlot = nextSlot;

            if (nextSlot is { } slot && !_bodyHostNode.IsNone && arena.IsAlive(_bodyHostNode))
            {
                _ = ReactiveScheduler.RunUntracked(() =>
                {
                    var anchor = new AnchorSlot(arena, _bodyHostNode);
                    anchor.Mount(slot);
                    _activeContentSlot = anchor;
                    StyleResolver.ResolveTree(arena, _bodyHostNode);
                    return (byte)0;
                });
            }
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            mountedSlot = null;
            _activeContentSlot?.Dispose();
            _activeContentSlot = null;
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
        var name = string.IsNullOrEmpty(GroupId) ? "Dock group" : GroupId;
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: name, value: EffectiveActivePaneId);
    }

    private void HandleGroupPointerDown() => OnFocusGroup?.Invoke(GroupId);

    private void HandleTabPaneDropped(ArcDockDragPayload payload, string targetPaneId, bool insertAfter)
    {
        _isGroupDragOver.Value = false;
        if (string.IsNullOrEmpty(payload.PaneId) || string.IsNullOrEmpty(GroupId)) return;

        var panes = Panes;
        int? targetIndex = null;
        if (panes is not null)
        {
            for (var i = 0; i < panes.Count; i++)
            {
                if (string.Equals(panes[i].PaneId, targetPaneId, StringComparison.Ordinal))
                {
                    targetIndex = insertAfter ? i + 1 : i;
                    break;
                }
            }
        }
        OnMovePane?.Invoke(payload.PaneId, GroupId, targetIndex);
    }

    private void HandleGroupDragOver(RoutedEvent evt)
    {
        if (evt.DataTransfer?.LocalPayload is not ArcDockDragPayload) return;
        _isGroupDragOver.Value = true;
        evt.DataTransfer.DropEffect = DragDropEffect.Move;
        evt.PreventDefault();
        evt.StopPropagation();
    }

    private void HandleGroupDragLeave(RoutedEvent _) => _isGroupDragOver.Value = false;

    private void HandleGroupDrop(RoutedEvent evt)
    {
        _isGroupDragOver.Value = false;
        if (evt.DataTransfer?.LocalPayload is not ArcDockDragPayload payload || string.IsNullOrEmpty(GroupId)) return;
        OnMovePane?.Invoke(payload.PaneId, GroupId, null);
        evt.DataTransfer.DropEffect = DragDropEffect.Move;
        evt.PreventDefault();
        evt.StopPropagation();
    }

    private void HandlePinActive()
    {
        if (ActivePane is { CanPin: true } active)
        {
            PinPane(active.PaneId);
        }
    }

    private void HandleSplitGroup() => OnSplitGroup?.Invoke(GroupId);

    private void HandleCloseActive()
    {
        if (ActivePane is { CanClose: true } active)
        {
            ClosePane(active.PaneId);
        }
    }

    private void HandleTabStripKeyDown(RoutedEvent evt)
    {
        var panes = Panes;
        if (panes is null || panes.Count == 0) return;

        var key = (VirtualKey)evt.KeyCode;
        var activeId = EffectiveActivePaneId;
        var currentIdx = 0;
        for (var i = 0; i < panes.Count; i++)
        {
            if (string.Equals(panes[i].PaneId, activeId, StringComparison.Ordinal))
            {
                currentIdx = i;
                break;
            }
        }

        switch (key)
        {
            case VirtualKey.Right:
                SelectPane(panes[(currentIdx + 1) % panes.Count].PaneId);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.Left:
                SelectPane(panes[(currentIdx - 1 + panes.Count) % panes.Count].PaneId);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.Home:
                SelectPane(panes[0].PaneId);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.End:
                SelectPane(panes[panes.Count - 1].PaneId);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
        }
    }

    private static bool ContainsPane(IReadOnlyList<ArcDockPaneModel>? panes, string paneId)
    {
        if (panes is null) return false;
        for (var i = 0; i < panes.Count; i++)
        {
            if (string.Equals(panes[i].PaneId, paneId, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private static string? ResolveActivePaneId(IReadOnlyList<ArcDockPaneModel>? panes, string? candidate)
    {
        if (panes is null || panes.Count == 0) return null;
        if (!string.IsNullOrEmpty(candidate) && ContainsPane(panes, candidate))
        {
            return candidate;
        }
        return panes[0].PaneId;
    }
}
