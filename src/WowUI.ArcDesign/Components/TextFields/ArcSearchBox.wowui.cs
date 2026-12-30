using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Compact Arc Design search box (<c>ArcSearchBox.wowui</c> + <c>ArcSearchBox.wowui.cs</c>)
/// with search icon, clear button, keyboard shortcut hint badge (e.g. <c>Ctrl+K</c>),
/// and <see cref="TextEditModel"/>-backed input.
/// </summary>
public partial class ArcSearchBox : IArcFormDisabledTarget
{
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private IClipboard? _explicitClipboard;
    private ITextMeasurer? _explicitTextMeasurer;
    private bool _suppressModelSync;

    /// <summary>Underlying text editing model.</summary>
    public TextEditModel EditModel { get; } = new(isMultiline: false);

    /// <summary>Clipboard integration used by editing shortcuts (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard
    {
        get => ArcTextEditHelper.ResolveClipboard(MountedArena, _explicitClipboard);
        set => _explicitClipboard = value;
    }

    /// <summary>Text measurer for pointer caret placement (defaults to ambient GPU text measurer when hosted).</summary>
    public ITextMeasurer TextMeasurer
    {
        get => ArcTextEditHelper.ResolveTextMeasurer(MountedArena, _explicitTextMeasurer);
        set => _explicitTextMeasurer = value;
    }

    /// <summary>Inner <see cref="ElementTag.Input"/> node.</summary>
    public NodeId InputNode { get; private set; } = NodeId.None;

    /// <summary>True while the search input holds focus.</summary>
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

    /// <summary>True when the clear button is visible.</summary>
    public bool IsClearVisible => !Disabled && !string.IsNullOrEmpty(Query);

    /// <summary>True when the keyboard shortcut badge is visible.</summary>
    public bool ShowShortcutBadge => !IsFocused && string.IsNullOrEmpty(Query) && !string.IsNullOrEmpty(ShortcutHint);

    private float EffectiveIconSize => ArcTextEditHelper.IconSizeForControl(Size);

    /// <summary>Submits the current <see cref="Query"/> to <see cref="OnSearch"/>.</summary>
    public void SubmitSearch()
    {
        if (Disabled) return;
        OnSearch?.Invoke(Query ?? string.Empty);
    }

    /// <summary>Clears the active query and fires <see cref="OnChange"/> and <see cref="OnSearch"/>.</summary>
    public void Clear()
    {
        if (Disabled) return;
        EditModel.SetText(string.Empty, recordUndo: true);
        OnSearch?.Invoke(string.Empty);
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
        var inputNode = InputNode;
        var scheduler = ReactiveScheduler.Current;

        if (!inputNode.IsNone)
        {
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
                if (arena.IsAlive(inputNode))
                {
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, EditModel, IsShowingPlaceholder, isReadOnly: false, forceActivityBump: true);
                }
            }

            EditModel.TextChanged += OnModelTextChanged;
            EditModel.SelectionChanged += OnModelSelectionOrCompositionChanged;
            EditModel.CompositionChanged += OnModelSelectionOrCompositionChanged;

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                _ = Disabled;
                if (!EditModel.IsComposing) SyncModelFromQuery();
                var raw = EditModel.IsComposing ? EditModel.DisplayText : (Query ?? string.Empty);
                var showingPlaceholder = string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
                var display = string.IsNullOrEmpty(raw) ? (Placeholder ?? string.Empty) : raw;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, EditModel, showingPlaceholder, isReadOnly: false, forceActivityBump: true);
                    SyncInputSemantics(arena, inputNode);
                }
            }, scheduler));

            disposables.Add(new ActionDisposable(() =>
            {
                EditModel.TextChanged -= OnModelTextChanged;
                EditModel.SelectionChanged -= OnModelSelectionOrCompositionChanged;
                EditModel.CompositionChanged -= OnModelSelectionOrCompositionChanged;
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
            name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "Search"),
            value: EditModel.Text,
            helpText: AriaHelpText ?? ShortcutHint,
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
        if (MountedArena is { } arena && !InputNode.IsNone && arena.IsAlive(InputNode))
        {
            ArcTextEditHelper.SyncCaretState(arena, InputNode, EditModel, IsShowingPlaceholder, isReadOnly: false, forceActivityBump: true);
            SyncInputSemantics(arena, InputNode);
        }
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        EditModel.EndComposition();
        if (MountedArena is { } arena && !InputNode.IsNone && arena.IsAlive(InputNode))
        {
            SyncInputSemantics(arena, InputNode);
        }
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
        if (key == VirtualKey.Escape && !string.IsNullOrEmpty(Query))
        {
            evt.PreventDefault();
            Clear();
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

    private void HandleClearClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        Clear();
        ArcTextEditHelper.RefocusInput(MountedArena, InputNode);
    }
}
