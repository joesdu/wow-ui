using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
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
    private readonly TextEditModel _editModel = new(isMultiline: true);
    private readonly ScopedState<string> _uncontrolled = new(string.Empty);
    private readonly ScopedState<bool> _focused = new(false);
    private readonly ScopedState<bool> _recording = new(false);
    private readonly ScopedState<int> _editVersion = new(0);
    private IClipboard? _clipboard;
    private NodeId _inputNode = NodeId.None;
    private NodeId _actionBtnNode = NodeId.None;
    private NodeId _speechBtnNode = NodeId.None;
    private bool _suppressModelSync;

    /// <summary>Underlying grapheme-safe text editing model.</summary>
    public TextEditModel EditModel => _editModel;

    /// <summary>Clipboard integration used by Ctrl+C / Ctrl+X / Ctrl+V (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard
    {
        get => _clipboard ?? InputServicesAmbient.TryGetClipboard(MountedArena) ?? AntInput.DefaultSharedClipboard;
        set => _clipboard = value;
    }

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
    public NodeId InputNode => _inputNode;

    /// <summary>Primary submit / stop action button node.</summary>
    public NodeId ActionButtonNode => _actionBtnNode;

    /// <summary>Optional speech toggle button node when <see cref="AllowSpeech"/> is enabled.</summary>
    public NodeId SpeechButtonNode => _speechBtnNode;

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
            return _editModel.IsComposing ? _editModel.DisplayText : TextValue;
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

        if (!_inputNode.IsNone)
        {
            var inputNode = _inputNode;

            void OnModelTextChanged()
            {
                if (_suppressModelSync)
                {
                    return;
                }
                var next = _editModel.Text;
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
            }

            _editModel.TextChanged += OnModelTextChanged;
            _editModel.SelectionChanged += OnModelSelectionChanged;
            _editModel.CompositionChanged += OnModelSelectionChanged;

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                if (!_editModel.IsComposing)
                {
                    SyncModelFromCurrent();
                }
                var raw = _editModel.IsComposing ? _editModel.DisplayText : TextValue;
                var display = string.IsNullOrEmpty(raw) ? EffectivePlaceholder : raw;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    SemanticsTree.SetSemantics(
                        arena,
                        inputNode,
                        role: AriaRole ?? SemanticsRole.TextBox,
                        name: AriaLabel ?? EffectivePlaceholder,
                        value: _editModel.Text,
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
                if (_editModel.HandleTextInput(evt.Text))
                {
                    evt.PreventDefault();
                }
            }

            arena.AddEventListener(inputNode, EventKind.TextInput, HandleTextInput);
            disposables.Add(new ActionDisposable(() =>
            {
                _editModel.TextChanged -= OnModelTextChanged;
                _editModel.SelectionChanged -= OnModelSelectionChanged;
                _editModel.CompositionChanged -= OnModelSelectionChanged;
                if (arena.IsAlive(inputNode))
                {
                    arena.RemoveEventListener(inputNode, EventKind.TextInput, HandleTextInput);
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
        _inputNode = NodeId.None;
        _actionBtnNode = NodeId.None;
        _speechBtnNode = NodeId.None;
        base.OnUnmounting();
    }

    private void SyncModelFromCurrent()
    {
        _editModel.IsReadOnly = Disabled || ReadOnly;
        var target = TextValue;
        if (string.Equals(_editModel.Text, target, StringComparison.Ordinal))
        {
            return;
        }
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
        if (Disabled)
        {
            return;
        }
        SyncModelFromCurrent();
        _focused.Value = true;
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        _editModel.EndComposition();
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

        if (_editModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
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

    private void HandleSpeechClick() => _ = ToggleSpeech();
}
