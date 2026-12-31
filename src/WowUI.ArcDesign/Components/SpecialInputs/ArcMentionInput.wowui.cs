using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Candidate mention item rendered inside <see cref="ArcMentionInput"/>'s suggestion popup.</summary>
public sealed record ArcMentionSuggestion(
    string Id,
    string Label,
    string? Detail = null,
    bool Disabled = false);

/// <summary>
/// Arc Design <c>@</c> / <c>#</c> mention text input (<c>ArcMentionInput.wowui</c> + <c>ArcMentionInput.wowui.cs</c>)
/// detecting trigger queries at the live caret position with filtered suggestions and keyboard/click selection.
/// </summary>
public partial class ArcMentionInput : IArcFormStatusTarget, IArcFormDisabledTarget
{
    private readonly record struct IndexedSuggestion(string Key, int Index, ArcMentionSuggestion Suggestion);

    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private readonly ArcScopedState<string> _activeQuery = new(string.Empty);
    private readonly ArcScopedState<bool> _triggerActive = new(false);
    private readonly ArcScopedState<int> _highlightedIndex = new(0);
    private readonly ArcPopupPortalHost _popupHost = new("ArcMentionInputPopup")
    {
        MatchAnchorWidth = true,
        MinPopupWidth = 180f,
        EstimatedWidth = 240f,
        EstimatedHeight = 160f,
        AllowAnchorPointerEvents = true,
        RestoreFocusOnClose = false
    };
    private readonly ITextMeasurer _textMeasurer = EstimatedTextMeasurer.Instance;
    private NodeId _wrapperNode = NodeId.None;
    private NodeId _popupNode = NodeId.None;
    private int _triggerStartIndex = -1;
    private int _triggerEndIndex = -1;
    private bool _suppressModelSync;

    /// <summary>Optional external <see cref="PortalOverlayManager"/>; automatically discovers ambient manager when unset.</summary>
    public PortalOverlayManager? OverlayManager
    {
        get => _popupHost.ExplicitManager;
        set => _popupHost.ExplicitManager = value;
    }

    /// <summary>Optional explicit viewport bounds used for anchor flip/shift calculations.</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Active portal overlay entry while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay => _popupHost.ActiveOverlay;

    /// <summary>Underlying text editing model.</summary>
    public TextEditModel EditModel { get; } = new(isMultiline: false);

    /// <summary>Clipboard integration used by editing shortcuts.</summary>
    public IClipboard Clipboard { get; set => field = value ?? ArcTextEditHelper.DefaultSharedClipboard; } = ArcTextEditHelper.DefaultSharedClipboard;

    /// <summary>Inner <see cref="ElementTag.Input"/> node.</summary>
    public NodeId InputNode { get; private set; } = NodeId.None;

    /// <summary>True while the mention input holds focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>Active filter query immediately following <see cref="TriggerChar"/>, or empty when inactive.</summary>
    public string ActiveQuery => _activeQuery.Value;

    /// <summary>Zero-based index of the keyboard-highlighted suggestion.</summary>
    public int HighlightedIndex => _highlightedIndex.Value;

    /// <summary>True while a mention trigger is active and at least one filtered suggestion matches.</summary>
    public bool IsPopupOpen => _triggerActive.Value && !Disabled && !ReadOnly && FilteredSuggestions.Count > 0;

    /// <summary>True when placeholder hint text is currently displayed.</summary>
    public bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            var raw = EditModel.IsComposing ? EditModel.DisplayText : (Value ?? string.Empty);
            return string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
        }
    }

    /// <summary>Filtered suggestions matching <see cref="ActiveQuery"/>.</summary>
    public IReadOnlyList<ArcMentionSuggestion> FilteredSuggestions
    {
        get
        {
            var src = Suggestions;
            if (src is null || src.Count == 0) return [];
            var query = _activeQuery.Value;
            var results = new List<ArcMentionSuggestion>(src.Count);
            for (var i = 0; i < src.Count; i++)
            {
                var item = src[i];
                if (string.IsNullOrEmpty(query)
                    || item.Label.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || item.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrEmpty(item.Detail) && item.Detail.Contains(query, StringComparison.OrdinalIgnoreCase)))
                {
                    results.Add(item);
                }
            }
            return results;
        }
    }

    private IReadOnlyList<IndexedSuggestion> IndexedSuggestions
    {
        get
        {
            var filtered = FilteredSuggestions;
            if (filtered.Count == 0) return [];
            var arr = new IndexedSuggestion[filtered.Count];
            for (var i = 0; i < filtered.Count; i++)
            {
                var item = filtered[i];
                arr[i] = new IndexedSuggestion(string.Create(CultureInfo.InvariantCulture, $"{i}:{item.Id}"), i, item);
            }
            return arr;
        }
    }

    /// <summary>Replaces the active mention query span with <paramref name="suggestion"/> and invokes <see cref="OnMentionSelect"/>.</summary>
    public void SelectSuggestion(ArcMentionSuggestion suggestion)
    {
        ArgumentNullException.ThrowIfNull(suggestion);
        if (Disabled || ReadOnly || suggestion.Disabled) return;

        var current = Value ?? string.Empty;
        var start = _triggerStartIndex >= 0 ? Math.Clamp(_triggerStartIndex, 0, current.Length) : current.Length;
        var end = _triggerEndIndex >= start ? Math.Clamp(_triggerEndIndex, start, current.Length) : current.Length;
        var before = current[..start];
        var after = current[end..];
        var inserted = $"{TriggerChar}{suggestion.Label} ";
        var next = before + inserted + after;
        var nextCaret = before.Length + inserted.Length;

        DismissPopup();
        _suppressModelSync = true;
        try
        {
            EditModel.SetText(next);
            EditModel.SetCaret(nextCaret);
        }
        finally
        {
            _suppressModelSync = false;
        }

        Value = next;
        _editVersion.Value = _editVersion.Peek() + 1;
        OnChange?.Invoke(next);
        OnMentionSelect?.Invoke(suggestion);
    }

    /// <summary>Dismisses the active mention suggestion list.</summary>
    public void DismissPopup()
    {
        _triggerStartIndex = -1;
        _triggerEndIndex = -1;
        _triggerActive.Value = false;
        _activeQuery.Value = string.Empty;
        _highlightedIndex.Value = 0;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _focused.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        _activeQuery.Attach(ref disposables);
        _triggerActive.Attach(ref disposables);
        _highlightedIndex.Attach(ref disposables);
        SyncModelFromValue();
        DetectTrigger(EditModel.Text, EditModel.CaretIndex);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var inputNode = InputNode;
        var scheduler = ReactiveScheduler.Current;

        _popupHost.Attach(
            arena,
            rootNode,
            ref disposables,
            isOpen: () => _triggerActive.Value && FilteredSuggestions.Count > 0,
            getPopupNode: () => _popupNode,
            getAnchorNode: () => !_wrapperNode.IsNone ? _wrapperNode : rootNode,
            getViewportRect: () => ResolveViewportRect(ViewportRect),
            refreshPopup: (a, popup) =>
            {
                var theme = CurrentTheme;
                var global = ResolveArcToken(in theme, ResolveActiveConfigProvider(), out _);
                var token = ArcFieldToken.FromGlobal(in global);
                ApplyExtendedLayoutTree(a, popup, in token);
                StyleResolver.ResolveTree(a, popup);
            },
            onDismissed: DismissPopup,
            isBlocked: () => Disabled || ReadOnly || AmbientDisabled);

        if (!inputNode.IsNone)
        {
            void OnModelTextChanged()
            {
                if (_suppressModelSync) return;
                var next = EditModel.Text;
                Value = next;
                _editVersion.Value = _editVersion.Peek() + 1;
                DetectTrigger(next, EditModel.CaretIndex);
                OnChange?.Invoke(next);
            }

            void OnModelSelectionChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
                DetectTrigger(EditModel.Text, EditModel.CaretIndex);
                if (arena.IsAlive(inputNode))
                {
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, EditModel, IsShowingPlaceholder, ReadOnly, forceActivityBump: true);
                }
            }

            EditModel.TextChanged += OnModelTextChanged;
            EditModel.SelectionChanged += OnModelSelectionChanged;

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                _ = ReadOnly;
                _ = Disabled;
                if (!EditModel.IsComposing) SyncModelFromValue();
                var raw = EditModel.IsComposing ? EditModel.DisplayText : (Value ?? string.Empty);
                var showingPlaceholder = string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
                var display = string.IsNullOrEmpty(raw) ? (Placeholder ?? string.Empty) : raw;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, EditModel, showingPlaceholder, ReadOnly, forceActivityBump: true);
                    SyncInputSemantics(arena, inputNode);
                }
            }, scheduler));

            disposables.Add(new ActionDisposable(() =>
            {
                EditModel.TextChanged -= OnModelTextChanged;
                EditModel.SelectionChanged -= OnModelSelectionChanged;
                TextInputStateTable.TryGetFor(arena)?.Clear(arena, inputNode);
            }));
        }

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcFieldToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        _popupHost.RefreshTheme(arena, (a, popup) =>
        {
            ApplyExtendedLayoutTree(a, popup, in token);
            StyleResolver.ResolveTree(a, popup);
        });
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (!InputNode.IsNone && arena.IsAlive(InputNode))
        {
            SyncInputSemantics(arena, InputNode);
        }
    }

    private void SyncInputSemantics(NodeArena arena, NodeId inputNode)
    {
        SemanticsTree.SetSemantics(
            arena,
            inputNode,
            role: AriaRole ?? SemanticsRole.TextBox,
            name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "Mention input"),
            value: EditModel.Text,
            helpText: AriaHelpText,
            isEnabled: !Disabled,
            isFocusable: !Disabled,
            isFocused: _focused.Peek(),
            isHidden: AriaHidden ? true : null);
    }

    private void SyncModelFromValue()
    {
        EditModel.IsReadOnly = Disabled || ReadOnly;
        var target = Value ?? string.Empty;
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
        DetectTrigger(target, EditModel.CaretIndex);
    }

    private void DetectTrigger(string text, int caretIndex)
    {
        if (Disabled || ReadOnly || string.IsNullOrEmpty(text))
        {
            DismissPopup();
            return;
        }

        var endIdx = Math.Clamp(caretIndex, 0, text.Length);
        var tokenStart = endIdx;
        while (tokenStart > 0 && !char.IsWhiteSpace(text[tokenStart - 1]))
        {
            tokenStart--;
        }

        if (tokenStart >= endIdx || text[tokenStart] != TriggerChar)
        {
            DismissPopup();
            return;
        }

        _triggerStartIndex = tokenStart;
        _triggerEndIndex = endIdx;
        _activeQuery.Value = text.Substring(tokenStart + 1, endIdx - tokenStart - 1);
        _triggerActive.Value = true;
        _highlightedIndex.Value = 0;
    }

    private void HandleFocus()
    {
        if (Disabled) return;
        _focused.Value = true;
        DetectTrigger(EditModel.Text, EditModel.CaretIndex);
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        EditModel.EndComposition();
    }

    private void HandleTextInput(RoutedEvent evt)
    {
        if (Disabled || ReadOnly || string.IsNullOrEmpty(evt.Text)) return;
        SyncModelFromValue();
        if (EditModel.HandleTextInput(evt.Text))
        {
            evt.PreventDefault();
        }
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        SyncModelFromValue();
        var key = (VirtualKey)evt.KeyCode;

        if (IsPopupOpen)
        {
            var filtered = FilteredSuggestions;
            if (key == VirtualKey.Escape)
            {
                DismissPopup();
                evt.PreventDefault();
                return;
            }
            if (key == VirtualKey.Down && filtered.Count > 0)
            {
                _highlightedIndex.Value = FindNextEnabled(filtered, _highlightedIndex.Peek(), +1);
                evt.PreventDefault();
                return;
            }
            if (key == VirtualKey.Up && filtered.Count > 0)
            {
                _highlightedIndex.Value = FindNextEnabled(filtered, _highlightedIndex.Peek(), -1);
                evt.PreventDefault();
                return;
            }
            if ((key == VirtualKey.Enter || key == VirtualKey.Tab) && filtered.Count > 0)
            {
                var idx = Math.Clamp(_highlightedIndex.Peek(), 0, filtered.Count - 1);
                if (!filtered[idx].Disabled)
                {
                    SelectSuggestion(filtered[idx]);
                }
                evt.PreventDefault();
                return;
            }
        }

        if (EditModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
        {
            evt.PreventDefault();
        }
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (Disabled || MountedArena is not { } arena || InputNode.IsNone) return;
        ArcTextEditHelper.MoveCaretFromPointer(arena, InputNode, EditModel, _textMeasurer, evt, IsShowingPlaceholder, ReadOnly);
        DetectTrigger(EditModel.Text, EditModel.CaretIndex);
    }

    private static int FindNextEnabled(IReadOnlyList<ArcMentionSuggestion> items, int current, int step)
    {
        var count = items.Count;
        if (count == 0) return 0;
        var idx = current;
        for (var i = 0; i < count; i++)
        {
            idx = (idx + step + count) % count;
            if (!items[idx].Disabled) return idx;
        }
        return Math.Clamp(current, 0, count - 1);
    }
}
