using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design single-line text input (<c>ArcInput.wowui</c> + <c>ArcInput.wowui.cs</c>) backed by
/// <see cref="TextEditModel"/>, <see cref="TextInputStateTable"/> caret/selection synchronization,
/// <see cref="IClipboard"/>, and optional <see cref="IImeBridge"/>.
/// </summary>
public partial class ArcInput : IArcFormStatusTarget, IArcFormDisabledTarget
{
    private readonly TextEditModel _editModel = new(isMultiline: false);
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private IClipboard? _clipboard;
    private IImeBridge? _imeBridge;
    private IImeBridge? _attachedImeBridge;
    private IDisposable? _imeSubscription;
    private ITextMeasurer? _textMeasurer;
    private NodeId _inputNode = NodeId.None;
    private bool _suppressModelSync;

    /// <summary>Underlying grapheme-safe single-line text editing state machine.</summary>
    public TextEditModel EditModel => _editModel;

    /// <summary>
    /// Optional callback invoked on explicit paste (Ctrl+V / Cmd+V) when the clipboard holds an image.
    /// Return <see langword="true"/> to consume the pasted image and suppress duplicate text paste; return <see langword="false"/> to fall back to text.
    /// </summary>
    public Func<ClipboardImage, bool>? OnPasteImage
    {
        get => _editModel.OnPasteImage;
        set => _editModel.OnPasteImage = value;
    }

    /// <summary>Clipboard integration used by Ctrl+C / Ctrl+X / Ctrl+V shortcuts (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard
    {
        get => _clipboard ?? InputServicesAmbient.TryGetClipboard(MountedArena) ?? ArcTextEditHelper.DefaultSharedClipboard;
        set => _clipboard = value;
    }

    /// <summary>Optional IME bridge wired automatically during mount and focus transitions (defaults to ambient OS IME bridge when hosted).</summary>
    public IImeBridge? ImeBridge
    {
        get => _imeBridge ?? InputServicesAmbient.TryGetImeBridge(MountedArena);
        set
        {
            if (ReferenceEquals(_imeBridge, value)) return;
            var prev = _attachedImeBridge ?? _imeBridge;
            if (_focused.Peek()) prev?.EndTextInput();
            _imeSubscription?.Dispose();
            _imeSubscription = null;
            _attachedImeBridge = null;
            _imeBridge = value;
            AttachEffectiveImeBridge();
        }
    }

    /// <summary>Text measurer used for caret hit-testing and IME positioning (defaults to ambient GPU text measurer when hosted).</summary>
    public ITextMeasurer TextMeasurer
    {
        get => _textMeasurer ?? InputServicesAmbient.TryGetTextMeasurer(MountedArena) ?? EstimatedTextMeasurer.Instance;
        set => _textMeasurer = value;
    }

    private void AttachEffectiveImeBridge()
    {
        if (MountedArena is not { } arena || _inputNode.IsNone || !arena.IsAlive(_inputNode)) return;
        var effective = ImeBridge;
        if (ReferenceEquals(_attachedImeBridge, effective) && (_imeSubscription is not null || effective is null)) return;
        _imeSubscription?.Dispose();
        _imeSubscription = null;
        _attachedImeBridge = effective;
        if (effective is not null)
        {
            var node = _inputNode;
            _imeSubscription = _editModel.AttachImeBridge(
                effective,
                () => ArcTextEditHelper.ComputeViewportCaretRect(arena, node, _editModel, TextMeasurer),
                isActive: () => _focused.Peek());
            if (_focused.Peek())
            {
                effective.BeginTextInput(ArcTextEditHelper.ComputeViewportCaretRect(arena, node, _editModel, TextMeasurer));
            }
        }
    }

    /// <summary>Inner <see cref="ElementTag.Input"/> node receiving keyboard, focus, and text events.</summary>
    public NodeId InputNode => _inputNode;

    /// <summary>True while the inner input node holds focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>True when placeholder hint text is currently displayed.</summary>
    public bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            var raw = _editModel.IsComposing ? _editModel.DisplayText : (Value ?? string.Empty);
            return string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
        }
    }

    /// <summary>True when the clear button is currently visible and actionable.</summary>
    public bool IsClearVisible => AllowClear && !Disabled && !ReadOnly && !string.IsNullOrEmpty(Value);

    private float EffectiveIconSize => ArcTextEditHelper.IconSizeForControl(Size);

    /// <summary>Clears the text value if enabled and editable, invoking <see cref="OnClear"/> and <see cref="OnChange"/>.</summary>
    public bool Clear()
    {
        if (Disabled || ReadOnly) return false;
        if (string.IsNullOrEmpty(Value) && _editModel.Text.Length == 0) return false;

        _editModel.SetText(string.Empty, recordUndo: true);
        OnClear?.Invoke();
        return true;
    }

    /// <summary>Selects all text in the input.</summary>
    public void SelectAll()
    {
        SyncModelFromValue();
        _editModel.SelectAll();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _focused.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        SyncModelFromValue();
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
                if (MaxLength.HasValue && MaxLength.Value >= 0)
                {
                    next = ArcTextEditHelper.TruncateGraphemeSafe(next, MaxLength.Value);
                }
                Value = next;
                _editVersion.Value = _editVersion.Peek() + 1;
                OnChange?.Invoke(next);
            }

            void OnModelSelectionOrCompositionChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
                if (arena.IsAlive(inputNode))
                {
                    ArcTextEditHelper.SyncCaretState(
                        arena,
                        inputNode,
                        _editModel,
                        IsShowingPlaceholder,
                        ReadOnly,
                        forceActivityBump: true);
                }
            }

            _editModel.TextChanged += OnModelTextChanged;
            _editModel.SelectionChanged += OnModelSelectionOrCompositionChanged;
            _editModel.CompositionChanged += OnModelSelectionOrCompositionChanged;

            AttachEffectiveImeBridge();

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                _ = MaxLength;
                _ = ReadOnly;
                _ = Disabled;
                if (!_editModel.IsComposing) SyncModelFromValue();
                var raw = _editModel.IsComposing ? _editModel.DisplayText : (Value ?? string.Empty);
                var showingPlaceholder = string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
                var display = string.IsNullOrEmpty(raw) ? (Placeholder ?? string.Empty) : raw;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    ArcTextEditHelper.SyncCaretState(
                        arena,
                        inputNode,
                        _editModel,
                        showingPlaceholder,
                        ReadOnly,
                        forceActivityBump: true);
                    SyncInputSemantics(arena, inputNode);
                }
            }, scheduler));

            disposables.Add(new ActionDisposable(() =>
            {
                _editModel.TextChanged -= OnModelTextChanged;
                _editModel.SelectionChanged -= OnModelSelectionOrCompositionChanged;
                _editModel.CompositionChanged -= OnModelSelectionOrCompositionChanged;
                _imeSubscription?.Dispose();
                _imeSubscription = null;
                if (_focused.Peek()) (_attachedImeBridge ?? ImeBridge)?.EndTextInput();
                _attachedImeBridge = null;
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
            name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "Text input"),
            value: _editModel.Text,
            helpText: AriaHelpText,
            isEnabled: !Disabled,
            isFocusable: !Disabled,
            isFocused: _focused.Peek(),
            isHidden: AriaHidden ? true : null);
    }

    private void SyncModelFromValue()
    {
        _editModel.IsReadOnly = Disabled || ReadOnly;
        _editModel.MaxLength = MaxLength;
        var target = Value ?? string.Empty;
        if (MaxLength.HasValue && MaxLength.Value >= 0 && target.Length > MaxLength.Value)
        {
            target = ArcTextEditHelper.TruncateGraphemeSafe(target, MaxLength.Value);
        }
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
        SyncModelFromValue();
        _focused.Value = true;
        if (MountedArena is { } arena && !_inputNode.IsNone && arena.IsAlive(_inputNode))
        {
            ArcTextEditHelper.SyncCaretState(arena, _inputNode, _editModel, IsShowingPlaceholder, ReadOnly, forceActivityBump: true);
            SyncInputSemantics(arena, _inputNode);
            AttachEffectiveImeBridge();
            (_attachedImeBridge ?? ImeBridge)?.BeginTextInput(ArcTextEditHelper.ComputeViewportCaretRect(arena, _inputNode, _editModel, TextMeasurer));
        }
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        _editModel.EndComposition();
        (_attachedImeBridge ?? ImeBridge)?.EndTextInput();
        if (MountedArena is { } arena && !_inputNode.IsNone && arena.IsAlive(_inputNode))
        {
            SyncInputSemantics(arena, _inputNode);
        }
    }

    private void HandleTextInput(RoutedEvent evt)
    {
        if (Disabled || ReadOnly || string.IsNullOrEmpty(evt.Text)) return;
        SyncModelFromValue();
        if (_editModel.HandleTextInput(evt.Text))
        {
            evt.PreventDefault();
        }
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled || evt.IsDefaultPrevented) return;
        SyncModelFromValue();
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter && (evt.Modifiers & (KeyModifiers.Control | KeyModifiers.Alt)) == 0)
        {
            evt.PreventDefault();
            OnSubmit?.Invoke(_editModel.Text);
            return;
        }

        if (_editModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
        {
            evt.PreventDefault();
        }
    }

    private void HandleInputPointerDown(RoutedEvent evt)
    {
        if (Disabled || MountedArena is not { } arena || _inputNode.IsNone) return;
        ArcTextEditHelper.MoveCaretFromPointer(arena, _inputNode, _editModel, TextMeasurer, evt, IsShowingPlaceholder, ReadOnly);
    }

    private void HandleWrapperPointerDown(RoutedEvent evt)
    {
        if (Disabled || MountedArena is not { } arena || _inputNode.IsNone || !arena.IsAlive(_inputNode)) return;
        if (evt.Target == _inputNode) return;
        var vpInput = OverlayPositioner.ComputeNodeViewportRect(arena, _inputNode);
        var extend = (evt.Modifiers & KeyModifiers.Shift) != 0;
        if (evt.PointerX <= vpInput.X)
        {
            _editModel.MoveHome(extendSelection: extend);
        }
        else
        {
            _editModel.MoveEnd(extendSelection: extend);
        }
        ArcTextEditHelper.SyncCaretState(arena, _inputNode, _editModel, IsShowingPlaceholder, ReadOnly, forceActivityBump: true);
    }

    private void HandleClearClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        _ = Clear();
    }
}
