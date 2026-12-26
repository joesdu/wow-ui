using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design password input (<c>ArcPasswordField.wowui</c> + <c>ArcPasswordField.wowui.cs</c>)
/// featuring show/hide eye toggle, grapheme-safe bullet masking, and masked <see cref="SemanticsTree"/> value.
/// </summary>
public partial class ArcPasswordField : IArcFormStatusTarget, IArcFormDisabledTarget
{
    private readonly TextEditModel _editModel = new(isMultiline: false);
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private IClipboard _clipboard = ArcTextEditHelper.DefaultSharedClipboard;
    private ITextMeasurer _textMeasurer = EstimatedTextMeasurer.Instance;
    private NodeId _inputNode = NodeId.None;
    private NodeId _toggleNode = NodeId.None;
    private bool _suppressModelSync;

    /// <summary>Underlying grapheme-safe text editing model.</summary>
    public TextEditModel EditModel => _editModel;

    /// <summary>Clipboard integration used by editing shortcuts.</summary>
    public IClipboard Clipboard
    {
        get => _clipboard;
        set => _clipboard = value ?? ArcTextEditHelper.DefaultSharedClipboard;
    }

    /// <summary>Text measurer for caret positioning.</summary>
    public ITextMeasurer TextMeasurer
    {
        get => _textMeasurer;
        set => _textMeasurer = value ?? EstimatedTextMeasurer.Instance;
    }

    /// <summary>Inner <see cref="ElementTag.Input"/> node.</summary>
    public NodeId InputNode => _inputNode;

    /// <summary>Built-in show/hide password toggle <see cref="ElementTag.Button"/> node.</summary>
    public NodeId ToggleNode => _toggleNode;

    /// <summary>Resolved tooltip text for the show/hide password toggle button based on <see cref="Visible"/>.</summary>
    public string? EffectiveToggleTooltip
    {
        get
        {
            var stateSpecific = Visible ? HidePasswordTooltip : ShowPasswordTooltip;
            return !string.IsNullOrEmpty(stateSpecific) ? stateSpecific : ToggleTooltip;
        }
    }

    private string EffectiveToggleAriaLabel
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(ToggleAriaLabel)) return ToggleAriaLabel;
            var tip = EffectiveToggleTooltip;
            if (!string.IsNullOrWhiteSpace(tip)) return tip;
            return Visible ? "Hide password" : "Show password";
        }
    }

    /// <summary>True while the password input holds keyboard focus.</summary>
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

    /// <summary>Rendered text value: plaintext when <see cref="Visible"/> is true, bullet glyphs otherwise.</summary>
    public string DisplayText
    {
        get
        {
            _ = _editVersion.Value;
            var raw = _editModel.IsComposing ? _editModel.DisplayText : (Value ?? string.Empty);
            if (raw.Length == 0) return Placeholder ?? string.Empty;
            return Visible ? raw : new string('•', ArcTextEditHelper.CountGraphemes(raw));
        }
    }

    /// <summary>Masked value exposed to assistive technologies when <see cref="Visible"/> is false.</summary>
    public string MaskedSemanticsValue
    {
        get
        {
            var raw = Value ?? string.Empty;
            if (raw.Length == 0) return string.Empty;
            return Visible ? raw : new string('•', ArcTextEditHelper.CountGraphemes(raw));
        }
    }

    private float EffectiveIconSize => ArcTextEditHelper.IconSizeForControl(Size);

    /// <summary>Toggles password plaintext visibility when enabled.</summary>
    public void ToggleVisibility()
    {
        if (Disabled) return;
        var next = !Visible;
        Visible = next;
        OnVisibleChange?.Invoke(next);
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
                        maskAsBullets: !Visible,
                        forceActivityBump: true);
                }
            }

            _editModel.TextChanged += OnModelTextChanged;
            _editModel.SelectionChanged += OnModelSelectionOrCompositionChanged;
            _editModel.CompositionChanged += OnModelSelectionOrCompositionChanged;

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                var isVisible = Visible;
                _ = ReadOnly;
                _ = Disabled;
                if (!_editModel.IsComposing) SyncModelFromValue();
                var showingPlaceholder = IsShowingPlaceholder;
                var display = DisplayText;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    ArcTextEditHelper.SyncCaretState(
                        arena,
                        inputNode,
                        _editModel,
                        showingPlaceholder,
                        ReadOnly,
                        maskAsBullets: !isVisible,
                        forceActivityBump: true);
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

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Visible;
            _ = Disabled;
            // Read the same computed expression as the template @if so the branch swap always runs before SyncToggleSemantics.
            _ = EffectiveToggleTooltip;
            _ = ToggleAriaLabel;
            SyncToggleSemantics(arena);
        }, scheduler));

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
        SyncToggleSemantics(arena);
    }

    private void SyncToggleSemantics(NodeArena arena)
    {
        if (_toggleNode.IsNone || !arena.IsAlive(_toggleNode)) return;
        SemanticsTree.SetSemantics(
            arena,
            _toggleNode,
            role: SemanticsRole.Button,
            name: EffectiveToggleAriaLabel,
            isEnabled: !Disabled,
            isFocusable: !Disabled);
    }

    private void SyncInputSemantics(NodeArena arena, NodeId inputNode)
    {
        SemanticsTree.SetSemantics(
            arena,
            inputNode,
            role: AriaRole ?? SemanticsRole.TextBox,
            name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "Password"),
            value: MaskedSemanticsValue,
            helpText: AriaHelpText,
            isEnabled: !Disabled,
            isFocusable: !Disabled,
            isFocused: _focused.Peek(),
            isHidden: AriaHidden ? true : null);
    }

    private void SyncModelFromValue()
    {
        _editModel.IsReadOnly = Disabled || ReadOnly;
        var target = Value ?? string.Empty;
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
            ArcTextEditHelper.SyncCaretState(
                arena,
                _inputNode,
                _editModel,
                IsShowingPlaceholder,
                ReadOnly,
                maskAsBullets: !Visible,
                forceActivityBump: true);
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
        if (Disabled || ReadOnly || string.IsNullOrEmpty(evt.Text)) return;
        SyncModelFromValue();
        if (_editModel.HandleTextInput(evt.Text))
        {
            evt.PreventDefault();
        }
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        SyncModelFromValue();
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter && (evt.Modifiers & (KeyModifiers.Control | KeyModifiers.Alt)) == 0)
        {
            evt.PreventDefault();
            OnSubmit?.Invoke(_editModel.Text);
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
        ArcTextEditHelper.MoveCaretFromPointer(
            arena,
            _inputNode,
            _editModel,
            _textMeasurer,
            evt,
            IsShowingPlaceholder,
            ReadOnly,
            maskAsBullets: !Visible);
    }

    private void HandleToggleClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        ToggleVisibility();
    }
}
