using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Option item descriptor for <see cref="ArcCombobox"/>.</summary>
public readonly record struct ArcComboboxOption(
    string Value,
    string Label,
    string? Description = null,
    ArcIconName Icon = ArcIconName.None,
    bool Disabled = false);

/// <summary>
/// Searchable autocomplete combobox (<c>ArcCombobox.wowui</c> + <c>ArcCombobox.wowui.cs</c>)
/// supporting live filtering, keyboard navigation, and optional <see cref="AllowCustomValue"/> creation.
/// </summary>
public partial class ArcCombobox
{
    internal readonly record struct ComboboxRow(int FilteredIndex, ArcComboboxOption Option, bool IsSelected, bool IsHighlighted);

    private readonly ArcScopedState<int> _highlightedIndex = new(-1);
    private readonly ArcScopedState<bool> _isEditingQuery = new(false);
    private NodeId _inputNode = NodeId.None;
    private NodeId _placeholderNode = NodeId.None;
    private string? _lastObservedValue;
    private bool _hasObservedValue;
    private bool _suppressBlurClose;

    /// <summary>Message shown when no matching options exist.</summary>
    public string EmptyText { get; set; } = "No matching options";

    /// <summary>Callback invoked whenever the live query string changes.</summary>
    public Action<string>? OnQueryChange { get; set; }

    /// <summary>Callback invoked when the popup opens or closes.</summary>
    public Action<bool>? OnOpenChange { get; set; }

    /// <summary>Underlying input node.</summary>
    public NodeId InputNode => _inputNode;

    private string InputText
    {
        get
        {
            if (_isEditingQuery.Value)
            {
                return Query ?? string.Empty;
            }
            var q = Query;
            if (!string.IsNullOrEmpty(q)) return q;
            return ResolveLabelForValue(Value) ?? string.Empty;
        }
        set
        {
            if (Disabled) return;
            var next = value ?? string.Empty;
            _isEditingQuery.Value = true;
            Query = next;
            OnQueryChange?.Invoke(next);
            if (!Open)
            {
                Open = true;
                OnOpenChange?.Invoke(true);
            }
            _highlightedIndex.Value = 0;
        }
    }

    private bool ShowPlaceholder => string.IsNullOrEmpty(InputText) && !string.IsNullOrEmpty(Placeholder);

    private bool ShowCustomOption
    {
        get
        {
            if (!AllowCustomValue) return false;
            var q = Query.Trim();
            if (q.Length == 0) return false;
            var opts = Options;
            if (opts is not null)
            {
                for (var i = 0; i < opts.Count; i++)
                {
                    if (string.Equals(opts[i].Value, q, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(opts[i].Label, q, StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                }
            }
            return true;
        }
    }

    private string CustomOptionLabel => $"Use \"{Query.Trim()}\"";

    internal IReadOnlyList<ComboboxRow> FilteredRows
    {
        get
        {
            var opts = Options;
            if (opts is null || opts.Count == 0) return Array.Empty<ComboboxRow>();
            var q = Query.Trim();
            var hasQuery = _isEditingQuery.Value && q.Length > 0;
            var currentVal = Value;
            var highlighted = _highlightedIndex.Value;
            var rows = new List<ComboboxRow>(opts.Count);
            var filteredIdx = 0;
            for (var i = 0; i < opts.Count; i++)
            {
                var opt = opts[i];
                if (hasQuery
                    && !opt.Label.Contains(q, StringComparison.OrdinalIgnoreCase)
                    && !opt.Value.Contains(q, StringComparison.OrdinalIgnoreCase)
                    && (string.IsNullOrEmpty(opt.Description) || !opt.Description.Contains(q, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                var selected = !string.IsNullOrEmpty(currentVal) && string.Equals(opt.Value, currentVal, StringComparison.Ordinal);
                rows.Add(new ComboboxRow(filteredIdx, opt, selected, filteredIdx == highlighted));
                filteredIdx++;
            }
            return rows;
        }
    }

    /// <summary>Selects <paramref name="option"/> and closes the combobox dropdown.</summary>
    public void PickOption(ArcComboboxOption option)
    {
        if (Disabled || option.Disabled) return;
        _suppressBlurClose = false;
        _isEditingQuery.Value = false;
        Value = option.Value;
        Query = option.Label;
        Open = false;
        _highlightedIndex.Value = -1;
        OnOpenChange?.Invoke(false);
        OnChange?.Invoke(option.Value);
    }

    /// <summary>Commits the typed <see cref="Query"/> as a custom value when <see cref="AllowCustomValue"/> is enabled.</summary>
    public void CommitCustomQuery()
    {
        if (Disabled || !AllowCustomValue) return;
        var trimmed = Query.Trim();
        if (trimmed.Length == 0) return;
        _suppressBlurClose = false;
        _isEditingQuery.Value = false;
        Value = trimmed;
        Query = trimmed;
        Open = false;
        _highlightedIndex.Value = -1;
        OnOpenChange?.Invoke(false);
        OnChange?.Invoke(trimmed);
    }

    /// <summary>Clears the active value and query text.</summary>
    public void Clear()
    {
        if (Disabled) return;
        _suppressBlurClose = false;
        _isEditingQuery.Value = false;
        Value = null;
        Query = string.Empty;
        _highlightedIndex.Value = -1;
        OnQueryChange?.Invoke(string.Empty);
        OnChange?.Invoke(null);
    }

    private void HandleFocus()
    {
        if (Disabled || Open) return;
        Open = true;
        _highlightedIndex.Value = 0;
        OnOpenChange?.Invoke(true);
    }

    private void HandleBlur()
    {
        if (_suppressBlurClose)
        {
            _suppressBlurClose = false;
            return;
        }
        if (Open)
        {
            Open = false;
            _isEditingQuery.Value = false;
            OnOpenChange?.Invoke(false);
        }
    }

    private void HandleControlPointerDown(RoutedEvent _)
    {
        _suppressBlurClose = true;
    }

    private void HandleToggleClick(RoutedEvent evt)
    {
        if (Disabled) return;
        _suppressBlurClose = false;
        evt.StopPropagation();
        var next = !Open;
        Open = next;
        OnOpenChange?.Invoke(next);
    }

    private void HandleClearClick(RoutedEvent evt)
    {
        _suppressBlurClose = false;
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
                    Open = false;
                    OnOpenChange?.Invoke(false);
                    evt.PreventDefault();
                }
                break;
            case VirtualKey.Down:
                if (!Open)
                {
                    Open = true;
                    _highlightedIndex.Value = 0;
                    OnOpenChange?.Invoke(true);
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
            case VirtualKey.Enter:
                if (Open)
                {
                    var rows = FilteredRows;
                    var hi = _highlightedIndex.Peek();
                    if (hi >= 0 && hi < rows.Count && !rows[hi].Option.Disabled)
                    {
                        PickOption(rows[hi].Option);
                    }
                    else if (ShowCustomOption)
                    {
                        CommitCustomQuery();
                    }
                    evt.PreventDefault();
                }
                break;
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

    private string? ResolveLabelForValue(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        var opts = Options;
        if (opts is not null)
        {
            for (var i = 0; i < opts.Count; i++)
            {
                if (string.Equals(opts[i].Value, value, StringComparison.Ordinal))
                {
                    return opts[i].Label;
                }
            }
        }
        return value;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _highlightedIndex.Attach(ref disposables);
        _isEditingQuery.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            var curVal = Value;
            if (_hasObservedValue && !string.Equals(curVal, _lastObservedValue, StringComparison.Ordinal))
            {
                _isEditingQuery.Value = false;
            }
            _lastObservedValue = curVal;
            _hasObservedValue = true;
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = ShowPlaceholder;
            if (!_placeholderNode.IsNone && arena.IsAlive(_placeholderNode))
            {
                arena.SetBoundaries(_placeholderNode, arena.GetBoundaries(_placeholderNode) | NodeBoundaryFlags.IgnoreHitTest);
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.TextBox,
                name: string.IsNullOrEmpty(Placeholder) ? "Combobox" : Placeholder,
                value: Value ?? Query,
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
    }
}
