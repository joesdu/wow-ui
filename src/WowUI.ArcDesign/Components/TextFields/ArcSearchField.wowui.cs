using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Full Arc Design search field (<c>ArcSearchField.wowui</c> + <c>ArcSearchField.wowui.cs</c>)
/// featuring an optional scope selector label, spinning loading state, clear action, and submit button.
/// </summary>
public partial class ArcSearchField : IArcFormDisabledTarget
{
    private readonly TextEditModel _editModel = new(isMultiline: false);
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private readonly ArcScopedState<int> _scopeIndex = new(0);
    private IClipboard _clipboard = ArcTextEditHelper.DefaultSharedClipboard;
    private readonly ITextMeasurer _textMeasurer = EstimatedTextMeasurer.Instance;
    private NodeId _inputNode = NodeId.None;
    private bool _suppressModelSync;

    /// <summary>Underlying text editing model.</summary>
    public TextEditModel EditModel => _editModel;

    /// <summary>Clipboard integration used by editing shortcuts.</summary>
    public IClipboard Clipboard
    {
        get => _clipboard;
        set => _clipboard = value ?? ArcTextEditHelper.DefaultSharedClipboard;
    }

    /// <summary>Inner <see cref="ElementTag.Input"/> node.</summary>
    public NodeId InputNode => _inputNode;

    /// <summary>True while the search field holds keyboard focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>True when placeholder hint text is currently displayed.</summary>
    public bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            var raw = _editModel.IsComposing ? _editModel.DisplayText : (Query ?? string.Empty);
            return string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
        }
    }

    /// <summary>True when a scope label or list of scopes is configured.</summary>
    public bool HasScope => !string.IsNullOrEmpty(ScopeLabel) || (Scopes is not null && Scopes.Count > 0);

    /// <summary>True when multiple scopes are available to cycle through.</summary>
    public bool HasMultipleScopes => Scopes is not null && Scopes.Count > 1;

    /// <summary>Currently active scope label.</summary>
    public string ActiveScopeLabel
    {
        get
        {
            if (Scopes is { Count: > 0 } scopes)
            {
                var idx = Math.Clamp(_scopeIndex.Value, 0, scopes.Count - 1);
                return scopes[idx];
            }
            return ScopeLabel ?? string.Empty;
        }
    }

    /// <summary>True when the clear button is currently visible.</summary>
    public bool IsClearVisible => AllowClear && !Disabled && !string.IsNullOrEmpty(Query);

    private float EffectiveIconSize => ArcTextEditHelper.IconSizeForControl(Size);

    /// <summary>Submits the active search query when enabled and not loading.</summary>
    public void SubmitSearch()
    {
        if (Disabled || Loading) return;
        OnSearch?.Invoke(Query ?? string.Empty);
    }

    /// <summary>Clears the active query and fires <see cref="OnClear"/> and <see cref="OnChange"/>.</summary>
    public void Clear()
    {
        if (Disabled || Loading) return;
        _editModel.SetText(string.Empty, recordUndo: true);
        OnClear?.Invoke();
    }

    /// <summary>Advances to the next scope in <see cref="Scopes"/> and fires <see cref="OnScopeChange"/>.</summary>
    public void CycleScope()
    {
        if (Disabled || Scopes is not { Count: > 1 } scopes) return;
        var next = (_scopeIndex.Peek() + 1) % scopes.Count;
        _scopeIndex.Value = next;
        ScopeLabel = scopes[next];
        OnScopeChange?.Invoke(scopes[next]);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _focused.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        _scopeIndex.Attach(ref disposables);
        SyncModelFromQuery();
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var inputNode = _inputNode;
        var scheduler = ReactiveScheduler.Current;

        if (!inputNode.IsNone)
        {
            void OnModelTextChanged()
            {
                if (_suppressModelSync) return;
                var next = _editModel.Text;
                Query = next;
                _editVersion.Value = _editVersion.Peek() + 1;
                OnChange?.Invoke(next);
            }

            void OnModelSelectionOrCompositionChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
                if (arena.IsAlive(inputNode))
                {
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, _editModel, IsShowingPlaceholder, isReadOnly: false, forceActivityBump: true);
                }
            }

            _editModel.TextChanged += OnModelTextChanged;
            _editModel.SelectionChanged += OnModelSelectionOrCompositionChanged;
            _editModel.CompositionChanged += OnModelSelectionOrCompositionChanged;

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                _ = Disabled;
                if (!_editModel.IsComposing) SyncModelFromQuery();
                var raw = _editModel.IsComposing ? _editModel.DisplayText : (Query ?? string.Empty);
                var showingPlaceholder = string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
                var display = string.IsNullOrEmpty(raw) ? (Placeholder ?? string.Empty) : raw;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, _editModel, showingPlaceholder, isReadOnly: false, forceActivityBump: true);
                    SyncInputSemantics(arena, inputNode);
                }
            }, scheduler));

            disposables.Add(new ActionDisposable(() =>
            {
                _editModel.TextChanged -= OnModelTextChanged;
                _editModel.SelectionChanged -= OnModelSelectionOrCompositionChanged;
                _editModel.CompositionChanged -= OnModelSelectionOrCompositionChanged;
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
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (!_inputNode.IsNone && arena.IsAlive(_inputNode))
        {
            SyncInputSemantics(arena, _inputNode);
        }
    }

    private void SyncInputSemantics(NodeArena arena, NodeId inputNode)
    {
        SemanticsTree.SetSemantics(
            arena,
            inputNode,
            role: AriaRole ?? SemanticsRole.TextBox,
            name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "Search field"),
            value: _editModel.Text,
            helpText: AriaHelpText,
            isEnabled: !Disabled,
            isFocusable: !Disabled,
            isFocused: _focused.Peek(),
            isHidden: AriaHidden ? true : null);
    }

    private void SyncModelFromQuery()
    {
        _editModel.IsReadOnly = Disabled;
        var target = Query ?? string.Empty;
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

    private void HandleFocus()
    {
        if (Disabled) return;
        SyncModelFromQuery();
        _focused.Value = true;
        if (MountedArena is { } arena && !_inputNode.IsNone && arena.IsAlive(_inputNode))
        {
            ArcTextEditHelper.SyncCaretState(arena, _inputNode, _editModel, IsShowingPlaceholder, isReadOnly: false, forceActivityBump: true);
            SyncInputSemantics(arena, _inputNode);
        }
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        _editModel.EndComposition();
        if (MountedArena is { } arena && !_inputNode.IsNone && arena.IsAlive(_inputNode))
        {
            SyncInputSemantics(arena, _inputNode);
        }
    }

    private void HandleTextInput(RoutedEvent evt)
    {
        if (Disabled || string.IsNullOrEmpty(evt.Text)) return;
        SyncModelFromQuery();
        if (_editModel.HandleTextInput(evt.Text))
        {
            evt.PreventDefault();
        }
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        SyncModelFromQuery();
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter && (evt.Modifiers & (KeyModifiers.Control | KeyModifiers.Alt)) == 0)
        {
            evt.PreventDefault();
            SubmitSearch();
            return;
        }
        if (key == VirtualKey.Escape && !string.IsNullOrEmpty(Query))
        {
            evt.PreventDefault();
            Clear();
            return;
        }

        if (_editModel.HandleKeyDown(key, evt.Modifiers, _clipboard))
        {
            evt.PreventDefault();
        }
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (Disabled || MountedArena is not { } arena || _inputNode.IsNone) return;
        ArcTextEditHelper.MoveCaretFromPointer(arena, _inputNode, _editModel, _textMeasurer, evt, IsShowingPlaceholder, isReadOnly: false);
    }

    private void HandleClearClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        Clear();
    }

    private void HandleSubmitClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        SubmitSearch();
    }
}
