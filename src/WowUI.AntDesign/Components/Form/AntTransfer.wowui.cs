using WowUI.Core;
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
        var items = BuildSideList(isTarget: false);
        var selectable = new List<string>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            if (!items[i].Item.Disabled) selectable.Add(items[i].Item.Key);
        }
        var allSelected = selectable.Count > 0 && _sourceSelected.Peek().Length == selectable.Count;
        var next = allSelected ? Array.Empty<string>() : selectable.ToArray();
        _sourceSelected.Value = next;
        OnSelectChange?.Invoke(next, _targetSelected.Peek());
    }

    public void ToggleSelectAllTarget()
    {
        if (Disabled) return;
        var items = BuildSideList(isTarget: true);
        var selectable = new List<string>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            if (!items[i].Item.Disabled) selectable.Add(items[i].Item.Key);
        }
        var allSelected = selectable.Count > 0 && _targetSelected.Peek().Length == selectable.Count;
        var next = allSelected ? Array.Empty<string>() : selectable.ToArray();
        _targetSelected.Value = next;
        OnSelectChange?.Invoke(_sourceSelected.Peek(), next);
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

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables) => BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = TransferToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
