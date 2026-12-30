using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Numeric comparison operator for <see cref="ArcNumberFilterBox"/>.</summary>
public enum ArcNumberFilterOperator : byte
{
    Equals = 0,
    GreaterThan = 1,
    LessThan = 2,
    Between = 3
}

/// <summary>
/// Column numeric filter control (<c>ArcNumberFilterBox.wowui</c> + <c>ArcNumberFilterBox.wowui.cs</c>)
/// supporting <c>Equals</c>, <c>GreaterThan</c>, <c>LessThan</c>, and <c>Between</c> comparisons
/// with dual min/max numeric inputs and deterministic range evaluation.
/// </summary>
public partial class ArcNumberFilterBox
{
    private const double EqualityEpsilon = 1e-9;

    private readonly TextEditModel _minModel = new(isMultiline: false);
    private readonly TextEditModel _maxModel = new(isMultiline: false);
    private readonly ArcScopedState<ArcNumberFilterOperator> _localOperator = new(ArcNumberFilterOperator.Equals);
    private readonly ArcScopedState<string> _minText = new(string.Empty);
    private readonly ArcScopedState<string> _maxText = new(string.Empty);
    private readonly ArcScopedState<double?> _localMin = new(null);
    private readonly ArcScopedState<double?> _localMax = new(null);
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);

    private ArcNumberFilterOperator _lastSyncedOp;
    private double? _lastSyncedMin;
    private double? _lastSyncedMax;
    private IClipboard? _explicitClipboard;
    private bool _suppressSync;

    /// <summary>Clipboard integration for keyboard editing shortcuts (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard
    {
        get => _explicitClipboard ?? InputServicesAmbient.TryGetClipboard(MountedArena) ?? ArcTablesContentShared.DefaultClipboard;
        set => _explicitClipboard = value;
    }

    /// <summary>Primary/minimum value input node.</summary>
    public NodeId MinInputNode { get; private set; } = NodeId.None;

    /// <summary>Maximum value input node (mounted when operator is <see cref="ArcNumberFilterOperator.Between"/>).</summary>
    public NodeId MaxInputNode { get; private set; } = NodeId.None;

    /// <summary>Currently active comparison operator.</summary>
    public ArcNumberFilterOperator CurrentOperator => _localOperator.Value;

    /// <summary>Parsed primary/minimum numeric value.</summary>
    public double? CurrentMinValue => _localMin.Value;

    /// <summary>Parsed maximum numeric value (used with <see cref="ArcNumberFilterOperator.Between"/>).</summary>
    public double? CurrentMaxValue => _localMax.Value;

    /// <summary>True while either numeric input holds focus.</summary>
    public bool IsFocused => _focused.Value;

    internal bool HasAnyValue => !string.IsNullOrEmpty(_minText.Value) || !string.IsNullOrEmpty(_maxText.Value);

    internal bool IsMinShowingPlaceholder => string.IsNullOrEmpty(_minText.Value) && !string.IsNullOrEmpty(EffectiveMinPlaceholder);

    internal bool IsMaxShowingPlaceholder => string.IsNullOrEmpty(_maxText.Value) && !string.IsNullOrEmpty(MaxPlaceholder);

    private string EffectiveMinPlaceholder
        => _localOperator.Value == ArcNumberFilterOperator.Between && string.Equals(MinPlaceholder, "Value", StringComparison.Ordinal)
            ? "Min"
            : (MinPlaceholder ?? string.Empty);

    internal string OperatorLabel => _localOperator.Value switch
    {
        ArcNumberFilterOperator.GreaterThan => ">",
        ArcNumberFilterOperator.LessThan => "<",
        ArcNumberFilterOperator.Between => "Between",
        _ => "="
    };

    /// <summary>Sets the active comparison operator and invokes <see cref="OnFilterChange"/>.</summary>
    public void SetOperator(ArcNumberFilterOperator nextOp)
    {
        if (Disabled || _localOperator.Peek() == nextOp) return;
        _localOperator.Value = nextOp;
        OnFilterChange?.Invoke(nextOp, _localMin.Peek(), nextOp == ArcNumberFilterOperator.Between ? _localMax.Peek() : null);
    }

    /// <summary>Cycles through <c>Equals -&gt; GreaterThan -&gt; LessThan -&gt; Between</c>.</summary>
    public void CycleOperator()
    {
        var next = _localOperator.Peek() switch
        {
            ArcNumberFilterOperator.Equals => ArcNumberFilterOperator.GreaterThan,
            ArcNumberFilterOperator.GreaterThan => ArcNumberFilterOperator.LessThan,
            ArcNumberFilterOperator.LessThan => ArcNumberFilterOperator.Between,
            _ => ArcNumberFilterOperator.Equals
        };
        SetOperator(next);
    }

    /// <summary>Sets the minimum/primary numeric filter value programmatically.</summary>
    public void SetMinValue(double? value)
    {
        if (Disabled) return;
        var formatted = FormatNumber(value);
        _localMin.Value = value;
        _minText.Value = formatted;
        SyncModel(_minModel, formatted);
        OnFilterChange?.Invoke(_localOperator.Peek(), value, _localOperator.Peek() == ArcNumberFilterOperator.Between ? _localMax.Peek() : null);
    }

    /// <summary>Sets the maximum numeric filter value programmatically.</summary>
    public void SetMaxValue(double? value)
    {
        if (Disabled) return;
        var formatted = FormatNumber(value);
        _localMax.Value = value;
        _maxText.Value = formatted;
        SyncModel(_maxModel, formatted);
        OnFilterChange?.Invoke(_localOperator.Peek(), _localMin.Peek(), value);
    }

    /// <summary>Clears both minimum and maximum numeric filter values.</summary>
    public void Clear()
    {
        if (Disabled) return;
        _localMin.Value = null;
        _localMax.Value = null;
        _minText.Value = string.Empty;
        _maxText.Value = string.Empty;
        SyncModel(_minModel, string.Empty);
        SyncModel(_maxModel, string.Empty);
        OnFilterChange?.Invoke(_localOperator.Peek(), null, null);
    }

    /// <summary>Evaluates whether <paramref name="candidate"/> matches the current numeric filter.</summary>
    public bool Matches(double candidate)
        => Matches(candidate, _localOperator.Peek(), _localMin.Peek(), _localMax.Peek());

    /// <summary>Evaluates a numeric filter predicate deterministically.</summary>
    public static bool Matches(double candidate, ArcNumberFilterOperator op, double? min, double? max)
    {
        if (!double.IsFinite(candidate)) return false;
        return op switch
        {
            ArcNumberFilterOperator.Equals => !min.HasValue || Math.Abs(candidate - min.Value) <= EqualityEpsilon,
            ArcNumberFilterOperator.GreaterThan => !min.HasValue || candidate > min.Value,
            ArcNumberFilterOperator.LessThan => !min.HasValue || candidate < min.Value,
            ArcNumberFilterOperator.Between => (!min.HasValue || candidate >= min.Value) && (!max.HasValue || candidate <= max.Value),
            _ => true
        };
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _lastSyncedOp = Operator;
        _lastSyncedMin = MinValue;
        _lastSyncedMax = MaxValue;

        _localOperator.Value = Operator;
        _localMin.Value = MinValue;
        _localMax.Value = MaxValue;
        _minText.Value = FormatNumber(MinValue);
        _maxText.Value = FormatNumber(MaxValue);

        _localOperator.Attach(ref disposables);
        _minText.Attach(ref disposables);
        _maxText.Attach(ref disposables);
        _localMin.Attach(ref disposables);
        _localMax.Attach(ref disposables);
        _focused.Attach(ref disposables);
        _editVersion.Attach(ref disposables);

        SyncModel(_minModel, _minText.Peek());
        SyncModel(_maxModel, _maxText.Peek());
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            var nextOp = Operator;
            if (nextOp != _lastSyncedOp)
            {
                _lastSyncedOp = nextOp;
                _localOperator.Value = nextOp;
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            var nextMin = MinValue;
            if (nextMin != _lastSyncedMin)
            {
                _lastSyncedMin = nextMin;
                _localMin.Value = nextMin;
                var formatted = FormatNumber(nextMin);
                _minText.Value = formatted;
                SyncModel(_minModel, formatted);
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            var nextMax = MaxValue;
            if (nextMax != _lastSyncedMax)
            {
                _lastSyncedMax = nextMax;
                _localMax.Value = nextMax;
                var formatted = FormatNumber(nextMax);
                _maxText.Value = formatted;
                SyncModel(_maxModel, formatted);
            }
        }, scheduler));

        void OnMinModelChanged()
        {
            if (_suppressSync) return;
            var raw = _minModel.Text;
            _minText.Value = raw;
            var parsed = TryParseNumber(raw);
            _localMin.Value = parsed;
            _editVersion.Value = _editVersion.Peek() + 1;
            OnFilterChange?.Invoke(_localOperator.Peek(), parsed, _localOperator.Peek() == ArcNumberFilterOperator.Between ? _localMax.Peek() : null);
        }

        void OnMaxModelChanged()
        {
            if (_suppressSync) return;
            var raw = _maxModel.Text;
            _maxText.Value = raw;
            var parsed = TryParseNumber(raw);
            _localMax.Value = parsed;
            _editVersion.Value = _editVersion.Peek() + 1;
            OnFilterChange?.Invoke(_localOperator.Peek(), _localMin.Peek(), parsed);
        }

        void OnSelectionChanged() => _editVersion.Value = _editVersion.Peek() + 1;

        _minModel.TextChanged += OnMinModelChanged;
        _minModel.SelectionChanged += OnSelectionChanged;
        _maxModel.TextChanged += OnMaxModelChanged;
        _maxModel.SelectionChanged += OnSelectionChanged;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = _editVersion.Value;
            _ = _localOperator.Value;
            _minModel.IsReadOnly = Disabled;
            _maxModel.IsReadOnly = Disabled;

            var minRaw = _minText.Value;
            var minPh = EffectiveMinPlaceholder;
            var minShowPh = string.IsNullOrEmpty(minRaw) && !string.IsNullOrEmpty(minPh);
            if (!MinInputNode.IsNone && arena.IsAlive(MinInputNode))
            {
                arena.SetText(MinInputNode, minShowPh ? minPh : minRaw);
                ArcTablesContentShared.SyncTextInputCaret(arena, MinInputNode, _minModel, minShowPh, Disabled);
            }

            var maxRaw = _maxText.Value;
            var maxPh = MaxPlaceholder ?? string.Empty;
            var maxShowPh = string.IsNullOrEmpty(maxRaw) && !string.IsNullOrEmpty(maxPh);
            if (!MaxInputNode.IsNone && arena.IsAlive(MaxInputNode))
            {
                arena.SetText(MaxInputNode, maxShowPh ? maxPh : maxRaw);
                ArcTablesContentShared.SyncTextInputCaret(arena, MaxInputNode, _maxModel, maxShowPh, Disabled);
            }
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            _minModel.TextChanged -= OnMinModelChanged;
            _minModel.SelectionChanged -= OnSelectionChanged;
            _maxModel.TextChanged -= OnMaxModelChanged;
            _maxModel.SelectionChanged -= OnSelectionChanged;
            if (!MinInputNode.IsNone) TextInputStateTable.TryGetFor(arena)?.Clear(arena, MinInputNode);
            if (!MaxInputNode.IsNone) TextInputStateTable.TryGetFor(arena)?.Clear(arena, MaxInputNode);
        }));

        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Number Filter", isEnabled: !Disabled);
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcTableToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    private void SyncModel(TextEditModel model, string text)
    {
        if (string.Equals(model.Text, text, StringComparison.Ordinal)) return;
        _suppressSync = true;
        try
        {
            model.SetText(text);
        }
        finally
        {
            _suppressSync = false;
        }
    }

    private void HandleFocus()
    {
        if (!Disabled) _focused.Value = true;
    }

    private void HandleBlur() => _focused.Value = false;

    private void HandleMinKeyDown(RoutedEvent evt) => HandleNumericKeyDown(evt, _minModel);
    private void HandleMaxKeyDown(RoutedEvent evt) => HandleNumericKeyDown(evt, _maxModel);

    private void HandleMinTextInput(RoutedEvent evt) => HandleNumericTextInput(evt, _minModel);
    private void HandleMaxTextInput(RoutedEvent evt) => HandleNumericTextInput(evt, _maxModel);

    private void HandleNumericKeyDown(RoutedEvent evt, TextEditModel model)
    {
        if (Disabled) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Escape)
        {
            evt.PreventDefault();
            Clear();
            return;
        }
        if (model.HandleKeyDown(key, evt.Modifiers, Clipboard))
        {
            evt.PreventDefault();
        }
    }

    private void HandleNumericTextInput(RoutedEvent evt, TextEditModel model)
    {
        if (Disabled || string.IsNullOrEmpty(evt.Text)) return;
        var filtered = FilterNumericCharacters(evt.Text);
        if (filtered.Length > 0 && model.HandleTextInput(filtered))
        {
            evt.PreventDefault();
        }
    }

    private static string FilterNumericCharacters(string input)
    {
        Span<char> buffer = input.Length <= 64 ? stackalloc char[input.Length] : new char[input.Length];
        var len = 0;
        for (var i = 0; i < input.Length; i++)
        {
            var c = input[i];
            if (c is >= '0' and <= '9' or '.' or '-' or '+')
            {
                buffer[len++] = c;
            }
        }
        return len == 0 ? string.Empty : new string(buffer[..len]);
    }

    private static string FormatNumber(double? value)
        => value.HasValue && double.IsFinite(value.Value)
            ? value.Value.ToString("0.######", CultureInfo.InvariantCulture)
            : string.Empty;

    private static double? TryParseNumber(string? text)
        => !string.IsNullOrWhiteSpace(text)
           && double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
           && double.IsFinite(parsed)
            ? parsed
            : null;
}
