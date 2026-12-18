using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design exact <see cref="decimal"/> numeric input (<c>ArcNumberField.wowui</c> + <c>ArcNumberField.wowui.cs</c>)
/// with increment/decrement stepper buttons, Up/Down arrow stepping, range clamping, and precision rounding.
/// </summary>
public partial class ArcNumberField : IArcFormStatusTarget, IArcFormDisabledTarget
{
    private readonly TextEditModel _editModel = new(isMultiline: false);
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private readonly ITextMeasurer _textMeasurer = EstimatedTextMeasurer.Instance;
    private IClipboard _clipboard = ArcTextEditHelper.DefaultSharedClipboard;
    private NodeId _inputNode = NodeId.None;
    private bool _isEditingRaw;
    private bool _suppressModelSync;

    /// <summary>Underlying text editing model.</summary>
    public TextEditModel EditModel => _editModel;

    /// <summary>Clipboard integration used by editing shortcuts.</summary>
    public IClipboard Clipboard
    {
        get => _clipboard;
        set => _clipboard = value ?? ArcTextEditHelper.DefaultSharedClipboard;
    }

    /// <summary>Inner <see cref="ElementTag.Input"/> node.</summary>
    public NodeId InputNode => _inputNode;

    /// <summary>True while the numeric input holds keyboard focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>True when placeholder hint text is displayed.</summary>
    public bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            return _isEditingRaw && _editModel.Text.Length == 0 && !string.IsNullOrEmpty(Placeholder);
        }
    }

    /// <summary>True when stepping upward is permitted.</summary>
    public bool CanIncrement => !Disabled && !ReadOnly && (!Max.HasValue || Value < Max.Value);

    /// <summary>True when stepping downward is permitted.</summary>
    public bool CanDecrement => !Disabled && !ReadOnly && (!Min.HasValue || Value > Min.Value);

    /// <summary>Formatted representation of <see cref="Value"/> honoring <see cref="Precision"/>.</summary>
    public string FormattedValue => FormatDecimal(Value, Precision);

    /// <summary>Increments <see cref="Value"/> by <see cref="Step"/> respecting <see cref="Max"/> and <see cref="Precision"/>.</summary>
    public void StepUp()
    {
        if (!CanIncrement) return;
        var delta = Step > 0m ? Step : 1m;
        SetClampedValue(Value + delta);
    }

    /// <summary>Decrements <see cref="Value"/> by <see cref="Step"/> respecting <see cref="Min"/> and <see cref="Precision"/>.</summary>
    public void StepDown()
    {
        if (!CanDecrement) return;
        var delta = Step > 0m ? Step : 1m;
        SetClampedValue(Value - delta);
    }

    /// <summary>Clamps, rounds, assigns <paramref name="next"/>, and invokes <see cref="OnChange"/> if changed.</summary>
    public void SetClampedValue(decimal next)
    {
        var clamped = ClampAndRound(next, Min, Max, Precision);
        _isEditingRaw = false;
        SyncModelText(FormatDecimal(clamped, Precision));
        if (clamped == Value)
        {
            _editVersion.Value = _editVersion.Peek() + 1;
            return;
        }
        Value = clamped;
        _editVersion.Value = _editVersion.Peek() + 1;
        OnChange?.Invoke(clamped);
    }

    /// <summary>Parses and commits the current raw draft text buffer.</summary>
    public bool CommitRawText()
    {
        _isEditingRaw = false;
        var raw = _editModel.Text.Trim();
        if (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
        {
            SetClampedValue(parsed);
            return true;
        }

        SyncModelText(FormatDecimal(Value, Precision));
        _editVersion.Value = _editVersion.Peek() + 1;
        return false;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _focused.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        SyncModelText(FormatDecimal(ClampAndRound(Value, Min, Max, Precision), Precision));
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
                _isEditingRaw = true;
                var raw = _editModel.Text.Trim();
                if (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
                {
                    var clamped = ClampAndRound(parsed, Min, Max, Precision);
                    if (clamped != Value)
                    {
                        Value = clamped;
                        OnChange?.Invoke(clamped);
                    }
                }
                _editVersion.Value = _editVersion.Peek() + 1;
            }

            void OnModelSelectionChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
                if (arena.IsAlive(inputNode))
                {
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, _editModel, IsShowingPlaceholder, ReadOnly, forceActivityBump: true);
                }
            }

            _editModel.TextChanged += OnModelTextChanged;
            _editModel.SelectionChanged += OnModelSelectionChanged;

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                var currentVal = Value;
                var precision = Precision;
                _ = ReadOnly;
                _ = Disabled;
                _editModel.IsReadOnly = Disabled || ReadOnly;

                if (!_isEditingRaw)
                {
                    SyncModelText(FormatDecimal(currentVal, precision));
                }

                var rawText = _editModel.Text;
                var showingPlaceholder = rawText.Length == 0 && !string.IsNullOrEmpty(Placeholder);
                var display = rawText.Length == 0 ? (Placeholder ?? string.Empty) : rawText;

                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, _editModel, showingPlaceholder, ReadOnly, forceActivityBump: true);
                    SyncInputSemantics(arena, inputNode);
                }
            }, scheduler));

            disposables.Add(new ActionDisposable(() =>
            {
                _editModel.TextChanged -= OnModelTextChanged;
                _editModel.SelectionChanged -= OnModelSelectionChanged;
                TextInputStateTable.TryGetFor(arena)?.Clear(arena, inputNode);
            }));
        }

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
    }

    private void SyncInputSemantics(NodeArena arena, NodeId inputNode)
    {
        SemanticsTree.SetSemantics(
            arena,
            inputNode,
            role: AriaRole ?? SemanticsRole.TextBox,
            name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "Number"),
            value: FormattedValue,
            helpText: AriaHelpText,
            isEnabled: !Disabled,
            isFocusable: !Disabled,
            isFocused: _focused.Peek(),
            isHidden: AriaHidden ? true : null);
    }

    private void SyncModelText(string formatted)
    {
        _editModel.IsReadOnly = Disabled || ReadOnly;
        if (string.Equals(_editModel.Text, formatted, StringComparison.Ordinal)) return;

        _suppressModelSync = true;
        try
        {
            _editModel.SetText(formatted);
        }
        finally
        {
            _suppressModelSync = false;
        }
    }

    private void HandleFocus()
    {
        if (Disabled) return;
        _focused.Value = true;
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        _ = CommitRawText();
    }

    private void HandleTextInput(RoutedEvent evt)
    {
        if (Disabled || ReadOnly || string.IsNullOrEmpty(evt.Text)) return;
        var filtered = ArcTextEditHelper.FilterChars(evt.Text, ArcTextEditHelper.IsNumericChar);
        if (filtered.Length > 0 && _editModel.HandleTextInput(filtered))
        {
            evt.PreventDefault();
        }
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Up)
        {
            evt.PreventDefault();
            StepUp();
            return;
        }
        if (key == VirtualKey.Down)
        {
            evt.PreventDefault();
            StepDown();
            return;
        }
        if (key == VirtualKey.Enter)
        {
            evt.PreventDefault();
            _ = CommitRawText();
            return;
        }
        if (key == VirtualKey.Escape)
        {
            evt.PreventDefault();
            _isEditingRaw = false;
            SyncModelText(FormatDecimal(Value, Precision));
            _editVersion.Value = _editVersion.Peek() + 1;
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
        ArcTextEditHelper.MoveCaretFromPointer(arena, _inputNode, _editModel, _textMeasurer, evt, IsShowingPlaceholder, ReadOnly);
    }

    private void HandleStepUpClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        StepUp();
    }

    private void HandleStepDownClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        StepDown();
    }

    private static decimal ClampAndRound(decimal value, decimal? min, decimal? max, int? precision)
    {
        var result = value;
        if (min.HasValue && result < min.Value) result = min.Value;
        if (max.HasValue && result > max.Value) result = max.Value;
        if (precision.HasValue)
        {
            var digits = Math.Clamp(precision.Value, 0, 28);
            result = Math.Round(result, digits, MidpointRounding.AwayFromZero);
        }
        return result;
    }

    private static string FormatDecimal(decimal value, int? precision)
    {
        if (precision.HasValue)
        {
            var digits = Math.Clamp(precision.Value, 0, 28);
            var fmt = string.Create(CultureInfo.InvariantCulture, $"F{digits}");
            return value.ToString(fmt, CultureInfo.InvariantCulture);
        }
        return value.ToString(CultureInfo.InvariantCulture);
    }
}
