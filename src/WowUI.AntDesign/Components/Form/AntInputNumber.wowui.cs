using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>CSS-in-C# stylesheet factory for <see cref="AntInputNumber"/>.</summary>
public static class AntInputNumberStyles
{
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntInputNumber");
    public static readonly ushort ClassWrapper = CssAtomRegistry.Intern("ant-input-number");
    public static readonly ushort ClassInput = CssAtomRegistry.Intern("ant-input-number-input");
    public static readonly ushort ClassHandlerWrap = CssAtomRegistry.Intern("ant-input-number-handler-wrap");
    public static readonly ushort ClassHandlerBtn = CssAtomRegistry.Intern("ant-input-number-handler");
    public static readonly ushort ClassSm = CssAtomRegistry.Intern("ant-input-number-sm");
    public static readonly ushort ClassLg = CssAtomRegistry.Intern("ant-input-number-lg");
    public static readonly ushort ClassFocused = CssAtomRegistry.Intern("ant-input-number-focused");
    public static readonly ushort ClassDisabled = CssAtomRegistry.Intern("ant-input-number-disabled");
    public static readonly ushort ClassStatusWarning = CssAtomRegistry.Intern("ant-input-number-status-warning");
    public static readonly ushort ClassStatusError = CssAtomRegistry.Intern("ant-input-number-status-error");
    public static readonly ushort ClassPlaceholder = CssAtomRegistry.Intern("ant-input-number-placeholder");

    private static readonly StyleSelector SelWarningFocused = AntSelectorHelpers.Classes(ClassWrapper, ClassStatusWarning, ClassFocused);
    private static readonly StyleSelector SelErrorFocused = AntSelectorHelpers.Classes(ClassWrapper, ClassStatusError, ClassFocused);

    public static ResolvedStyleSheet Generate(in InputToken token)
    {
        var t = token;
        var a = t.Alias;
        var transparent = new ColorRgba(0, 0, 0, 0);
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(ClassWrapper)
            .FlexRow()
            .AlignCenter()
            .Height(t.ControlHeight)
            .Background(t.Bg)
            .Border(a.LineWidth, t.BorderColor)
            .BorderRadius(t.BorderRadius)
            .Color(t.TextColor)
            .FontSize(t.InputFontSize)
            .LineHeight(a.LineHeight)
            .When(ElementStateFlags.Hover, r => r.BorderColor(t.HoverBorderColor))
            .When(ElementStateFlags.Disabled, r => r
                .Background(t.DisabledBg)
                .BorderColor(t.BorderColor)
                .Color(t.DisabledTextColor));

        css.Rule(ClassWrapper, ClassSm)
            .Height(t.ControlHeightSM)
            .FontSize(t.InputFontSizeSM)
            .BorderRadius(t.BorderRadiusSM);

        css.Rule(ClassWrapper, ClassLg)
            .Height(t.ControlHeightLG)
            .FontSize(t.InputFontSizeLG)
            .BorderRadius(t.BorderRadiusLG);

        css.Rule(ClassWrapper, ClassFocused)
            .BorderColor(t.ActiveBorderColor)
            .BoxShadow(new BoxShadowLayer(0f, 0f, 0f, t.ActiveShadowSpread, t.ActiveShadowColor));

        css.Rule(ClassWrapper, ClassStatusWarning)
            .BorderColor(a.ColorWarning);

        css.Rule(SelWarningFocused)
            .BorderColor(a.ColorWarning)
            .BoxShadow(new BoxShadowLayer(0f, 0f, 0f, t.ActiveShadowSpread, t.WarningActiveShadowColor));

        css.Rule(ClassWrapper, ClassStatusError)
            .BorderColor(a.ColorError);

        css.Rule(SelErrorFocused)
            .BorderColor(a.ColorError)
            .BoxShadow(new BoxShadowLayer(0f, 0f, 0f, t.ActiveShadowSpread, t.ErrorActiveShadowColor));

        css.Rule(ClassWrapper, ClassDisabled)
            .Background(t.DisabledBg)
            .BorderColor(t.BorderColor)
            .Color(t.DisabledTextColor)
            .BoxShadow(BoxShadowToken.None);

        css.Rule(ClassInput)
            .FlexGrow(1f)
            .WhiteSpaceNoWrap()
            .Padding(t.PaddingBlock, t.PaddingInline)
            .Background(transparent)
            .Color(t.TextColor)
            .FontSize(t.InputFontSize);

        css.Rule(ClassInput, ClassPlaceholder)
            .Color(t.PlaceholderColor);

        css.Rule(ClassInput, ClassDisabled)
            .Color(t.DisabledTextColor);

        css.Rule(ClassHandlerWrap)
            .FlexColumn()
            .Width(22f)
            .Border(a.LineWidth, a.ColorBorder);

        css.Rule(ClassHandlerBtn)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .FlexGrow(1f)
            .Background(transparent)
            .Color(a.ColorTextDescription)
            .FontSize(10f)
            .When(ElementStateFlags.Hover, r => r.Color(a.ColorPrimary))
            .When(ElementStateFlags.Disabled, r => r.Color(a.ColorTextDisabled));

        return css.Build();
    }
}

/// <summary>
/// Ant Design v5 Numeric Input (<c>InputNumber</c>) supporting <see cref="Min"/>, <see cref="Max"/>,
/// <see cref="Step"/>, <see cref="Precision"/>, Up/Down step buttons, Up/Down keyboard arrows,
/// clamping, and invariant numeric formatting.
/// </summary>
public sealed partial class AntInputNumber : IAntFormStatusTarget
{
    private readonly TextEditModel _editModel = new();
    private IClipboard? _clipboard;
    private ITextMeasurer? _textMeasurer;

    private double? _value;
    private double _min = double.NegativeInfinity;
    private double _max = double.PositiveInfinity;
    private double _step = 1.0;
    private int? _precision;
    private AntControlSize _size = AntControlSize.Middle;
    private AntFormStatus _status = AntFormStatus.Default;
    private string? _placeholder;
    private bool _disabled;
    private bool _readOnly;
    private bool _controls = true;
    private bool _focused;

    private NodeId _inputNode = NodeId.None;
    private NodeId _handlerWrapNode = NodeId.None;
    private NodeId _upBtnNode = NodeId.None;
    private NodeId _downBtnNode = NodeId.None;

    public AntInputNumber(double? initialValue = null)
    {
        if (initialValue.HasValue)
        {
            _value = ClampAndRound(initialValue.Value);
            _editModel.SetText(FormatValue(_value));
        }
    }

    /// <summary>Underlying text edit model for direct numeric keyboard editing.</summary>
    public TextEditModel EditModel => _editModel;

    /// <summary>Clipboard integration used by Ctrl+C / Ctrl+X / Ctrl+V shortcuts (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard
    {
        get => _clipboard ?? InputServicesAmbient.TryGetClipboard(MountedArena) ?? AntInput.DefaultSharedClipboard;
        set => _clipboard = value;
    }

    /// <summary>Text measurer used for click-to-position caret hit-testing (defaults to ambient GPU text measurer when hosted).</summary>
    public ITextMeasurer TextMeasurer
    {
        get => _textMeasurer ?? InputServicesAmbient.TryGetTextMeasurer(MountedArena) ?? EstimatedTextMeasurer.Instance;
        set => _textMeasurer = value;
    }

    /// <summary>Current numeric value (clamped to [<see cref="Min"/>, <see cref="Max"/>] and rounded to <see cref="Precision"/>).</summary>
    public double? Value
    {
        get => _value;
        set => SetValueCore(value, notify: false);
    }

    /// <summary>Convenience <see cref="decimal"/> projection of <see cref="Value"/>.</summary>
    public decimal? DecimalValue
    {
        get => _value.HasValue && double.IsFinite(_value.Value) ? (decimal)_value.Value : null;
        set => Value = value.HasValue ? (double)value.Value : null;
    }

    /// <summary>Minimum allowed value (inclusive).</summary>
    public double Min
    {
        get => _min;
        set
        {
            if (_min == value) return;
            _min = value;
            if (_value.HasValue)
            {
                SetValueCore(_value.Value, notify: false);
            }
            SyncStepButtonStates();
        }
    }

    /// <summary>Maximum allowed value (inclusive).</summary>
    public double Max
    {
        get => _max;
        set
        {
            if (_max == value) return;
            _max = value;
            if (_value.HasValue)
            {
                SetValueCore(_value.Value, notify: false);
            }
            SyncStepButtonStates();
        }
    }

    /// <summary>Step increment/decrement applied by Up/Down arrows and step buttons (default <c>1.0</c>).</summary>
    public double Step
    {
        get => _step;
        set
        {
            if (!double.IsFinite(value) || value <= 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "AntInputNumber.Step must be positive and finite.");
            }
            _step = value;
        }
    }

    /// <summary>Optional fixed decimal precision (e.g. <c>2</c> formats <c>1.5</c> as <c>"1.50"</c>).</summary>
    public int? Precision
    {
        get => _precision;
        set
        {
            if (value.HasValue && value.Value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "AntInputNumber.Precision must be >= 0.");
            }
            if (_precision == value) return;
            _precision = value;
            if (_value.HasValue)
            {
                SetValueCore(_value.Value, notify: false);
            }
        }
    }

    /// <summary>Control height/font size preset.</summary>
    public AntControlSize Size
    {
        get => _size;
        set { if (_size == value) return; _size = value; SyncVisualClasses(); }
    }

    /// <summary>Validation status highlight (<c>Default</c>/<c>Warning</c>/<c>Error</c>).</summary>
    public AntFormStatus Status
    {
        get => _status;
        set { if (_status == value) return; _status = value; SyncVisualClasses(); }
    }

    /// <summary>Placeholder shown when <see cref="Value"/> is <see langword="null"/> and edit text is empty.</summary>
    public string? Placeholder
    {
        get => _placeholder;
        set
        {
            if (string.Equals(_placeholder, value, StringComparison.Ordinal)) return;
            _placeholder = value;
            SyncDisplayText();
        }
    }

    /// <summary>Disables stepping and text editing.</summary>
    public bool Disabled
    {
        get => _disabled;
        set
        {
            if (_disabled == value) return;
            _disabled = value;
            if (_disabled) _focused = false;
            SyncInteractionStates();
        }
    }

    /// <summary>Prevents mutations while allowing focus and Copy.</summary>
    public bool ReadOnly
    {
        get => _readOnly;
        set
        {
            if (_readOnly == value) return;
            _readOnly = value;
            _editModel.IsReadOnly = value;
            SyncInteractionStates();
        }
    }

    /// <summary>Shows Up/Down step buttons when <see langword="true"/> (default <see langword="true"/>).</summary>
    public bool Controls
    {
        get => _controls;
        set { if (_controls == value) return; _controls = value; SyncControlsVisibility(); }
    }

    /// <summary>Formatted invariant string representation of <see cref="Value"/>.</summary>
    public string FormattedText => FormatValue(_value);

    /// <summary>Inner numeric input node.</summary>
    public NodeId InputNode => _inputNode;

    /// <summary>Increment (<c>▲</c>) step button node.</summary>
    public NodeId StepUpButtonNode => _upBtnNode;

    /// <summary>Decrement (<c>▼</c>) step button node.</summary>
    public NodeId StepDownButtonNode => _downBtnNode;

    /// <summary>Callback invoked whenever the committed numeric value changes via user input or stepping.</summary>
    public Action<double?>? ValueChanged { get; set; }

    /// <summary>Increments <see cref="Value"/> by <see cref="Step"/>, rounding to <see cref="Precision"/> and clamping to [<see cref="Min"/>, <see cref="Max"/>].</summary>
    public bool StepUp() => ApplyStep(+1);

    /// <summary>Decrements <see cref="Value"/> by <see cref="Step"/>, rounding to <see cref="Precision"/> and clamping to [<see cref="Min"/>, <see cref="Max"/>].</summary>
    public bool StepDown() => ApplyStep(-1);

    /// <summary>Parses, rounds, and clamps the current text buffer into <see cref="Value"/> (reverting invalid text).</summary>
    public bool CommitText()
    {
        var raw = _editModel.Text.Trim();
        if (raw.Length == 0)
        {
            var changed = _value.HasValue;
            SetValueCore(null, notify: changed);
            return changed;
        }

        if (double.TryParse(raw, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var parsed)
            && double.IsFinite(parsed))
        {
            return SetValueCore(parsed, notify: true);
        }

        // Revert invalid text to last valid formatted value
        _editModel.SetText(FormatValue(_value));
        SyncDisplayText();
        return false;
    }

    /// <summary>Applies an explicit <see cref="InputToken"/> (e.g. from <see cref="InputTokenPatch"/>).</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        in InputToken token,
        StyleSheetCache cache,
        uint componentTokenHash = 0u)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        if (RootNode.IsNone || !arena.IsAlive(RootNode)) return;

        RecordTheme(in theme);
        var handle = cache.GetOrCreate(in theme, AntInputNumberStyles.StyleKey, in token, componentTokenHash, AntInputNumberStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
            StyleResolver.ResolveTree(arena, RootNode);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var wrapper = rootNode;
        var arena = ctx.Arena;
        _editModel.IsReadOnly = _readOnly;

        _inputNode = ctx.CreateElement(ElementTag.Input, "ant-input-number-input");
        StyleResolver.SetNodeScope(arena, _inputNode, AntInputNumberStyles.StyleKey.ScopeId);
        arena.ToggleClass(_inputNode, AntInputNumberStyles.ClassInput, true);
        ref var inputLayout = ref LayoutStyleTable.Edit(arena, _inputNode);
        inputLayout.MinWidth = LayoutLength.Px(0f);
        inputLayout.HasFlexShrink = true;
        inputLayout.FlexShrink = 1f;
        inputLayout.OverflowX = OverflowMode.Hidden;
        inputLayout.OverflowY = OverflowMode.Hidden;
        arena.AppendChild(wrapper, _inputNode);

        _handlerWrapNode = ctx.CreateElement(ElementTag.Div, "ant-input-number-handler-wrap");
        StyleResolver.SetNodeScope(arena, _handlerWrapNode, AntInputNumberStyles.StyleKey.ScopeId);
        arena.ToggleClass(_handlerWrapNode, AntInputNumberStyles.ClassHandlerWrap, true);
        ref var handlerLayout = ref LayoutStyleTable.Edit(arena, _handlerWrapNode);
        handlerLayout.HasFlexShrink = true;
        handlerLayout.FlexShrink = 0f;
        arena.AppendChild(wrapper, _handlerWrapNode);

        _upBtnNode = ctx.CreateElement(ElementTag.Button, "ant-input-number-handler-up");
        StyleResolver.SetNodeScope(arena, _upBtnNode, AntInputNumberStyles.StyleKey.ScopeId);
        arena.ToggleClass(_upBtnNode, AntInputNumberStyles.ClassHandlerBtn, true);
        arena.SetTabIndex(_upBtnNode, -1);
        arena.SetText(_upBtnNode, "▲");
        arena.AppendChild(_handlerWrapNode, _upBtnNode);

        _downBtnNode = ctx.CreateElement(ElementTag.Button, "ant-input-number-handler-down");
        StyleResolver.SetNodeScope(arena, _downBtnNode, AntInputNumberStyles.StyleKey.ScopeId);
        arena.ToggleClass(_downBtnNode, AntInputNumberStyles.ClassHandlerBtn, true);
        arena.SetTabIndex(_downBtnNode, -1);
        arena.SetText(_downBtnNode, "▼");
        arena.AppendChild(_handlerWrapNode, _downBtnNode);

        ApplyVisualClasses(arena, wrapper);
        ApplyInteractionStates(arena, wrapper);
        ApplyDisplayText(arena, _inputNode);
        ApplyControlsVisibility(arena, _handlerWrapNode);

        void HandleFocus(RoutedEvent evt)
        {
            _ = evt;
            if (_disabled || !arena.IsAlive(wrapper)) return;
            _focused = true;
            arena.ToggleClass(wrapper, AntInputNumberStyles.ClassFocused, true);
            arena.SetStateFlag(wrapper, ElementStateFlags.Focus, true);
            StyleResolver.ResolveNode(arena, wrapper);
            SyncCaretVisualState(arena, _inputNode, forceActivityBump: true);
        }

        void HandleBlur(RoutedEvent evt)
        {
            _ = evt;
            if (!arena.IsAlive(wrapper)) return;
            _focused = false;
            arena.ToggleClass(wrapper, AntInputNumberStyles.ClassFocused, false);
            arena.SetStateFlag(wrapper, ElementStateFlags.Focus, false);
            _ = CommitText();
            StyleResolver.ResolveNode(arena, wrapper);
            SyncCaretVisualState(arena, _inputNode);
        }

        void HandleTextInput(RoutedEvent evt)
        {
            if (_disabled || _readOnly || string.IsNullOrEmpty(evt.Text)) return;
            if (_editModel.HandleTextInput(evt.Text))
            {
                ApplyDisplayText(arena, _inputNode);
                evt.PreventDefault();
            }
        }

        void HandleKeyDown(RoutedEvent evt)
        {
            if (_disabled) return;
            var key = (VirtualKey)evt.KeyCode;
            if (key == VirtualKey.Up)
            {
                evt.PreventDefault();
                _ = StepUp();
                return;
            }
            if (key == VirtualKey.Down)
            {
                evt.PreventDefault();
                _ = StepDown();
                return;
            }
            if (key == VirtualKey.Enter)
            {
                evt.PreventDefault();
                _ = CommitText();
                return;
            }

            if (_editModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
            {
                ApplyDisplayText(arena, _inputNode);
                evt.PreventDefault();
            }
        }

        void HandleUpClick(RoutedEvent evt)
        {
            evt.StopPropagation();
            _ = StepUp();
        }

        void HandleDownClick(RoutedEvent evt)
        {
            evt.StopPropagation();
            _ = StepDown();
        }

        var inputNode = _inputNode;
        var upBtnNode = _upBtnNode;
        var downBtnNode = _downBtnNode;

        void OnModelSelectionChanged() => SyncCaretVisualState(arena, inputNode, forceActivityBump: true);

        void HandleInputPointerDown(RoutedEvent evt)
        {
            if (_disabled || !arena.IsAlive(inputNode)) return;
            var fontSize = arena.GetVisualStyle(inputNode).FontSize;
            if (fontSize <= 0f) fontSize = 14f;
            var vp = OverlayPositioner.ComputeNodeViewportRect(arena, inputNode);
            ref var box = ref arena.GetBoxModel(inputNode);
            var localX = evt.PointerX - (vp.X + box.Border.Left + box.Padding.Left);
            _ = _editModel.MoveCaretToX(TextMeasurer, localX, fontSize, extendSelection: (evt.Modifiers & KeyModifiers.Shift) != 0);
            SyncCaretVisualState(arena, inputNode, forceActivityBump: true);
        }

        _editModel.SelectionChanged += OnModelSelectionChanged;
        arena.AddEventListener(inputNode, EventKind.Focus, HandleFocus);
        arena.AddEventListener(inputNode, EventKind.Blur, HandleBlur);
        arena.AddEventListener(inputNode, EventKind.TextInput, HandleTextInput);
        arena.AddEventListener(inputNode, EventKind.KeyDown, HandleKeyDown);
        arena.AddEventListener(inputNode, EventKind.PointerDown, HandleInputPointerDown);
        arena.AddEventListener(upBtnNode, EventKind.Click, HandleUpClick);
        arena.AddEventListener(downBtnNode, EventKind.Click, HandleDownClick);

        disposables.Add(new ActionDisposable(() =>
        {
            _editModel.SelectionChanged -= OnModelSelectionChanged;
            TextInputStateTable.TryGetFor(arena)?.Clear(arena, inputNode);
            if (arena.IsAlive(inputNode))
            {
                arena.RemoveEventListener(inputNode, EventKind.Focus, HandleFocus);
                arena.RemoveEventListener(inputNode, EventKind.Blur, HandleBlur);
                arena.RemoveEventListener(inputNode, EventKind.TextInput, HandleTextInput);
                arena.RemoveEventListener(inputNode, EventKind.KeyDown, HandleKeyDown);
                arena.RemoveEventListener(inputNode, EventKind.PointerDown, HandleInputPointerDown);
            }
            if (arena.IsAlive(upBtnNode))
            {
                arena.RemoveEventListener(upBtnNode, EventKind.Click, HandleUpClick);
            }
            if (arena.IsAlive(downBtnNode))
            {
                arena.RemoveEventListener(downBtnNode, EventKind.Click, HandleDownClick);
            }
        }));

        BindConfigThemeIfPresent(arena, wrapper, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Input ?? default;
        var token = InputToken.FromAlias(theme.Alias, in patch);
        var handle = cache.GetOrCreate(in theme, AntInputNumberStyles.StyleKey, in token, patch.GetHash(), AntInputNumberStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }

    protected override void OnUnmounting()
    {
        _inputNode = NodeId.None;
        _handlerWrapNode = NodeId.None;
        _upBtnNode = NodeId.None;
        _downBtnNode = NodeId.None;
        _focused = false;
        base.OnUnmounting();
    }

    private bool ApplyStep(int direction)
    {
        if (_disabled || _readOnly) return false;

        var baseVal = _value ?? (double.IsFinite(_min) && _min > 0.0 ? _min : 0.0);
        double next;
        try
        {
            // Use decimal arithmetic within safe range to avoid binary float drift (e.g. 0.1 + 0.2).
            if (Math.Abs(baseVal) < 1e15 && Math.Abs(_step) < 1e15)
            {
                var decNext = (decimal)baseVal + ((decimal)_step * direction);
                next = (double)decNext;
            }
            else
            {
                next = baseVal + _step * direction;
            }
        }
        catch (OverflowException)
        {
            next = baseVal + _step * direction;
        }

        return SetValueCore(next, notify: true);
    }

    private bool SetValueCore(double? candidate, bool notify)
    {
        double? next = null;
        if (candidate.HasValue && double.IsFinite(candidate.Value))
        {
            next = ClampAndRound(candidate.Value);
        }

        var changed = _value != next;
        _value = next;
        _editModel.SetText(FormatValue(_value));
        SyncDisplayText();
        SyncStepButtonStates();

        if (changed && notify)
        {
            ValueChanged?.Invoke(_value);
        }

        return changed;
    }

    private double ClampAndRound(double raw)
    {
        var effectiveMin = _min <= _max ? _min : _max;
        var effectiveMax = _min <= _max ? _max : _min;
        var clamped = Math.Clamp(raw, effectiveMin, effectiveMax);
        if (_precision is int p)
        {
            clamped = Math.Round(clamped, Math.Min(p, 15), MidpointRounding.AwayFromZero);
            clamped = Math.Clamp(clamped, effectiveMin, effectiveMax);
        }
        return clamped;
    }

    private string FormatValue(double? value)
    {
        if (!value.HasValue || !double.IsFinite(value.Value))
        {
            return string.Empty;
        }

        if (_precision is int p)
        {
            return value.Value.ToString($"F{p}", CultureInfo.InvariantCulture);
        }

        return value.Value.ToString("G15", CultureInfo.InvariantCulture);
    }

    private void SyncVisualClasses()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyVisualClasses(MountedArena, RootNode);
        StyleResolver.ResolveNode(MountedArena, RootNode);
    }

    private void SyncInteractionStates()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyInteractionStates(MountedArena, RootNode);
        StyleResolver.ResolveTree(MountedArena, RootNode);
    }

    private void SyncDisplayText()
    {
        if (!IsMountedAlive || MountedArena is null || _inputNode.IsNone || !MountedArena.IsAlive(_inputNode)) return;
        ApplyDisplayText(MountedArena, _inputNode);
    }

    private void SyncStepButtonStates()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyStepButtonStates(MountedArena);
    }

    private void SyncControlsVisibility()
    {
        if (!IsMountedAlive || MountedArena is null || _handlerWrapNode.IsNone || !MountedArena.IsAlive(_handlerWrapNode)) return;
        ApplyControlsVisibility(MountedArena, _handlerWrapNode);
    }

    private void ApplyVisualClasses(NodeArena arena, NodeId wrapper)
    {
        arena.ToggleClass(wrapper, AntInputNumberStyles.ClassSm, _size == AntControlSize.Small);
        arena.ToggleClass(wrapper, AntInputNumberStyles.ClassLg, _size == AntControlSize.Large);
        arena.ToggleClass(wrapper, AntInputNumberStyles.ClassStatusWarning, _status == AntFormStatus.Warning);
        arena.ToggleClass(wrapper, AntInputNumberStyles.ClassStatusError, _status == AntFormStatus.Error);
        arena.ToggleClass(wrapper, AntInputNumberStyles.ClassFocused, _focused);
    }

    private void ApplyInteractionStates(NodeArena arena, NodeId wrapper)
    {
        arena.SetStateFlag(wrapper, ElementStateFlags.Disabled, _disabled);
        arena.ToggleClass(wrapper, AntInputNumberStyles.ClassDisabled, _disabled);
        if (_disabled)
        {
            arena.ToggleClass(wrapper, AntInputNumberStyles.ClassFocused, false);
            arena.SetStateFlag(wrapper, ElementStateFlags.Focus, false);
        }
        if (!_inputNode.IsNone && arena.IsAlive(_inputNode))
        {
            arena.SetStateFlag(_inputNode, ElementStateFlags.Disabled, _disabled);
            arena.ToggleClass(_inputNode, AntInputNumberStyles.ClassDisabled, _disabled);
            SyncCaretVisualState(arena, _inputNode);
            SyncInputNumberSemantics(arena, _inputNode);
        }
        ApplyStepButtonStates(arena);
    }

    private void ApplyStepButtonStates(NodeArena arena)
    {
        var upDisabled = _disabled || _readOnly || (_value.HasValue && _value.Value >= _max);
        var downDisabled = _disabled || _readOnly || (_value.HasValue && _value.Value <= _min);
        if (!_upBtnNode.IsNone && arena.IsAlive(_upBtnNode))
        {
            arena.SetStateFlag(_upBtnNode, ElementStateFlags.Disabled, upDisabled);
            StyleResolver.ResolveNode(arena, _upBtnNode);
        }
        if (!_downBtnNode.IsNone && arena.IsAlive(_downBtnNode))
        {
            arena.SetStateFlag(_downBtnNode, ElementStateFlags.Disabled, downDisabled);
            StyleResolver.ResolveNode(arena, _downBtnNode);
        }
    }

    private void ApplyDisplayText(NodeArena arena, NodeId inputNode)
    {
        var hasText = !string.IsNullOrEmpty(_editModel.Text);
        arena.SetText(inputNode, hasText ? _editModel.Text : (_placeholder ?? string.Empty));
        arena.ToggleClass(inputNode, AntInputNumberStyles.ClassPlaceholder, !hasText && !string.IsNullOrEmpty(_placeholder));
        StyleResolver.ResolveNode(arena, inputNode);
        SyncCaretVisualState(arena, inputNode, forceActivityBump: true);
        SyncInputNumberSemantics(arena, inputNode);
    }

    private void SyncInputNumberSemantics(NodeArena arena, NodeId inputNode)
    {
        if (inputNode.IsNone || !arena.IsAlive(inputNode)) return;
        SemanticsTree.SetSemantics(
            arena,
            inputNode,
            role: AriaRole ?? SemanticsRole.TextBox,
            name: AriaLabel ?? (!string.IsNullOrEmpty(_placeholder) ? _placeholder : "Number Input"),
            value: _editModel.Text,
            helpText: AriaHelpText,
            isEnabled: !_disabled,
            isFocusable: !_disabled,
            isHidden: AriaHidden ? true : null);
    }

    private void SyncCaretVisualState(NodeArena arena, NodeId inputNode, bool forceActivityBump = false)
    {
        if (inputNode.IsNone || !arena.IsAlive(inputNode)) return;
        var showingPlaceholder = string.IsNullOrEmpty(_editModel.Text) && !string.IsNullOrEmpty(_placeholder);
        var caretIdx = showingPlaceholder ? 0 : _editModel.DisplayCaretIndex;
        var selStart = showingPlaceholder ? 0 : _editModel.SelectionStart;
        var selEnd = showingPlaceholder ? 0 : _editModel.SelectionEnd;
        TextInputStateTable.For(arena).UpdateCaretAndSelection(
            arena,
            inputNode,
            caretIdx,
            selStart,
            selEnd,
            showingPlaceholder,
            _readOnly,
            hideCaret: _disabled,
            forceActivityBump: forceActivityBump);
    }

    private void ApplyControlsVisibility(NodeArena arena, NodeId wrap)
    {
        if (_controls)
        {
            StyleResolver.ClearInlineStyle(arena, wrap);
        }
        else
        {
            StyleResolver.SetInlineStyle(arena, wrap, new StyleDeclaration
            {
                Width = 0f,
                Height = 0f,
                Opacity = 0f
            });
        }
    }
}
