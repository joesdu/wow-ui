using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Candidate mention entry for <see cref="AntMentions"/>.</summary>
public sealed record AntMentionOption(string Value, string? Label = null, bool Disabled = false)
{
    public string DisplayLabel => Label ?? Value;
}

/// <summary>
/// Ant Design v5 Mentions (<c>AntMentions.wowui</c> + <c>AntMentions.wowui.cs</c>)
/// backed by <see cref="TextEditModel"/>, <see cref="IClipboard"/>, and <see cref="IImeBridge"/>,
/// detecting active trigger prefixes across spaces and newlines with full keyboard navigation.
/// </summary>
public partial class AntMentions : IAntFormStatusTarget
{
    private readonly TextEditModel _editModel = new(isMultiline: true);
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
    private string _activePrefix = string.Empty;
    private int _triggerStartIndex = -1;
    private int _triggerEndIndex = -1;
    private string _searchQuery = string.Empty;
    private int _highlightedIndex;
    private bool _suppressModelSync;

    /// <summary>Underlying grapheme-safe multiline text editing state machine.</summary>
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

    /// <summary>Trigger prefix strings (defaults to <c>["@"]</c>).</summary>
    public IReadOnlyList<string> Prefixes { get; set; } = ["@"];

    /// <summary>Candidate mention options.</summary>
    public IReadOnlyList<AntMentionOption> Options { get; set; } = Array.Empty<AntMentionOption>();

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
                ClosePopup();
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

    /// <summary>Active detected prefix while mention popup is triggered.</summary>
    public string ActivePrefix => _activePrefix;

    /// <summary>Current search query typed immediately after <see cref="ActivePrefix"/>.</summary>
    public string SearchQuery => _searchQuery;

    /// <summary>Inner <see cref="ElementTag.Input"/> node receiving keyboard, focus, and text events.</summary>
    public NodeId InputNode => _inputNode;

    /// <summary>True while the inner mentions input holds focus.</summary>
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

    /// <summary>True while the mention suggestion overlay is open.</summary>
    public bool IsPopupOpen => _openEntry is not null;

    /// <summary>Effective text value.</summary>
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
            DetectMentionTrigger(next, next.Length);
        }
    }

    /// <summary>Filtered mention options matching <see cref="SearchQuery"/>.</summary>
    public IReadOnlyList<AntMentionOption> FilteredOptions
    {
        get
        {
            var res = new List<AntMentionOption>(Options.Count);
            for (var i = 0; i < Options.Count; i++)
            {
                var opt = Options[i];
                if (string.IsNullOrEmpty(_searchQuery) ||
                    opt.Value.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase) ||
                    opt.DisplayLabel.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase))
                {
                    res.Add(opt);
                }
            }
            return res;
        }
    }

    /// <summary>Replaces the active trigger token with <c>{prefix}{option.Value}{Split}</c> and closes the overlay.</summary>
    public void SelectOption(AntMentionOption option)
    {
        if (Disabled || ReadOnly || option.Disabled || _triggerStartIndex < 0) return;
        var current = TextValue;
        var start = Math.Clamp(_triggerStartIndex, 0, current.Length);
        var end = _triggerEndIndex >= start ? Math.Clamp(_triggerEndIndex, start, current.Length) : current.Length;
        var before = current[..start];
        var after = current[end..];
        var inserted = $"{_activePrefix}{option.Value}{Split}";
        var next = before + inserted + after;
        var nextCaret = before.Length + inserted.Length;

        var usedPrefix = _activePrefix;
        ClosePopup();
        if (Value is null) _uncontrolledText.Value = next;
        _suppressModelSync = true;
        try
        {
            _editModel.SetText(next);
            _editModel.SetCaret(nextCaret);
        }
        finally
        {
            _suppressModelSync = false;
        }
        _editVersion.Value = _editVersion.Peek() + 1;
        OnChange?.Invoke(next);
        OnSelect?.Invoke(option, usedPrefix);
    }

    public void ClosePopup()
    {
        _triggerStartIndex = -1;
        _triggerEndIndex = -1;
        _activePrefix = string.Empty;
        _searchQuery = string.Empty;
        _highlightedIndex = 0;
        if (_openEntry is not null && _activeOverlays is not null)
        {
            var e = _openEntry;
            _openEntry = null;
            _activeOverlays.Close(e, OverlayDismissReason.Programmatic);
        }
    }

    private void SyncModelFromCurrent()
    {
        _editModel.IsReadOnly = Disabled || ReadOnly;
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

    private void HandleFocus()
    {
        if (Disabled) return;
        SyncModelFromCurrent();
        _focused.Value = true;
        if (MountedArena is { } arena && !_inputNode.IsNone && arena.IsAlive(_inputNode))
        {
            AntInputEditHelper.SyncCaretState(arena, _inputNode, _editModel, IsShowingPlaceholder, ReadOnly, forceActivityBump: true);
            AttachEffectiveImeBridge();
            (_attachedImeBridge ?? ImeBridge)?.BeginTextInput(AntInputEditHelper.ComputeViewportCaretRect(arena, _inputNode, _editModel, TextMeasurer));
        }
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        _editModel.EndComposition();
        (_attachedImeBridge ?? ImeBridge)?.EndTextInput();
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
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "ant-mentions-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            _activeOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
        }

        disposables.Add(new ActionDisposable(() =>
        {
            ClosePopup();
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
                DetectMentionTrigger(next, _editModel.CaretIndex);
            }

            void OnModelSelectionOrCompositionChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
                if (arena.IsAlive(inputNode))
                {
                    AntInputEditHelper.SyncCaretState(arena, inputNode, _editModel, IsShowingPlaceholder, ReadOnly, forceActivityBump: true);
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
                    AntInputEditHelper.SyncCaretState(arena, inputNode, _editModel, showingPlaceholder, ReadOnly, forceActivityBump: true);
                    SemanticsTree.SetSemantics(
                        arena,
                        inputNode,
                        role: AriaRole ?? SemanticsRole.TextBox,
                        name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "Mentions"),
                        value: _editModel.Text,
                        helpText: AriaHelpText,
                        isEnabled: !Disabled,
                        isFocusable: !Disabled,
                        isHidden: AriaHidden ? true : null);
                }
            }, scheduler));

            void HandleTextInput(RoutedEvent evt)
            {
                if (Disabled || ReadOnly || string.IsNullOrEmpty(evt.Text)) return;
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

    private void DetectMentionTrigger(string text, int caretIndex)
    {
        if (Disabled || ReadOnly || string.IsNullOrEmpty(text))
        {
            ClosePopup();
            return;
        }

        var endIdx = Math.Clamp(caretIndex, 0, text.Length);
        var beforeCaret = text[..endIdx];

        var tokenStart = 0;
        if (!string.IsNullOrEmpty(Split))
        {
            var lastSplit = beforeCaret.LastIndexOf(Split, StringComparison.Ordinal);
            if (lastSplit >= 0)
            {
                tokenStart = Math.Max(tokenStart, lastSplit + Split.Length);
            }
        }
        var lastNewline = beforeCaret.LastIndexOfAny(['\n', '\r']);
        if (lastNewline >= 0)
        {
            tokenStart = Math.Max(tokenStart, lastNewline + 1);
        }

        var token = beforeCaret[tokenStart..];

        string? matchedPrefix = null;
        for (var i = 0; i < Prefixes.Count; i++)
        {
            var p = Prefixes[i];
            if (!string.IsNullOrEmpty(p) && token.StartsWith(p, StringComparison.Ordinal))
            {
                matchedPrefix = p;
                break;
            }
        }

        if (matchedPrefix is null)
        {
            ClosePopup();
            return;
        }

        _triggerStartIndex = tokenStart;
        _triggerEndIndex = endIdx;
        _activePrefix = matchedPrefix;
        _searchQuery = token[matchedPrefix.Length..];
        _highlightedIndex = 0;
        OnSearch?.Invoke(_searchQuery, matchedPrefix);
        OpenPopup();
    }

    private void OpenPopup()
    {
        var filtered = FilteredOptions;
        if (filtered.Count == 0)
        {
            if (_openEntry is not null && _activeOverlays is not null)
            {
                var e = _openEntry;
                _openEntry = null;
                _activeOverlays.Close(e, OverlayDismissReason.Programmatic);
            }
            return;
        }

        if (_openEntry is not null && _activeOverlays is not null)
        {
            var old = _openEntry;
            _openEntry = null;
            _activeOverlays.Close(old, OverlayDismissReason.Programmatic);
        }

        if (MountedArena is not { } arena || _activeOverlays is null || _anchorNode.IsNone) return;

        _highlightedIndex = Math.Clamp(_highlightedIndex, 0, filtered.Count - 1);
        var clsDrop = CssAtomRegistry.Intern("ant-mentions-dropdown");
        var clsOpt = CssAtomRegistry.Intern("ant-mentions-option");

        _openEntry = _activeOverlays.OpenAnchored(
            kind: OverlayKind.Dropdown,
            anchorNode: _anchorNode,
            viewportRect: ResolveViewportRect(ViewportRect),
            popupWidth: 200f,
            popupHeight: MathF.Min(220f, filtered.Count * 34f + 8f),
            placement: OverlayPlacement.BottomLeft,
            offset: 4f,
            renderContent: (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
            {
                var box = c.CreateElement(ElementTag.Div, "ant-mentions-dropdown");
                StyleResolver.SetNodeScope(arena, box, StyleKey.ScopeId);
                arena.ToggleClass(box, clsDrop, true);
                c.AttachChild(host, box, before);

                for (var i = 0; i < filtered.Count; i++)
                {
                    var opt = filtered[i];
                    var btn = c.CreateElement(ElementTag.Button, "ant-mentions-option");
                    StyleResolver.SetNodeScope(arena, btn, StyleKey.ScopeId);
                    arena.ToggleClass(btn, clsOpt, true);
                    arena.SetStateFlag(btn, ElementStateFlags.Disabled, opt.Disabled);
                    arena.SetStateFlag(btn, ElementStateFlags.Hover, i == _highlightedIndex && !opt.Disabled);
                    arena.SetTabIndex(btn, -1);
                    arena.AppendChild(box, btn);
                    _ = c.CreateText(btn, opt.DisplayLabel, "ant-mentions-opt-label");
                    void HandleClick(RoutedEvent _)
                    {
                        if (!opt.Disabled) SelectOption(opt);
                    }
                    arena.AddEventListener(btn, EventKind.Click, HandleClick);
                    d.Add(new ActionDisposable(() => { if (arena.IsAlive(btn)) arena.RemoveEventListener(btn, EventKind.Click, HandleClick); }));
                }
                StyleResolver.ResolveTree(arena, box);
            },
            onClosed: (entry, _) =>
            {
                if (!ReferenceEquals(_openEntry, entry)) return;
                _openEntry = null;
                _triggerStartIndex = -1;
                _triggerEndIndex = -1;
                _activePrefix = string.Empty;
                _searchQuery = string.Empty;
            });
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        SyncModelFromCurrent();
        var key = (VirtualKey)evt.KeyCode;

        if (IsPopupOpen)
        {
            var filtered = FilteredOptions;
            if (key == VirtualKey.Escape)
            {
                ClosePopup();
                evt.PreventDefault();
                return;
            }
            if (key == VirtualKey.Down && filtered.Count > 0)
            {
                _highlightedIndex = FindNextEnabledOption(filtered, _highlightedIndex, +1);
                OpenPopup();
                evt.PreventDefault();
                return;
            }
            if (key == VirtualKey.Up && filtered.Count > 0)
            {
                _highlightedIndex = FindNextEnabledOption(filtered, _highlightedIndex, -1);
                OpenPopup();
                evt.PreventDefault();
                return;
            }
            if (key == VirtualKey.Enter && filtered.Count > 0)
            {
                var idx = Math.Clamp(_highlightedIndex, 0, filtered.Count - 1);
                if (!filtered[idx].Disabled)
                {
                    SelectOption(filtered[idx]);
                }
                evt.PreventDefault();
                return;
            }
        }
        else if (key == VirtualKey.Escape)
        {
            ClosePopup();
            return;
        }

        if (_editModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
        {
            evt.PreventDefault();
        }
    }

    private static int FindNextEnabledOption(IReadOnlyList<AntMentionOption> filtered, int current, int step)
    {
        var count = filtered.Count;
        if (count == 0) return 0;
        var candidate = current;
        for (var i = 0; i < count; i++)
        {
            candidate = (candidate + step + count) % count;
            if (!filtered[candidate].Disabled) return candidate;
        }
        return Math.Clamp(current, 0, count - 1);
    }
}
