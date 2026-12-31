using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Typed option descriptor used by <see cref="ArcSelect{TValue}"/> and <see cref="ArcMultiSelect{TValue}"/>.</summary>
public readonly record struct ArcSelectOption<TValue>(
    TValue Value,
    string Label,
    string? Description = null,
    ArcIconName Icon = ArcIconName.None,
    bool Disabled = false);

/// <summary>
/// Generic single-select dropdown (<c>ArcSelect.wowui</c> + <c>ArcSelect.wowui.cs</c>) supporting
/// typed values, live search filtering, clear action, keyboard navigation, semantic statuses,
/// compact density, and <see cref="PortalOverlayManager"/> anchored popup mounting.
/// </summary>
public partial class ArcSelect<TValue>
{
    internal readonly record struct SelectOptionRow(
        int Index,
        int FilteredIndex,
        ArcSelectOption<TValue> Option,
        bool IsSelected,
        bool IsHighlighted);

    private readonly ArcScopedState<TValue?> _value = new(default);
    private readonly ArcScopedState<bool> _hasValueAssigned = new(false);
    private readonly ArcScopedState<string> _searchQuery = new(string.Empty);
    private readonly ArcScopedState<int> _highlightedIndex = new(-1);
    private readonly ArcPopupPortalHost _popupHost = new("ArcSelectPopup")
    {
        MatchAnchorWidth = true,
        MinPopupWidth = 180f,
        EstimatedWidth = 220f,
        EstimatedHeight = 220f
    };
    private NodeId _popupNode = NodeId.None;
    private NodeId _searchInputNode = NodeId.None;

    /// <summary>Currently selected value (or <c>default</c> when unselected).</summary>
    public TValue? Value
    {
        get => _value.Value;
        set
        {
            _value.Value = value;
            _hasValueAssigned.Value = true;
        }
    }

    /// <summary>Equality comparer used to match <see cref="Value"/> against <see cref="Options"/>.</summary>
    public IEqualityComparer<TValue> Comparer { get; set; } = EqualityComparer<TValue>.Default;

    /// <summary>Empty state message shown when no options match the search filter.</summary>
    public string EmptyText { get; set; } = "No options";

    /// <summary>Preferred anchor placement for the dropdown popup (default <see cref="OverlayPlacement.BottomLeft"/>).</summary>
    public OverlayPlacement Placement
    {
        get => _popupHost.Placement;
        set => _popupHost.Placement = value;
    }

    /// <summary>Optional viewport rectangle for <see cref="PortalOverlayManager"/> popup placement.</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Active portal overlay entry while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay => _popupHost.ActiveOverlay;

    /// <summary>Optional custom filter predicate receiving the query and candidate option.</summary>
    public Func<string, ArcSelectOption<TValue>, bool>? FilterOption { get; set; }

    /// <summary>Callback invoked when the dropdown opens or closes.</summary>
    public Action<bool>? OnOpenChange { get; set; }

    /// <summary>Callback invoked when the search filter text changes.</summary>
    public Action<string>? OnSearch { get; set; }

    /// <summary>Trigger button node in <see cref="NodeArena"/>.</summary>
    public NodeId TriggerNode { get; private set; } = NodeId.None;

    /// <summary>Active search query string.</summary>
    public string SearchQuery
    {
        get => _searchQuery.Value;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_searchQuery.Peek(), next, StringComparison.Ordinal)) return;
            _searchQuery.Value = next;
            _highlightedIndex.Value = 0;
            OnSearch?.Invoke(next);
        }
    }

    /// <summary>True when a valid selection matches an option or an explicit value is set.</summary>
    public bool HasSelection
    {
        get
        {
            if (!_hasValueAssigned.Value)
            {
                return false;
            }

            var current = _value.Value;
            if (TryFindOptionIndex(current, out _))
            {
                return true;
            }

            return default(TValue) is null
                ? current is not null
                : !Comparer.Equals(current!, default!);
        }
    }

    /// <summary>Display label for the active selection, or <see langword="null"/> when empty.</summary>
    public string? SelectedLabel
    {
        get
        {
            if (!HasSelection) return null;
            var current = Value;
            var opts = Options;
            if (opts is not null)
            {
                for (var i = 0; i < opts.Count; i++)
                {
                    if (Comparer.Equals(opts[i].Value, current!))
                    {
                        return opts[i].Label;
                    }
                }
            }
            return current?.ToString();
        }
    }

    private string DisplayLabel => SelectedLabel ?? (string.IsNullOrEmpty(Placeholder) ? AmbientLocale.SelectPlaceholder : Placeholder);

    private bool ShowClearButton => AllowClear && !Disabled && HasSelection;

    internal IReadOnlyList<SelectOptionRow> FilteredRows
    {
        get
        {
            var opts = Options;
            if (opts is null || opts.Count == 0) return [];
            var query = _searchQuery.Value;
            var hasQuery = Searchable && !string.IsNullOrWhiteSpace(query);
            var hasSelection = HasSelection;
            var current = Value;
            var highlighted = _highlightedIndex.Value;
            var rows = new List<SelectOptionRow>(opts.Count);
            var filteredIdx = 0;
            for (var i = 0; i < opts.Count; i++)
            {
                var opt = opts[i];
                if (hasQuery && !MatchesFilter(query, in opt))
                {
                    continue;
                }
                var selected = hasSelection && Comparer.Equals(opt.Value, current!);
                rows.Add(new SelectOptionRow(i, filteredIdx, opt, selected, filteredIdx == highlighted));
                filteredIdx++;
            }
            return rows;
        }
    }

    /// <summary>Selects <paramref name="value"/> programmatically and closes the dropdown.</summary>
    public void SelectValue(TValue? value)
    {
        if (Disabled) return;
        Value = value;
        if (default(TValue) is null && value is null && !TryFindOptionIndex(value, out _))
        {
            _hasValueAssigned.Value = false;
        }
        CloseDropdown();
        OnChange?.Invoke(value);
    }

    /// <summary>Clears the current selection when enabled.</summary>
    public void Clear()
    {
        if (Disabled || !HasSelection) return;
        _value.Value = default;
        _hasValueAssigned.Value = false;
        OnChange?.Invoke(default);
    }

    /// <summary>Toggles the dropdown open or closed.</summary>
    public void ToggleOpen()
    {
        if (Disabled) return;
        if (Open) CloseDropdown();
        else OpenDropdown();
    }

    /// <summary>Opens the dropdown list.</summary>
    public void OpenDropdown()
    {
        if (Disabled || Open) return;
        _highlightedIndex.Value = FindInitialHighlightIndex();
        Open = true;
        OnOpenChange?.Invoke(true);
    }

    /// <summary>Closes the dropdown list and resets search query.</summary>
    public void CloseDropdown()
    {
        if (!Open && _popupHost.ActiveOverlay is null) return;
        _searchQuery.Value = string.Empty;
        _highlightedIndex.Value = -1;
        _popupHost.CloseOverlayProgrammatically();
        if (Open)
        {
            Open = false;
            OnOpenChange?.Invoke(false);
        }
    }

    private void SelectFilteredIndex(int filteredIndex)
    {
        var rows = FilteredRows;
        if (filteredIndex < 0 || filteredIndex >= rows.Count) return;
        var opt = rows[filteredIndex].Option;
        if (opt.Disabled) return;
        Value = opt.Value;
        CloseDropdown();
        OnChange?.Invoke(opt.Value);
    }

    private void HandleTriggerClick(RoutedEvent evt)
    {
        if (Disabled) return;
        evt.StopPropagation();
        ToggleOpen();
    }

    private void HandleClearClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        Clear();
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var key = (VirtualKey)evt.KeyCode;
        switch (key)
        {
            case VirtualKey.Escape:
                if (Open)
                {
                    CloseDropdown();
                    evt.PreventDefault();
                }
                break;
            case VirtualKey.Down:
                if (!Open)
                {
                    OpenDropdown();
                }
                else
                {
                    MoveHighlight(1);
                }
                evt.PreventDefault();
                break;
            case VirtualKey.Up:
                if (Open)
                {
                    MoveHighlight(-1);
                    evt.PreventDefault();
                }
                break;
            case VirtualKey.Home:
                if (Open)
                {
                    _highlightedIndex.Value = FindFirstEnabledFilteredIndex();
                    evt.PreventDefault();
                }
                break;
            case VirtualKey.End:
                if (Open)
                {
                    _highlightedIndex.Value = FindLastEnabledFilteredIndex();
                    evt.PreventDefault();
                }
                break;
            case VirtualKey.Enter:
            case VirtualKey.Space:
            {
                var isSearchTarget = !_searchInputNode.IsNone && evt.Target == _searchInputNode;
                if (key == VirtualKey.Space && isSearchTarget)
                {
                    break;
                }
                if (!Open)
                {
                    OpenDropdown();
                }
                else if (_highlightedIndex.Peek() >= 0)
                {
                    SelectFilteredIndex(_highlightedIndex.Peek());
                }
                evt.PreventDefault();
                break;
            }
        }
    }

    private void MoveHighlight(int delta)
    {
        var rows = FilteredRows;
        if (rows.Count == 0)
        {
            _highlightedIndex.Value = -1;
            return;
        }
        var current = _highlightedIndex.Peek();
        var start = current < 0 ? (delta > 0 ? -1 : rows.Count) : current;
        for (var step = 1; step <= rows.Count; step++)
        {
            var idx = (start + (delta * step) + (rows.Count * 2)) % rows.Count;
            if (!rows[idx].Option.Disabled)
            {
                _highlightedIndex.Value = idx;
                return;
            }
        }
    }

    private int FindInitialHighlightIndex()
    {
        var rows = FilteredRows;
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].IsSelected && !rows[i].Option.Disabled) return i;
        }
        return FindFirstEnabledFilteredIndex();
    }

    private int FindFirstEnabledFilteredIndex()
    {
        var rows = FilteredRows;
        for (var i = 0; i < rows.Count; i++)
        {
            if (!rows[i].Option.Disabled) return i;
        }
        return -1;
    }

    private int FindLastEnabledFilteredIndex()
    {
        var rows = FilteredRows;
        for (var i = rows.Count - 1; i >= 0; i--)
        {
            if (!rows[i].Option.Disabled) return i;
        }
        return -1;
    }

    private bool MatchesFilter(string query, in ArcSelectOption<TValue> option)
    {
        if (FilterOption is not null) return FilterOption(query, option);
        if (option.Label.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        return !string.IsNullOrEmpty(option.Description)
            && option.Description.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private bool TryFindOptionIndex(TValue? value, out int index)
    {
        var opts = Options;
        if (opts is not null)
        {
            for (var i = 0; i < opts.Count; i++)
            {
                if (Comparer.Equals(opts[i].Value, value!))
                {
                    index = i;
                    return true;
                }
            }
        }
        index = -1;
        return false;
    }

    private void ApplyPopupStyles(NodeArena arena, NodeId popup)
    {
        var theme = CurrentTheme;
        var globalToken = ResolveArcToken(in theme, ResolveActiveConfigProvider(), out _);
        var token = ArcSelectToken.FromGlobal(in globalToken);
        ApplyExtendedLayoutTree(arena, popup, in token);
        StyleResolver.ResolveTree(arena, popup);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _value.Attach(ref disposables);
        _hasValueAssigned.Attach(ref disposables);
        _searchQuery.Attach(ref disposables);
        _highlightedIndex.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _popupHost.ExplicitManager = OverlayManager;
        }, scheduler));

        _popupHost.Attach(
            arena,
            rootNode,
            ref disposables,
            isOpen: () => Open,
            getPopupNode: () => _popupNode,
            getAnchorNode: () => TriggerNode,
            getViewportRect: () => ResolveViewportRect(ViewportRect),
            refreshPopup: ApplyPopupStyles,
            onDismissed: () =>
            {
                _searchQuery.Value = string.Empty;
                _highlightedIndex.Value = -1;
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
                name: string.IsNullOrEmpty(Placeholder) ? "Select" : Placeholder,
                value: SelectedLabel ?? string.Empty,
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

    protected override void OnUnmounting()
    {
        _popupHost.CloseOverlayProgrammatically();
        base.OnUnmounting();
    }
}
