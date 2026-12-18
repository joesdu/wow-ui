using WowUI.Controls;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Suggestion option for <see cref="AntAutoComplete"/>.</summary>
public sealed record AntAutoCompleteOption(string Value, string? Label = null, bool Disabled = false)
{
    public string DisplayLabel => Label ?? Value;
}

/// <summary>
/// Ant Design v5 AutoComplete (<c>AntAutoComplete.wowui</c> + <c>AntAutoComplete.wowui.cs</c>)
/// combining free-form input with an anchored, live-filtered suggestion popup via <see cref="PortalOverlayManager"/>.
/// </summary>
public partial class AntAutoComplete
{
    private readonly ScopedState<string> _uncontrolledText = new(string.Empty);
    private readonly ScopedState<bool> _focused = new(false);
    private NodeId _anchorNode = NodeId.None;
    private NodeId _inputNode = NodeId.None;
    private PortalOverlayManager? _overlayManager;
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private OverlayEntry? _openEntry;
    private int _highlightedIndex;
    private bool _suppressFocusOpen;

    /// <summary>Candidate suggestion options.</summary>
    public IReadOnlyList<AntAutoCompleteOption> Options { get; set; } = Array.Empty<AntAutoCompleteOption>();

    /// <summary>Optional custom filter predicate; defaults to case-insensitive substring match.</summary>
    public Func<string, AntAutoCompleteOption, bool>? FilterOption { get; set; }

    /// <summary>Optional external <see cref="PortalOverlayManager"/>.</summary>
    public PortalOverlayManager? OverlayManager
    {
        get => _overlayManager;
        set
        {
            if (ReferenceEquals(_overlayManager, value)) return;
            _overlayManager = value;
            if (MountedArena is { } arena && value is not null && !ReferenceEquals(_activeOverlays, value))
            {
                CloseDropdown();
                _activeOverlays = value;
                if (!_ownedPortalRoot.IsNone && arena.IsAlive(_ownedPortalRoot))
                {
                    arena.DestroySubtree(_ownedPortalRoot);
                    _ownedPortalRoot = NodeId.None;
                }
            }
        }
    }

    /// <summary>Optional viewport rectangle for popup positioning (auto-detected from root arena bounds when unset).</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Inner <see cref="ElementTag.Input"/> node receiving keyboard, focus, and text events.</summary>
    public NodeId InputNode => _inputNode;

    /// <summary>True while the inner autocomplete input holds focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>True when placeholder hint text is currently displayed.</summary>
    public bool IsShowingPlaceholder => string.IsNullOrEmpty(TextValue) && !string.IsNullOrEmpty(Placeholder);

    /// <summary>True while the suggestion dropdown is open.</summary>
    public bool IsDropdownOpen => _openEntry is not null;

    /// <summary>Effective input text value.</summary>
    public string TextValue
    {
        get => Value ?? _uncontrolledText.Value;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(TextValue, next, StringComparison.Ordinal)) return;
            if (Value is null) _uncontrolledText.Value = next;
            OnChange?.Invoke(next);
            OnSearch?.Invoke(next);
            RefreshDropdown();
        }
    }

    /// <summary>Computes the filtered list of matching options for the active input text.</summary>
    public IReadOnlyList<AntAutoCompleteOption> FilteredOptions
    {
        get
        {
            var query = TextValue;
            var res = new List<AntAutoCompleteOption>(Options.Count);
            for (var i = 0; i < Options.Count; i++)
            {
                var opt = Options[i];
                var match = FilterOption is not null
                    ? FilterOption(query, opt)
                    : (string.IsNullOrEmpty(query) || opt.DisplayLabel.Contains(query, StringComparison.OrdinalIgnoreCase) || opt.Value.Contains(query, StringComparison.OrdinalIgnoreCase));
                if (match) res.Add(opt);
            }
            return res;
        }
    }

    /// <summary>Selects <paramref name="option"/>, updates the text, raises <see cref="OnSelect"/>, and closes the popup.</summary>
    public void SelectOption(AntAutoCompleteOption option)
    {
        if (Disabled || option.Disabled) return;
        if (Value is null) _uncontrolledText.Value = option.Value;
        OnChange?.Invoke(option.Value);
        OnSelect?.Invoke(option.Value, option);
        CloseDropdown();
    }

    /// <summary>Clears the current text value.</summary>
    public void Clear()
    {
        TextValue = string.Empty;
        CloseDropdown();
    }

    public void OpenDropdown()
    {
        if (Disabled) return;
        RefreshDropdown(forceOpen: true);
    }

    public void CloseDropdown()
    {
        if (_openEntry is not null && _activeOverlays is not null)
        {
            var e = _openEntry;
            _openEntry = null;
            _suppressFocusOpen = true;
            try
            {
                _activeOverlays.Close(e, OverlayDismissReason.Programmatic);
            }
            finally
            {
                _suppressFocusOpen = false;
            }
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledText.Value = DefaultValue ?? string.Empty;
        _uncontrolledText.Attach(ref disposables);
        _focused.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (OverlayManager is not null)
        {
            _activeOverlays = OverlayManager;
        }
        else
        {
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "ant-autocomplete-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            _activeOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
        }

        disposables.Add(new ActionDisposable(() =>
        {
            CloseDropdown();
            _activeOverlays = null;
            _ownedPortalRoot = NodeId.None;
        }));

        if (!_inputNode.IsNone)
        {
            var inputNode = _inputNode;
            var scheduler = WowUI.Reactive.ReactiveScheduler.Current;
            disposables.Add(new WowUI.Reactive.ReactiveEffect(() =>
            {
                var showingPlaceholder = IsShowingPlaceholder;
                var display = string.IsNullOrEmpty(TextValue) ? (Placeholder ?? string.Empty) : TextValue;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    TextInputStateTable.For(arena).SetPlaceholderState(arena, inputNode, showingPlaceholder, bumpActivity: true);
                }
            }, scheduler));

            void HandleTextInput(RoutedEvent evt)
            {
                if (Disabled || string.IsNullOrEmpty(evt.Text)) return;
                TextValue += evt.Text;
                evt.PreventDefault();
            }
            arena.AddEventListener(inputNode, EventKind.TextInput, HandleTextInput);
            disposables.Add(new ActionDisposable(() =>
            {
                TextInputStateTable.TryGetFor(arena)?.Clear(arena, inputNode);
                if (arena.IsAlive(inputNode)) arena.RemoveEventListener(inputNode, EventKind.TextInput, HandleTextInput);
            }));
        }

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = InputToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private void RefreshDropdown(bool forceOpen = false)
    {
        var filtered = FilteredOptions;
        if (filtered.Count == 0)
        {
            CloseDropdown();
            return;
        }

        if (!forceOpen && _openEntry is null && string.IsNullOrEmpty(TextValue)) return;

        CloseDropdown();
        if (MountedArena is not { } arena || _activeOverlays is null || _anchorNode.IsNone) return;

        _highlightedIndex = Math.Clamp(_highlightedIndex, 0, filtered.Count - 1);
        var clsDrop = CssAtomRegistry.Intern("ant-autocomplete-dropdown");
        var clsOpt = CssAtomRegistry.Intern("ant-autocomplete-option");
        var clsAct = CssAtomRegistry.Intern("ant-autocomplete-option-active");

        _openEntry = _activeOverlays.OpenAnchored(
            kind: OverlayKind.Dropdown,
            anchorNode: _anchorNode,
            viewportRect: ResolveViewportRect(ViewportRect),
            popupWidth: 220f,
            popupHeight: MathF.Min(256f, filtered.Count * 34f + 8f),
            placement: OverlayPlacement.BottomLeft,
            offset: 4f,
            renderContent: (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
            {
                var box = c.CreateElement(ElementTag.Div, "ant-autocomplete-dropdown");
                StyleResolver.SetNodeScope(arena, box, StyleKey.ScopeId);
                arena.ToggleClass(box, clsDrop, true);
                c.AttachChild(host, box, before);

                for (var i = 0; i < filtered.Count; i++)
                {
                    var opt = filtered[i];
                    var btn = c.CreateElement(ElementTag.Button, "ant-autocomplete-option");
                    StyleResolver.SetNodeScope(arena, btn, StyleKey.ScopeId);
                    arena.ToggleClass(btn, clsOpt, true);
                    arena.ToggleClass(btn, clsAct, i == _highlightedIndex);
                    arena.SetTabIndex(btn, -1);
                    arena.SetStateFlag(btn, ElementStateFlags.Disabled, opt.Disabled);
                    arena.AppendChild(box, btn);
                    _ = c.CreateText(btn, opt.DisplayLabel, "ant-autocomplete-option-text");
                    void OnOptClick(RoutedEvent _) => SelectOption(opt);
                    arena.AddEventListener(btn, EventKind.Click, OnOptClick);
                    d.Add(new ActionDisposable(() => { if (arena.IsAlive(btn)) arena.RemoveEventListener(btn, EventKind.Click, OnOptClick); }));
                }
                StyleResolver.ResolveTree(arena, box);
            },
            onClosed: (_, _) => _openEntry = null);
    }

    private void HandleFocus()
    {
        if (Disabled) return;
        _focused.Value = true;
        if (MountedArena is { } arena && !_inputNode.IsNone && arena.IsAlive(_inputNode))
        {
            TextInputStateTable.For(arena).SetPlaceholderState(arena, _inputNode, IsShowingPlaceholder, bumpActivity: true);
        }
        if (_suppressFocusOpen) return;
        OpenDropdown();
    }

    private void HandleBlur()
    {
        _focused.Value = false;
    }

    private void HandleInputClick()
    {
        if (!IsDropdownOpen) OpenDropdown();
    }

    private void HandleClearClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        Clear();
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var filtered = FilteredOptions;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Down && filtered.Count > 0)
        {
            _highlightedIndex = (_highlightedIndex + 1) % filtered.Count;
            RefreshDropdown(forceOpen: true);
            evt.PreventDefault();
        }
        else if (key == VirtualKey.Up && filtered.Count > 0)
        {
            _highlightedIndex = (_highlightedIndex - 1 + filtered.Count) % filtered.Count;
            RefreshDropdown(forceOpen: true);
            evt.PreventDefault();
        }
        else if (key == VirtualKey.Enter && IsDropdownOpen && _highlightedIndex >= 0 && _highlightedIndex < filtered.Count)
        {
            SelectOption(filtered[_highlightedIndex]);
            evt.PreventDefault();
        }
        else if (key == VirtualKey.Backspace)
        {
            var cur = TextValue;
            if (cur.Length > 0) TextValue = cur[..^1];
            evt.PreventDefault();
        }
        else if (key == VirtualKey.Escape)
        {
            CloseDropdown();
        }
    }
}
