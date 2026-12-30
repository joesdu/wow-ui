using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Input.Search (<c>AntInputSearch.wowui</c> + <c>AntInputSearch.wowui.cs</c>) backed by <see cref="TextEditModel"/>, <see cref="IClipboard"/>, and <see cref="IImeBridge"/>.</summary>
public partial class AntInputSearch : IAntFormStatusTarget
{
    private readonly ScopedState<AntFormStatus> _status = new(AntFormStatus.Default);

    /// <summary>Validation status highlight (<c>Default</c>, <c>Warning</c>, or <c>Error</c>).</summary>
    public AntFormStatus Status
    {
        get => _status.Value;
        set => _status.Value = value;
    }

    private AntFormStatus EffectiveStatus => _status.Value;

    private AntButtonSize ButtonSize => Size switch
    {
        AntControlSize.Small => AntButtonSize.Small,
        AntControlSize.Large => AntButtonSize.Large,
        _ => AntButtonSize.Middle
    };

    private readonly ScopedState<string> _uncontrolled = new(string.Empty);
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

    /// <summary>True while the inner search input holds focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>True when placeholder hint text is currently displayed.</summary>
    public bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            var raw = EditModel.IsComposing ? EditModel.DisplayText : Query;
            return string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
        }
    }

    public string Query
    {
        get => Value ?? _uncontrolled.Value;
        set
        {
            if (Disabled) return;
            var next = value ?? string.Empty;
            if (string.Equals(Query, next, StringComparison.Ordinal))
            {
                SyncModelFromCurrent();
                return;
            }
            if (Value is null) _uncontrolled.Value = next;
            SyncModelFromCurrent();
            OnChange?.Invoke(next);
        }
    }

    public void SubmitSearch()
    {
        if (Disabled || Loading) return;
        OnSearch?.Invoke(Query);
    }

    public void Clear()
    {
        if (Disabled || Loading) return;
        Query = string.Empty;
        OnSearch?.Invoke(string.Empty);
    }

    // Only the clear button returns focus to the field; Clear() may be called while the user is typing elsewhere.
    private void HandleClearClick()
    {
        Clear();
        AntInputEditHelper.RefocusInput(MountedArena, InputNode);
    }

    private void SyncModelFromCurrent()
    {
        EditModel.IsReadOnly = Disabled;
        var target = Query;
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

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        SyncModelFromCurrent();
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter && (evt.Modifiers & (KeyModifiers.Control | KeyModifiers.Alt)) == 0)
        {
            evt.PreventDefault();
            SubmitSearch();
            return;
        }

        if (EditModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
        {
            evt.PreventDefault();
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolled.Value = DefaultValue ?? string.Empty;
        _uncontrolled.Attach(ref disposables);
        _focused.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        _status.Attach(ref disposables);
        SyncModelFromCurrent();
    }

    private void HandleFocus()
    {
        if (Disabled) return;
        SyncModelFromCurrent();
        _focused.Value = true;
        if (MountedArena is { } arena && !InputNode.IsNone && arena.IsAlive(InputNode))
        {
            AntInputEditHelper.SyncCaretState(arena, InputNode, EditModel, IsShowingPlaceholder, isReadOnly: false, forceActivityBump: true);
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
                    AntInputEditHelper.SyncCaretState(arena, inputNode, EditModel, IsShowingPlaceholder, isReadOnly: false, forceActivityBump: true);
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
                var raw = EditModel.IsComposing ? EditModel.DisplayText : Query;
                var showingPlaceholder = string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
                var display = string.IsNullOrEmpty(raw) ? (Placeholder ?? string.Empty) : raw;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    AntInputEditHelper.SyncCaretState(arena, inputNode, EditModel, showingPlaceholder, isReadOnly: false, forceActivityBump: true);
                    SemanticsTree.SetSemantics(
                        arena,
                        inputNode,
                        role: AriaRole ?? SemanticsRole.TextBox,
                        name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "Search"),
                        value: EditModel.Text,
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
                AntInputEditHelper.MoveCaretFromPointer(arena, inputNode, EditModel, TextMeasurer, evt, IsShowingPlaceholder, isReadOnly: false);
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
