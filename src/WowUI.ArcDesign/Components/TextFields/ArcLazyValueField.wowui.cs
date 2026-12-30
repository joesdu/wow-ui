using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design deferred-commit text field (<c>ArcLazyValueField.wowui</c> + <c>ArcLazyValueField.wowui.cs</c>)
/// tracking draft edits separately from <see cref="Value"/> and committing only on Enter, blur, or explicit <see cref="Save"/>.
/// </summary>
public partial class ArcLazyValueField : IArcFormStatusTarget, IArcFormDisabledTarget
{
    private readonly ArcScopedState<string> _draft = new(string.Empty);
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private IClipboard? _explicitClipboard;
    private ITextMeasurer? _explicitTextMeasurer;
    private string _lastCommittedValue = string.Empty;
    private bool _suppressModelSync;
    private bool _suppressBlurCommit;

    /// <summary>Underlying text editing model holding the live draft text.</summary>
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

    /// <summary>Inner <see cref="ElementTag.Input"/> node.</summary>
    public NodeId InputNode { get; private set; } = NodeId.None;

    /// <summary>Current uncommitted draft value.</summary>
    public string DraftValue
    {
        get => _draft.Value;
        set
        {
            if (Disabled || ReadOnly) return;
            var next = value ?? string.Empty;
            if (string.Equals(_draft.Peek(), next, StringComparison.Ordinal)) return;
            _draft.Value = next;
            SyncModelFromDraft(next);
            OnDraftChange?.Invoke(next);
        }
    }

    /// <summary>True when <see cref="DraftValue"/> differs from the committed <see cref="Value"/>.</summary>
    public bool Dirty => !string.Equals(_draft.Value, Value ?? string.Empty, StringComparison.Ordinal);

    /// <summary>True while the inner input holds focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>True when placeholder hint text is currently displayed.</summary>
    public bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            var raw = EditModel.IsComposing ? EditModel.DisplayText : _draft.Value;
            return string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
        }
    }

    /// <summary>Commits <see cref="DraftValue"/> into <see cref="Value"/> and invokes <see cref="OnCommit"/> when dirty.</summary>
    public bool Save()
    {
        if (Disabled || ReadOnly) return false;
        var next = _draft.Peek();
        var committed = Value ?? string.Empty;
        if (string.Equals(next, committed, StringComparison.Ordinal)) return false;

        _lastCommittedValue = next;
        Value = next;
        OnCommit?.Invoke(next);
        return true;
    }

    /// <summary>Reverts <see cref="DraftValue"/> back to the last committed <see cref="Value"/>.</summary>
    public void Revert()
    {
        var committed = Value ?? string.Empty;
        _draft.Value = committed;
        SyncModelFromDraft(committed);
        _editVersion.Value = _editVersion.Peek() + 1;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        var initial = Value ?? string.Empty;
        _lastCommittedValue = initial;
        _draft.Value = initial;
        _draft.Attach(ref disposables);
        _focused.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        SyncModelFromDraft(initial);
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
                _draft.Value = next;
                _editVersion.Value = _editVersion.Peek() + 1;
                OnDraftChange?.Invoke(next);
            }

            void OnModelSelectionOrCompositionChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
                if (arena.IsAlive(inputNode))
                {
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, EditModel, IsShowingPlaceholder, ReadOnly, forceActivityBump: true);
                }
            }

            EditModel.TextChanged += OnModelTextChanged;
            EditModel.SelectionChanged += OnModelSelectionOrCompositionChanged;
            EditModel.CompositionChanged += OnModelSelectionOrCompositionChanged;

            disposables.Add(new ReactiveEffect(() =>
            {
                var committed = Value ?? string.Empty;
                if (!string.Equals(committed, _lastCommittedValue, StringComparison.Ordinal))
                {
                    _lastCommittedValue = committed;
                    _draft.Value = committed;
                    SyncModelFromDraft(committed);
                }

                _ = _editVersion.Value;
                _ = ReadOnly;
                _ = Disabled;
                EditModel.IsReadOnly = Disabled || ReadOnly;

                var raw = EditModel.IsComposing ? EditModel.DisplayText : _draft.Value;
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
            name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "Lazy value field"),
            value: _draft.Peek(),
            helpText: AriaHelpText ?? (Dirty ? "Unsaved changes" : null),
            isEnabled: !Disabled,
            isFocusable: !Disabled,
            isFocused: _focused.Peek(),
            isHidden: AriaHidden ? true : null);
    }

    private void SyncModelFromDraft(string draft)
    {
        EditModel.IsReadOnly = Disabled || ReadOnly;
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

    private void HandleBlur(RoutedEvent evt)
    {
        _focused.Value = false;
        EditModel.EndComposition();
        if (IsInsideComponent(evt.RelatedTarget))
        {
            return;
        }
        if (_suppressBlurCommit)
        {
            _suppressBlurCommit = false;
            return;
        }
        if (CommitOnBlur && Dirty)
        {
            _ = Save();
        }
    }

    private bool IsInsideComponent(NodeId node)
    {
        if (node.IsNone || MountedArena is not { } arena || RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            return false;
        }
        var cur = node;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            if (cur == RootNode) return true;
            cur = arena.GetTopology(cur).Parent;
        }
        return false;
    }

    private void HandleTextInput(RoutedEvent evt)
    {
        if (Disabled || ReadOnly || string.IsNullOrEmpty(evt.Text)) return;
        if (EditModel.HandleTextInput(evt.Text))
        {
            evt.PreventDefault();
        }
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter && (evt.Modifiers & (KeyModifiers.Control | KeyModifiers.Alt)) == 0)
        {
            evt.PreventDefault();
            _ = Save();
            return;
        }
        if (key == VirtualKey.Escape)
        {
            evt.PreventDefault();
            Revert();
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
        ArcTextEditHelper.MoveCaretFromPointer(arena, InputNode, EditModel, TextMeasurer, evt, IsShowingPlaceholder, ReadOnly);
    }

    private void HandleActionPointerDown(RoutedEvent _)
    {
        _suppressBlurCommit = true;
    }

    private void HandleSaveClick(RoutedEvent evt)
    {
        _suppressBlurCommit = false;
        evt.StopPropagation();
        _ = Save();
    }

    private void HandleSaveKeyDown(RoutedEvent evt)
    {
        if ((VirtualKey)evt.KeyCode is VirtualKey.Enter or VirtualKey.Space)
        {
            _suppressBlurCommit = false;
            evt.PreventDefault();
            evt.StopPropagation();
            _ = Save();
            ArcTextEditHelper.RefocusInput(MountedArena, InputNode);
        }
    }

    private void HandleRevertClick(RoutedEvent evt)
    {
        _suppressBlurCommit = false;
        evt.StopPropagation();
        Revert();
        ArcTextEditHelper.RefocusInput(MountedArena, InputNode);
    }

    private void HandleRevertKeyDown(RoutedEvent evt)
    {
        if ((VirtualKey)evt.KeyCode is VirtualKey.Enter or VirtualKey.Space)
        {
            _suppressBlurCommit = false;
            evt.PreventDefault();
            evt.StopPropagation();
            Revert();
            ArcTextEditHelper.RefocusInput(MountedArena, InputNode);
        }
    }
}
