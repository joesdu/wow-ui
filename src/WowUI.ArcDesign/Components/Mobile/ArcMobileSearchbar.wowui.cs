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
    private readonly TextEditModel _editModel = new(isMultiline: false);
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<bool> _disabled = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private readonly ITextMeasurer _textMeasurer = EstimatedTextMeasurer.Instance;
    private IClipboard _clipboard = ArcTextEditHelper.DefaultSharedClipboard;
    private NodeId _inputNode = NodeId.None;
    private NodeId _clearButtonNode = NodeId.None;
    private NodeId _cancelButtonNode = NodeId.None;
    private bool _suppressModelSync;

    /// <summary>Underlying text editing model.</summary>
    public TextEditModel EditModel => _editModel;

    /// <summary>Clipboard integration used by editing shortcuts.</summary>
    public IClipboard Clipboard
    {
        get => _clipboard;
        set => _clipboard = value ?? ArcTextEditHelper.DefaultSharedClipboard;
    }

    /// <summary>When true, disables input, clear, and cancel interactions.</summary>
    public bool Disabled
    {
        get => _disabled.Value;
        set => _disabled.Value = value;
    }

    /// <summary>Inner <see cref="ElementTag.Input"/> node.</summary>
    public NodeId InputNode => _inputNode;

    /// <summary>True while the search input holds focus.</summary>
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
        if (_editModel.Text.Length > 0)
        {
            _editModel.SetText(string.Empty, recordUndo: true);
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
        _editModel.EndComposition();
        if (MountedArena is { } arena && !_inputNode.IsNone && arena.IsAlive(_inputNode))
        {
            var fm = PortalOverlayManager.TryGetForArena(arena)?.FocusManager;
            if (fm is not null && fm.FocusedNode == _inputNode)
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
                _ = _disabled.Value;
                _ = ShowCancel;
                _ = CancelText;
                if (!_editModel.IsComposing) SyncModelFromQuery();
                var raw = _editModel.IsComposing ? _editModel.DisplayText : (Query ?? string.Empty);
                var showingPlaceholder = string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
                var display = string.IsNullOrEmpty(raw) ? (Placeholder ?? string.Empty) : raw;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, _editModel, showingPlaceholder, isReadOnly: false, forceActivityBump: true);
                    SyncSemantics(arena, rootNode);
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
        var token = ArcMobileToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (!_inputNode.IsNone && arena.IsAlive(_inputNode))
        {
            SemanticsTree.SetSemantics(
                arena,
                _inputNode,
                role: AriaRole ?? SemanticsRole.TextBox,
                name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "Search"),
                value: _editModel.Text,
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
            SyncSemantics(arena, RootNode);
        }
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        _editModel.EndComposition();
        if (MountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            SyncSemantics(arena, RootNode);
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
        if (key == VirtualKey.Escape)
        {
            evt.PreventDefault();
            if (!string.IsNullOrEmpty(Query)) Clear();
            else Cancel();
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

    private void HandleCancelClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        Cancel();
    }

    private void HandleCancelKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter || key == VirtualKey.Space)
        {
            evt.PreventDefault();
            Cancel();
        }
    }
}
