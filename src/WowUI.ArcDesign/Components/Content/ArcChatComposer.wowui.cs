using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Attachment chip descriptor shown inside <see cref="ArcChatComposer"/>.</summary>
public sealed record ArcChatAttachment(string Id, string Name, string? Detail = null);

/// <summary>
/// Chat message composer bar (<c>ArcChatComposer.wowui</c> + <c>ArcChatComposer.wowui.cs</c>)
/// featuring an attachments strip, multiline <see cref="TextEditModel"/> input with Enter-to-send / Shift+Enter newline,
/// attach trigger, and primary Send / Stop generation toggle button.
/// </summary>
public partial class ArcChatComposer
{
    private readonly TextEditModel _editModel = new(isMultiline: true);
    private readonly ArcScopedState<string> _localText = new(string.Empty);
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private IClipboard? _explicitClipboard;
    private ITextMeasurer? _explicitTextMeasurer;
    private string _lastSyncedValue = string.Empty;
    private bool _suppressSync;

    /// <summary>Clipboard implementation for copy/cut/paste keyboard shortcuts (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard
    {
        get => _explicitClipboard ?? InputServicesAmbient.TryGetClipboard(MountedArena) ?? ArcTablesContentShared.DefaultClipboard;
        set => _explicitClipboard = value;
    }

    /// <summary>Text measurer used for pointer caret placement (defaults to ambient GPU text measurer when hosted).</summary>
    public ITextMeasurer TextMeasurer
    {
        get => ArcTextEditHelper.ResolveTextMeasurer(MountedArena, _explicitTextMeasurer);
        set => _explicitTextMeasurer = value;
    }

    /// <summary>Underlying <see cref="ElementTag.Input"/> node.</summary>
    public NodeId InputNode { get; private set; } = NodeId.None;

    /// <summary>Current draft message text.</summary>
    public string CurrentText => _localText.Value;

    /// <summary>True while the message input holds focus.</summary>
    public bool IsFocused => _focused.Value;

    internal IReadOnlyList<ArcChatAttachment> SafeAttachments => Attachments ?? [];

    internal bool CanSend => !Disabled && !Generating && (!string.IsNullOrWhiteSpace(_localText.Value) || SafeAttachments.Count > 0);

    internal bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            var raw = _editModel.IsComposing ? _editModel.DisplayText : _localText.Value;
            return string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
        }
    }

    /// <summary>Updates the draft message text programmatically and invokes <see cref="OnValueChange"/>.</summary>
    public void SetValue(string text)
    {
        if (Disabled) return;
        var next = text ?? string.Empty;
        if (string.Equals(_localText.Peek(), next, StringComparison.Ordinal))
        {
            SyncModelFromLocal();
            return;
        }
        _localText.Value = next;
        SyncModelFromLocal();
        OnValueChange?.Invoke(next);
    }

    /// <summary>Clears the draft message text.</summary>
    public void Clear() => SetValue(string.Empty);

    /// <summary>Submits the current draft via <see cref="OnSend"/> and clears the draft text.</summary>
    public void Send()
    {
        if (!CanSend) return;
        var payload = _localText.Peek();
        _localText.Value = string.Empty;
        SyncModelFromLocal();
        OnValueChange?.Invoke(string.Empty);
        OnSend?.Invoke(payload);
    }

    /// <summary>Invokes <see cref="OnStop"/> while <see cref="Generating"/> is active.</summary>
    public void Stop()
    {
        if (Disabled || !Generating) return;
        OnStop?.Invoke();
    }

    /// <summary>Requests removal of attachment <paramref name="id"/> via <see cref="OnRemoveAttachment"/>.</summary>
    public void RemoveAttachment(string id)
    {
        if (Disabled || string.IsNullOrEmpty(id)) return;
        OnRemoveAttachment?.Invoke(id);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _lastSyncedValue = Value ?? string.Empty;
        _localText.Value = _lastSyncedValue;
        _localText.Attach(ref disposables);
        _focused.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        SyncModelFromLocal();
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            var next = Value ?? string.Empty;
            if (!string.Equals(next, _lastSyncedValue, StringComparison.Ordinal))
            {
                _lastSyncedValue = next;
                _localText.Value = next;
                SyncModelFromLocal();
            }
        }, scheduler));

        if (!InputNode.IsNone)
        {
            var inputNode = InputNode;

            void OnModelTextChanged()
            {
                if (_suppressSync) return;
                var next = _editModel.Text;
                _localText.Value = next;
                _editVersion.Value = _editVersion.Peek() + 1;
                OnValueChange?.Invoke(next);
            }

            void OnModelSelectionChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
                if (arena.IsAlive(inputNode))
                {
                    ArcTablesContentShared.SyncTextInputCaret(arena, inputNode, _editModel, IsShowingPlaceholder, Disabled, forceActivityBump: true);
                }
            }

            void OnTextInput(RoutedEvent evt)
            {
                if (Disabled || string.IsNullOrEmpty(evt.Text)) return;
                SyncModelFromLocal();
                if (_editModel.HandleTextInput(evt.Text))
                {
                    evt.PreventDefault();
                }
            }

            void OnPointerDown(RoutedEvent evt)
            {
                if (Disabled) return;
                SyncModelFromLocal();
                ArcTextEditHelper.MoveCaretFromPointer(arena, inputNode, _editModel, TextMeasurer, evt, IsShowingPlaceholder, Disabled);
            }

            _editModel.TextChanged += OnModelTextChanged;
            _editModel.SelectionChanged += OnModelSelectionChanged;
            _editModel.CompositionChanged += OnModelSelectionChanged;
            arena.AddEventListener(inputNode, EventKind.TextInput, OnTextInput);
            arena.AddEventListener(inputNode, EventKind.PointerDown, OnPointerDown);

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                _editModel.IsReadOnly = Disabled;
                if (!_editModel.IsComposing) SyncModelFromLocal();
                var raw = _editModel.IsComposing ? _editModel.DisplayText : _localText.Value;
                var placeholder = Placeholder ?? string.Empty;
                var showingPlaceholder = string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(placeholder);
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, showingPlaceholder ? placeholder : raw);
                    ArcTablesContentShared.SyncTextInputCaret(arena, inputNode, _editModel, showingPlaceholder, Disabled);
                }
            }, scheduler));

            disposables.Add(new ActionDisposable(() =>
            {
                _editModel.TextChanged -= OnModelTextChanged;
                _editModel.SelectionChanged -= OnModelSelectionChanged;
                _editModel.CompositionChanged -= OnModelSelectionChanged;
                TextInputStateTable.TryGetFor(arena)?.Clear(arena, inputNode);
                if (arena.IsAlive(inputNode))
                {
                    arena.RemoveEventListener(inputNode, EventKind.TextInput, OnTextInput);
                    arena.RemoveEventListener(inputNode, EventKind.PointerDown, OnPointerDown);
                }
            }));
        }

        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Chat Composer", isEnabled: !Disabled);
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    private void SyncModelFromLocal()
    {
        _editModel.IsReadOnly = Disabled;
        var target = _localText.Peek();
        if (string.Equals(_editModel.Text, target, StringComparison.Ordinal)) return;
        _suppressSync = true;
        try
        {
            _editModel.SetText(target);
        }
        finally
        {
            _suppressSync = false;
        }
    }

    private void HandleAttachClick()
    {
        if (Disabled || Generating) return;
        OnAttach?.Invoke();
    }

    private void HandleFocus()
    {
        if (Disabled) return;
        SyncModelFromLocal();
        _focused.Value = true;
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        _editModel.EndComposition();
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        SyncModelFromLocal();
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter && (evt.Modifiers & KeyModifiers.Shift) == 0)
        {
            evt.PreventDefault();
            if (!Generating)
            {
                Send();
            }
            return;
        }

        if (_editModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
        {
            evt.PreventDefault();
        }
    }
}
