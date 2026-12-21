using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Suggestion option for <see cref="AntAutoComplete"/>.</summary>
public sealed record AntAutoCompleteOption(string Value, string? Label = null, bool Disabled = false)
{
    public string DisplayLabel => Label ?? Value;
}

/// <summary>
/// Ant Design v5 AutoComplete (<c>AntAutoComplete.wowui</c> + <c>AntAutoComplete.wowui.cs</c>)
/// combining <see cref="TextEditModel"/>-backed input with an anchored, live-filtered suggestion popup via <see cref="PortalOverlayManager"/>.
/// </summary>
public partial class AntAutoComplete : IAntFormStatusTarget
{
    private readonly TextEditModel _editModel = new(isMultiline: false);
    private readonly ScopedState<string> _uncontrolledText = new(string.Empty);
    private readonly ScopedState<bool> _focused = new(false);
    private readonly ScopedState<int> _editVersion = new(0);
    private IClipboard? _clipboard;
    private IImeBridge? _imeBridge;
    private IImeBridge? _attachedImeBridge;
    private IDisposable? _imeSubscription;
    private ITextMeasurer? _textMeasurer;
    private NodeId _anchorNode = NodeId.None;
    private NodeId _inputNode = NodeId.None;
    private PortalOverlayManager? _overlayManager;
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private OverlayEntry? _openEntry;
    private int _highlightedIndex;
    private bool _suppressFocusOpen;
    private bool _suppressModelSync;

    /// <summary>Underlying grapheme-safe text editing state machine.</summary>
    public TextEditModel EditModel => _editModel;

    /// <summary>Clipboard integration used by Ctrl+C / Ctrl+X / Ctrl+V shortcuts (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard
    {
        get => _clipboard ?? InputServicesAmbient.TryGetClipboard(MountedArena) ?? AntInput.DefaultSharedClipboard;
        set => _clipboard = value;
    }

    /// <summary>Optional IME bridge wired automatically during mount and focus transitions (defaults to ambient OS IME bridge when hosted).</summary>
    public IImeBridge? ImeBridge
    {
        get => _imeBridge ?? InputServicesAmbient.TryGetImeBridge(MountedArena);
        set
        {
            if (ReferenceEquals(_imeBridge, value)) return;
            var prev = _attachedImeBridge ?? _imeBridge;
            if (_focused.Peek()) prev?.EndTextInput();
            _imeSubscription?.Dispose();
            _imeSubscription = null;
            _attachedImeBridge = null;
            _imeBridge = value;
            AttachEffectiveImeBridge();
        }
    }

    /// <summary>Text measurer used for IME caret rectangle calculation (defaults to ambient GPU text measurer when hosted).</summary>
    public ITextMeasurer TextMeasurer
    {
        get => _textMeasurer ?? InputServicesAmbient.TryGetTextMeasurer(MountedArena) ?? EstimatedTextMeasurer.Instance;
        set => _textMeasurer = value;
    }

    private void AttachEffectiveImeBridge()
    {
        if (MountedArena is not { } arena || _inputNode.IsNone || !arena.IsAlive(_inputNode)) return;
        var effective = ImeBridge;
        if (ReferenceEquals(_attachedImeBridge, effective) && (_imeSubscription is not null || effective is null)) return;
        _imeSubscription?.Dispose();
        _imeSubscription = null;
        _attachedImeBridge = effective;
        if (effective is not null)
        {
            var node = _inputNode;
            _imeSubscription = _editModel.AttachImeBridge(
                effective,
                () => AntInputEditHelper.ComputeViewportCaretRect(arena, node, _editModel, TextMeasurer),
                isActive: () => _focused.Peek());
            if (_focused.Peek())
            {
                effective.BeginTextInput(AntInputEditHelper.ComputeViewportCaretRect(arena, node, _editModel, TextMeasurer));
            }
        }
    }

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
    public bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            var raw = _editModel.IsComposing ? _editModel.DisplayText : TextValue;
            return string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
        }
    }

    /// <summary>True while the suggestion dropdown is open.</summary>
    public bool IsDropdownOpen => _openEntry is not null;

    /// <summary>Effective input text value.</summary>
    public string TextValue
    {
        get => Value ?? _uncontrolledText.Value;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(TextValue, next, StringComparison.Ordinal))
            {
                SyncModelFromCurrent();
                return;
            }
            if (Value is null) _uncontrolledText.Value = next;
            SyncModelFromCurrent();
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
        SyncModelFromCurrent();
        OnChange?.Invoke(option.Value);
        OnSelect?.Invoke(option.Value, option);
        CloseDropdown();
    }

    /// <summary>Clears the current text value.</summary>
    public void Clear()
    {
        if (Disabled) return;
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

    private void SyncModelFromCurrent()
    {
        _editModel.IsReadOnly = Disabled;
        var target = TextValue;
        if (string.Equals(_editModel.Text, target, StringComparison.Ordinal)) return;
        _suppressModelSync = true;
        try
        {
            _editModel.SetText(target);
        }
        finally
        {
            _suppressModelSync = false;
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledText.Value = DefaultValue ?? string.Empty;
        _uncontrolledText.Attach(ref disposables);
        _focused.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        SyncModelFromCurrent();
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

            void OnModelTextChanged()
            {
                if (_suppressModelSync) return;
                var next = _editModel.Text;
                if (Value is null) _uncontrolledText.Value = next;
                _editVersion.Value = _editVersion.Peek() + 1;
                OnChange?.Invoke(next);
                OnSearch?.Invoke(next);
                RefreshDropdown();
            }

            void OnModelSelectionOrCompositionChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
                if (arena.IsAlive(inputNode))
                {
                    AntInputEditHelper.SyncCaretState(arena, inputNode, _editModel, IsShowingPlaceholder, isReadOnly: false, forceActivityBump: true);
                }
            }

            _editModel.TextChanged += OnModelTextChanged;
            _editModel.SelectionChanged += OnModelSelectionOrCompositionChanged;
            _editModel.CompositionChanged += OnModelSelectionOrCompositionChanged;
            AttachEffectiveImeBridge();

            disposables.Add(new WowUI.Reactive.ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                if (!_editModel.IsComposing) SyncModelFromCurrent();
                var raw = _editModel.IsComposing ? _editModel.DisplayText : TextValue;
                var showingPlaceholder = string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
                var display = string.IsNullOrEmpty(raw) ? (Placeholder ?? string.Empty) : raw;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    AntInputEditHelper.SyncCaretState(arena, inputNode, _editModel, showingPlaceholder, isReadOnly: false, forceActivityBump: true);
                    SemanticsTree.SetSemantics(
                        arena,
                        inputNode,
                        role: AriaRole ?? SemanticsRole.TextBox,
                        name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "AutoComplete"),
                        value: _editModel.Text,
                        helpText: AriaHelpText,
                        isEnabled: !Disabled,
                        isFocusable: !Disabled,
                        isHidden: AriaHidden ? true : null);
                }
            }, scheduler));

            void HandleTextInput(RoutedEvent evt)
            {
                if (Disabled || string.IsNullOrEmpty(evt.Text)) return;
                SyncModelFromCurrent();
                if (_editModel.HandleTextInput(evt.Text))
                {
                    evt.PreventDefault();
                }
            }
            arena.AddEventListener(inputNode, EventKind.TextInput, HandleTextInput);
            disposables.Add(new ActionDisposable(() =>
            {
                _editModel.TextChanged -= OnModelTextChanged;
                _editModel.SelectionChanged -= OnModelSelectionOrCompositionChanged;
                _editModel.CompositionChanged -= OnModelSelectionOrCompositionChanged;
                _imeSubscription?.Dispose();
                _imeSubscription = null;
                if (_focused.Peek()) (_attachedImeBridge ?? ImeBridge)?.EndTextInput();
                _attachedImeBridge = null;
                TextInputStateTable.TryGetFor(arena)?.Clear(arena, inputNode);
                if (arena.IsAlive(inputNode)) arena.RemoveEventListener(inputNode, EventKind.TextInput, HandleTextInput);
            }));
        }

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Input ?? default;
        var token = InputToken.FromAlias(theme.Alias, in patch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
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
        SyncModelFromCurrent();
        _focused.Value = true;
        if (MountedArena is { } arena && !_inputNode.IsNone && arena.IsAlive(_inputNode))
        {
            AntInputEditHelper.SyncCaretState(arena, _inputNode, _editModel, IsShowingPlaceholder, isReadOnly: false, forceActivityBump: true);
            AttachEffectiveImeBridge();
            (_attachedImeBridge ?? ImeBridge)?.BeginTextInput(AntInputEditHelper.ComputeViewportCaretRect(arena, _inputNode, _editModel, TextMeasurer));
        }
        if (_suppressFocusOpen) return;
        OpenDropdown();
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        _editModel.EndComposition();
        (_attachedImeBridge ?? ImeBridge)?.EndTextInput();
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
        SyncModelFromCurrent();
        var filtered = FilteredOptions;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Down && filtered.Count > 0)
        {
            _highlightedIndex = (_highlightedIndex + 1) % filtered.Count;
            RefreshDropdown(forceOpen: true);
            evt.PreventDefault();
            return;
        }
        if (key == VirtualKey.Up && filtered.Count > 0)
        {
            _highlightedIndex = (_highlightedIndex - 1 + filtered.Count) % filtered.Count;
            RefreshDropdown(forceOpen: true);
            evt.PreventDefault();
            return;
        }
        if (key == VirtualKey.Enter && IsDropdownOpen && _highlightedIndex >= 0 && _highlightedIndex < filtered.Count)
        {
            SelectOption(filtered[_highlightedIndex]);
            evt.PreventDefault();
            return;
        }
        if (key == VirtualKey.Escape)
        {
            CloseDropdown();
            evt.PreventDefault();
            return;
        }

        if (_editModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
        {
            evt.PreventDefault();
        }
    }
}
