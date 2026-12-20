using System.Text.Json;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Root IDE docking workspace (<c>ArcDockLayout.wowui</c> + <c>ArcDockLayout.wowui.cs</c>)
/// orchestrating split tabbed dock groups, draggable ratio splitter, edge auto-hide strip,
/// Ctrl+Tab keyboard pane switcher, and zero-reflection <see cref="ArcDockJsonContext"/> JSON persistence.
/// </summary>
public partial class ArcDockLayout
{
    private const float MinSplitRatio = 0.15f;
    private const float MaxSplitRatio = 0.85f;
    private static readonly ushort ClsLayoutCell = CssAtomRegistry.Intern("arc-dock-layout-cell");

    internal sealed record IndexedGroup(int Index, bool IsFocused, ArcDockGroupModel Group);

    private readonly ArcScopedState<string?> _expandedAutoHideId = new(null);
    private readonly ArcScopedState<bool> _switcherOpen = new(false);
    private readonly ArcScopedState<int> _switcherIndex = new(0);
    private readonly ArcScopedState<bool> _isDraggingSplitter = new(false);
    private NodeId _splitHostNode = NodeId.None;
    private float _dragStartCoord;
    private float _dragStartRatio;
    private int _capturedPointerId = -1;

    /// <summary>Workspace edge used by the embedded <see cref="ArcDockAutoHide"/> strip (default <see cref="ArcDockAutoHideEdge.Left"/>).</summary>
    public ArcDockAutoHideEdge AutoHideEdge { get; set; } = ArcDockAutoHideEdge.Left;

    /// <summary>Clamped primary split ratio within <c>[0.15, 0.85]</c>.</summary>
    public float EffectiveSplitRatio => ClampRatio(SplitRatio);

    /// <summary>Resolved active group identifier, falling back to the first group when unset.</summary>
    public string? EffectiveActiveGroupId => ResolveActiveGroupId(Groups, ActiveGroupId);

    /// <summary>All docked panes flattened across groups in display order (used by Ctrl+Tab switcher).</summary>
    public ArcDockPaneModel[] AllDockedPanes
    {
        get
        {
            var groups = Groups;
            if (groups is null || groups.Count == 0) return Array.Empty<ArcDockPaneModel>();
            var total = 0;
            for (var i = 0; i < groups.Count; i++)
            {
                total += groups[i].Panes?.Count ?? 0;
            }
            if (total == 0) return Array.Empty<ArcDockPaneModel>();
            var list = new ArcDockPaneModel[total];
            var idx = 0;
            for (var i = 0; i < groups.Count; i++)
            {
                var panes = groups[i].Panes;
                if (panes is null) continue;
                for (var j = 0; j < panes.Count; j++)
                {
                    list[idx++] = panes[j];
                }
            }
            return list;
        }
    }

    private bool HasAutoHidePanes => AutoHidePanes is { Count: > 0 };

    internal IndexedGroup[] IndexedGroups
    {
        get
        {
            var groups = Groups;
            if (groups is null || groups.Count == 0) return Array.Empty<IndexedGroup>();
            var activeGroup = EffectiveActiveGroupId;
            var arr = new IndexedGroup[groups.Count];
            for (var i = 0; i < groups.Count; i++)
            {
                var g = groups[i];
                arr[i] = new IndexedGroup(i, string.Equals(g.GroupId, activeGroup, StringComparison.Ordinal), g);
            }
            return arr;
        }
    }

    /// <summary>Captures a strongly-typed AOT-safe <see cref="ArcDockLayoutSnapshot"/> of the current workspace state.</summary>
    public ArcDockLayoutSnapshot CaptureSnapshot()
    {
        var groups = Groups;
        var groupSnaps = new ArcDockGroupSnapshot[groups?.Count ?? 0];
        if (groups is not null)
        {
            for (var i = 0; i < groups.Count; i++)
            {
                groupSnaps[i] = ArcDockGroupSnapshot.FromModel(groups[i]);
            }
        }

        var autoHide = AutoHidePanes;
        var autoHideSnaps = new ArcDockPaneSnapshot[autoHide?.Count ?? 0];
        if (autoHide is not null)
        {
            for (var i = 0; i < autoHide.Count; i++)
            {
                autoHideSnaps[i] = ArcDockPaneSnapshot.FromModel(autoHide[i]);
            }
        }

        return new ArcDockLayoutSnapshot(
            Version: 1,
            SplitOrientation: (int)SplitOrientation,
            SplitRatio: EffectiveSplitRatio,
            ActiveGroupId: EffectiveActiveGroupId,
            Groups: groupSnaps,
            AutoHidePanes: autoHideSnaps);
    }

    /// <summary>Serializes the workspace layout to JSON using the zero-reflection <see cref="ArcDockJsonContext"/>.</summary>
    public string SaveLayoutJson()
    {
        var snapshot = CaptureSnapshot();
        return JsonSerializer.Serialize(snapshot, ArcDockJsonContext.Default.ArcDockLayoutSnapshot);
    }

    /// <summary>
    /// Restores the workspace layout from <paramref name="json"/> using the zero-reflection <see cref="ArcDockJsonContext"/>.
    /// Returns <see langword="false"/> if the payload is null, empty, or malformed JSON.
    /// </summary>
    public bool LoadLayoutJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;

        ArcDockLayoutSnapshot? snapshot;
        try
        {
            snapshot = JsonSerializer.Deserialize(json, ArcDockJsonContext.Default.ArcDockLayoutSnapshot);
        }
        catch (JsonException)
        {
            return false;
        }

        if (snapshot is null) return false;

        var restoredGroups = new ArcDockGroupModel[snapshot.Groups?.Length ?? 0];
        if (snapshot.Groups is not null)
        {
            for (var i = 0; i < snapshot.Groups.Length; i++)
            {
                restoredGroups[i] = snapshot.Groups[i].ToModel();
            }
        }

        var restoredAutoHide = new ArcDockPaneModel[snapshot.AutoHidePanes?.Length ?? 0];
        if (snapshot.AutoHidePanes is not null)
        {
            for (var i = 0; i < snapshot.AutoHidePanes.Length; i++)
            {
                restoredAutoHide[i] = snapshot.AutoHidePanes[i].ToModel();
            }
        }

        SplitOrientation = snapshot.SplitOrientation == (int)ArcDockSplitOrientation.Vertical
            ? ArcDockSplitOrientation.Vertical
            : ArcDockSplitOrientation.Horizontal;
        SplitRatio = ClampRatio(snapshot.SplitRatio);
        Groups = restoredGroups;
        AutoHidePanes = restoredAutoHide;
        ActiveGroupId = ResolveActiveGroupId(restoredGroups, snapshot.ActiveGroupId);
        _expandedAutoHideId.Value = null;

        NotifyLayoutChanged();
        return true;
    }

    /// <summary>Activates the pane matching <paramref name="paneId"/> across docked groups or auto-hide strips.</summary>
    public bool ActivatePane(string paneId)
    {
        if (string.IsNullOrEmpty(paneId)) return false;

        var groups = Groups;
        if (groups is not null)
        {
            for (var g = 0; g < groups.Count; g++)
            {
                var group = groups[g];
                var panes = group.Panes;
                if (panes is null) continue;
                for (var p = 0; p < panes.Count; p++)
                {
                    if (string.Equals(panes[p].PaneId, paneId, StringComparison.Ordinal))
                    {
                        var updated = CopyGroups(groups);
                        updated[g] = group with { ActivePaneId = paneId };
                        Groups = updated;
                        ActiveGroupId = group.GroupId;
                        NotifyLayoutChanged();
                        return true;
                    }
                }
            }
        }

        var autoHide = AutoHidePanes;
        if (autoHide is not null)
        {
            for (var i = 0; i < autoHide.Count; i++)
            {
                if (string.Equals(autoHide[i].PaneId, paneId, StringComparison.Ordinal))
                {
                    _expandedAutoHideId.Value = paneId;
                    NotifyLayoutChanged();
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Closes the closable pane matching <paramref name="paneId"/> from docked groups or auto-hide panes.</summary>
    public bool ClosePane(string paneId)
    {
        if (string.IsNullOrEmpty(paneId)) return false;

        var groups = Groups;
        if (groups is not null)
        {
            for (var g = 0; g < groups.Count; g++)
            {
                var group = groups[g];
                var panes = group.Panes;
                if (panes is null) continue;
                for (var p = 0; p < panes.Count; p++)
                {
                    if (!string.Equals(panes[p].PaneId, paneId, StringComparison.Ordinal)) continue;
                    if (!panes[p].CanClose) return false;

                    var nextPanes = RemoveAt(panes, p);
                    var nextActivePane = string.Equals(group.ActivePaneId, paneId, StringComparison.Ordinal)
                        ? (nextPanes.Length > 0 ? nextPanes[Math.Min(p, nextPanes.Length - 1)].PaneId : null)
                        : group.ActivePaneId;

                    var updated = CopyGroups(groups);
                    updated[g] = group with { Panes = nextPanes, ActivePaneId = nextActivePane };
                    Groups = updated;
                    NotifyLayoutChanged();
                    return true;
                }
            }
        }

        var autoHide = AutoHidePanes;
        if (autoHide is not null)
        {
            for (var i = 0; i < autoHide.Count; i++)
            {
                if (!string.Equals(autoHide[i].PaneId, paneId, StringComparison.Ordinal)) continue;
                if (!autoHide[i].CanClose) return false;

                AutoHidePanes = RemoveAt(autoHide, i);
                if (string.Equals(_expandedAutoHideId.Peek(), paneId, StringComparison.Ordinal))
                {
                    _expandedAutoHideId.Value = null;
                }
                NotifyLayoutChanged();
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Toggles pin state on <paramref name="paneId"/>:
    /// restores an auto-hide pane back into the active dock group as pinned;
    /// pins an unpinned docked pane in place;
    /// or collapses a pinned docked pane into <see cref="AutoHidePanes"/>.
    /// </summary>
    public bool PinPane(string paneId)
    {
        if (string.IsNullOrEmpty(paneId)) return false;

        // 1. Restore from AutoHidePanes into active/first dock group as Pinned = true
        var autoHide = AutoHidePanes;
        if (autoHide is not null)
        {
            for (var i = 0; i < autoHide.Count; i++)
            {
                if (!string.Equals(autoHide[i].PaneId, paneId, StringComparison.Ordinal)) continue;
                var restored = autoHide[i] with { Pinned = true };
                var nextAutoHide = RemoveAt(autoHide, i);

                var groups = Groups;
                ArcDockGroupModel[] nextGroups;
                string targetGroupId;
                if (groups is null || groups.Count == 0)
                {
                    targetGroupId = "main";
                    nextGroups = [new ArcDockGroupModel(targetGroupId, [restored], restored.PaneId)];
                }
                else
                {
                    var activeId = EffectiveActiveGroupId;
                    var targetIdx = 0;
                    for (var g = 0; g < groups.Count; g++)
                    {
                        if (string.Equals(groups[g].GroupId, activeId, StringComparison.Ordinal))
                        {
                            targetIdx = g;
                            break;
                        }
                    }
                    nextGroups = CopyGroups(groups);
                    var target = nextGroups[targetIdx];
                    var appended = AppendItem(target.Panes, restored);
                    nextGroups[targetIdx] = target with { Panes = appended, ActivePaneId = restored.PaneId };
                    targetGroupId = target.GroupId;
                }

                AutoHidePanes = nextAutoHide;
                Groups = nextGroups;
                ActiveGroupId = targetGroupId;
                if (string.Equals(_expandedAutoHideId.Peek(), paneId, StringComparison.Ordinal))
                {
                    _expandedAutoHideId.Value = null;
                }
                NotifyLayoutChanged();
                return true;
            }
        }

        // 2. Toggle pin on a docked pane
        var dockedGroups = Groups;
        if (dockedGroups is not null)
        {
            for (var g = 0; g < dockedGroups.Count; g++)
            {
                var group = dockedGroups[g];
                var panes = group.Panes;
                if (panes is null) continue;
                for (var p = 0; p < panes.Count; p++)
                {
                    if (!string.Equals(panes[p].PaneId, paneId, StringComparison.Ordinal)) continue;
                    var pane = panes[p];
                    if (!pane.CanPin) return false;

                    if (!pane.Pinned)
                    {
                        var nextPanes = CopyPanes(panes);
                        nextPanes[p] = pane with { Pinned = true };
                        var nextGroups = CopyGroups(dockedGroups);
                        nextGroups[g] = group with { Panes = nextPanes };
                        Groups = nextGroups;
                    }
                    else
                    {
                        var remainingPanes = RemoveAt(panes, p);
                        var nextActivePane = string.Equals(group.ActivePaneId, paneId, StringComparison.Ordinal)
                            ? (remainingPanes.Length > 0 ? remainingPanes[Math.Min(p, remainingPanes.Length - 1)].PaneId : null)
                            : group.ActivePaneId;
                        var nextGroups = CopyGroups(dockedGroups);
                        nextGroups[g] = group with { Panes = remainingPanes, ActivePaneId = nextActivePane };
                        Groups = nextGroups;
                        AutoHidePanes = AppendItem(AutoHidePanes, pane with { Pinned = false });
                    }

                    NotifyLayoutChanged();
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Updates <see cref="SplitRatio"/> clamped to <c>[0.15, 0.85]</c> and notifies <see cref="OnLayoutChanged"/>.</summary>
    public void SetSplitRatio(float ratio)
    {
        var clamped = ClampRatio(ratio);
        if (MathF.Abs(SplitRatio - clamped) < 0.0005f) return;
        SplitRatio = clamped;
        NotifyLayoutChanged();
    }

    /// <summary>Reorders a pane within <paramref name="groupId"/> from <paramref name="fromIndex"/> to <paramref name="toIndex"/>.</summary>
    public bool ReorderPane(string groupId, int fromIndex, int toIndex)
    {
        var groups = Groups;
        if (groups is null || string.IsNullOrEmpty(groupId)) return false;

        for (var g = 0; g < groups.Count; g++)
        {
            var group = groups[g];
            if (!string.Equals(group.GroupId, groupId, StringComparison.Ordinal)) continue;
            var panes = group.Panes;
            if (panes is null || panes.Count < 2) return false;

            var src = Math.Clamp(fromIndex, 0, panes.Count - 1);
            var dst = Math.Clamp(toIndex, 0, panes.Count - 1);
            if (src == dst) return false;

            var reordered = DragDropReorder.MoveItem(panes, src, dst);
            var nextGroups = CopyGroups(groups);
            nextGroups[g] = group with { Panes = reordered };
            Groups = nextGroups;
            NotifyLayoutChanged();
            return true;
        }
        return false;
    }

    /// <summary>
    /// Moves <paramref name="paneId"/> from its current dock group into <paramref name="targetGroupId"/> at
    /// optional <paramref name="targetIndex"/> (reordering in place when source and target groups are identical),
    /// activates the moved pane, and invokes <see cref="OnLayoutChanged"/>.
    /// </summary>
    public bool MovePane(string paneId, string targetGroupId, int? targetIndex = null)
    {
        var groups = Groups;
        if (groups is null || string.IsNullOrEmpty(paneId) || string.IsNullOrEmpty(targetGroupId)) return false;

        var srcGroupIdx = -1;
        var srcPaneIdx = -1;
        var dstGroupIdx = -1;
        for (var g = 0; g < groups.Count; g++)
        {
            if (string.Equals(groups[g].GroupId, targetGroupId, StringComparison.Ordinal))
            {
                dstGroupIdx = g;
            }
            var panes = groups[g].Panes;
            if (srcGroupIdx < 0 && panes is not null)
            {
                for (var p = 0; p < panes.Count; p++)
                {
                    if (string.Equals(panes[p].PaneId, paneId, StringComparison.Ordinal))
                    {
                        srcGroupIdx = g;
                        srcPaneIdx = p;
                        break;
                    }
                }
            }
        }

        if (srcGroupIdx < 0 || dstGroupIdx < 0) return false;

        var srcGroup = groups[srcGroupIdx];
        var srcPanes = srcGroup.Panes!;
        var movedPane = srcPanes[srcPaneIdx];

        if (srcGroupIdx == dstGroupIdx)
        {
            var rawIdx = targetIndex ?? (srcPanes.Count - 1);
            var dstIdx = rawIdx > srcPaneIdx ? rawIdx - 1 : rawIdx;
            dstIdx = Math.Clamp(dstIdx, 0, srcPanes.Count - 1);
            if (dstIdx == srcPaneIdx) return false;

            var reordered = DragDropReorder.MoveItem(srcPanes, srcPaneIdx, dstIdx);
            var nextGroups = CopyGroups(groups);
            nextGroups[srcGroupIdx] = srcGroup with { Panes = reordered, ActivePaneId = movedPane.PaneId };
            Groups = nextGroups;
            ActiveGroupId = targetGroupId;
            NotifyLayoutChanged();
            return true;
        }

        var remainingSrc = RemoveAt(srcPanes, srcPaneIdx);
        var nextSrcActive = string.Equals(srcGroup.ActivePaneId, paneId, StringComparison.Ordinal)
            ? (remainingSrc.Length > 0 ? remainingSrc[Math.Min(srcPaneIdx, remainingSrc.Length - 1)].PaneId : null)
            : srcGroup.ActivePaneId;

        var dstGroup = groups[dstGroupIdx];
        var dstPanes = dstGroup.Panes ?? Array.Empty<ArcDockPaneModel>();
        var insertAt = Math.Clamp(targetIndex ?? dstPanes.Count, 0, dstPanes.Count);
        var updatedDst = new ArcDockPaneModel[dstPanes.Count + 1];
        for (var i = 0; i < insertAt; i++) updatedDst[i] = dstPanes[i];
        updatedDst[insertAt] = movedPane;
        for (var i = insertAt; i < dstPanes.Count; i++) updatedDst[i + 1] = dstPanes[i];

        var updatedGroups = CopyGroups(groups);
        updatedGroups[srcGroupIdx] = srcGroup with { Panes = remainingSrc, ActivePaneId = nextSrcActive };
        updatedGroups[dstGroupIdx] = dstGroup with { Panes = updatedDst, ActivePaneId = movedPane.PaneId };
        Groups = updatedGroups;
        ActiveGroupId = targetGroupId;
        NotifyLayoutChanged();
        return true;
    }

    /// <summary>Splits the group identified by <paramref name="groupId"/> by moving its active pane into a sibling dock group.</summary>
    public bool SplitGroup(string groupId)
    {
        var groups = Groups;
        if (groups is null || string.IsNullOrEmpty(groupId)) return false;

        for (var g = 0; g < groups.Count; g++)
        {
            var group = groups[g];
            if (!string.Equals(group.GroupId, groupId, StringComparison.Ordinal)) continue;
            var panes = group.Panes;
            if (panes is null || panes.Count < 2) return false;

            var moveIdx = panes.Count - 1;
            if (!string.IsNullOrEmpty(group.ActivePaneId))
            {
                for (var p = 0; p < panes.Count; p++)
                {
                    if (string.Equals(panes[p].PaneId, group.ActivePaneId, StringComparison.Ordinal))
                    {
                        moveIdx = p;
                        break;
                    }
                }
            }

            var movedPane = panes[moveIdx];
            var remaining = RemoveAt(panes, moveIdx);
            var newGroupId = $"{groupId}-split-{groups.Count + 1}";
            var newGroup = new ArcDockGroupModel(newGroupId, [movedPane], movedPane.PaneId);

            var nextGroups = new ArcDockGroupModel[groups.Count + 1];
            for (var i = 0; i < groups.Count; i++)
            {
                nextGroups[i] = i == g
                    ? group with { Panes = remaining, ActivePaneId = remaining[0].PaneId }
                    : groups[i];
            }
            nextGroups[groups.Count] = newGroup;

            Groups = nextGroups;
            ActiveGroupId = newGroupId;
            NotifyLayoutChanged();
            return true;
        }

        return false;
    }

    /// <summary>Opens the embedded Ctrl+Tab <see cref="ArcDockPaneSwitcher"/> overlay.</summary>
    public void OpenSwitcher(int initialIndex = 0)
    {
        var all = AllDockedPanes;
        if (all.Length == 0) return;
        _switcherIndex.Value = ((initialIndex % all.Length) + all.Length) % all.Length;
        _switcherOpen.Value = true;
    }

    /// <summary>Closes the embedded <see cref="ArcDockPaneSwitcher"/> overlay.</summary>
    public void CloseSwitcher() => _switcherOpen.Value = false;

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _expandedAutoHideId.Attach(ref disposables);
        _switcherOpen.Attach(ref disposables);
        _switcherIndex.Attach(ref disposables);
        _isDraggingSplitter.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        var splitHost = _splitHostNode;
        if (!splitHost.IsNone && arena.IsAlive(splitHost))
        {
            void OnLostCapture(RoutedEvent _)
            {
                _capturedPointerId = -1;
                _isDraggingSplitter.Value = false;
            }
            arena.AddEventListener(splitHost, EventKind.LostPointerCapture, OnLostCapture);
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(splitHost)) arena.RemoveEventListener(splitHost, EventKind.LostPointerCapture, OnLostCapture);
            }));
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Groups;
            _ = SplitOrientation;
            _ = SplitRatio;
            _ = ActiveGroupId;
            _ = AutoHidePanes;
            if (!arena.IsAlive(rootNode)) return;
            SyncSplitWeights(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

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
        SyncSplitWeights(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Dock workspace",
            value: EffectiveActiveGroupId);
    }

    private void SyncSplitWeights(NodeArena arena)
    {
        if (_splitHostNode.IsNone || !arena.IsAlive(_splitHostNode)) return;
        var groups = Groups;
        if (groups is null || groups.Count == 0) return;

        var ratio = EffectiveSplitRatio;
        var cellIndex = 0;
        var child = arena.GetTopology(_splitHostNode).FirstChild;
        while (!child.IsNone)
        {
            if (arena.IsAlive(child) && HasClassAtom(arena, child, ClsLayoutCell))
            {
                float weight;
                if (groups.Count == 1)
                {
                    weight = 1f;
                }
                else if (groups.Count == 2)
                {
                    weight = cellIndex == 0 ? ratio : (1f - ratio);
                }
                else
                {
                    var groupWeight = cellIndex < groups.Count && float.IsFinite(groups[cellIndex].Weight) && groups[cellIndex].Weight > 0f
                        ? groups[cellIndex].Weight
                        : 1f;
                    weight = cellIndex == 0 ? groupWeight * (ratio * 2f) : groupWeight;
                }

                var inline = new StyleDeclaration { FlexGrow = weight };
                StyleResolver.SetInlineStyle(arena, child, inline);
                cellIndex++;
            }
            child = arena.GetTopology(child).NextSibling;
        }
    }

    private void HandleSelectPane(string paneId) => ActivatePane(paneId);

    private void HandleClosePane(string paneId) => ClosePane(paneId);

    private void HandlePinPane(string paneId) => PinPane(paneId);

    private void HandleSplitGroup(string groupId) => SplitGroup(groupId);

    private void HandleMovePane(string paneId, string targetGroupId, int? targetIndex)
        => _ = MovePane(paneId, targetGroupId, targetIndex);

    private void HandleFocusGroup(string groupId)
    {
        if (!string.Equals(ActiveGroupId, groupId, StringComparison.Ordinal))
        {
            ActiveGroupId = groupId;
            NotifyLayoutChanged();
        }
    }

    private void HandleAutoHideToggle(string? paneId) => _expandedAutoHideId.Value = paneId;

    private void HandleAutoHidePin(string paneId) => PinPane(paneId);

    private void HandleSwitcherSelect(string paneId)
    {
        _switcherOpen.Value = false;
        ActivatePane(paneId);
    }

    private void HandleSwitcherOpenChange(bool open) => _switcherOpen.Value = open;

    private void HandleWorkspaceKeyDown(RoutedEvent evt)
    {
        if ((VirtualKey)evt.KeyCode == VirtualKey.Tab && (evt.Modifiers & KeyModifiers.Control) != 0)
        {
            var all = AllDockedPanes;
            if (all.Length > 0)
            {
                var step = (evt.Modifiers & KeyModifiers.Shift) != 0 ? -1 : 1;
                if (!_switcherOpen.Peek())
                {
                    OpenSwitcher(step > 0 ? 1 % all.Length : all.Length - 1);
                }
                else
                {
                    _switcherIndex.Value = ((_switcherIndex.Peek() + step) % all.Length + all.Length) % all.Length;
                }
                evt.PreventDefault();
                evt.StopPropagation();
            }
        }
    }

    private void HandleSplitterDown(RoutedEvent evt)
    {
        if (evt.PointerButton != 0) return;
        _isDraggingSplitter.Value = true;
        _dragStartCoord = SplitOrientation == ArcDockSplitOrientation.Vertical ? evt.PointerY : evt.PointerX;
        _dragStartRatio = EffectiveSplitRatio;
        if (MountedArena is { } arena && !_splitHostNode.IsNone && arena.IsAlive(_splitHostNode))
        {
            _capturedPointerId = evt.PointerId;
            arena.SetPointerCapture(_splitHostNode, evt.PointerId);
        }
        evt.StopPropagation();
    }

    private void HandleSplitterMove(RoutedEvent evt)
    {
        if (!_isDraggingSplitter.Peek() || MountedArena is not { } arena || _splitHostNode.IsNone || !arena.IsAlive(_splitHostNode))
        {
            return;
        }

        var box = arena.GetBoxModel(_splitHostNode).BorderBox;
        var span = SplitOrientation == ArcDockSplitOrientation.Vertical ? box.Height : box.Width;
        if (span <= 1f) return;

        var currentCoord = SplitOrientation == ArcDockSplitOrientation.Vertical ? evt.PointerY : evt.PointerX;
        var deltaRatio = (currentCoord - _dragStartCoord) / span;
        SplitRatio = ClampRatio(_dragStartRatio + deltaRatio);
    }

    private void HandleSplitterUp(RoutedEvent _)
    {
        if (_capturedPointerId >= 0 && MountedArena is { } arena && !_splitHostNode.IsNone && arena.IsAlive(_splitHostNode))
        {
            arena.ReleasePointerCapture(_splitHostNode, _capturedPointerId);
        }
        _capturedPointerId = -1;
        if (_isDraggingSplitter.Peek())
        {
            _isDraggingSplitter.Value = false;
            NotifyLayoutChanged();
        }
    }

    private void NotifyLayoutChanged() => OnLayoutChanged?.Invoke(CaptureSnapshot());

    private static bool HasClassAtom(NodeArena arena, NodeId node, ushort atom)
    {
        foreach (var a in arena.GetClassAtoms(node))
        {
            if (a == atom) return true;
        }
        return false;
    }

    private static float ClampRatio(float ratio)
        => float.IsFinite(ratio) ? Math.Clamp(ratio, MinSplitRatio, MaxSplitRatio) : 0.5f;

    private static string? ResolveActiveGroupId(IReadOnlyList<ArcDockGroupModel>? groups, string? candidate)
    {
        if (groups is null || groups.Count == 0) return null;
        if (!string.IsNullOrEmpty(candidate))
        {
            for (var i = 0; i < groups.Count; i++)
            {
                if (string.Equals(groups[i].GroupId, candidate, StringComparison.Ordinal))
                {
                    return candidate;
                }
            }
        }
        return groups[0].GroupId;
    }

    private static ArcDockGroupModel[] CopyGroups(IReadOnlyList<ArcDockGroupModel> groups)
    {
        var copy = new ArcDockGroupModel[groups.Count];
        for (var i = 0; i < groups.Count; i++) copy[i] = groups[i];
        return copy;
    }

    private static ArcDockPaneModel[] CopyPanes(IReadOnlyList<ArcDockPaneModel> panes)
    {
        var copy = new ArcDockPaneModel[panes.Count];
        for (var i = 0; i < panes.Count; i++) copy[i] = panes[i];
        return copy;
    }

    private static ArcDockPaneModel[] RemoveAt(IReadOnlyList<ArcDockPaneModel> source, int removeIndex)
    {
        var result = new ArcDockPaneModel[source.Count - 1];
        var dst = 0;
        for (var i = 0; i < source.Count; i++)
        {
            if (i != removeIndex) result[dst++] = source[i];
        }
        return result;
    }

    private static ArcDockPaneModel[] AppendItem(IReadOnlyList<ArcDockPaneModel>? source, ArcDockPaneModel item)
    {
        var count = source?.Count ?? 0;
        var result = new ArcDockPaneModel[count + 1];
        if (source is not null)
        {
            for (var i = 0; i < count; i++) result[i] = source[i];
        }
        result[count] = item;
        return result;
    }
}
