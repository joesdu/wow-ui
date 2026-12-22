using WowUI.Controls;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Input keyboard / masking hint for <see cref="AdmInput"/>.</summary>
public enum AdmInputType : byte
{
    /// <summary>Plain single-line text.</summary>
    Text = 0,

    /// <summary>Masked password text.</summary>
    Password = 1,

    /// <summary>Numeric keypad hint.</summary>
    Number = 2,

    /// <summary>Telephone keypad hint.</summary>
    Tel = 3,

    /// <summary>Email address hint.</summary>
    Email = 4
}

/// <summary>
/// Ant Design Mobile v5 single-line Input component (C+D <c>@component</c>) backed by <see cref="TextEditModel"/>,
/// two-way reactive value binding, clear button, <see cref="MaxLength"/> enforcement, and Enter-key submission.
/// </summary>
public partial class AdmInput
{
    private readonly TextEditModel _editModel = new(isMultiline: false);
    private NodeId _inputNode = NodeId.None;
    private bool _syncing;

    /// <summary>Reactive two-way text value mirrored to the underlying <c>input</c> element.</summary>
    public Signal<string> BoundValue { get; } = new(string.Empty);

    /// <summary>Live IME composing (preedit) string displayed inline while the OS input method is composing.</summary>
    public Signal<string> ComposingPreview { get; } = new(string.Empty);

    /// <summary>Underlying <c>&lt;input&gt;</c> node handle.</summary>
    public NodeId InputNode => _inputNode;

    /// <summary>Underlying grapheme-safe <see cref="TextEditModel"/> supporting selection, Undo/Redo, and IME.</summary>
    public TextEditModel EditModel => _editModel;

    /// <inheritdoc />
    public override ComponentStyleKey EffectiveStyleKey => StyleKey;

    /// <summary>Programmatically updates the input text, respecting <see cref="MaxLength"/>, <see cref="ReadOnly"/>, and <see cref="Disabled"/>.</summary>
    public void SetInputValue(string? nextValue)
    {
        if (Disabled || ReadOnly) return;
        ApplyNormalizedValue(nextValue ?? string.Empty, fireChange: true);
    }

    /// <summary>Clears the input text and invokes <see cref="OnClear"/> and <see cref="OnChange"/>.</summary>
    public void Clear()
    {
        if (Disabled || ReadOnly) return;
        ApplyNormalizedValue(string.Empty, fireChange: true);
        OnClear?.Invoke();
    }

    /// <summary>Triggers Enter-key submission when enabled.</summary>
    public void SubmitEnter()
    {
        if (Disabled) return;
        OnEnterPress?.Invoke();
    }

    /// <inheritdoc />
    public override void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = ResolveThemeToken(in theme, out var patchHash);
        var sheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        if (sheet is not null)
        {
            ActiveStyleSheet = sheet;
            var root = ActiveRootNode;
            if (!root.IsNone && arena.IsAlive(root))
            {
                StyleResolver.ResolveTree(arena, root);
            }
        }
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        _editModel.IsReadOnly = ReadOnly || Disabled;
        _editModel.MaxLength = MaxLength;
        _editModel.SetText(Value ?? string.Empty);
        BoundValue.Value = _editModel.Text;

        var scheduler = ReactiveScheduler.Current;
        var inputNode = _inputNode;

        void SyncInputVisualText()
        {
            if (inputNode.IsNone || !arena.IsAlive(inputNode)) return;
            var raw = BoundValue.Peek() ?? string.Empty;
            var preedit = ComposingPreview.Peek() ?? string.Empty;
            var combined = preedit.Length > 0 ? raw + preedit : raw;
            var display = Type == AdmInputType.Password ? new string('\u2022', combined.Length) : combined;
            arena.SetText(inputNode, display);
        }

        // Effect 1: External Value / Type / MaxLength / ReadOnly / Disabled prop changes -> sync model & visual text.
        // Uses BoundValue.Peek() so internal typing updates to BoundValue never loop back and overwrite with stale Value.
        disposables.Add(new ReactiveEffect(() =>
        {
            _editModel.IsReadOnly = ReadOnly || Disabled;
            _editModel.MaxLength = MaxLength;
            var extVal = Value ?? string.Empty;
            _ = Type;
            if (!_syncing && !string.Equals(extVal, BoundValue.Peek(), StringComparison.Ordinal))
            {
                ApplyNormalizedValue(extVal, fireChange: false);
            }
            SyncInputVisualText();
        }, scheduler));

        // Effect 2: Direct BoundValue signal updates -> sync model, Value prop, visual text & OnChange.
        disposables.Add(new ReactiveEffect(() =>
        {
            var current = BoundValue.Value ?? string.Empty;
            if (_syncing)
            {
                SyncInputVisualText();
                return;
            }
            if (Disabled || ReadOnly)
            {
                _syncing = true;
                try { BoundValue.Value = _editModel.Text; }
                finally { _syncing = false; }
                SyncInputVisualText();
                return;
            }

            if (!string.Equals(current, _editModel.Text, StringComparison.Ordinal))
            {
                ApplyNormalizedValue(current, fireChange: true);
            }
            SyncInputVisualText();
        }, scheduler));

        if (!inputNode.IsNone && arena.IsAlive(inputNode))
        {
            void OnTextInput(RoutedEvent evt)
            {
                if (Disabled || ReadOnly) return;
                var incoming = evt.Text ?? string.Empty;
                var current = _editModel.Text;
                var next = evt.IsIncrementalTextInput ? current + incoming : incoming;
                ApplyNormalizedValue(next, fireChange: true);
                SyncInputVisualText();
                TextInputStateTable.For(arena).NotifyCaretActivity(arena, inputNode);
                evt.PreventDefault();
            }

            void OnKeyDown(RoutedEvent evt)
            {
                if (Disabled) return;
                var key = (VirtualKey)evt.KeyCode;
                if (key == VirtualKey.Enter)
                {
                    SubmitEnter();
                    evt.PreventDefault();
                    return;
                }

                if (key == VirtualKey.Backspace && !ReadOnly)
                {
                    var current = _editModel.Text;
                    if (current.Length > 0)
                    {
                        var trimLen = current.Length >= 2 && char.IsLowSurrogate(current[^1]) && char.IsHighSurrogate(current[^2]) ? 2 : 1;
                        ApplyNormalizedValue(current[..^trimLen], fireChange: true);
                        SyncInputVisualText();
                        TextInputStateTable.For(arena).NotifyCaretActivity(arena, inputNode);
                    }
                    evt.PreventDefault();
                }
            }

            arena.AddEventListener(inputNode, EventKind.TextInput, OnTextInput);
            arena.AddEventListener(inputNode, EventKind.KeyDown, OnKeyDown);

            IImeBridge? imeBridge = InputServicesAmbient.TryGetImeBridge(arena);
            Action<ImeCompositionUpdate>? onImeUpdate = null;
            Action? onImeEnd = null;
            if (imeBridge is not null)
            {
                onImeUpdate = update =>
                {
                    if (Disabled || ReadOnly || inputNode.IsNone || !arena.IsAlive(inputNode)) return;
                    if ((arena.GetState(inputNode) & ElementStateFlags.Focus) == 0) return;
                    ComposingPreview.Value = update.Text ?? string.Empty;
                    SyncInputVisualText();
                    TextInputStateTable.For(arena).NotifyCaretActivity(arena, inputNode);
                };
                onImeEnd = () =>
                {
                    if (ComposingPreview.Peek().Length == 0) return;
                    ComposingPreview.Value = string.Empty;
                    SyncInputVisualText();
                };
                imeBridge.CompositionUpdated += onImeUpdate;
                imeBridge.CompositionEnded += onImeEnd;
            }

            disposables.Add(new ActionDisposable(() =>
            {
                if (imeBridge is not null)
                {
                    if (onImeUpdate is not null) imeBridge.CompositionUpdated -= onImeUpdate;
                    if (onImeEnd is not null) imeBridge.CompositionEnded -= onImeEnd;
                }
                ComposingPreview.Value = string.Empty;
                if (arena.IsAlive(inputNode))
                {
                    arena.RemoveEventListener(inputNode, EventKind.TextInput, OnTextInput);
                    arena.RemoveEventListener(inputNode, EventKind.KeyDown, OnKeyDown);
                }
                _inputNode = NodeId.None;
            }));
        }

        InitializeAdmRoot(
            arena,
            rootNode,
            ref disposables,
            defaultRole: SemanticsRole.TextBox,
            defaultNameGetter: () => Placeholder,
            valueGetter: () => Type == AdmInputType.Password ? new string('\u2022', BoundValue.Value.Length) : BoundValue.Value,
            enabledGetter: () => !Disabled);
    }

    private void ApplyNormalizedValue(string raw, bool fireChange)
    {
        _syncing = true;
        try
        {
            _editModel.MaxLength = MaxLength;
            _editModel.SetText(raw);
            var normalized = _editModel.Text;
            BoundValue.Value = normalized;
            Value = normalized;
        }
        finally
        {
            _syncing = false;
        }

        if (fireChange)
        {
            OnChange?.Invoke(_editModel.Text);
        }
    }
}
