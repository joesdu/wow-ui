using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Transferable item descriptor for <see cref="ArcTransferBox"/>.</summary>
public readonly record struct ArcTransferItem(
    string Key,
    string Label,
    string? Description = null,
    bool Disabled = false);

/// <summary>
/// Dual-pane left/right transfer list (<c>ArcTransferBox.wowui</c> + <c>ArcTransferBox.wowui.cs</c>)
/// with live per-pane search, select-all headers, checkbox item selection, and move buttons.
/// </summary>
public partial class ArcTransferBox
{
    internal readonly record struct TransferRow(ArcTransferItem Item, bool IsChecked);

    private readonly ArcScopedState<string> _sourceSearch = new(string.Empty);
    private readonly ArcScopedState<string> _targetSearch = new(string.Empty);
    private readonly ArcScopedState<int> _checkVersion = new(0);
    private readonly HashSet<string> _checkedSource = new(StringComparer.Ordinal);
    private readonly HashSet<string> _checkedTarget = new(StringComparer.Ordinal);

    private NodeId _sourceScrollNode = NodeId.None;
    private NodeId _targetScrollNode = NodeId.None;

    /// <summary>Search filter applied to the source pane.</summary>
    public string SourceSearch
    {
        get => _sourceSearch.Value;
        set => _sourceSearch.Value = value ?? string.Empty;
    }

    /// <summary>Search filter applied to the target pane.</summary>
    public string TargetSearch
    {
        get => _targetSearch.Value;
        set => _targetSearch.Value = value ?? string.Empty;
    }

    /// <summary>Number of currently checked source items.</summary>
    public int CheckedSourceCount
    {
        get
        {
            _ = _checkVersion.Value;
            return _checkedSource.Count;
        }
    }

    /// <summary>Number of currently checked target items.</summary>
    public int CheckedTargetCount
    {
        get
        {
            _ = _checkVersion.Value;
            return _checkedTarget.Count;
        }
    }

    internal IReadOnlyList<TransferRow> SourceRows => BuildPaneRows(inTarget: false, _sourceSearch.Value, _checkedSource);
    internal IReadOnlyList<TransferRow> TargetRows => BuildPaneRows(inTarget: true, _targetSearch.Value, _checkedTarget);

    private bool AllSourceChecked
    {
        get
        {
            var rows = SourceRows;
            var enabledCount = 0;
            for (var i = 0; i < rows.Count; i++)
            {
                if (rows[i].Item.Disabled) continue;
                enabledCount++;
                if (!rows[i].IsChecked) return false;
            }
            return enabledCount > 0;
        }
    }

    private bool AllTargetChecked
    {
        get
        {
            var rows = TargetRows;
            var enabledCount = 0;
            for (var i = 0; i < rows.Count; i++)
            {
                if (rows[i].Item.Disabled) continue;
                enabledCount++;
                if (!rows[i].IsChecked) return false;
            }
            return enabledCount > 0;
        }
    }

    private string SourceSummary => string.Format(CultureInfo.InvariantCulture, "{0}/{1}", CheckedSourceCount, SourceRows.Count);
    private string TargetSummary => string.Format(CultureInfo.InvariantCulture, "{0}/{1}", CheckedTargetCount, TargetRows.Count);

    /// <summary>Toggles check state for a source pane item.</summary>
    public void ToggleSourceCheck(string key)
    {
        if (Disabled || string.IsNullOrEmpty(key) || IsItemDisabled(key)) return;
        if (!_checkedSource.Add(key)) _checkedSource.Remove(key);
        _checkVersion.Value = _checkVersion.Peek() + 1;
    }

    /// <summary>Toggles check state for a target pane item.</summary>
    public void ToggleTargetCheck(string key)
    {
        if (Disabled || string.IsNullOrEmpty(key) || IsItemDisabled(key)) return;
        if (!_checkedTarget.Add(key)) _checkedTarget.Remove(key);
        _checkVersion.Value = _checkVersion.Peek() + 1;
    }

    private bool IsItemDisabled(string key)
    {
        var items = Items;
        if (items is null) return false;
        for (var i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i].Key, key, StringComparison.Ordinal))
            {
                return items[i].Disabled;
            }
        }
        return false;
    }

    /// <summary>Toggles select-all on enabled visible source pane items.</summary>
    public void ToggleAllSource()
    {
        if (Disabled) return;
        var rows = SourceRows;
        var checkAll = !AllSourceChecked;
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].Item.Disabled) continue;
            if (checkAll) _checkedSource.Add(rows[i].Item.Key);
            else _checkedSource.Remove(rows[i].Item.Key);
        }
        _checkVersion.Value = _checkVersion.Peek() + 1;
    }

    /// <summary>Toggles select-all on enabled visible target pane items.</summary>
    public void ToggleAllTarget()
    {
        if (Disabled) return;
        var rows = TargetRows;
        var checkAll = !AllTargetChecked;
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].Item.Disabled) continue;
            if (checkAll) _checkedTarget.Add(rows[i].Item.Key);
            else _checkedTarget.Remove(rows[i].Item.Key);
        }
        _checkVersion.Value = _checkVersion.Peek() + 1;
    }

    /// <summary>Moves all checked source items to the target pane.</summary>
    public void MoveToTarget()
    {
        if (Disabled || _checkedSource.Count == 0) return;
        var targetSet = new HashSet<string>(TargetKeys ?? Array.Empty<string>(), StringComparer.Ordinal);
        foreach (var k in _checkedSource) targetSet.Add(k);
        _checkedSource.Clear();
        CommitTargetKeys(targetSet);
    }

    /// <summary>Moves all checked target items back to the source pane.</summary>
    public void MoveToSource()
    {
        if (Disabled || _checkedTarget.Count == 0) return;
        var targetSet = new HashSet<string>(TargetKeys ?? Array.Empty<string>(), StringComparer.Ordinal);
        foreach (var k in _checkedTarget) targetSet.Remove(k);
        _checkedTarget.Clear();
        CommitTargetKeys(targetSet);
    }

    private void CommitTargetKeys(HashSet<string> targetSet)
    {
        var items = Items;
        var ordered = new List<string>(targetSet.Count);
        if (items is not null)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (targetSet.Contains(items[i].Key)) ordered.Add(items[i].Key);
            }
        }
        else
        {
            ordered.AddRange(targetSet);
        }

        TargetKeys = ordered;
        _checkVersion.Value = _checkVersion.Peek() + 1;
        OnChange?.Invoke(ordered);
    }

    private IReadOnlyList<TransferRow> BuildPaneRows(bool inTarget, string search, HashSet<string> checkedSet)
    {
        _ = _checkVersion.Value;
        var items = Items;
        if (items is null || items.Count == 0) return Array.Empty<TransferRow>();
        var targetSet = new HashSet<string>(TargetKeys ?? Array.Empty<string>(), StringComparer.Ordinal);
        var query = search.Trim();
        var hasQuery = ShowSearch && query.Length > 0;
        var rows = new List<TransferRow>(items.Count);

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (targetSet.Contains(item.Key) != inTarget) continue;
            if (hasQuery
                && !item.Label.Contains(query, StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrEmpty(item.Description) || !item.Description.Contains(query, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            rows.Add(new TransferRow(item, checkedSet.Contains(item.Key)));
        }
        return rows;
    }

    private static void AttachWheelScroller(NodeArena arena, NodeId scrollNode, ref DisposableBag disposables)
    {
        if (scrollNode.IsNone || !arena.IsAlive(scrollNode)) return;
        var scroller = new ScrollViewController(
            arena,
            scrollNode,
            ScrollPhysicsProfile.DesktopSmooth,
            OverflowMode.Hidden,
            OverflowMode.Scroll,
            attachWheelListener: false);
        disposables.Add(scroller);

        void OnScroll(RoutedEvent evt)
        {
            if (evt.DeltaY == 0f) return;
            scroller.ScrollTo(0f, scroller.ScrollOffsetY + evt.DeltaY, animated: false);
            evt.StopPropagation();
        }
        arena.AddEventListener(scrollNode, EventKind.Scroll, OnScroll);
        disposables.Add(new ActionDisposable(() =>
        {
            if (arena.IsAlive(scrollNode)) arena.RemoveEventListener(scrollNode, EventKind.Scroll, OnScroll);
        }));
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _sourceSearch.Attach(ref disposables);
        _targetSearch.Attach(ref disposables);
        _checkVersion.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        AttachWheelScroller(arena, _sourceScrollNode, ref disposables);
        AttachWheelScroller(arena, _targetScrollNode, ref disposables);

        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            var targetCount = TargetKeys?.Count ?? 0;
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: $"{SourceTitle} / {TargetTitle}",
                value: string.Format(CultureInfo.InvariantCulture, "{0} transferred", targetCount),
                isEnabled: !Disabled);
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
    }
}
