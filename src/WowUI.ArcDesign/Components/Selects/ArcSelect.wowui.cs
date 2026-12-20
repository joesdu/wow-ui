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
/// compact density, and optional <see cref="PortalOverlayManager"/> anchored popup mounting.
/// </summary>
public partial class ArcSelect<TValue>
{
    internal readonly record struct SelectOptionRow(
        int Index,
        int FilteredIndex,
        ArcSelectOption<TValue> Option,
        bool IsSelected,
        bool IsHighlighted);

    private readonly ArcScopedState<string> _searchQuery = new(string.Empty);
    private readonly ArcScopedState<int> _highlightedIndex = new(-1);
    private readonly ArcScopedState<bool> _cleared = new(false);

    private NodeId _triggerNode = NodeId.None;
    private NodeId _inlineSearchInputNode = NodeId.None;
    private OverlayEntry? _openEntry;
    private NodeId _portalDropdownNode = NodeId.None;
    private NodeId _portalSearchInputNode = NodeId.None;
    private NodeId _portalListNode = NodeId.None;
    private readonly List<NodeId> _portalOptionButtons = new(8);
    private DisposableBag _portalListDisposables;
    private TValue? _lastObservedValue;
    private bool _hasObservedValue;

    /// <summary>Equality comparer used to match <see cref="Value"/> against <see cref="Options"/>.</summary>
    public IEqualityComparer<TValue> Comparer { get; set; } = EqualityComparer<TValue>.Default;

    /// <summary>Empty state message shown when no options match the search filter.</summary>
    public string EmptyText { get; set; } = "No options";

    /// <summary>Optional viewport rectangle for <see cref="PortalOverlayManager"/> popup placement.</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Optional custom filter predicate receiving the query and candidate option.</summary>
    public Func<string, ArcSelectOption<TValue>, bool>? FilterOption { get; set; }

    /// <summary>Callback invoked when the dropdown opens or closes.</summary>
    public Action<bool>? OnOpenChange { get; set; }

    /// <summary>Callback invoked when the search filter text changes.</summary>
    public Action<string>? OnSearch { get; set; }

    /// <summary>Trigger button node in <see cref="NodeArena"/>.</summary>
    public NodeId TriggerNode => _triggerNode;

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
            if (_openEntry is not null)
            {
                RefreshPortalDropdown();
            }
        }
    }

    /// <summary>True when a valid selection matches an option or a non-null value is set.</summary>
    public bool HasSelection
    {
        get
        {
            if (_cleared.Value) return false;
            var current = Value;
            if (TryFindOptionIndex(current, out _)) return true;
            return current is not null;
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
            if (opts is null || opts.Count == 0) return Array.Empty<SelectOptionRow>();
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
        _cleared.Value = value is null && !TryFindOptionIndex(value, out _);
        Value = value;
        CloseDropdown();
        OnChange?.Invoke(value);
    }

    /// <summary>Clears the current selection when enabled.</summary>
    public void Clear()
    {
        if (Disabled || !HasSelection) return;
        _cleared.Value = true;
        Value = default;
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
        if (!Open && _openEntry is null) return;
        _searchQuery.Value = string.Empty;
        _highlightedIndex.Value = -1;
        ClosePortalOverlay();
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
        _cleared.Value = false;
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
                var isSearchTarget = evt.Target == _portalSearchInputNode || evt.Target == _inlineSearchInputNode;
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
            var idx = (start + delta * step + rows.Count * 2) % rows.Count;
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

    private PortalOverlayManager? EffectiveOverlayManager
        => OverlayManager ?? (MountedArena is { } a ? PortalOverlayManager.TryGetForArena(a) : null);

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _searchQuery.Attach(ref disposables);
        _highlightedIndex.Attach(ref disposables);
        _cleared.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            var currentVal = Value;
            if (_hasObservedValue && !Comparer.Equals(currentVal!, _lastObservedValue!))
            {
                _cleared.Value = false;
            }
            _lastObservedValue = currentVal;
            _hasObservedValue = true;
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            var isOpen = Open;
            var mgr = EffectiveOverlayManager;
            if (!arena.IsAlive(rootNode)) return;
            if (isOpen && mgr is not null)
            {
                OpenPortalOverlay(arena, mgr);
            }
            else
            {
                ClosePortalOverlay();
            }
        }, scheduler));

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

        disposables.Add(new ActionDisposable(ClosePortalOverlay));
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
        if (!_portalDropdownNode.IsNone && arena.IsAlive(_portalDropdownNode))
        {
            StyleResolver.ResolveTree(arena, _portalDropdownNode);
        }
    }

    protected override void OnUnmounting()
    {
        ClosePortalOverlay();
        base.OnUnmounting();
    }

    private void OpenPortalOverlay(NodeArena arena, PortalOverlayManager manager)
    {
        if (_openEntry is not null || _triggerNode.IsNone || !arena.IsAlive(_triggerNode)) return;
        var anchorRect = OverlayPositioner.ComputeNodeViewportRect(arena, _triggerNode);
        var popupWidth = MathF.Max(180f, anchorRect.Width > 1f ? anchorRect.Width : 220f);
        var rows = FilteredRows;
        var popupHeight = MathF.Min(280f, MathF.Max(56f, rows.Count * 36f + (Searchable ? 44f : 12f)));

        _openEntry = manager.OpenAnchored(
            kind: OverlayKind.Dropdown,
            anchorNode: _triggerNode,
            viewportRect: ResolveViewportRect(ViewportRect),
            popupWidth: popupWidth,
            popupHeight: popupHeight,
            placement: OverlayPlacement.BottomLeft,
            offset: 4f,
            renderContent: (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
            {
                MountPortalDropdown(ref c, host, before, ref d, arena, popupWidth);
            },
            onClosed: (_, _) =>
            {
                _openEntry = null;
                _portalDropdownNode = NodeId.None;
                _portalSearchInputNode = NodeId.None;
                _portalListNode = NodeId.None;
                _portalOptionButtons.Clear();
                _portalListDisposables.Dispose();
                _portalListDisposables = default;
                if (Open)
                {
                    Open = false;
                    OnOpenChange?.Invoke(false);
                }
            });
    }

    private void MountPortalDropdown(
        ref ComponentMountContext c,
        NodeId host,
        NodeId before,
        ref DisposableBag d,
        NodeArena arena,
        float popupWidth)
    {
        var scopeId = ArcSelectStyles.StyleKey.ScopeId;
        var theme = CurrentTheme;
        var globalToken = ResolveArcToken(in theme, ResolveActiveConfigProvider(), out _);
        var token = ArcSelectToken.FromGlobal(in globalToken);
        var cache = ResolveStyleCache();

        var clsDropdown = CssAtomRegistry.Intern("arc-select-dropdown");
        var clsSearchRow = CssAtomRegistry.Intern("arc-select-search-row");
        var clsSearch = CssAtomRegistry.Intern("arc-select-search");
        var clsList = CssAtomRegistry.Intern("arc-select-list");
        var clsOption = CssAtomRegistry.Intern("arc-select-option");
        var clsOptionSelected = CssAtomRegistry.Intern("arc-select-option-selected");
        var clsOptionActive = CssAtomRegistry.Intern("arc-select-option-active");
        var clsOptionBody = CssAtomRegistry.Intern("arc-select-option-body");
        var clsOptionLabel = CssAtomRegistry.Intern("arc-select-option-label");
        var clsOptionDesc = CssAtomRegistry.Intern("arc-select-option-desc");
        var clsEmpty = CssAtomRegistry.Intern("arc-select-empty");
        var clsEmptyText = CssAtomRegistry.Intern("arc-select-empty-text");

        var dropdown = c.CreateElement(ElementTag.Div, "arc-select-portal-dropdown");
        StyleResolver.SetNodeScope(arena, dropdown, scopeId);
        arena.ToggleClass(dropdown, clsDropdown, true);
        c.AttachChild(host, dropdown, before);
        _portalDropdownNode = dropdown;

        if (Searchable)
        {
            var searchRow = c.CreateElement(ElementTag.Div, "arc-select-portal-search-row");
            StyleResolver.SetNodeScope(arena, searchRow, scopeId);
            arena.ToggleClass(searchRow, clsSearchRow, true);
            arena.AppendChild(dropdown, searchRow);

            var searchIcon = new ArcIcon { Name = ArcIconName.Search, Size = 14f };
            c.MountChild(searchIcon, searchRow, ref d);
            searchIcon.ApplyTheme(arena, in theme, cache);

            var searchInput = c.CreateElement(ElementTag.Input, "arc-select-portal-search");
            StyleResolver.SetNodeScope(arena, searchInput, scopeId);
            arena.ToggleClass(searchInput, clsSearch, true);
            arena.SetTabIndex(searchInput, 0);
            arena.SetText(searchInput, _searchQuery.Peek());
            arena.AppendChild(searchRow, searchInput);
            _portalSearchInputNode = searchInput;

            void OnSearchTextInput(RoutedEvent evt)
            {
                if (!arena.IsAlive(searchInput)) return;
                var incoming = evt.Text ?? string.Empty;
                var next = evt.IsIncrementalTextInput
                    ? string.Concat(arena.GetText(searchInput) ?? _searchQuery.Peek(), incoming)
                    : incoming;
                arena.SetText(searchInput, next);
                TextInputStateTable.For(arena).NotifyCaretActivity(arena, searchInput);
                SearchQuery = next;
            }
            void OnSearchKeyDown(RoutedEvent evt)
            {
                if (!arena.IsAlive(searchInput)) return;
                if (evt.KeyCode == (ushort)VirtualKey.Backspace)
                {
                    var cur = arena.GetText(searchInput) ?? _searchQuery.Peek();
                    if (cur.Length > 0)
                    {
                        var removeLen = cur.Length >= 2 && char.IsLowSurrogate(cur[^1]) && char.IsHighSurrogate(cur[^2]) ? 2 : 1;
                        var next = cur[..^removeLen];
                        arena.SetText(searchInput, next);
                        TextInputStateTable.For(arena).NotifyCaretActivity(arena, searchInput);
                        SearchQuery = next;
                        evt.StopPropagation();
                        return;
                    }
                }
                HandleKeyDown(evt);
            }
            arena.AddEventListener(searchInput, EventKind.TextInput, OnSearchTextInput);
            arena.AddEventListener(searchInput, EventKind.KeyDown, OnSearchKeyDown);
            d.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(searchInput))
                {
                    arena.RemoveEventListener(searchInput, EventKind.TextInput, OnSearchTextInput);
                    arena.RemoveEventListener(searchInput, EventKind.KeyDown, OnSearchKeyDown);
                }
                if (_portalSearchInputNode == searchInput) _portalSearchInputNode = NodeId.None;
            }));
        }

        var list = c.CreateElement(ElementTag.ScrollView, "arc-select-portal-list");
        StyleResolver.SetNodeScope(arena, list, scopeId);
        arena.ToggleClass(list, clsList, true);
        arena.AppendChild(dropdown, list);
        _portalListNode = list;

        RebuildPortalOptionList(arena, list, in theme, in token, cache);

        d.Add(new ReactiveEffect(() =>
        {
            var hi = _highlightedIndex.Value;
            if (_portalListNode.IsNone || !arena.IsAlive(_portalListNode)) return;
            for (var i = 0; i < _portalOptionButtons.Count; i++)
            {
                var btn = _portalOptionButtons[i];
                if (arena.IsAlive(btn))
                {
                    arena.ToggleClass(btn, clsOptionActive, i == hi);
                }
            }
            StyleResolver.ResolveTree(arena, _portalListNode);
        }, ReactiveScheduler.Current));

        ApplyExtendedLayoutTree(arena, dropdown, in token);
        LayoutStyleTable.Edit(arena, dropdown).Width = LayoutLength.Px(popupWidth);
        StyleResolver.ResolveTree(arena, dropdown);
    }

    private void RebuildPortalOptionList(
        NodeArena arena,
        NodeId list,
        in ResolvedTheme theme,
        in ArcSelectToken token,
        StyleSheetCache cache)
    {
        _portalListDisposables.Dispose();
        _portalListDisposables = default;
        _portalOptionButtons.Clear();

        if (list.IsNone || !arena.IsAlive(list)) return;
        var existingChild = arena.GetTopology(list).FirstChild;
        while (!existingChild.IsNone)
        {
            var nextChild = arena.GetTopology(existingChild).NextSibling;
            arena.DestroySubtree(existingChild);
            existingChild = nextChild;
        }

        var scopeId = ArcSelectStyles.StyleKey.ScopeId;
        var clsOption = CssAtomRegistry.Intern("arc-select-option");
        var clsOptionSelected = CssAtomRegistry.Intern("arc-select-option-selected");
        var clsOptionActive = CssAtomRegistry.Intern("arc-select-option-active");
        var clsOptionBody = CssAtomRegistry.Intern("arc-select-option-body");
        var clsOptionLabel = CssAtomRegistry.Intern("arc-select-option-label");
        var clsOptionDesc = CssAtomRegistry.Intern("arc-select-option-desc");
        var clsEmpty = CssAtomRegistry.Intern("arc-select-empty");
        var clsEmptyText = CssAtomRegistry.Intern("arc-select-empty-text");

        var c = new ComponentMountContext(arena);
        var rows = FilteredRows;
        if (rows.Count == 0)
        {
            var empty = c.CreateElement(ElementTag.Div, "arc-select-portal-empty");
            StyleResolver.SetNodeScope(arena, empty, scopeId);
            arena.ToggleClass(empty, clsEmpty, true);
            arena.AppendChild(list, empty);

            var emptyText = c.CreateText(empty, EmptyText, "arc-select-portal-empty-text");
            StyleResolver.SetNodeScope(arena, emptyText, scopeId);
            arena.ToggleClass(emptyText, clsEmptyText, true);
        }
        else
        {
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var btn = c.CreateElement(ElementTag.Button, "arc-select-portal-option");
                StyleResolver.SetNodeScope(arena, btn, scopeId);
                arena.ToggleClass(btn, clsOption, true);
                arena.ToggleClass(btn, clsOptionSelected, row.IsSelected);
                arena.ToggleClass(btn, clsOptionActive, row.IsHighlighted);
                arena.SetStateFlag(btn, ElementStateFlags.Disabled, row.Option.Disabled);
                arena.SetTabIndex(btn, row.Option.Disabled ? -1 : 0);
                arena.AppendChild(list, btn);
                _portalOptionButtons.Add(btn);

                if (row.Option.Icon != ArcIconName.None)
                {
                    var optIcon = new ArcIcon { Name = row.Option.Icon, Size = 15f };
                    c.MountChild(optIcon, btn, ref _portalListDisposables);
                    optIcon.ApplyTheme(arena, in theme, cache);
                }

                var optBody = c.CreateElement(ElementTag.Div, "arc-select-portal-option-body");
                StyleResolver.SetNodeScope(arena, optBody, scopeId);
                arena.ToggleClass(optBody, clsOptionBody, true);
                arena.AppendChild(btn, optBody);

                var lbl = c.CreateText(optBody, row.Option.Label, "arc-select-portal-option-label");
                StyleResolver.SetNodeScope(arena, lbl, scopeId);
                arena.ToggleClass(lbl, clsOptionLabel, true);

                if (!string.IsNullOrEmpty(row.Option.Description))
                {
                    var desc = c.CreateText(optBody, row.Option.Description, "arc-select-portal-option-desc");
                    StyleResolver.SetNodeScope(arena, desc, scopeId);
                    arena.ToggleClass(desc, clsOptionDesc, true);
                }

                if (row.IsSelected)
                {
                    var checkIcon = new ArcIcon { Name = ArcIconName.Check, Size = 14f };
                    c.MountChild(checkIcon, btn, ref _portalListDisposables);
                    checkIcon.ApplyTheme(arena, in theme, cache);
                }

                var capturedIdx = row.FilteredIndex;
                void OnPick(RoutedEvent evt)
                {
                    evt.StopPropagation();
                    SelectFilteredIndex(capturedIdx);
                }
                arena.AddEventListener(btn, EventKind.Click, OnPick);
                _portalListDisposables.Add(new ActionDisposable(() =>
                {
                    if (arena.IsAlive(btn)) arena.RemoveEventListener(btn, EventKind.Click, OnPick);
                }));
            }
        }

        ApplyExtendedLayoutTree(arena, list, in token);
        StyleResolver.ResolveTree(arena, list);
        arena.MarkDirty(list, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    private void RefreshPortalDropdown()
    {
        if (MountedArena is not { } arena || EffectiveOverlayManager is not { } mgr || !Open) return;
        if (!_portalListNode.IsNone && arena.IsAlive(_portalListNode))
        {
            var theme = CurrentTheme;
            var globalToken = ResolveArcToken(in theme, ResolveActiveConfigProvider(), out _);
            var token = ArcSelectToken.FromGlobal(in globalToken);
            RebuildPortalOptionList(arena, _portalListNode, in theme, in token, ResolveStyleCache());
            return;
        }
        ClosePortalOverlay();
        OpenPortalOverlay(arena, mgr);
    }

    private void ClosePortalOverlay()
    {
        var entry = _openEntry;
        _openEntry = null;
        _portalDropdownNode = NodeId.None;
        _portalSearchInputNode = NodeId.None;
        _portalListNode = NodeId.None;
        _portalOptionButtons.Clear();
        _portalListDisposables.Dispose();
        _portalListDisposables = default;
        if (entry is { IsOpen: true })
        {
            _ = entry.Close(OverlayDismissReason.Programmatic);
        }
    }
}
