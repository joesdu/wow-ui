using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design currency-formatted <see cref="decimal"/> input (<c>ArcMoneyInput.wowui</c> + <c>ArcMoneyInput.wowui.cs</c>)
/// pairing a currency symbol prefix, exact decimal precision formatting, currency code badge, and keyboard stepping.
/// </summary>
public partial class ArcMoneyInput : IArcFormStatusTarget, IArcFormDisabledTarget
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

    /// <summary>True while the money input holds focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>True when placeholder hint text is shown.</summary>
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
            return !effMax.HasValue || Amount < effMax.Value;
        }
    }

    /// <summary>True when stepping downward is permitted.</summary>
    public bool CanDecrement
    {
        get
        {
            if (Disabled || ReadOnly) return false;
            ResolveEffectiveBounds(Min, Max, Precision, out var effMin, out _);
            return !effMin.HasValue || Amount > effMin.Value;
        }
    }

    /// <summary>Formatted amount including <see cref="CurrencySymbol"/> (e.g. <c>"$1,234.50"</c>).</summary>
    public string FormattedAmount
    {
        get
        {
            var digits = Math.Clamp(Precision, 0, 8);
            var num = Amount.ToString(FormatSpecifier('N', digits), CultureInfo.InvariantCulture);
            return $"{CurrencySymbol}{num}";
        }
    }

    /// <summary>Clamps, rounds, assigns <paramref name="next"/>, and invokes <see cref="OnChange"/> if changed.</summary>
    public void SetAmount(decimal next)
    {
        var clamped = ClampAndRound(next, Min, Max, Precision);
        _isEditingRaw = false;
        SyncModelText(FormatDisplay(clamped, Precision, _focused.Peek()));
        if (clamped == Amount)
        {
            _editVersion.Value = _editVersion.Peek() + 1;
            return;
        }
        Amount = clamped;
        _editVersion.Value = _editVersion.Peek() + 1;
        OnChange?.Invoke(clamped);
    }

    /// <summary>Increments <see cref="Amount"/> by <see cref="Step"/>.</summary>
    public void StepUp()
    {
        if (!CanIncrement) return;
        SetAmount(Amount + (Step > 0m ? Step : 1m));
    }

    /// <summary>Decrements <see cref="Amount"/> by <see cref="Step"/>.</summary>
    public void StepDown()
    {
        if (!CanDecrement) return;
        SetAmount(Amount - (Step > 0m ? Step : 1m));
    }

    /// <summary>Parses and commits the live draft text buffer.</summary>
    public bool CommitRawText()
    {
        _isEditingRaw = false;
        if (TryParseAmount(EditModel.Text, CurrencySymbol, out var parsed))
        {
            SetAmount(parsed);
            return true;
        }

        SyncModelText(FormatDisplay(Amount, Precision, _focused.Peek()));
        _editVersion.Value = _editVersion.Peek() + 1;
        return false;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _focused.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        SyncModelText(FormatDisplay(ClampAndRound(Amount, Min, Max, Precision), Precision, focused: false));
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
                if (TryParseAmount(EditModel.Text, CurrencySymbol, out var parsed))
                {
                    var clamped = ClampAndRound(parsed, Min, Max, Precision);
                    if (clamped != Amount)
                    {
                        Amount = clamped;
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
                var currentAmount = Amount;
                var precision = Precision;
                var isFocused = _focused.Value;
                _ = ReadOnly;
                _ = Disabled;
                EditModel.IsReadOnly = Disabled || ReadOnly;

                if (!_isEditingRaw)
                {
                    SyncModelText(FormatDisplay(currentAmount, precision, isFocused));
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
            name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : $"Amount ({CurrencyCode})"),
            value: FormattedAmount,
            helpText: AriaHelpText,
            isEnabled: !Disabled,
            isFocusable: !Disabled,
            isFocused: _focused.Peek(),
            isHidden: AriaHidden ? true : null);
    }

    private void SyncModelText(string text)
    {
        EditModel.IsReadOnly = Disabled || ReadOnly;
        if (string.Equals(EditModel.Text, text, StringComparison.Ordinal)) return;

        _suppressModelSync = true;
        try
        {
            EditModel.SetText(text);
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
        SyncModelText(FormatDisplay(Amount, Precision, focused: true));
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        _ = CommitRawText();
    }

    private void HandleTextInput(RoutedEvent evt)
    {
        if (Disabled || ReadOnly || string.IsNullOrEmpty(evt.Text)) return;
        var filtered = ArcTextEditHelper.FilterChars(evt.Text, static c => ArcTextEditHelper.IsNumericChar(c) || c == ',');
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
            SyncModelText(FormatDisplay(Amount, Precision, _focused.Peek()));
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

    private static bool TryParseAmount(string raw, string? symbol, out decimal parsed)
    {
        var cleaned = (raw ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(symbol) && cleaned.StartsWith(symbol, StringComparison.Ordinal))
        {
            cleaned = cleaned[symbol.Length..].Trim();
        }
        cleaned = cleaned.Replace(",", string.Empty, StringComparison.Ordinal);
        return decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out parsed);
    }

    private static void ResolveEffectiveBounds(
        decimal? min,
        decimal? max,
        int precision,
        out decimal? effectiveMin,
        out decimal? effectiveMax)
    {
        if (min.HasValue && max.HasValue && min.Value > max.Value)
        {
            (min, max) = (max, min);
        }

        var digits = Math.Clamp(precision, 0, 8);
        var gridMin = min.HasValue ? Math.Round(min.Value, digits, MidpointRounding.ToPositiveInfinity) : (decimal?)null;
        var gridMax = max.HasValue ? Math.Round(max.Value, digits, MidpointRounding.ToNegativeInfinity) : (decimal?)null;
        if (!gridMin.HasValue || !gridMax.HasValue || gridMin.Value <= gridMax.Value)
        {
            effectiveMin = gridMin;
            effectiveMax = gridMax;
            return;
        }

        effectiveMin = min;
        effectiveMax = max;
    }

    private static decimal ClampAndRound(decimal value, decimal? min, decimal? max, int precision)
    {
        ResolveEffectiveBounds(min, max, precision, out var effMin, out var effMax);
        var result = value;
        if (effMin.HasValue && result < effMin.Value) result = effMin.Value;
        if (effMax.HasValue && result > effMax.Value) result = effMax.Value;
        var digits = Math.Clamp(precision, 0, 8);
        result = Math.Round(result, digits, MidpointRounding.AwayFromZero);
        if (effMin.HasValue && result < effMin.Value) result = effMin.Value;
        if (effMax.HasValue && result > effMax.Value) result = effMax.Value;
        return result;
    }

    private static string FormatDisplay(decimal amount, int precision, bool focused)
    {
        var digits = Math.Clamp(precision, 0, 8);
        return focused
            ? amount.ToString(FormatSpecifier('F', digits), CultureInfo.InvariantCulture)
            : amount.ToString(FormatSpecifier('N', digits), CultureInfo.InvariantCulture);
    }

    private static string FormatSpecifier(char kind, int digits)
        => string.Create(CultureInfo.InvariantCulture, $"{kind}{digits}");
}
