using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design click-to-edit inline text field (<c>ArcInlineEdit.wowui</c> + <c>ArcInlineEdit.wowui.cs</c>)
/// with confirm/cancel action buttons and Enter/Escape keyboard commit/cancel handling.
/// </summary>
public partial class ArcInlineEdit : IArcFormDisabledTarget
{
    private readonly ArcScopedState<string> _draft = new(string.Empty);
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private IClipboard? _explicitClipboard;
    private ITextMeasurer? _explicitTextMeasurer;
    private bool _suppressModelSync;

    /// <summary>Underlying text editing model active during inline editing.</summary>
    public TextEditModel EditModel { get; } = new(isMultiline: false);

    /// <summary>Clipboard integration used by editing shortcuts (defaults to ambient OS clipboard when hosted).</summary>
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

    /// <summary>Current uncommitted draft text while <see cref="Editing"/> is true.</summary>
    public string DraftValue
    {
        get => _draft.Value;
        set
        {
            var next = value ?? string.Empty;
            _draft.Value = next;
            SyncModelFromDraft(next);
        }
    }

    /// <summary>Inner <see cref="ElementTag.Input"/> node while editing, or <see cref="NodeId.None"/>.</summary>
    public NodeId InputNode { get; private set; } = NodeId.None;

    /// <summary>True while the inline editor input holds focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>Text displayed in view mode (falls back to <see cref="Placeholder"/> when empty).</summary>
    public string DisplayText => !string.IsNullOrEmpty(Value) ? Value : (Placeholder ?? string.Empty);

    /// <summary>True when placeholder hint text is shown inside the editor input.</summary>
    public bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            var raw = EditModel.IsComposing ? EditModel.DisplayText : _draft.Value;
            return string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
        }
    }

    /// <summary>Text rendered inside the active editor input.</summary>
    public string EditorDisplayText
    {
        get
        {
            _ = _editVersion.Value;
            var raw = EditModel.IsComposing ? EditModel.DisplayText : _draft.Value;
            return string.IsNullOrEmpty(raw) ? (Placeholder ?? string.Empty) : raw;
        }
    }

    /// <summary>Enters inline editing mode seeded with the current <see cref="Value"/>.</summary>
    public void BeginEdit()
    {
        if (Disabled || Editing) return;
        var current = Value ?? string.Empty;
        _draft.Value = current;
        SyncModelFromDraft(current);
        EditModel.SelectAll();
        Editing = true;
    }

    /// <summary>Commits <see cref="DraftValue"/> to <see cref="Value"/>, exits edit mode, and invokes <see cref="OnCommit"/>.</summary>
    public void Commit()
    {
        if (Disabled || !Editing) return;
        var committed = _draft.Peek();
        Value = committed;
        _focused.Value = false;
        Editing = false;
        OnCommit?.Invoke(committed);
    }

    /// <summary>Discards <see cref="DraftValue"/>, exits edit mode, and invokes <see cref="OnCancel"/>.</summary>
    public void Cancel()
    {
        if (!Editing) return;
        var original = Value ?? string.Empty;
        _draft.Value = original;
        SyncModelFromDraft(original);
        _focused.Value = false;
        Editing = false;
        OnCancel?.Invoke();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _draft.Value = Value ?? string.Empty;
        _draft.Attach(ref disposables);
        _focused.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        SyncModelFromDraft(_draft.Peek());
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        void OnModelTextChanged()
        {
            if (_suppressModelSync) return;
            _draft.Value = EditModel.Text;
            _editVersion.Value = _editVersion.Peek() + 1;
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

        var wasEditing = Editing;
        disposables.Add(new ReactiveEffect(() =>
        {
            var isEditing = Editing;
            var currentVal = Value ?? string.Empty;
            _ = _editVersion.Value;
            if (!isEditing)
            {
                if (!string.Equals(_draft.Peek(), currentVal, StringComparison.Ordinal))
                {
                    _draft.Value = currentVal;
                    SyncModelFromDraft(currentVal);
                }
            }
            var node = InputNode;
            if (isEditing && !node.IsNone && arena.IsAlive(node))
            {
                ArcTextEditHelper.SyncCaretState(arena, node, EditModel, IsShowingPlaceholder, isReadOnly: false, forceActivityBump: true);
                SemanticsTree.SetSemantics(
                    arena,
                    node,
                    role: AriaRole ?? SemanticsRole.TextBox,
                    name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "Inline edit"),
                    value: EditModel.Text,
                    helpText: AriaHelpText,
                    isEnabled: !Disabled,
                    isFocusable: !Disabled,
                    isFocused: _focused.Peek(),
                    isHidden: AriaHidden ? true : null);
                if (!wasEditing)
                {
                    ArcTextEditHelper.RefocusInput(arena, node);
                }
            }
            else if (arena.IsAlive(rootNode))
            {
                ApplyRootSemantics(
                    arena,
                    rootNode,
                    role: SemanticsRole.Group,
                    name: AriaLabel ?? "Inline edit",
                    value: currentVal,
                    isEnabled: !Disabled);
            }
            wasEditing = isEditing;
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

    private void SyncModelFromDraft(string draft)
    {
        EditModel.IsReadOnly = Disabled;
        if (string.Equals(EditModel.Text, draft, StringComparison.Ordinal)) return;

        _suppressModelSync = true;
        try
        {
            EditModel.SetText(draft);
        }
        finally
        {
            _suppressModelSync = false;
        }
    }

    private void HandleFocus()
    {
        if (Disabled) return;
        _focused.Value = true;
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        EditModel.EndComposition();
    }

    private void HandleTextInput(RoutedEvent evt)
    {
        if (Disabled || !Editing || string.IsNullOrEmpty(evt.Text)) return;
        if (EditModel.HandleTextInput(evt.Text))
        {
            evt.PreventDefault();
        }
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled || !Editing) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter && (evt.Modifiers & (KeyModifiers.Control | KeyModifiers.Alt)) == 0)
        {
            evt.PreventDefault();
            Commit();
            return;
        }
        if (key == VirtualKey.Escape)
        {
            evt.PreventDefault();
            Cancel();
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

    private void HandleConfirmClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        Commit();
    }

    private void HandleCancelClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        Cancel();
    }
}
