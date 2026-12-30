using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Touch-first mobile search bar (<c>ArcMobileSearchbar.wowui</c> + <c>ArcMobileSearchbar.wowui.cs</c>)
/// backed by <see cref="TextEditModel"/> with leading search icon, inline clear button,
/// cancel action button, and Enter/Escape keyboard handling.
/// </summary>
public partial class ArcMobileSearchbar : IArcFormDisabledTarget
{
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<bool> _disabled = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private IClipboard? _explicitClipboard;
    private ITextMeasurer? _explicitTextMeasurer;
    private NodeId _clearButtonNode = NodeId.None;
    private NodeId _cancelButtonNode = NodeId.None;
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

    /// <summary>When true, disables input, clear, and cancel interactions.</summary>
    public bool Disabled
    {
        get => _disabled.Value;
        set => _disabled.Value = value;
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

    private bool IsClearVisible => !Disabled && !string.IsNullOrEmpty(Query);
    private bool IsCancelVisible => ShowCancel && !string.IsNullOrEmpty(CancelText);

    /// <summary>Submits the active <see cref="Query"/> to <see cref="OnSearch"/>.</summary>
    public void SubmitSearch()
    {
        if (Disabled) return;
        OnSearch?.Invoke(Query ?? string.Empty);
    }

    /// <summary>Clears the current query and raises <see cref="OnChange"/>.</summary>
    public void Clear()
    {
        if (Disabled) return;
        var hadQuery = !string.IsNullOrEmpty(Query);
        if (EditModel.Text.Length > 0)
        {
            EditModel.SetText(string.Empty, recordUndo: true);
        }
        else if (hadQuery)
        {
            Query = string.Empty;
            _editVersion.Value = _editVersion.Peek() + 1;
            OnChange?.Invoke(string.Empty);
        }
    }

    /// <summary>Clears focus and query, then invokes <see cref="OnCancel"/>.</summary>
    public void Cancel()
    {
        if (Disabled) return;
        _focused.Value = false;
        EditModel.EndComposition();
        if (MountedArena is { } arena && !InputNode.IsNone && arena.IsAlive(InputNode))
        {
            var fm = PortalOverlayManager.TryGetForArena(arena)?.FocusManager;
            if (fm is not null && fm.FocusedNode == InputNode)
            {
                _ = fm.ClearFocus();
            }
        }
        Clear();
        OnCancel?.Invoke();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _focused.Attach(ref disposables);
        _disabled.Attach(ref disposables);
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
                _ = _disabled.Value;
                _ = ShowCancel;
                _ = CancelText;
                if (!EditModel.IsComposing) SyncModelFromQuery();
                var raw = EditModel.IsComposing ? EditModel.DisplayText : (Query ?? string.Empty);
                var showingPlaceholder = string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
                var display = string.IsNullOrEmpty(raw) ? (Placeholder ?? string.Empty) : raw;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, EditModel, showingPlaceholder, isReadOnly: false, forceActivityBump: true);
                    SyncSemantics(arena, rootNode);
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
        var token = ArcMobileToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (!InputNode.IsNone && arena.IsAlive(InputNode))
        {
            SemanticsTree.SetSemantics(
                arena,
                InputNode,
                role: AriaRole ?? SemanticsRole.TextBox,
                name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "Search"),
                value: EditModel.Text,
                helpText: AriaHelpText,
                isEnabled: !Disabled,
                isFocusable: !Disabled,
                isFocused: _focused.Peek(),
                isHidden: AriaHidden ? true : null);
        }

        if (!_clearButtonNode.IsNone && arena.IsAlive(_clearButtonNode))
        {
            SemanticsTree.SetSemantics(
                arena,
                _clearButtonNode,
                role: SemanticsRole.Button,
                name: AmbientLocale.ClearText,
                isEnabled: !Disabled,
                isFocusable: false);
        }

        if (!_cancelButtonNode.IsNone && arena.IsAlive(_cancelButtonNode))
        {
            SemanticsTree.SetSemantics(
                arena,
                _cancelButtonNode,
                role: SemanticsRole.Button,
                name: CancelText,
                isEnabled: !Disabled,
                isFocusable: !Disabled);
        }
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
            SyncSemantics(arena, RootNode);
        }
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        EditModel.EndComposition();
        if (MountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            SyncSemantics(arena, RootNode);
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
        if (key == VirtualKey.Escape)
        {
            evt.PreventDefault();
            if (!string.IsNullOrEmpty(Query)) Clear();
            else Cancel();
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

    private void HandleCancelClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        Cancel();
    }

    private void HandleCancelKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            Cancel();
        }
    }
}
