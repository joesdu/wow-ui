using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Generic multi-select dropdown (<c>ArcMultiSelect.wowui</c> + <c>ArcMultiSelect.wowui.cs</c>)
/// featuring removable selection chips with <see cref="MaxDisplayTags"/> overflow badge,
/// live search filter, Select All / Clear actions, and checkbox-backed option rows.
/// </summary>
public partial class ArcMultiSelect<TValue>
{
    internal readonly record struct SelectedChipEntry(int Index, TValue Value, string Label);
    internal readonly record struct MultiOptionRow(int Index, ArcSelectOption<TValue> Option, bool IsSelected);

    private readonly ArcScopedState<string> _searchQuery = new(string.Empty);
    private readonly ArcPopupPortalHost _popupHost = new("ArcMultiSelectPopup")
    {
        MatchAnchorWidth = true,
        MinPopupWidth = 220f,
        EstimatedWidth = 260f,
        EstimatedHeight = 260f
    };
    private NodeId _popupNode = NodeId.None;

    /// <summary>Optional external <see cref="PortalOverlayManager"/>; automatically discovers ambient manager when unset.</summary>
    public PortalOverlayManager? OverlayManager
    {
        get => _popupHost.ExplicitManager;
        set => _popupHost.ExplicitManager = value;
    }

    /// <summary>Preferred anchor placement for the dropdown popup (default <see cref="OverlayPlacement.BottomLeft"/>).</summary>
    public OverlayPlacement Placement
    {
        get => _popupHost.Placement;
        set => _popupHost.Placement = value;
    }

    /// <summary>Optional explicit viewport bounds used for anchor flip/shift calculations.</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Active portal overlay entry while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay => _popupHost.ActiveOverlay;

    /// <summary>Value equality comparer used to match selected items against <see cref="Options"/>.</summary>
    public IEqualityComparer<TValue> Comparer { get; set; } = EqualityComparer<TValue>.Default;

    /// <summary>Text displayed when no options match the active search query.</summary>
    public string EmptyText { get; set; } = "No options";

    /// <summary>Callback invoked when the dropdown opens or closes.</summary>
    public Action<bool>? OnOpenChange { get; set; }

    /// <summary>Trigger node in <see cref="NodeArena"/>.</summary>
    public NodeId TriggerNode { get; private set; } = NodeId.None;

    /// <summary>Live search query filtering displayed dropdown options.</summary>
    public string SearchQuery
    {
        get => _searchQuery.Value;
        set => _searchQuery.Value = value ?? string.Empty;
    }

    internal IReadOnlyList<SelectedChipEntry> SelectedEntries
    {
        get
        {
            var selected = SelectedValues;
            if (selected is null || selected.Count == 0) return [];
            var opts = Options;
            var entries = new SelectedChipEntry[selected.Count];
            for (var i = 0; i < selected.Count; i++)
            {
                var val = selected[i];
                var label = ResolveLabel(opts, val);
                entries[i] = new SelectedChipEntry(i, val, label);
            }
            return entries;
        }
    }

    internal IReadOnlyList<SelectedChipEntry> VisibleChips
    {
        get
        {
            var all = SelectedEntries;
            var max = Math.Max(0, MaxDisplayTags);
            if (all.Count <= max) return all;
            var sliced = new SelectedChipEntry[max];
            for (var i = 0; i < max; i++) sliced[i] = all[i];
            return sliced;
        }
    }

    private int OverflowTagCount => Math.Max(0, SelectedEntries.Count - Math.Max(0, MaxDisplayTags));

    private string OverflowTagLabel => "+" + OverflowTagCount.ToString(CultureInfo.InvariantCulture);

    internal IReadOnlyList<MultiOptionRow> FilteredRows
    {
        get
        {
            var opts = Options;
            if (opts is null || opts.Count == 0) return [];
            var query = _searchQuery.Value;
            var hasQuery = !string.IsNullOrWhiteSpace(query);
            var selected = SelectedValues;
            var rows = new List<MultiOptionRow>(opts.Count);
            for (var i = 0; i < opts.Count; i++)
            {
                var opt = opts[i];
                if (hasQuery
                    && !opt.Label.Contains(query, StringComparison.OrdinalIgnoreCase)
                    && (string.IsNullOrEmpty(opt.Description) || !opt.Description.Contains(query, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                rows.Add(new MultiOptionRow(i, opt, ContainsValue(selected, opt.Value)));
            }
            return rows;
        }
    }

    /// <summary>Toggles inclusion of <paramref name="value"/> in <see cref="SelectedValues"/>.</summary>
    public void ToggleValue(TValue value)
    {
        if (Disabled || IsOptionDisabled(value)) return;
        var next = new List<TValue>();
        var existing = SelectedValues;
        var removed = false;
        if (existing is not null)
        {
            for (var i = 0; i < existing.Count; i++)
            {
                if (Comparer.Equals(existing[i], value))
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
            next.Add(value);
        }
        CommitSelection(next);
    }

    /// <summary>Removes <paramref name="value"/> from <see cref="SelectedValues"/> if present.</summary>
    public void RemoveValue(TValue value)
    {
        if (Disabled) return;
        var existing = SelectedValues;
        if (existing is null || existing.Count == 0) return;
        var next = new List<TValue>(existing.Count);
        var changed = false;
        for (var i = 0; i < existing.Count; i++)
        {
            if (Comparer.Equals(existing[i], value))
            {
                changed = true;
            }
            else
            {
                next.Add(existing[i]);
            }
        }
        if (changed) CommitSelection(next);
    }

    /// <summary>Selects every enabled visible option.</summary>
    public void SelectAll()
    {
        if (Disabled) return;
        var rows = FilteredRows;
        var next = new List<TValue>();
        var existing = SelectedValues;
        if (existing is not null)
        {
            for (var i = 0; i < existing.Count; i++) next.Add(existing[i]);
        }
        for (var i = 0; i < rows.Count; i++)
        {
            var opt = rows[i].Option;
            if (!opt.Disabled && !ContainsValue(next, opt.Value))
            {
                next.Add(opt.Value);
            }
        }
        CommitSelection(next);
    }

    /// <summary>Clears all selected values.</summary>
    public void ClearAll()
    {
        if (Disabled) return;
        CommitSelection([]);
    }

    /// <summary>Toggles the dropdown open or closed.</summary>
    public void ToggleOpen()
    {
        if (Disabled) return;
        var next = !Open;
        if (!next) _searchQuery.Value = string.Empty;
        Open = next;
        OnOpenChange?.Invoke(next);
    }

    private void CommitSelection(IReadOnlyList<TValue> next)
    {
        SelectedValues = next;
        OnChange?.Invoke(next);
    }

    private void HandleTriggerClick(RoutedEvent evt)
    {
        if (Disabled) return;
        evt.StopPropagation();
        ToggleOpen();
    }

    private Action<RoutedEvent> CreateRemoveChipHandler(TValue value) => evt =>
    {
        evt.StopPropagation();
        RemoveValue(value);
    };

    private void HandleClearClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        ClearAll();
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Escape && Open)
        {
            ToggleOpen();
            evt.PreventDefault();
        }
        else if (key == VirtualKey.Down && !Open)
        {
            ToggleOpen();
            evt.PreventDefault();
        }
    }

    private bool IsOptionDisabled(TValue value)
    {
        var opts = Options;
        if (opts is null) return false;
        for (var i = 0; i < opts.Count; i++)
        {
            if (Comparer.Equals(opts[i].Value, value)) return opts[i].Disabled;
        }
        return false;
    }

    private bool ContainsValue(IReadOnlyList<TValue>? list, TValue value)
    {
        if (list is null) return false;
        for (var i = 0; i < list.Count; i++)
        {
            if (Comparer.Equals(list[i], value)) return true;
        }
        return false;
    }

    private string ResolveLabel(IReadOnlyList<ArcSelectOption<TValue>>? options, TValue value)
    {
        if (options is not null)
        {
            for (var i = 0; i < options.Count; i++)
            {
                if (Comparer.Equals(options[i].Value, value)) return options[i].Label;
            }
        }
        return value?.ToString() ?? string.Empty;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _searchQuery.Attach(ref disposables);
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
                _searchQuery.Value = string.Empty;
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
            var count = SelectedValues?.Count ?? 0;
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: string.IsNullOrEmpty(Placeholder) ? "MultiSelect" : Placeholder,
                value: string.Format(CultureInfo.InvariantCulture, "{0} selected", count),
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
