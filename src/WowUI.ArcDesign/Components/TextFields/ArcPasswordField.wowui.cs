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
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private IClipboard? _explicitClipboard;
    private ITextMeasurer? _explicitTextMeasurer;
    private bool _suppressModelSync;

    /// <summary>Underlying grapheme-safe text editing model.</summary>
    public TextEditModel EditModel { get; } = new(isMultiline: false);

    /// <summary>Clipboard integration used by editing shortcuts (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard
    {
        get => ArcTextEditHelper.ResolveClipboard(MountedArena, _explicitClipboard);
        set => _explicitClipboard = value;
    }

    /// <summary>Text measurer for caret positioning (defaults to ambient GPU text measurer when hosted).</summary>
    public ITextMeasurer TextMeasurer
    {
        get => ArcTextEditHelper.ResolveTextMeasurer(MountedArena, _explicitTextMeasurer);
        set => _explicitTextMeasurer = value;
    }

    /// <summary>Inner <see cref="ElementTag.Input"/> node.</summary>
    public NodeId InputNode { get; private set; } = NodeId.None;

    /// <summary>Built-in show/hide password toggle <see cref="ElementTag.Button"/> node.</summary>
    public NodeId ToggleNode { get; private set; } = NodeId.None;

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
            var raw = EditModel.IsComposing ? EditModel.DisplayText : (Value ?? string.Empty);
            return string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
        }
    }

    /// <summary>Rendered text value: plaintext when <see cref="Visible"/> is true, bullet glyphs otherwise.</summary>
    public string DisplayText
    {
        get
        {
            _ = _editVersion.Value;
            var raw = EditModel.IsComposing ? EditModel.DisplayText : (Value ?? string.Empty);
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
        var inputNode = InputNode;
        var scheduler = ReactiveScheduler.Current;

        if (!inputNode.IsNone)
        {
            void OnModelTextChanged()
            {
                if (_suppressModelSync) return;
                var next = EditModel.Text;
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
                        EditModel,
                        IsShowingPlaceholder,
                        ReadOnly,
                        maskAsBullets: !Visible,
                        forceActivityBump: true);
                }
            }

            EditModel.TextChanged += OnModelTextChanged;
            EditModel.SelectionChanged += OnModelSelectionOrCompositionChanged;
            EditModel.CompositionChanged += OnModelSelectionOrCompositionChanged;

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                var isVisible = Visible;
                _ = ReadOnly;
                _ = Disabled;
                if (!EditModel.IsComposing) SyncModelFromValue();
                var showingPlaceholder = IsShowingPlaceholder;
                var display = DisplayText;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    ArcTextEditHelper.SyncCaretState(
                        arena,
                        inputNode,
                        EditModel,
                        showingPlaceholder,
                        ReadOnly,
                        maskAsBullets: !isVisible,
                        forceActivityBump: true);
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
        if (!InputNode.IsNone && arena.IsAlive(InputNode))
        {
            SyncInputSemantics(arena, InputNode);
        }
        SyncToggleSemantics(arena);
    }

    private void SyncToggleSemantics(NodeArena arena)
    {
        if (ToggleNode.IsNone || !arena.IsAlive(ToggleNode)) return;
        SemanticsTree.SetSemantics(
            arena,
            ToggleNode,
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
        EditModel.IsReadOnly = Disabled || ReadOnly;
        var target = Value ?? string.Empty;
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
        SyncModelFromValue();
        _focused.Value = true;
        if (MountedArena is { } arena && !InputNode.IsNone && arena.IsAlive(InputNode))
        {
            ArcTextEditHelper.SyncCaretState(
                arena,
                InputNode,
                EditModel,
                IsShowingPlaceholder,
                ReadOnly,
                maskAsBullets: !Visible,
                forceActivityBump: true);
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
        if (Disabled || ReadOnly || string.IsNullOrEmpty(evt.Text)) return;
        SyncModelFromValue();
        if (EditModel.HandleTextInput(evt.Text))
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
            OnSubmit?.Invoke(EditModel.Text);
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
        ArcTextEditHelper.MoveCaretFromPointer(
            arena,
            InputNode,
            EditModel,
            TextMeasurer,
            evt,
            IsShowingPlaceholder,
            ReadOnly,
            maskAsBullets: !Visible);
    }

    private void HandleToggleClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        ToggleVisibility();
        ArcTextEditHelper.RefocusInput(MountedArena, InputNode);
    }
}
