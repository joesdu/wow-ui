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
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private IClipboard? _explicitClipboard;
    private ITextMeasurer? _explicitTextMeasurer;
    private bool _isEditingRaw;
    private bool _suppressModelSync;

    /// <summary>Underlying text editing model.</summary>
    public TextEditModel EditModel { get; } = new(isMultiline: false);

    /// <summary>Clipboard integration used by editing shortcuts (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard
    {
        get => ArcTextEditHelper.ResolveClipboard(MountedArena, _explicitClipboard);
        set => _explicitClipboard = value;
    }

    /// <summary>Text measurer for pointer caret placement (defaults to ambient GPU text measurer when hosted).</summary>
    public ITextMeasurer TextMeasurer
    {
        get => ArcTextEditHelper.ResolveTextMeasurer(MountedArena, _explicitTextMeasurer);
        set => _explicitTextMeasurer = value;
    }

    /// <summary>Inner <see cref="ElementTag.Input"/> node.</summary>
    public NodeId InputNode { get; private set; } = NodeId.None;

    /// <summary>True while the numeric input holds keyboard focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>True when placeholder hint text is displayed.</summary>
    public bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            return _isEditingRaw && EditModel.Text.Length == 0 && !string.IsNullOrEmpty(Placeholder);
        }
    }

    /// <summary>True when stepping upward is permitted.</summary>
    public bool CanIncrement
    {
        get
        {
            if (Disabled || ReadOnly) return false;
            ResolveEffectiveBounds(Min, Max, Precision, out _, out var effMax);
            return !effMax.HasValue || Value < effMax.Value;
        }
    }

    /// <summary>True when stepping downward is permitted.</summary>
    public bool CanDecrement
    {
        get
        {
            if (Disabled || ReadOnly) return false;
            ResolveEffectiveBounds(Min, Max, Precision, out var effMin, out _);
            return !effMin.HasValue || Value > effMin.Value;
        }
    }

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
        var raw = EditModel.Text.Trim();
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
        var inputNode = InputNode;
        var scheduler = ReactiveScheduler.Current;

        if (!inputNode.IsNone)
        {
            void OnModelTextChanged()
            {
                if (_suppressModelSync) return;
                _isEditingRaw = true;
                var raw = EditModel.Text.Trim();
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
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, EditModel, IsShowingPlaceholder, ReadOnly, forceActivityBump: true);
                }
            }

            EditModel.TextChanged += OnModelTextChanged;
            EditModel.SelectionChanged += OnModelSelectionChanged;

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                var currentVal = Value;
                var precision = Precision;
                _ = ReadOnly;
                _ = Disabled;
                EditModel.IsReadOnly = Disabled || ReadOnly;

                if (!_isEditingRaw)
                {
                    SyncModelText(FormatDecimal(currentVal, precision));
                }

                var rawText = EditModel.Text;
                var showingPlaceholder = rawText.Length == 0 && !string.IsNullOrEmpty(Placeholder);
                var display = rawText.Length == 0 ? (Placeholder ?? string.Empty) : rawText;

                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, EditModel, showingPlaceholder, ReadOnly, forceActivityBump: true);
                    SyncInputSemantics(arena, inputNode);
                }
            }, scheduler));

            disposables.Add(new ActionDisposable(() =>
            {
                EditModel.TextChanged -= OnModelTextChanged;
                EditModel.SelectionChanged -= OnModelSelectionChanged;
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
        if (!InputNode.IsNone && arena.IsAlive(InputNode))
        {
            SyncInputSemantics(arena, InputNode);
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
        EditModel.IsReadOnly = Disabled || ReadOnly;
        if (string.Equals(EditModel.Text, formatted, StringComparison.Ordinal)) return;

        _suppressModelSync = true;
        try
        {
            EditModel.SetText(formatted);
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
        if (filtered.Length > 0 && EditModel.HandleTextInput(filtered))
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

        if (EditModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
        {
            evt.PreventDefault();
        }
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (Disabled || MountedArena is not { } arena || InputNode.IsNone) return;
        ArcTextEditHelper.MoveCaretFromPointer(arena, InputNode, EditModel, TextMeasurer, evt, IsShowingPlaceholder, ReadOnly);
    }

    private void HandleStepUpClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        StepUp();
        ArcTextEditHelper.RefocusInput(MountedArena, InputNode);
    }

    private void HandleStepDownClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        StepDown();
        ArcTextEditHelper.RefocusInput(MountedArena, InputNode);
    }

    private static void ResolveEffectiveBounds(
        decimal? min,
        decimal? max,
        int? precision,
        out decimal? effectiveMin,
        out decimal? effectiveMax)
    {
        if (min.HasValue && max.HasValue && min.Value > max.Value)
        {
            (min, max) = (max, min);
        }

        if (precision.HasValue)
        {
            var digits = Math.Clamp(precision.Value, 0, 28);
            var gridMin = min.HasValue ? Math.Round(min.Value, digits, MidpointRounding.ToPositiveInfinity) : (decimal?)null;
            var gridMax = max.HasValue ? Math.Round(max.Value, digits, MidpointRounding.ToNegativeInfinity) : (decimal?)null;
            if (!gridMin.HasValue || !gridMax.HasValue || gridMin.Value <= gridMax.Value)
            {
                effectiveMin = gridMin;
                effectiveMax = gridMax;
                return;
            }
        }

        effectiveMin = min;
        effectiveMax = max;
    }

    private static decimal ClampAndRound(decimal value, decimal? min, decimal? max, int? precision)
    {
        ResolveEffectiveBounds(min, max, precision, out var effMin, out var effMax);
        var result = value;
        if (effMin.HasValue && result < effMin.Value) result = effMin.Value;
        if (effMax.HasValue && result > effMax.Value) result = effMax.Value;
        if (precision.HasValue)
        {
            var digits = Math.Clamp(precision.Value, 0, 28);
            result = Math.Round(result, digits, MidpointRounding.AwayFromZero);
            if (effMin.HasValue && result < effMin.Value) result = effMin.Value;
            if (effMax.HasValue && result > effMax.Value) result = effMax.Value;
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
