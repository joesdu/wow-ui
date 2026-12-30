using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Input.Password (<c>AntInputPassword.wowui</c> + <c>AntInputPassword.wowui.cs</c>) backed by <see cref="TextEditModel"/>, <see cref="IClipboard"/>, and <see cref="IImeBridge"/>.</summary>
public partial class AntInputPassword : IAntFormStatusTarget
{
    private readonly ScopedState<string> _uncontrolled = new(string.Empty);
    private readonly ScopedState<bool> _visible = new(false);
    private readonly ScopedState<bool> _focused = new(false);
    private readonly ScopedState<int> _editVersion = new(0);
    private IImeBridge? _attachedImeBridge;
    private IDisposable? _imeSubscription;
    private bool _suppressModelSync;

    /// <summary>Underlying grapheme-safe text editing state machine.</summary>
    public TextEditModel EditModel { get; } = new(isMultiline: false);

    /// <summary>Clipboard integration used by Ctrl+C / Ctrl+X / Ctrl+V shortcuts (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard { get => field ?? InputServicesAmbient.TryGetClipboard(MountedArena) ?? AntInput.DefaultSharedClipboard; set; }

    /// <summary>Optional IME bridge wired automatically during mount and focus transitions (defaults to ambient OS IME bridge when hosted).</summary>
    public IImeBridge? ImeBridge
    {
        get => field ?? InputServicesAmbient.TryGetImeBridge(MountedArena);
        set
        {
            if (ReferenceEquals(field, value)) return;
            var prev = _attachedImeBridge ?? field;
            if (_focused.Peek()) prev?.EndTextInput();
            _imeSubscription?.Dispose();
            _imeSubscription = null;
            _attachedImeBridge = null;
            field = value;
            AttachEffectiveImeBridge();
        }
    }

    /// <summary>Text measurer used for IME caret rectangle calculation (defaults to ambient GPU text measurer when hosted).</summary>
    public ITextMeasurer TextMeasurer { get => field ?? InputServicesAmbient.TryGetTextMeasurer(MountedArena) ?? EstimatedTextMeasurer.Instance; set; }

    private void AttachEffectiveImeBridge()
    {
        if (MountedArena is not { } arena || InputNode.IsNone || !arena.IsAlive(InputNode)) return;
        var effective = ImeBridge;
        if (ReferenceEquals(_attachedImeBridge, effective) && (_imeSubscription is not null || effective is null)) return;
        _imeSubscription?.Dispose();
        _imeSubscription = null;
        _attachedImeBridge = effective;
        if (effective is not null)
        {
            var node = InputNode;
            _imeSubscription = EditModel.AttachImeBridge(
                effective,
                () => AntInputEditHelper.ComputeViewportCaretRect(arena, node, EditModel, TextMeasurer),
                isActive: () => _focused.Peek());
            if (_focused.Peek())
            {
                effective.BeginTextInput(AntInputEditHelper.ComputeViewportCaretRect(arena, node, EditModel, TextMeasurer));
            }
        }
    }

    /// <summary>Inner <see cref="ElementTag.Input"/> node receiving keyboard, focus, and text events.</summary>
    public NodeId InputNode { get; private set; } = NodeId.None;

    /// <summary>True while the inner password input holds focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>True when placeholder hint text is currently displayed.</summary>
    public bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            var raw = EditModel.IsComposing ? EditModel.DisplayText : PasswordValue;
            return string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
        }
    }

    public string PasswordValue
    {
        get => Value ?? _uncontrolled.Value;
        set
        {
            if (Disabled) return;
            var next = value ?? string.Empty;
            if (string.Equals(PasswordValue, next, StringComparison.Ordinal))
            {
                SyncModelFromCurrent();
                return;
            }
            if (Value is null) _uncontrolled.Value = next;
            SyncModelFromCurrent();
            OnChange?.Invoke(next);
        }
    }

    public bool IsVisible => _visible.Value;

    public string DisplayValue
    {
        get
        {
            _ = _editVersion.Value;
            var raw = EditModel.IsComposing ? EditModel.DisplayText : PasswordValue;
            if (raw.Length == 0) return Placeholder ?? string.Empty;
            return _visible.Value ? raw : new string('•', AntInputEditHelper.CountGraphemes(raw));
        }
    }

    public void ToggleVisibility()
    {
        if (!VisibilityToggle || Disabled) return;
        var next = !_visible.Peek();
        _visible.Value = next;
        OnVisibleChange?.Invoke(next);
    }

    // Only the eye button returns focus to the field; ToggleVisibility() may be called while the user is typing elsewhere.
    private void HandleVisibilityClick()
    {
        if (!VisibilityToggle || Disabled) return;
        ToggleVisibility();
        AntInputEditHelper.RefocusInput(MountedArena, InputNode);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolled.Value = DefaultValue ?? string.Empty;
        _uncontrolled.Attach(ref disposables);
        _visible.Attach(ref disposables);
        _focused.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        SyncModelFromCurrent();
    }

    private void SyncModelFromCurrent()
    {
        EditModel.IsReadOnly = Disabled;
        var target = PasswordValue;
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
        SyncModelFromCurrent();
        _focused.Value = true;
        if (MountedArena is { } arena && !InputNode.IsNone && arena.IsAlive(InputNode))
        {
            AntInputEditHelper.SyncCaretState(arena, InputNode, EditModel, IsShowingPlaceholder, isReadOnly: false, maskAsBullets: !_visible.Peek(), forceActivityBump: true);
            AttachEffectiveImeBridge();
            (_attachedImeBridge ?? ImeBridge)?.BeginTextInput(AntInputEditHelper.ComputeViewportCaretRect(arena, InputNode, EditModel, TextMeasurer));
        }
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        EditModel.EndComposition();
        (_attachedImeBridge ?? ImeBridge)?.EndTextInput();
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        SyncModelFromCurrent();
        var key = (VirtualKey)evt.KeyCode;
        if (EditModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
        {
            evt.PreventDefault();
        }
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (!InputNode.IsNone)
        {
            var inputNode = InputNode;
            var scheduler = WowUI.Reactive.ReactiveScheduler.Current;

            void OnModelTextChanged()
            {
                if (_suppressModelSync) return;
                var next = EditModel.Text;
                if (Value is null) _uncontrolled.Value = next;
                _editVersion.Value = _editVersion.Peek() + 1;
                OnChange?.Invoke(next);
            }

            void OnModelSelectionOrCompositionChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
                if (arena.IsAlive(inputNode))
                {
                    AntInputEditHelper.SyncCaretState(arena, inputNode, EditModel, IsShowingPlaceholder, isReadOnly: false, maskAsBullets: !_visible.Peek(), forceActivityBump: true);
                }
            }

            EditModel.TextChanged += OnModelTextChanged;
            EditModel.SelectionChanged += OnModelSelectionOrCompositionChanged;
            EditModel.CompositionChanged += OnModelSelectionOrCompositionChanged;
            AttachEffectiveImeBridge();

            disposables.Add(new WowUI.Reactive.ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                var isVisible = _visible.Value;
                if (!EditModel.IsComposing) SyncModelFromCurrent();
                var showingPlaceholder = IsShowingPlaceholder;
                var display = DisplayValue;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    AntInputEditHelper.SyncCaretState(arena, inputNode, EditModel, showingPlaceholder, isReadOnly: false, maskAsBullets: !isVisible, forceActivityBump: true);
                    var raw = EditModel.Text;
                    var accessibleValue = isVisible ? raw : (raw.Length > 0 ? new string('•', raw.Length) : string.Empty);
                    SemanticsTree.SetSemantics(
                        arena,
                        inputNode,
                        role: AriaRole ?? SemanticsRole.TextBox,
                        name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "Password"),
                        value: accessibleValue,
                        helpText: AriaHelpText,
                        isEnabled: !Disabled,
                        isFocusable: !Disabled,
                        isHidden: AriaHidden ? true : null);
                }
            }, scheduler));

            void HandleTextInput(RoutedEvent evt)
            {
                if (Disabled || string.IsNullOrEmpty(evt.Text)) return;
                SyncModelFromCurrent();
                if (EditModel.HandleTextInput(evt.Text))
                {
                    evt.PreventDefault();
                }
            }
            void HandleInputPointerDown(RoutedEvent evt)
            {
                if (Disabled) return;
                SyncModelFromCurrent();
                AntInputEditHelper.MoveCaretFromPointer(arena, inputNode, EditModel, TextMeasurer, evt, IsShowingPlaceholder, isReadOnly: false, maskAsBullets: !_visible.Peek());
            }

            arena.AddEventListener(inputNode, EventKind.TextInput, HandleTextInput);
            arena.AddEventListener(inputNode, EventKind.PointerDown, HandleInputPointerDown);
            disposables.Add(new ActionDisposable(() =>
            {
                EditModel.TextChanged -= OnModelTextChanged;
                EditModel.SelectionChanged -= OnModelSelectionOrCompositionChanged;
                EditModel.CompositionChanged -= OnModelSelectionOrCompositionChanged;
                _imeSubscription?.Dispose();
                _imeSubscription = null;
                if (_focused.Peek()) (_attachedImeBridge ?? ImeBridge)?.EndTextInput();
                _attachedImeBridge = null;
                TextInputStateTable.TryGetFor(arena)?.Clear(arena, inputNode);
                if (arena.IsAlive(inputNode))
                {
                    arena.RemoveEventListener(inputNode, EventKind.TextInput, HandleTextInput);
                    arena.RemoveEventListener(inputNode, EventKind.PointerDown, HandleInputPointerDown);
                }
            }));
        }
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Input ?? default;
        var token = InputToken.FromAlias(theme.Alias, in patch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
    }
}
