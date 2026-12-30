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
    private readonly ScopedState<string> _uncontrolledText = new(string.Empty);
    private readonly ScopedState<bool> _focused = new(false);
    private readonly ScopedState<int> _editVersion = new(0);
    private IImeBridge? _attachedImeBridge;
    private IDisposable? _imeSubscription;
    private NodeId _anchorNode = NodeId.None;
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private OverlayEntry? _openEntry;
    private ScrollViewController? _dropdownScroller;
    private int _highlightedIndex;
    private bool _suppressFocusOpen;
    private bool _suppressModelSync;

    /// <summary>Underlying grapheme-safe text editing state machine.</summary>
    public TextEditModel EditModel { get; } = new(isMultiline: false);

    /// <summary>Clipboard integration used by Ctrl+C / Ctrl+X / Ctrl+V shortcuts (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard { get => field ?? InputServicesAmbient.TryGetClipboard(MountedArena) ?? AntInput.DefaultSharedClipboard; set; }

    /// <summary>Optional IME bridge wired automatically during mount and focus transitions (defaults to ambient OS IME bridge when hosted).</summary>
    public IImeBridge? ImeBridge
    {
        get => field ?? InputServicesAmbient.TryGetImeBridge(MountedArena);
        set
        {
            if (ReferenceEquals(field, value)) return;
            var prev = _attachedImeBridge ?? field;
            if (_focused.Peek()) prev?.EndTextInput();
            _imeSubscription?.Dispose();
            _imeSubscription = null;
            _attachedImeBridge = null;
            field = value;
            AttachEffectiveImeBridge();
        }
    }

    /// <summary>Text measurer used for IME caret rectangle calculation (defaults to ambient GPU text measurer when hosted).</summary>
    public ITextMeasurer TextMeasurer { get => field ?? InputServicesAmbient.TryGetTextMeasurer(MountedArena) ?? EstimatedTextMeasurer.Instance; set; }

    private void AttachEffectiveImeBridge()
    {
        if (MountedArena is not { } arena || InputNode.IsNone || !arena.IsAlive(InputNode)) return;
        var effective = ImeBridge;
        if (ReferenceEquals(_attachedImeBridge, effective) && (_imeSubscription is not null || effective is null)) return;
        _imeSubscription?.Dispose();
        _imeSubscription = null;
        _attachedImeBridge = effective;
        if (effective is not null)
        {
            var node = InputNode;
            _imeSubscription = EditModel.AttachImeBridge(
                effective,
                () => AntInputEditHelper.ComputeViewportCaretRect(arena, node, EditModel, TextMeasurer),
                isActive: () => _focused.Peek());
            if (_focused.Peek())
            {
                effective.BeginTextInput(AntInputEditHelper.ComputeViewportCaretRect(arena, node, EditModel, TextMeasurer));
            }
        }
    }

    /// <summary>Candidate suggestion options.</summary>
    public IReadOnlyList<AntAutoCompleteOption> Options { get; set; } = [];

    /// <summary>Optional custom filter predicate; defaults to case-insensitive substring match.</summary>
    public Func<string, AntAutoCompleteOption, bool>? FilterOption { get; set; }

    /// <summary>Optional external <see cref="PortalOverlayManager"/>.</summary>
    public PortalOverlayManager? OverlayManager { get; set
        {
            if (ReferenceEquals(field, value)) return;
            field = value;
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
        } }

    /// <summary>Optional viewport rectangle for popup positioning (auto-detected from root arena bounds when unset).</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Inner <see cref="ElementTag.Input"/> node receiving keyboard, focus, and text events.</summary>
    public NodeId InputNode { get; private set; } = NodeId.None;

    /// <summary>True while the inner autocomplete input holds focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>True when placeholder hint text is currently displayed.</summary>
    public bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            var raw = EditModel.IsComposing ? EditModel.DisplayText : TextValue;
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
        EditModel.IsReadOnly = Disabled;
        var target = TextValue;
        if (string.Equals(EditModel.Text, target, StringComparison.Ordinal)) return;
        _suppressModelSync = true;
        try
        {
            EditModel.SetText(target);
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
        else if (PortalOverlayManager.TryGetForArena(arena) is { } ambientOverlays)
        {
            _activeOverlays = ambientOverlays;
        }
        else
        {
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "ant-autocomplete-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            var ownedOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
            _activeOverlays = ownedOverlays;
            disposables.Add(ownedOverlays);
        }

        disposables.Add(new ActionDisposable(() =>
        {
            CloseDropdown();
            _activeOverlays = null;
            _ownedPortalRoot = NodeId.None;
        }));

        if (!InputNode.IsNone)
        {
            var inputNode = InputNode;
            var scheduler = WowUI.Reactive.ReactiveScheduler.Current;

            void OnModelTextChanged()
            {
                if (_suppressModelSync) return;
                var next = EditModel.Text;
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
                    AntInputEditHelper.SyncCaretState(arena, inputNode, EditModel, IsShowingPlaceholder, isReadOnly: false, forceActivityBump: true);
                }
            }

            EditModel.TextChanged += OnModelTextChanged;
            EditModel.SelectionChanged += OnModelSelectionOrCompositionChanged;
            EditModel.CompositionChanged += OnModelSelectionOrCompositionChanged;
            AttachEffectiveImeBridge();

            disposables.Add(new WowUI.Reactive.ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                if (!EditModel.IsComposing) SyncModelFromCurrent();
                var raw = EditModel.IsComposing ? EditModel.DisplayText : TextValue;
                var showingPlaceholder = string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
                var display = string.IsNullOrEmpty(raw) ? (Placeholder ?? string.Empty) : raw;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    AntInputEditHelper.SyncCaretState(arena, inputNode, EditModel, showingPlaceholder, isReadOnly: false, forceActivityBump: true);
                    SemanticsTree.SetSemantics(
                        arena,
                        inputNode,
                        role: AriaRole ?? SemanticsRole.TextBox,
                        name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "AutoComplete"),
                        value: EditModel.Text,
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
                if (EditModel.HandleTextInput(evt.Text))
                {
                    evt.PreventDefault();
                }
            }
            void HandleInputPointerDown(RoutedEvent evt)
            {
                if (Disabled) return;
                SyncModelFromCurrent();
                AntInputEditHelper.MoveCaretFromPointer(arena, inputNode, EditModel, TextMeasurer, evt, IsShowingPlaceholder, isReadOnly: false);
            }

            arena.AddEventListener(inputNode, EventKind.TextInput, HandleTextInput);
            arena.AddEventListener(inputNode, EventKind.PointerDown, HandleInputPointerDown);
            disposables.Add(new ActionDisposable(() =>
            {
                EditModel.TextChanged -= OnModelTextChanged;
                EditModel.SelectionChanged -= OnModelSelectionOrCompositionChanged;
                EditModel.CompositionChanged -= OnModelSelectionOrCompositionChanged;
                _imeSubscription?.Dispose();
                _imeSubscription = null;
                if (_focused.Peek()) (_attachedImeBridge ?? ImeBridge)?.EndTextInput();
                _attachedImeBridge = null;
                TextInputStateTable.TryGetFor(arena)?.Clear(arena, inputNode);
                if (arena.IsAlive(inputNode))
                {
                    arena.RemoveEventListener(inputNode, EventKind.TextInput, HandleTextInput);
                    arena.RemoveEventListener(inputNode, EventKind.PointerDown, HandleInputPointerDown);
                }
            }));
        }

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Input ?? default;
        var token = InputToken.FromAlias(theme.Alias, in patch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
        if (_openEntry is { IsOpen: true } entry && arena.IsAlive(entry.ContentNode))
        {
            StyleResolver.ResolveTree(arena, entry.ContentNode);
        }
    }

    private static int FindNextEnabledIndex(IReadOnlyList<AntAutoCompleteOption> list, int current, int step)
    {
        if (list.Count == 0) return -1;
        for (var k = 1; k <= list.Count; k++)
        {
            var idx = ((current + (k * step)) % list.Count + list.Count) % list.Count;
            if (!list[idx].Disabled) return idx;
        }
        return Math.Clamp(current, 0, list.Count - 1);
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

        // Arrow keys rebuild the open list; keep its scroll position. Typing filters a different list, so that starts at the top.
        var previousOffsetY = forceOpen && _openEntry is not null ? _dropdownScroller?.ScrollOffsetY ?? 0f : 0f;
        CloseDropdown();
        if (MountedArena is not { } arena || _activeOverlays is null || _anchorNode.IsNone) return;

        _highlightedIndex = Math.Clamp(_highlightedIndex, 0, filtered.Count - 1);
        if (filtered[_highlightedIndex].Disabled)
        {
            _highlightedIndex = FindNextEnabledIndex(filtered, _highlightedIndex, +1);
        }
        var clsDrop = CssAtomRegistry.Intern("ant-autocomplete-dropdown");
        var clsOpt = CssAtomRegistry.Intern("ant-autocomplete-option");
        var clsAct = CssAtomRegistry.Intern("ant-autocomplete-option-active");
        var anchorRect = OverlayPositioner.ComputeNodeViewportRect(arena, _anchorNode);
        var popupW = MathF.Max(220f, anchorRect.Width);
        var popupH = MathF.Min(256f, (filtered.Count * 34f) + 8f);

        _openEntry = _activeOverlays.OpenAnchored(
            kind: OverlayKind.Dropdown,
            anchorNode: _anchorNode,
            viewportRect: ResolveViewportRect(ViewportRect),
            popupWidth: popupW,
            popupHeight: popupH,
            placement: OverlayPlacement.BottomLeft,
            offset: 4f,
            renderContent: (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
            {
                var box = c.CreateElement(ElementTag.ScrollView, "ant-autocomplete-dropdown");
                StyleResolver.SetNodeScope(arena, box, StyleKey.ScopeId);
                arena.ToggleClass(box, clsDrop, true);
                ref var boxExt = ref LayoutStyleTable.Edit(arena, box);
                boxExt.Width = LayoutLength.Px(popupW);
                boxExt.MaxHeight = LayoutLength.Px(256f);
                boxExt.SetOverflow(OverflowMode.Hidden, OverflowMode.Scroll);
                c.AttachChild(host, box, before);

                var scroller = new ScrollViewController(arena, box, ScrollPhysicsProfile.DesktopSmooth, OverflowMode.Hidden, OverflowMode.Scroll, attachWheelListener: false);
                d.Add(scroller);
                _dropdownScroller = scroller;
                var highlightedNode = NodeId.None;
                void OnWheel(RoutedEvent evt)
                {
                    if (evt.DeltaY == 0f) return;
                    scroller.ScrollTo(0f, scroller.ScrollOffsetY + evt.DeltaY, animated: false);
                    evt.StopPropagation();
                }
                arena.AddEventListener(box, EventKind.Scroll, OnWheel);
                d.Add(new ActionDisposable(() => { if (arena.IsAlive(box)) arena.RemoveEventListener(box, EventKind.Scroll, OnWheel); }));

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
                    if (i == _highlightedIndex) highlightedNode = btn;
                    _ = c.CreateText(btn, opt.DisplayLabel, "ant-autocomplete-option-text");
                    void OnOptClick(RoutedEvent _) => SelectOption(opt);
                    arena.AddEventListener(btn, EventKind.Click, OnOptClick);
                    d.Add(new ActionDisposable(() => { if (arena.IsAlive(btn)) arena.RemoveEventListener(btn, EventKind.Click, OnOptClick); }));
                }
                StyleResolver.ResolveTree(arena, box);
                AntInputEditHelper.RevealOptionAfterLayout(scroller, highlightedNode, previousOffsetY);
            },
            onClosed: (_, _) => _openEntry = null);
    }

    private void HandleFocus()
    {
        if (Disabled) return;
        SyncModelFromCurrent();
        _focused.Value = true;
        if (MountedArena is { } arena && !InputNode.IsNone && arena.IsAlive(InputNode))
        {
            AntInputEditHelper.SyncCaretState(arena, InputNode, EditModel, IsShowingPlaceholder, isReadOnly: false, forceActivityBump: true);
            AttachEffectiveImeBridge();
            (_attachedImeBridge ?? ImeBridge)?.BeginTextInput(AntInputEditHelper.ComputeViewportCaretRect(arena, InputNode, EditModel, TextMeasurer));
        }
        if (_suppressFocusOpen) return;
        OpenDropdown();
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        EditModel.EndComposition();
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
        if (MountedArena is { } arena && !InputNode.IsNone && arena.IsAlive(InputNode))
        {
            PortalOverlayManager.TryGetForArena(arena)?.FocusManager?.Focus(InputNode, FocusOrigin.Programmatic);
        }
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        SyncModelFromCurrent();
        var filtered = FilteredOptions;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Down && filtered.Count > 0)
        {
            _highlightedIndex = FindNextEnabledIndex(filtered, _highlightedIndex, +1);
            RefreshDropdown(forceOpen: true);
            evt.PreventDefault();
            return;
        }
        if (key == VirtualKey.Up && filtered.Count > 0)
        {
            _highlightedIndex = FindNextEnabledIndex(filtered, _highlightedIndex, -1);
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

        if (EditModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
        {
            evt.PreventDefault();
        }
    }
}
