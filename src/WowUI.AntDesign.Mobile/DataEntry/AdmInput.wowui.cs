using WowUI.Controls;
using WowUI.Core;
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
    private bool _syncing;

    /// <summary>Reactive two-way text value mirrored to the underlying <c>input</c> element.</summary>
    public Signal<string> BoundValue { get; } = new(string.Empty);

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
        disposables.Add(new ReactiveEffect(() =>
        {
            _editModel.IsReadOnly = ReadOnly || Disabled;
            _editModel.MaxLength = MaxLength;
            var extVal = Value ?? string.Empty;
            if (!_syncing && !string.Equals(extVal, BoundValue.Value, StringComparison.Ordinal))
            {
                ApplyNormalizedValue(extVal, fireChange: false);
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            var current = BoundValue.Value ?? string.Empty;
            if (_syncing) return;
            if (Disabled || ReadOnly)
            {
                _syncing = true;
                try { BoundValue.Value = _editModel.Text; }
                finally { _syncing = false; }
                return;
            }

            if (!string.Equals(current, _editModel.Text, StringComparison.Ordinal))
            {
                ApplyNormalizedValue(current, fireChange: true);
            }
        }, scheduler));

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
