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
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private IClipboard? _explicitClipboard;
    private ITextMeasurer? _explicitTextMeasurer;
    private bool _suppressModelSync;

    /// <summary>Underlying text editing model.</summary>
    public TextEditModel EditModel { get; } = new(isMultiline: false);

    /// <summary>Clipboard integration used for Copy/Cut/Paste shortcuts (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard
    {
        get => ArcTextEditHelper.ResolveClipboard(MountedArena, _explicitClipboard);
        set => _explicitClipboard = value;
    }

    /// <summary>Text measurer used for pointer caret placement (defaults to ambient GPU text measurer when hosted).</summary>
    public ITextMeasurer TextMeasurer
    {
        get => ArcTextEditHelper.ResolveTextMeasurer(MountedArena, _explicitTextMeasurer);
        set => _explicitTextMeasurer = value;
    }

    /// <summary>Inner <see cref="ElementTag.Input"/> node when expanded, or <see cref="NodeId.None"/>.</summary>
    public NodeId InputNode { get; private set; } = NodeId.None;

    /// <summary>True while the expanded input holds focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>True when placeholder hint text is currently displayed.</summary>
    public bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            var raw = EditModel.IsComposing ? EditModel.DisplayText : (Query ?? string.Empty);
            return string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
        }
    }

    /// <summary>Effective text rendered inside the expanded input.</summary>
    public string DisplayText
    {
        get
        {
            _ = _editVersion.Value;
            var raw = EditModel.IsComposing ? EditModel.DisplayText : (Query ?? string.Empty);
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
            var next = EditModel.Text;
            Query = next;
            _editVersion.Value = _editVersion.Peek() + 1;
            OnChange?.Invoke(next);
        }

        void OnModelSelectionOrCompositionChanged()
        {
            _editVersion.Value = _editVersion.Peek() + 1;
            if (!InputNode.IsNone && arena.IsAlive(InputNode))
            {
                ArcTextEditHelper.SyncCaretState(arena, InputNode, EditModel, IsShowingPlaceholder, isReadOnly: false, forceActivityBump: true);
            }
        }

        EditModel.TextChanged += OnModelTextChanged;
        EditModel.SelectionChanged += OnModelSelectionOrCompositionChanged;
        EditModel.CompositionChanged += OnModelSelectionOrCompositionChanged;

        var wasExpanded = Expanded;
        disposables.Add(new ReactiveEffect(() =>
        {
            var isExpanded = Expanded;
            _ = _editVersion.Value;
            _ = Disabled;
            if (!EditModel.IsComposing) SyncModelFromQuery();
            var node = InputNode;
            if (!node.IsNone && arena.IsAlive(node))
            {
                ArcTextEditHelper.SyncCaretState(arena, node, EditModel, IsShowingPlaceholder, isReadOnly: false, forceActivityBump: true);
                SyncInputSemantics(arena, node);
                if (isExpanded && !wasExpanded)
                {
                    ArcTextEditHelper.RefocusInput(arena, node);
                }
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
            wasExpanded = isExpanded;
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            EditModel.TextChanged -= OnModelTextChanged;
            EditModel.SelectionChanged -= OnModelSelectionOrCompositionChanged;
            EditModel.CompositionChanged -= OnModelSelectionOrCompositionChanged;
            if (!InputNode.IsNone)
            {
                TextInputStateTable.TryGetFor(arena)?.Clear(arena, InputNode);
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
        if (!InputNode.IsNone && arena.IsAlive(InputNode))
        {
            SyncInputSemantics(arena, InputNode);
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
            value: EditModel.Text,
            helpText: AriaHelpText,
            isEnabled: !Disabled,
            isFocusable: !Disabled,
            isFocused: _focused.Peek(),
            isHidden: AriaHidden ? true : null);
    }

    private void SyncModelFromQuery()
    {
        EditModel.IsReadOnly = Disabled;
        var target = Query ?? string.Empty;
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

    private void HandleFocus()
    {
        if (Disabled) return;
        SyncModelFromQuery();
        _focused.Value = true;
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        EditModel.EndComposition();
    }

    private void HandleTextInput(RoutedEvent evt)
    {
        if (Disabled || string.IsNullOrEmpty(evt.Text)) return;
        SyncModelFromQuery();
        if (EditModel.HandleTextInput(evt.Text))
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
                EditModel.SetText(string.Empty, recordUndo: true);
            }
            else
            {
                Collapse();
            }
            return;
        }

        if (EditModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
        {
            evt.PreventDefault();
        }
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (Disabled || MountedArena is not { } arena || InputNode.IsNone) return;
        ArcTextEditHelper.MoveCaretFromPointer(arena, InputNode, EditModel, TextMeasurer, evt, IsShowingPlaceholder, isReadOnly: false);
    }

    private void HandleCloseClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        if (!string.IsNullOrEmpty(Query))
        {
            EditModel.SetText(string.Empty, recordUndo: true);
        }
        Collapse();
    }
}
