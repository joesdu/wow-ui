using WowUI.Controls;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Candidate mention entry for <see cref="AntMentions"/>.</summary>
public sealed record AntMentionOption(string Value, string? Label = null, bool Disabled = false)
{
    public string DisplayLabel => Label ?? Value;
}

/// <summary>
/// Ant Design v5 Mentions (<c>AntMentions.wowui</c> + <c>AntMentions.wowui.cs</c>)
/// detecting active trigger prefixes (default <c>@</c>, customizable e.g. <c>["@", "#"]</c>),
/// filtering candidates into an anchored overlay, and inserting selected mentions cleanly.
/// </summary>
public partial class AntMentions
{
    private readonly ScopedState<string> _uncontrolledText = new(string.Empty);
    private readonly ScopedState<bool> _focused = new(false);
    private NodeId _anchorNode = NodeId.None;
    private NodeId _inputNode = NodeId.None;
    private PortalOverlayManager? _overlayManager;
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private OverlayEntry? _openEntry;
    private string _activePrefix = string.Empty;
    private int _triggerStartIndex = -1;
    private string _searchQuery = string.Empty;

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
    public bool IsShowingPlaceholder => string.IsNullOrEmpty(TextValue) && !string.IsNullOrEmpty(Placeholder);

    /// <summary>True while the mention suggestion overlay is open.</summary>
    public bool IsPopupOpen => _openEntry is not null;

    /// <summary>Effective text value.</summary>
    public string TextValue
    {
        get => Value ?? _uncontrolledText.Value;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(TextValue, next, StringComparison.Ordinal)) return;
            if (Value is null) _uncontrolledText.Value = next;
            OnChange?.Invoke(next);
            DetectMentionTrigger(next);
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
        var before = _triggerStartIndex <= current.Length ? current[.._triggerStartIndex] : current;
        var inserted = $"{_activePrefix}{option.Value}{Split}";
        var next = before + inserted;

        var usedPrefix = _activePrefix;
        ClosePopup();
        if (Value is null) _uncontrolledText.Value = next;
        OnChange?.Invoke(next);
        OnSelect?.Invoke(option, usedPrefix);
    }

    public void ClosePopup()
    {
        _triggerStartIndex = -1;
        _activePrefix = string.Empty;
        _searchQuery = string.Empty;
        if (_openEntry is not null && _activeOverlays is not null)
        {
            var e = _openEntry;
            _openEntry = null;
            _activeOverlays.Close(e, OverlayDismissReason.Programmatic);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledText.Value = DefaultValue ?? string.Empty;
        _uncontrolledText.Attach(ref disposables);
        _focused.Attach(ref disposables);
    }

    private void HandleFocus()
    {
        if (Disabled) return;
        _focused.Value = true;
        if (MountedArena is { } arena && !_inputNode.IsNone && arena.IsAlive(_inputNode))
        {
            TextInputStateTable.For(arena).SetPlaceholderState(arena, _inputNode, IsShowingPlaceholder, ReadOnly, bumpActivity: true);
        }
    }

    private void HandleBlur()
    {
        _focused.Value = false;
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
            disposables.Add(new WowUI.Reactive.ReactiveEffect(() =>
            {
                var showingPlaceholder = IsShowingPlaceholder;
                var display = string.IsNullOrEmpty(TextValue) ? (Placeholder ?? string.Empty) : TextValue;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    TextInputStateTable.For(arena).SetPlaceholderState(arena, inputNode, showingPlaceholder, ReadOnly, bumpActivity: true);
                }
            }, scheduler));

            void HandleTextInput(RoutedEvent evt)
            {
                if (Disabled || ReadOnly || string.IsNullOrEmpty(evt.Text)) return;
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

    private void DetectMentionTrigger(string text)
    {
        if (Disabled || ReadOnly || string.IsNullOrEmpty(text))
        {
            ClosePopup();
            return;
        }

        var lastSplit = string.IsNullOrEmpty(Split) ? -1 : text.LastIndexOf(Split, StringComparison.Ordinal);
        var tokenStart = lastSplit >= 0 ? lastSplit + Split.Length : 0;
        var token = text[tokenStart..];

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
        _activePrefix = matchedPrefix;
        _searchQuery = token[matchedPrefix.Length..];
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
                    arena.SetTabIndex(btn, -1);
                    arena.AppendChild(box, btn);
                    _ = c.CreateText(btn, opt.DisplayLabel, "ant-mentions-opt-label");
                    void HandleClick(RoutedEvent _) => SelectOption(opt);
                    arena.AddEventListener(btn, EventKind.Click, HandleClick);
                    d.Add(new ActionDisposable(() => { if (arena.IsAlive(btn)) arena.RemoveEventListener(btn, EventKind.Click, HandleClick); }));
                }
                StyleResolver.ResolveTree(arena, box);
            },
            onClosed: (_, _) =>
            {
                _openEntry = null;
                _triggerStartIndex = -1;
                _activePrefix = string.Empty;
                _searchQuery = string.Empty;
            });
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Escape)
        {
            ClosePopup();
        }
        else if (key == VirtualKey.Backspace && !Disabled && !ReadOnly)
        {
            var cur = TextValue;
            if (cur.Length > 0) TextValue = cur[..^1];
            evt.PreventDefault();
        }
    }
}
