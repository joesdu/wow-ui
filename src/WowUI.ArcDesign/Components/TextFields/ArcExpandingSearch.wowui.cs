using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design expanding search trigger (<c>ArcExpandingSearch.wowui</c> + <c>ArcExpandingSearch.wowui.cs</c>)
/// transitioning from a compact icon button into a full text search input on click.
/// </summary>
public partial class ArcExpandingSearch : IArcFormDisabledTarget
{
    private readonly TextEditModel _editModel = new(isMultiline: false);
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private readonly ITextMeasurer _textMeasurer = EstimatedTextMeasurer.Instance;
    private IClipboard _clipboard = ArcTextEditHelper.DefaultSharedClipboard;
    private NodeId _inputNode = NodeId.None;
    private bool _suppressModelSync;

    /// <summary>Underlying text editing model.</summary>
    public TextEditModel EditModel => _editModel;

    /// <summary>Clipboard integration used for Copy/Cut/Paste shortcuts.</summary>
    public IClipboard Clipboard
    {
        get => _clipboard;
        set => _clipboard = value ?? ArcTextEditHelper.DefaultSharedClipboard;
    }

    /// <summary>Inner <see cref="ElementTag.Input"/> node when expanded, or <see cref="NodeId.None"/>.</summary>
    public NodeId InputNode => _inputNode;

    /// <summary>True while the expanded input holds focus.</summary>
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

    /// <summary>Effective text rendered inside the expanded input.</summary>
    public string DisplayText
    {
        get
        {
            _ = _editVersion.Value;
            var raw = _editModel.IsComposing ? _editModel.DisplayText : (Query ?? string.Empty);
            return string.IsNullOrEmpty(raw) ? (Placeholder ?? string.Empty) : raw;
        }
    }

    private float EffectiveIconSize => ArcTextEditHelper.IconSizeForControl(Size);

    private float EffectiveWidth
    {
        get
        {
            if (Expanded)
            {
                return MathF.Max(120f, ExpandedWidth);
            }
            return CurrentArcToken.ResolveControlHeight(Size);
        }
    }

    /// <summary>Expands the search trigger into an active search field.</summary>
    public void Expand()
    {
        if (Disabled || Expanded) return;
        Expanded = true;
        OnExpandedChange?.Invoke(true);
    }

    /// <summary>Collapses the search field back to its compact icon trigger.</summary>
    public void Collapse()
    {
        if (!Expanded) return;
        _focused.Value = false;
        Expanded = false;
        OnExpandedChange?.Invoke(false);
    }

    /// <summary>Toggles between collapsed trigger and expanded input.</summary>
    public void Toggle()
    {
        if (Expanded) Collapse();
        else Expand();
    }

    /// <summary>Submits the active query to <see cref="OnSearch"/>.</summary>
    public void SubmitSearch()
    {
        if (Disabled) return;
        OnSearch?.Invoke(Query ?? string.Empty);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _focused.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        SyncModelFromQuery();
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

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
            if (!_inputNode.IsNone && arena.IsAlive(_inputNode))
            {
                ArcTextEditHelper.SyncCaretState(arena, _inputNode, _editModel, IsShowingPlaceholder, isReadOnly: false, forceActivityBump: true);
            }
        }

        _editModel.TextChanged += OnModelTextChanged;
        _editModel.SelectionChanged += OnModelSelectionOrCompositionChanged;
        _editModel.CompositionChanged += OnModelSelectionOrCompositionChanged;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Expanded;
            _ = _editVersion.Value;
            _ = Disabled;
            if (!_editModel.IsComposing) SyncModelFromQuery();
            var node = _inputNode;
            if (!node.IsNone && arena.IsAlive(node))
            {
                ArcTextEditHelper.SyncCaretState(arena, node, _editModel, IsShowingPlaceholder, isReadOnly: false, forceActivityBump: true);
                SyncInputSemantics(arena, node);
            }
            else if (arena.IsAlive(rootNode))
            {
                ApplyRootSemantics(
                    arena,
                    rootNode,
                    role: SemanticsRole.Button,
                    name: AriaLabel ?? "Open search",
                    isEnabled: !Disabled,
                    isFocusable: !Disabled);
            }
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            _editModel.TextChanged -= OnModelTextChanged;
            _editModel.SelectionChanged -= OnModelSelectionOrCompositionChanged;
            _editModel.CompositionChanged -= OnModelSelectionOrCompositionChanged;
            if (!_inputNode.IsNone)
            {
                TextInputStateTable.TryGetFor(arena)?.Clear(arena, _inputNode);
            }
        }));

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
        else
        {
            ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Button, name: "Open search", isEnabled: !Disabled);
        }
    }

    private void SyncInputSemantics(NodeArena arena, NodeId inputNode)
    {
        SemanticsTree.SetSemantics(
            arena,
            inputNode,
            role: AriaRole ?? SemanticsRole.TextBox,
            name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "Search"),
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
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        _editModel.EndComposition();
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
        if (key == VirtualKey.Escape)
        {
            evt.PreventDefault();
            if (!string.IsNullOrEmpty(Query))
            {
                _editModel.SetText(string.Empty, recordUndo: true);
            }
            else
            {
                Collapse();
            }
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

    private void HandleCloseClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        if (!string.IsNullOrEmpty(Query))
        {
            _editModel.SetText(string.Empty, recordUndo: true);
        }
        Collapse();
    }
}
