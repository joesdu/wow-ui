using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Input.TextArea (<c>AntTextArea.wowui</c> + <c>AntTextArea.wowui.cs</c>) backed by <see cref="TextEditModel"/>, <see cref="IClipboard"/>, and <see cref="IImeBridge"/>.</summary>
public partial class AntTextArea : IAntFormStatusTarget
{
    private readonly ScopedState<string> _uncontrolled = new(string.Empty);
    private readonly ScopedState<bool> _focused = new(false);
    private readonly ScopedState<int> _editVersion = new(0);
    private IImeBridge? _attachedImeBridge;
    private IDisposable? _imeSubscription;
    private bool _suppressModelSync;

    /// <summary>Underlying grapheme-safe multiline text editing state machine.</summary>
    public TextEditModel EditModel { get; } = new(isMultiline: true);

    /// <summary>
    /// Optional callback invoked on explicit paste (Ctrl+V / Cmd+V) when the clipboard holds an image.
    /// Return <see langword="true"/> to consume the pasted image and suppress duplicate text paste; return <see langword="false"/> to fall back to text.
    /// </summary>
    public Func<ClipboardImage, bool>? OnPasteImage
    {
        get => EditModel.OnPasteImage;
        set => EditModel.OnPasteImage = value;
    }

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

    /// <summary>True while the inner textarea input holds focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>True when placeholder hint text is currently displayed.</summary>
    public bool IsShowingPlaceholder => string.IsNullOrEmpty(DisplayedTextRaw) && !string.IsNullOrEmpty(Placeholder);

    private string DisplayedTextRaw
    {
        get
        {
            _ = _editVersion.Value;
            return EditModel.IsComposing ? EditModel.DisplayText : TextValue;
        }
    }

    public string TextValue
    {
        get => Value ?? _uncontrolled.Value;
        set
        {
            if (Disabled || ReadOnly) return;
            var next = value ?? string.Empty;
            if (MaxLength.HasValue && MaxLength.Value >= 0)
            {
                next = AntInputEditHelper.TruncateGraphemeSafe(next, MaxLength.Value);
            }
            if (string.Equals(TextValue, next, StringComparison.Ordinal))
            {
                SyncModelFromCurrent();
                return;
            }
            if (Value is null) _uncontrolled.Value = next;
            SyncModelFromCurrent();
            OnChange?.Invoke(next);
        }
    }

    private float EffectiveHeight => (Math.Max(1, Rows) * 22f) + 12f;

    public string CountLabel => MaxLength.HasValue
        ? $"{TextValue.Length} / {MaxLength.Value}"
        : TextValue.Length.ToString(CultureInfo.InvariantCulture);

    public void Clear() => TextValue = string.Empty;

    // Only the clear button returns focus to the field; Clear() may be called while the user is typing elsewhere.
    private void HandleClearClick()
    {
        Clear();
        AntInputEditHelper.RefocusInput(MountedArena, InputNode);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        var initial = DefaultValue ?? string.Empty;
        if (MaxLength.HasValue && MaxLength.Value >= 0)
        {
            initial = AntInputEditHelper.TruncateGraphemeSafe(initial, MaxLength.Value);
        }
        _uncontrolled.Value = initial;
        _uncontrolled.Attach(ref disposables);
        _focused.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        SyncModelFromCurrent();
    }

    private void SyncModelFromCurrent()
    {
        EditModel.IsReadOnly = Disabled || ReadOnly;
        EditModel.MaxLength = MaxLength;
        var target = TextValue;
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
            AntInputEditHelper.SyncCaretState(arena, InputNode, EditModel, IsShowingPlaceholder, ReadOnly, forceActivityBump: true);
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
        if (Disabled || evt.IsDefaultPrevented) return;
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
                if (MaxLength.HasValue && MaxLength.Value >= 0)
                {
                    next = AntInputEditHelper.TruncateGraphemeSafe(next, MaxLength.Value);
                }
                if (Value is null) _uncontrolled.Value = next;
                _editVersion.Value = _editVersion.Peek() + 1;
                OnChange?.Invoke(next);
            }

            void OnModelSelectionOrCompositionChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
                if (arena.IsAlive(inputNode))
                {
                    AntInputEditHelper.SyncCaretState(arena, inputNode, EditModel, IsShowingPlaceholder, ReadOnly, forceActivityBump: true);
                }
            }

            EditModel.TextChanged += OnModelTextChanged;
            EditModel.SelectionChanged += OnModelSelectionOrCompositionChanged;
            EditModel.CompositionChanged += OnModelSelectionOrCompositionChanged;
            AttachEffectiveImeBridge();

            disposables.Add(new WowUI.Reactive.ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                if (!EditModel.IsComposing) SyncModelFromCurrent();
                var raw = EditModel.IsComposing ? EditModel.DisplayText : TextValue;
                var showingPlaceholder = string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
                var display = string.IsNullOrEmpty(raw) ? (Placeholder ?? string.Empty) : raw;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    AntInputEditHelper.SyncCaretState(arena, inputNode, EditModel, showingPlaceholder, ReadOnly, forceActivityBump: true);
                    SemanticsTree.SetSemantics(
                        arena,
                        inputNode,
                        role: AriaRole ?? SemanticsRole.TextBox,
                        name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "Text Area"),
                        value: EditModel.Text,
                        helpText: AriaHelpText,
                        isEnabled: !Disabled,
                        isFocusable: !Disabled,
                        isHidden: AriaHidden ? true : null);
                }
            }, scheduler));

            void HandleTextInput(RoutedEvent evt)
            {
                if (Disabled || ReadOnly || string.IsNullOrEmpty(evt.Text)) return;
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
                AntInputEditHelper.MoveCaretFromPointer(arena, inputNode, EditModel, TextMeasurer, evt, IsShowingPlaceholder, ReadOnly);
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
