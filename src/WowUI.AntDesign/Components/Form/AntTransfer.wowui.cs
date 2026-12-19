using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Transfer shuttle direction.</summary>
public enum AntTransferDirection : byte
{
    Left = 0,
    Right = 1
}

/// <summary>Single transferable record in <see cref="AntTransfer"/>.</summary>
public sealed record AntTransferItem(string Key, string Title, string? Description = null, bool Disabled = false);

/// <summary>
/// Ant Design v5 Transfer (<c>AntTransfer.wowui</c> + <c>AntTransfer.wowui.cs</c>)
/// dual-list shuttle supporting search filtering, select-all toggles, disabled item exclusion, and <see cref="OneWay"/> mode.
/// </summary>
public partial class AntTransfer
{
    internal sealed record TransferRow(AntTransferItem Item, bool IsSelected);

    private readonly ScopedState<IReadOnlyList<AntTransferItem>> _dataSource = new(Array.Empty<AntTransferItem>());
    private readonly ScopedState<string[]> _targetKeys = new(Array.Empty<string>());
    private readonly ScopedState<string[]> _sourceSelected = new(Array.Empty<string>());
    private readonly ScopedState<string[]> _targetSelected = new(Array.Empty<string>());
    private readonly ScopedState<string> _sourceSearch = new(string.Empty);
    private readonly ScopedState<string> _targetSearch = new(string.Empty);
    private NodeId _sourceScrollNode = NodeId.None;
    private NodeId _targetScrollNode = NodeId.None;

    /// <summary>Complete pool of transferable items.</summary>
    public IReadOnlyList<AntTransferItem> DataSource
    {
        get => _dataSource.Value;
        set => _dataSource.Value = value ?? Array.Empty<AntTransferItem>();
    }

    /// <summary>Keys currently placed in the right (target) list.</summary>
    public IReadOnlyList<string> TargetKeys
    {
        get => _targetKeys.Value;
        set => _targetKeys.Value = value is null ? Array.Empty<string>() : [.. value];
    }

    public string SourceSearch
    {
        get => _sourceSearch.Value;
        set => _sourceSearch.Value = value ?? string.Empty;
    }

    public string TargetSearch
    {
        get => _targetSearch.Value;
        set => _targetSearch.Value = value ?? string.Empty;
    }

    public int SelectedSourceCount => _sourceSelected.Value.Length;
    public int SelectedTargetCount => _targetSelected.Value.Length;

    private string SourceHeaderSummary => $"{SelectedSourceCount}/{SourceItems.Count}";
    private string TargetHeaderSummary => $"{SelectedTargetCount}/{TargetItems.Count}";

    private bool IsAllSourceSelected => IsSideAllSelected(SourceItems);
    private bool IsSourceIndeterminate => IsSideIndeterminate(SourceItems);
    private bool IsAllTargetSelected => IsSideAllSelected(TargetItems);
    private bool IsTargetIndeterminate => IsSideIndeterminate(TargetItems);

    private static bool IsSideAllSelected(IReadOnlyList<TransferRow> rows)
    {
        var selectable = 0;
        var selected = 0;
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].Item.Disabled) continue;
            selectable++;
            if (rows[i].IsSelected) selected++;
        }
        return selectable > 0 && selected == selectable;
    }

    private static bool IsSideIndeterminate(IReadOnlyList<TransferRow> rows)
    {
        var selectable = 0;
        var selected = 0;
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].Item.Disabled) continue;
            selectable++;
            if (rows[i].IsSelected) selected++;
        }
        return selected > 0 && selected < selectable;
    }

    internal IReadOnlyList<TransferRow> SourceItems => BuildSideList(isTarget: false);
    internal IReadOnlyList<TransferRow> TargetItems => BuildSideList(isTarget: true);

    /// <summary>Toggles selection of a source-side item.</summary>
    public void ToggleSourceSelect(string key)
    {
        if (Disabled || IsItemDisabled(key)) return;
        var list = new List<string>(_sourceSelected.Peek());
        if (!list.Remove(key)) list.Add(key);
        var next = list.ToArray();
        _sourceSelected.Value = next;
        OnSelectChange?.Invoke(next, _targetSelected.Peek());
    }

    /// <summary>Toggles selection of a target-side item.</summary>
    public void ToggleTargetSelect(string key)
    {
        if (Disabled || IsItemDisabled(key)) return;
        var list = new List<string>(_targetSelected.Peek());
        if (!list.Remove(key)) list.Add(key);
        var next = list.ToArray();
        _targetSelected.Value = next;
        OnSelectChange?.Invoke(_sourceSelected.Peek(), next);
    }

    public void ToggleSelectAllSource()
    {
        if (Disabled) return;
        var next = ToggleSelectAllCore(BuildSideList(isTarget: false), _sourceSelected.Peek());
        _sourceSelected.Value = next;
        OnSelectChange?.Invoke(next, _targetSelected.Peek());
    }

    public void ToggleSelectAllTarget()
    {
        if (Disabled) return;
        var next = ToggleSelectAllCore(BuildSideList(isTarget: true), _targetSelected.Peek());
        _targetSelected.Value = next;
        OnSelectChange?.Invoke(_sourceSelected.Peek(), next);
    }

    private static string[] ToggleSelectAllCore(List<TransferRow> visibleItems, string[] currentSelected)
    {
        var visibleSelectable = new List<string>(visibleItems.Count);
        for (var i = 0; i < visibleItems.Count; i++)
        {
            if (!visibleItems[i].Item.Disabled)
            {
                visibleSelectable.Add(visibleItems[i].Item.Key);
            }
        }
        if (visibleSelectable.Count == 0) return currentSelected;

        var selectedSet = new HashSet<string>(currentSelected, StringComparer.Ordinal);
        var allVisibleSelected = true;
        for (var i = 0; i < visibleSelectable.Count; i++)
        {
            if (!selectedSet.Contains(visibleSelectable[i]))
            {
                allVisibleSelected = false;
                break;
            }
        }

        if (allVisibleSelected)
        {
            for (var i = 0; i < visibleSelectable.Count; i++)
            {
                selectedSet.Remove(visibleSelectable[i]);
            }
        }
        else
        {
            for (var i = 0; i < visibleSelectable.Count; i++)
            {
                selectedSet.Add(visibleSelectable[i]);
            }
        }

        var result = new string[selectedSet.Count];
        selectedSet.CopyTo(result);
        return result;
    }

    /// <summary>Moves all selected source items into the target list.</summary>
    public void MoveToTarget()
    {
        if (Disabled) return;
        var moved = _sourceSelected.Peek();
        if (moved.Length == 0) return;

        var targets = new List<string>(_targetKeys.Peek());
        for (var i = 0; i < moved.Length; i++)
        {
            if (!targets.Contains(moved[i])) targets.Add(moved[i]);
        }

        var nextTargets = targets.ToArray();
        _targetKeys.Value = nextTargets;
        _sourceSelected.Value = Array.Empty<string>();
        OnChange?.Invoke(nextTargets, AntTransferDirection.Right, moved);
    }

    /// <summary>Moves all selected target items back into the source list.</summary>
    public void MoveToSource()
    {
        if (Disabled) return;
        var moved = _targetSelected.Peek();
        if (moved.Length == 0) return;

        var movedSet = new HashSet<string>(moved, StringComparer.Ordinal);
        var targets = new List<string>();
        var current = _targetKeys.Peek();
        for (var i = 0; i < current.Length; i++)
        {
            if (!movedSet.Contains(current[i])) targets.Add(current[i]);
        }

        var nextTargets = targets.ToArray();
        _targetKeys.Value = nextTargets;
        _targetSelected.Value = Array.Empty<string>();
        OnChange?.Invoke(nextTargets, AntTransferDirection.Left, moved);
    }

    private void HandleTargetItemClick(string key)
    {
        if (OneWay)
        {
            if (Disabled || IsItemDisabled(key)) return;
            var targets = new List<string>(_targetKeys.Peek());
            if (targets.Remove(key))
            {
                var next = targets.ToArray();
                _targetKeys.Value = next;
                OnChange?.Invoke(next, AntTransferDirection.Left, [key]);
            }
            return;
        }
        ToggleTargetSelect(key);
    }

    private List<TransferRow> BuildSideList(bool isTarget)
    {
        var all = _dataSource.Value;
        var targetSet = new HashSet<string>(_targetKeys.Value, StringComparer.Ordinal);
        var selectedSet = new HashSet<string>(isTarget ? _targetSelected.Value : _sourceSelected.Value, StringComparer.Ordinal);
        var query = (isTarget ? _targetSearch.Value : _sourceSearch.Value).Trim();

        var list = new List<TransferRow>(all.Count);
        for (var i = 0; i < all.Count; i++)
        {
            var item = all[i];
            if (targetSet.Contains(item.Key) != isTarget) continue;
            if (!string.IsNullOrEmpty(query) && !item.Title.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            list.Add(new TransferRow(item, selectedSet.Contains(item.Key)));
        }
        return list;
    }

    private bool IsItemDisabled(string key)
    {
        var all = _dataSource.Peek();
        for (var i = 0; i < all.Count; i++)
        {
            if (string.Equals(all[i].Key, key, StringComparison.Ordinal)) return all[i].Disabled;
        }
        return false;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _dataSource.Attach(ref disposables);
        _targetKeys.Attach(ref disposables);
        _sourceSelected.Attach(ref disposables);
        _targetSelected.Attach(ref disposables);
        _sourceSearch.Attach(ref disposables);
        _targetSearch.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        AttachWheelScroll(arena, _sourceScrollNode, ref disposables);
        AttachWheelScroll(arena, _targetScrollNode, ref disposables);
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Transfer", isEnabled: !Disabled);
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    private static void AttachWheelScroll(NodeArena arena, NodeId scrollNode, ref DisposableBag disposables)
    {
        if (scrollNode.IsNone || !arena.IsAlive(scrollNode)) return;
        var scroller = new ScrollViewController(arena, scrollNode, ScrollPhysicsProfile.DesktopSmooth, OverflowMode.Hidden, OverflowMode.Scroll, attachWheelListener: false);
        disposables.Add(scroller);
        void OnWheel(RoutedEvent evt)
        {
            if (evt.DeltaY == 0f) return;
            scroller.ScrollTo(0f, scroller.ScrollOffsetY + evt.DeltaY, animated: false);
            evt.StopPropagation();
        }
        arena.AddEventListener(scrollNode, EventKind.Scroll, OnWheel);
        disposables.Add(new ActionDisposable(() => { if (arena.IsAlive(scrollNode)) arena.RemoveEventListener(scrollNode, EventKind.Scroll, OnWheel); }));
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = TransferToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
