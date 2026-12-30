using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.X;

/// <summary>
/// Ant Design X rich AI prompt input bar (<c>XSender.wowui</c> + <c>XSender.wowui.cs</c>) backed by
/// <see cref="TextEditModel"/>, supporting Enter submission, Loading-to-Stop button switching,
/// voice speech toggle, and <see cref="HeaderSlot"/> / <see cref="PrefixSlot"/> / <see cref="FooterSlot"/>.
/// </summary>
public partial class XSender
{
    private readonly ScopedState<string> _uncontrolled = new(string.Empty);
    private readonly ScopedState<bool> _focused = new(false);
    private readonly ScopedState<bool> _recording = new(false);
    private readonly ScopedState<int> _editVersion = new(0);
    private IImeBridge? _attachedImeBridge;
    private IDisposable? _imeSubscription;
    private bool _suppressModelSync;

    /// <summary>Underlying grapheme-safe text editing model.</summary>
    public TextEditModel EditModel { get; } = new(isMultiline: true);

    /// <summary>Clipboard integration used by Ctrl+C / Ctrl+X / Ctrl+V (defaults to ambient OS clipboard when hosted).</summary>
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

    /// <summary>Text measurer used for IME caret rectangle and pointer caret placement (defaults to ambient GPU text measurer when hosted).</summary>
    public ITextMeasurer TextMeasurer { get => field ?? InputServicesAmbient.TryGetTextMeasurer(MountedArena) ?? EstimatedTextMeasurer.Instance; set; }

    /// <summary>Optional named header slot rendered above the prompt input (e.g. <see cref="XAttachments"/>).</summary>
    public WowSlot? HeaderSlot
    {
        get => GetSlot("header");
        set => SetSlot("header", value);
    }

    /// <summary>Optional named prefix slot rendered before the text input.</summary>
    public WowSlot? PrefixSlot
    {
        get => GetSlot("prefix");
        set => SetSlot("prefix", value);
    }

    /// <summary>Optional named footer slot rendered below the prompt input.</summary>
    public WowSlot? FooterSlot
    {
        get => GetSlot("footer");
        set => SetSlot("footer", value);
    }

    /// <summary>Inner <see cref="ElementTag.Input"/> node receiving focus, keyboard, and text input events.</summary>
    public NodeId InputNode { get; private set; } = NodeId.None;

    /// <summary>Primary submit / stop action button node.</summary>
    public NodeId ActionButtonNode { get; private set; } = NodeId.None;

    /// <summary>Optional speech toggle button node when <see cref="AllowSpeech"/> is enabled.</summary>
    public NodeId SpeechButtonNode { get; private set; } = NodeId.None;

    /// <summary>True while the sender text input currently holds focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>True while voice speech input is actively recording.</summary>
    public bool IsRecording => _recording.Value;

    /// <summary>Current text value (controlled via <see cref="Value"/> or uncontrolled internal state).</summary>
    public string TextValue
    {
        get => Value ?? _uncontrolled.Value;
        set
        {
            if (Disabled || ReadOnly)
            {
                return;
            }
            var next = value ?? string.Empty;
            if (string.Equals(TextValue, next, StringComparison.Ordinal))
            {
                SyncModelFromCurrent();
                return;
            }
            if (Value is null)
            {
                _uncontrolled.Value = next;
            }
            SyncModelFromCurrent();
            OnChange?.Invoke(next);
        }
    }

    /// <summary>True when placeholder hint text is currently displayed.</summary>
    public bool IsShowingPlaceholder => string.IsNullOrEmpty(DisplayedTextRaw) && !string.IsNullOrEmpty(EffectivePlaceholder);

    private string EffectivePlaceholder => Placeholder ?? AmbientLocale.InputPlaceholder;

    private string DisplayedTextRaw
    {
        get
        {
            _ = _editVersion.Value;
            return EditModel.IsComposing ? EditModel.DisplayText : TextValue;
        }
    }

    private bool IsActionDisabled => Disabled || (!Loading && string.IsNullOrWhiteSpace(TextValue));

    private string ActionButtonText => Loading ? AmbientLocale.StopText : AmbientLocale.SendText;

    private string SpeechButtonText => IsRecording ? "REC" : "MIC";

    /// <summary>Submits the current non-empty prompt text via <see cref="OnSubmit"/>.</summary>
    public bool Submit()
    {
        if (Disabled || Loading)
        {
            return false;
        }
        var current = TextValue;
        if (string.IsNullOrWhiteSpace(current))
        {
            return false;
        }
        OnSubmit?.Invoke(current);
        return true;
    }

    /// <summary>Cancels the active streaming response via <see cref="OnCancel"/> when <see cref="Loading"/> is true.</summary>
    public bool Cancel()
    {
        if (Disabled || !Loading)
        {
            return false;
        }
        OnCancel?.Invoke();
        return true;
    }

    /// <summary>Toggles voice speech recording state and invokes <see cref="OnSpeechToggle"/>.</summary>
    public bool ToggleSpeech()
    {
        if (Disabled || !AllowSpeech)
        {
            return false;
        }
        var next = !_recording.Peek();
        _recording.Value = next;
        OnSpeechToggle?.Invoke(next);
        return next;
    }

    /// <summary>Clears the prompt input text when enabled and editable.</summary>
    public void Clear() => TextValue = string.Empty;

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        if (string.IsNullOrEmpty(_uncontrolled.Peek()) && !string.IsNullOrEmpty(DefaultValue))
        {
            _uncontrolled.Value = DefaultValue;
        }
        _uncontrolled.Attach(ref disposables);
        _focused.Attach(ref disposables);
        _recording.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        SyncModelFromCurrent();
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        if (!InputNode.IsNone)
        {
            var inputNode = InputNode;

            void OnModelTextChanged()
            {
                if (_suppressModelSync)
                {
                    return;
                }
                var next = EditModel.Text;
                if (Value is null)
                {
                    _uncontrolled.Value = next;
                }
                _editVersion.Value = _editVersion.Peek() + 1;
                OnChange?.Invoke(next);
            }

            void OnModelSelectionChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
                if (arena.IsAlive(inputNode))
                {
                    SyncCaretState(arena, inputNode, IsShowingPlaceholder);
                }
            }

            EditModel.TextChanged += OnModelTextChanged;
            EditModel.SelectionChanged += OnModelSelectionChanged;
            EditModel.CompositionChanged += OnModelSelectionChanged;
            AttachEffectiveImeBridge();

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                if (!EditModel.IsComposing)
                {
                    SyncModelFromCurrent();
                }
                var raw = EditModel.IsComposing ? EditModel.DisplayText : TextValue;
                var showingPlaceholder = string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(EffectivePlaceholder);
                var display = string.IsNullOrEmpty(raw) ? EffectivePlaceholder : raw;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    SyncCaretState(arena, inputNode, showingPlaceholder);
                    SemanticsTree.SetSemantics(
                        arena,
                        inputNode,
                        role: AriaRole ?? SemanticsRole.TextBox,
                        name: AriaLabel ?? EffectivePlaceholder,
                        value: EditModel.Text,
                        helpText: AriaHelpText,
                        isEnabled: !Disabled,
                        isFocusable: !Disabled,
                        isHidden: AriaHidden ? true : null);
                }
            }, scheduler));

            void HandleTextInput(RoutedEvent evt)
            {
                if (Disabled || ReadOnly || string.IsNullOrEmpty(evt.Text))
                {
                    return;
                }
                SyncModelFromCurrent();
                if (EditModel.HandleTextInput(evt.Text))
                {
                    evt.PreventDefault();
                }
            }

            void HandlePointerDown(RoutedEvent evt)
            {
                if (Disabled || !arena.IsAlive(inputNode))
                {
                    return;
                }
                SyncModelFromCurrent();
                var fontSize = arena.GetVisualStyle(inputNode).FontSize;
                if (fontSize <= 0f) fontSize = 14f;
                var cs = StyleResolver.GetComputedStyle(arena, inputNode);
                var lineHeightPx = cs.LineHeight > 0f ? fontSize * cs.LineHeight : MathF.Round(fontSize * 1.4f, MidpointRounding.AwayFromZero);
                var vp = OverlayPositioner.ComputeNodeViewportRect(arena, inputNode);
                ref var box = ref arena.GetBoxModel(inputNode);
                var localX = evt.PointerX - (vp.X + box.Border.Left + box.Padding.Left);
                var localY = evt.PointerY - (vp.Y + box.Border.Top + box.Padding.Top);
                var extend = (evt.Modifiers & KeyModifiers.Shift) != 0;
                _ = EditModel.MoveCaretToPoint(TextMeasurer, localX, localY, fontSize, lineHeightPx, extend, maxWidth: box.ContentBox.Width);
                SyncCaretState(arena, inputNode, IsShowingPlaceholder);
            }

            arena.AddEventListener(inputNode, EventKind.TextInput, HandleTextInput);
            arena.AddEventListener(inputNode, EventKind.PointerDown, HandlePointerDown);
            disposables.Add(new ActionDisposable(() =>
            {
                EditModel.TextChanged -= OnModelTextChanged;
                EditModel.SelectionChanged -= OnModelSelectionChanged;
                EditModel.CompositionChanged -= OnModelSelectionChanged;
                _imeSubscription?.Dispose();
                _imeSubscription = null;
                if (_focused.Peek()) (_attachedImeBridge ?? ImeBridge)?.EndTextInput();
                _attachedImeBridge = null;
                TextInputStateTable.TryGetFor(arena)?.Clear(arena, inputNode);
                if (arena.IsAlive(inputNode))
                {
                    arena.RemoveEventListener(inputNode, EventKind.TextInput, HandleTextInput);
                    arena.RemoveEventListener(inputNode, EventKind.PointerDown, HandlePointerDown);
                }
            }));
        }

        BindXThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var token = ResolveXToken(in theme, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void OnUnmounting()
    {
        InputNode = NodeId.None;
        ActionButtonNode = NodeId.None;
        SpeechButtonNode = NodeId.None;
        base.OnUnmounting();
    }

    private void SyncModelFromCurrent()
    {
        EditModel.IsReadOnly = Disabled || ReadOnly;
        var target = TextValue;
        if (string.Equals(EditModel.Text, target, StringComparison.Ordinal))
        {
            return;
        }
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
                () => ComputeViewportCaretRect(arena, node),
                isActive: () => _focused.Peek());
            if (_focused.Peek())
            {
                effective.BeginTextInput(ComputeViewportCaretRect(arena, node));
            }
        }
    }

    private LayoutRect ComputeViewportCaretRect(NodeArena arena, NodeId inputNode)
    {
        if (inputNode.IsNone || !arena.IsAlive(inputNode))
        {
            return new LayoutRect(0f, 0f, 1f, 16f);
        }
        var vp = OverlayPositioner.ComputeNodeViewportRect(arena, inputNode);
        ref var box = ref arena.GetBoxModel(inputNode);
        var fontSize = arena.GetVisualStyle(inputNode).FontSize;
        if (fontSize <= 0f) fontSize = 14f;
        var contentX = vp.X + box.Border.Left + box.Padding.Left;
        var contentY = vp.Y + box.Border.Top + box.Padding.Top;
        var lineHeight = MathF.Round(fontSize * 1.4f, MidpointRounding.AwayFromZero);
        var lineIndex = EditModel.GetDisplayCaretLineIndex();
        var caretX = EditModel.GetDisplayCaretX(TextMeasurer, fontSize);
        return new LayoutRect(contentX + caretX, contentY + (lineIndex * lineHeight), 1f, lineHeight);
    }

    private void SyncCaretState(NodeArena arena, NodeId inputNode, bool showingPlaceholder)
    {
        if (inputNode.IsNone || !arena.IsAlive(inputNode)) return;
        var caret = showingPlaceholder ? 0 : EditModel.DisplayCaretIndex;
        var selStart = showingPlaceholder ? 0 : (EditModel.IsComposing ? caret : EditModel.SelectionStart);
        var selEnd = showingPlaceholder ? 0 : (EditModel.IsComposing ? caret : EditModel.SelectionEnd);
        TextInputStateTable.For(arena).UpdateCaretAndSelection(
            arena,
            inputNode,
            caretIndex: caret,
            selectionStart: selStart,
            selectionEnd: selEnd,
            isShowingPlaceholder: showingPlaceholder,
            isReadOnly: ReadOnly,
            forceActivityBump: true);
    }

    private void HandleFocus()
    {
        if (Disabled)
        {
            return;
        }
        SyncModelFromCurrent();
        _focused.Value = true;
        if (MountedArena is { } arena && !InputNode.IsNone && arena.IsAlive(InputNode))
        {
            SyncCaretState(arena, InputNode, IsShowingPlaceholder);
            AttachEffectiveImeBridge();
            (_attachedImeBridge ?? ImeBridge)?.BeginTextInput(ComputeViewportCaretRect(arena, InputNode));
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
        if (Disabled)
        {
            return;
        }
        SyncModelFromCurrent();
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter && IsSubmitShortcut(evt.Modifiers))
        {
            if (Submit())
            {
                evt.PreventDefault();
            }
            return;
        }

        if (EditModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
        {
            evt.PreventDefault();
        }
    }

    private bool IsSubmitShortcut(KeyModifiers modifiers)
    {
        var shortcut = ResolveAmbientXContext()?.ShortcutKey ?? XShortcutKey.Enter;
        return shortcut switch
        {
            XShortcutKey.CtrlEnter => (modifiers & KeyModifiers.Control) != 0,
            XShortcutKey.MetaEnter => (modifiers & KeyModifiers.Meta) != 0,
            _ => (modifiers & (KeyModifiers.Shift | KeyModifiers.Alt)) == 0
        };
    }

    private void HandleActionClick()
    {
        if (Loading)
        {
            _ = Cancel();
        }
        else
        {
            _ = Submit();
        }
    }

    private void HandleSpeechClick()
    {
        _ = ToggleSpeech();
        if (MountedArena is { } arena && !InputNode.IsNone && arena.IsAlive(InputNode))
        {
            PortalOverlayManager.TryGetForArena(arena)?.FocusManager?.Focus(InputNode, FocusOrigin.Programmatic);
        }
    }
}
