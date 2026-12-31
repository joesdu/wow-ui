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
    /// <summary>Increment (<c>▲</c>) step button modifier class.</summary>
    public static readonly ushort ClassHandlerUp = CssAtomRegistry.Intern("ant-input-number-handler-up");
    /// <summary>Decrement (<c>▼</c>) step button modifier class carrying the middle divider border.</summary>
    public static readonly ushort ClassHandlerDown = CssAtomRegistry.Intern("ant-input-number-handler-down");
    public static readonly ushort ClassSm = CssAtomRegistry.Intern("ant-input-number-sm");
    public static readonly ushort ClassLg = CssAtomRegistry.Intern("ant-input-number-lg");
    /// <summary>RTL layout modifier class flipping the stepper divider border to the inline-start (right) edge.</summary>
    public static readonly ushort ClassRtl = CssAtomRegistry.Intern("ant-input-number-rtl");
    public static readonly ushort ClassFocused = CssAtomRegistry.Intern("ant-input-number-focused");
    public static readonly ushort ClassDisabled = CssAtomRegistry.Intern("ant-input-number-disabled");
    public static readonly ushort ClassStatusWarning = CssAtomRegistry.Intern("ant-input-number-status-warning");
    public static readonly ushort ClassStatusError = CssAtomRegistry.Intern("ant-input-number-status-error");
    public static readonly ushort ClassPlaceholder = CssAtomRegistry.Intern("ant-input-number-placeholder");

    private static readonly StyleSelector SelWarningFocused = AntSelectorHelpers.Classes(ClassWrapper, ClassStatusWarning, ClassFocused);
    private static readonly StyleSelector SelErrorFocused = AntSelectorHelpers.Classes(ClassWrapper, ClassStatusError, ClassFocused);
    private static readonly StyleSelector SelSmInput = StyleSelector.Parse(".ant-input-number-sm .ant-input-number-input");
    private static readonly StyleSelector SelLgInput = StyleSelector.Parse(".ant-input-number-lg .ant-input-number-input");
    private static readonly StyleSelector SelSmHandlerBtn = StyleSelector.Parse(".ant-input-number-sm .ant-input-number-handler");
    private static readonly StyleSelector SelLgHandlerBtn = StyleSelector.Parse(".ant-input-number-lg .ant-input-number-handler");
    private static readonly StyleSelector SelRtlHandlerWrap = StyleSelector.Parse(".ant-input-number-rtl .ant-input-number-handler-wrap");

    public static ResolvedStyleSheet Generate(in InputToken token)
    {
        var t = token;
        var a = t.Alias;
        var transparent = new ColorRgba(0, 0, 0, 0);
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(ClassWrapper)
            .FlexRow()
            .AlignItems(0)
            .Height(t.ControlHeight)
            .Background(t.Bg)
            .Border(a.LineWidth, t.BorderColor)
            .BorderRadius(t.BorderRadius)
            .Color(t.TextColor)
            .FontSize(t.InputFontSize)
            .LineHeight(a.LineHeight)
            .When(ElementStateFlags.Hover, r => r
                .Background(t.HoverBg)
                .BorderColor(t.HoverBorderColor))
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
            .LineHeight(a.LineHeightLG)
            .BorderRadius(t.BorderRadiusLG);

        css.Rule(ClassWrapper, ClassFocused)
            .Background(t.ActiveBg)
            .BorderColor(t.ActiveBorderColor)
            .BoxShadow(new BoxShadowLayer(0f, 0f, 0f, t.ActiveShadowSpread, t.ActiveShadowColor));

        css.Rule(ClassWrapper, ClassStatusWarning)
            .BorderColor(a.ColorWarning)
            .When(ElementStateFlags.Hover, r => r.BorderColor(a.ColorWarningBorderHover));

        css.Rule(SelWarningFocused)
            .BorderColor(a.ColorWarning)
            .BoxShadow(new BoxShadowLayer(0f, 0f, 0f, t.ActiveShadowSpread, t.WarningActiveShadowColor));

        css.Rule(ClassWrapper, ClassStatusError)
            .BorderColor(a.ColorError)
            .When(ElementStateFlags.Hover, r => r.BorderColor(a.ColorErrorBorderHover));

        css.Rule(SelErrorFocused)
            .BorderColor(a.ColorError)
            .BoxShadow(new BoxShadowLayer(0f, 0f, 0f, t.ActiveShadowSpread, t.ErrorActiveShadowColor));

        css.Rule(ClassWrapper, ClassDisabled)
            .Background(t.DisabledBg)
            .BorderColor(t.BorderColor)
            .Color(t.DisabledTextColor)
            .BoxShadow(BoxShadowToken.None);

        css.Rule(ClassInput)
            .FlexRow()
            .AlignCenter()
            .FlexGrow(1f)
            .Height(CssLength.Percent(100f))
            .WhiteSpaceNoWrap()
            .Padding(0f, t.PaddingInline)
            .Background(transparent)
            .Color(t.TextColor)
            .FontSize(t.InputFontSize)
            .LineHeight(a.LineHeight);

        css.Rule(SelSmInput)
            .Padding(0f, t.PaddingInlineSM)
            .FontSize(t.InputFontSizeSM);

        css.Rule(SelLgInput)
            .Padding(0f, t.PaddingInlineLG)
            .FontSize(t.InputFontSizeLG)
            .LineHeight(a.LineHeightLG);

        css.Rule(ClassInput, ClassPlaceholder)
            .Color(t.PlaceholderColor);

        css.Rule(ClassInput, ClassDisabled)
            .Color(t.DisabledTextColor);

        css.Rule(ClassHandlerWrap)
            .FlexColumn()
            .AlignItems(0)
            .Width(22f)
            .Height(CssLength.Percent(100f))
            .Background(transparent)
            .BorderLeft(a.LineWidth, t.BorderColor);

        css.Rule(SelRtlHandlerWrap)
            .BorderLeftWidth(0f)
            .BorderRight(a.LineWidth, t.BorderColor);

        css.Rule(ClassHandlerBtn)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .FlexGrow(1f)
            .Width(CssLength.Percent(100f))
            .Height(CssLength.Percent(50f))
            .LineHeight(1f)
            .Background(transparent)
            .Color(a.ColorTextDescription)
            .FontSize(8f)
            .When(ElementStateFlags.Hover, r => r
                .Background(a.ColorFillAlter)
                .Color(a.ColorPrimary))
            .When(ElementStateFlags.Disabled, r => r
                .Background(transparent)
                .Color(a.ColorTextDisabled));

        css.Rule(SelSmHandlerBtn)
            .FontSize(7f);

        css.Rule(SelLgHandlerBtn)
            .FontSize(9f);

        css.Rule(ClassHandlerBtn, ClassHandlerDown)
            .BorderTop(a.LineWidth, t.BorderColor);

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
    private double? _value;
    private bool _focused;
    private NodeId _handlerWrapNode = NodeId.None;

    public AntInputNumber(double? initialValue = null)
    {
        if (initialValue.HasValue)
        {
            _value = ClampAndRound(initialValue.Value);
            EditModel.SetText(FormatValue(_value));
        }
    }

    /// <summary>Underlying text edit model for direct numeric keyboard editing.</summary>
    public TextEditModel EditModel { get; } = new();

    /// <summary>Clipboard integration used by Ctrl+C / Ctrl+X / Ctrl+V shortcuts (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard { get => field ?? InputServicesAmbient.TryGetClipboard(MountedArena) ?? AntInput.DefaultSharedClipboard; set; }

    /// <summary>Text measurer used for click-to-position caret hit-testing (defaults to ambient GPU text measurer when hosted).</summary>
    public ITextMeasurer TextMeasurer { get => field ?? InputServicesAmbient.TryGetTextMeasurer(MountedArena) ?? EstimatedTextMeasurer.Instance; set; }

    /// <summary>Current numeric value (clamped to [<see cref="Min"/>, <see cref="Max"/>] and rounded to <see cref="Precision"/>).</summary>
    public double? Value
    {
        get => _value;
        set => SetValueCore(value, notify: false);
    }

    /// <summary>Convenience <see cref="decimal"/> projection of <see cref="Value"/>.</summary>
    public decimal? DecimalValue
    {
        get => _value.HasValue && double.IsFinite(_value.Value) && Math.Abs(_value.Value) <= (double)decimal.MaxValue
            ? (decimal)_value.Value
            : null;
        set => Value = value.HasValue ? (double)value.Value : null;
    }

    /// <summary>Minimum allowed value (inclusive).</summary>
    public double Min { get; set
        {
            if (field == value) return;
            field = value;
            if (_value.HasValue)
            {
                SetValueCore(_value.Value, notify: false);
            }
            SyncStepButtonStates();
        } } = double.NegativeInfinity;

    /// <summary>Maximum allowed value (inclusive).</summary>
    public double Max { get; set
        {
            if (field == value) return;
            field = value;
            if (_value.HasValue)
            {
                SetValueCore(_value.Value, notify: false);
            }
            SyncStepButtonStates();
        } } = double.PositiveInfinity;

    /// <summary>Step increment/decrement applied by Up/Down arrows and step buttons (default <c>1.0</c>).</summary>
    public double Step { get; set
        {
            if (!double.IsFinite(value) || value <= 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "AntInputNumber.Step must be positive and finite.");
            }
            field = value;
        } } = 1.0;

    /// <summary>Optional fixed decimal precision (e.g. <c>2</c> formats <c>1.5</c> as <c>"1.50"</c>).</summary>
    public int? Precision { get; set
        {
            if (value.HasValue && value.Value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "AntInputNumber.Precision must be >= 0.");
            }
            if (field == value) return;
            field = value;
            if (_value.HasValue)
            {
                SetValueCore(_value.Value, notify: false);
            }
        } }

    /// <summary>Control height/font size preset.</summary>
    public AntControlSize Size { get; set { if (field == value) return; field = value; SyncVisualClasses(); } } = AntControlSize.Middle;

    /// <summary>Validation status highlight (<c>Default</c>/<c>Warning</c>/<c>Error</c>).</summary>
    public AntFormStatus Status { get; set { if (field == value) return; field = value; SyncVisualClasses(); } } = AntFormStatus.Default;

    /// <summary>Placeholder shown when <see cref="Value"/> is <see langword="null"/> and edit text is empty.</summary>
    public string? Placeholder { get; set
        {
            if (string.Equals(field, value, StringComparison.Ordinal)) return;
            field = value;
            SyncDisplayText();
        } }

    /// <summary>Disables stepping and text editing.</summary>
    public bool Disabled { get; set
        {
            if (field == value) return;
            field = value;
            if (field) _focused = false;
            SyncInteractionStates();
        } }

    /// <summary>Prevents mutations while allowing focus and Copy.</summary>
    public bool ReadOnly { get; set
        {
            if (field == value) return;
            field = value;
            EditModel.IsReadOnly = value;
            SyncInteractionStates();
        } }

    /// <summary>Shows Up/Down step buttons when <see langword="true"/> (default <see langword="true"/>).</summary>
    public bool Controls { get; set { if (field == value) return; field = value; SyncControlsVisibility(); } } = true;

    /// <summary>Formatted invariant string representation of <see cref="Value"/>.</summary>
    public string FormattedText => FormatValue(_value);

    /// <summary>Inner numeric input node.</summary>
    public NodeId InputNode { get; private set; } = NodeId.None;

    /// <summary>Increment (<c>▲</c>) step button node.</summary>
    public NodeId StepUpButtonNode { get; private set; } = NodeId.None;

    /// <summary>Decrement (<c>▼</c>) step button node.</summary>
    public NodeId StepDownButtonNode { get; private set; } = NodeId.None;

    /// <summary>Callback invoked whenever the committed numeric value changes via user input or stepping.</summary>
    public Action<double?>? ValueChanged { get; set; }

    /// <summary>Increments <see cref="Value"/> by <see cref="Step"/>, rounding to <see cref="Precision"/> and clamping to [<see cref="Min"/>, <see cref="Max"/>].</summary>
    public bool StepUp() => ApplyStep(+1);

    /// <summary>Decrements <see cref="Value"/> by <see cref="Step"/>, rounding to <see cref="Precision"/> and clamping to [<see cref="Min"/>, <see cref="Max"/>].</summary>
    public bool StepDown() => ApplyStep(-1);

    /// <summary>Parses, rounds, and clamps the current text buffer into <see cref="Value"/> (reverting invalid text).</summary>
    public bool CommitText()
    {
        var raw = EditModel.Text.Trim();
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
        EditModel.SetText(FormatValue(_value));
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
        EditModel.IsReadOnly = ReadOnly;

        // Clip child content to the inner rounded padding box so the right-hand stepper never bleeds over rounded borders.
        ref var wrapperLayout = ref LayoutStyleTable.Edit(arena, wrapper);
        wrapperLayout.OverflowX = OverflowMode.Hidden;
        wrapperLayout.OverflowY = OverflowMode.Hidden;

        InputNode = ctx.CreateElement(ElementTag.Input, "ant-input-number-input");
        StyleResolver.SetNodeScope(arena, InputNode, AntInputNumberStyles.StyleKey.ScopeId);
        arena.ToggleClass(InputNode, AntInputNumberStyles.ClassInput, true);
        ref var inputLayout = ref LayoutStyleTable.Edit(arena, InputNode);
        inputLayout.MinWidth = LayoutLength.Px(0f);
        inputLayout.MinHeight = LayoutLength.Px(0f);
        inputLayout.HasFlexShrink = true;
        inputLayout.FlexShrink = 1f;
        inputLayout.AlignSelf = AlignSelf.Stretch;
        inputLayout.OverflowX = OverflowMode.Hidden;
        inputLayout.OverflowY = OverflowMode.Hidden;
        arena.AppendChild(wrapper, InputNode);

        _handlerWrapNode = ctx.CreateElement(ElementTag.Div, "ant-input-number-handler-wrap");
        StyleResolver.SetNodeScope(arena, _handlerWrapNode, AntInputNumberStyles.StyleKey.ScopeId);
        arena.ToggleClass(_handlerWrapNode, AntInputNumberStyles.ClassHandlerWrap, true);
        ref var handlerLayout = ref LayoutStyleTable.Edit(arena, _handlerWrapNode);
        handlerLayout.MinHeight = LayoutLength.Px(0f);
        handlerLayout.HasFlexShrink = true;
        handlerLayout.FlexShrink = 0f;
        handlerLayout.AlignSelf = AlignSelf.Stretch;
        handlerLayout.OverflowX = OverflowMode.Hidden;
        handlerLayout.OverflowY = OverflowMode.Hidden;
        arena.AppendChild(wrapper, _handlerWrapNode);

        StepUpButtonNode = ctx.CreateElement(ElementTag.Button, "ant-input-number-handler-up");
        StyleResolver.SetNodeScope(arena, StepUpButtonNode, AntInputNumberStyles.StyleKey.ScopeId);
        arena.ToggleClass(StepUpButtonNode, AntInputNumberStyles.ClassHandlerBtn, true);
        arena.ToggleClass(StepUpButtonNode, AntInputNumberStyles.ClassHandlerUp, true);
        ref var upLayout = ref LayoutStyleTable.Edit(arena, StepUpButtonNode);
        upLayout.FlexBasis = LayoutLength.Px(0f);
        upLayout.MinHeight = LayoutLength.Px(0f);
        upLayout.HasFlexShrink = true;
        upLayout.FlexShrink = 1f;
        upLayout.OverflowX = OverflowMode.Hidden;
        upLayout.OverflowY = OverflowMode.Hidden;
        arena.SetTabIndex(StepUpButtonNode, -1);
        arena.SetText(StepUpButtonNode, "▲");
        arena.AppendChild(_handlerWrapNode, StepUpButtonNode);

        StepDownButtonNode = ctx.CreateElement(ElementTag.Button, "ant-input-number-handler-down");
        StyleResolver.SetNodeScope(arena, StepDownButtonNode, AntInputNumberStyles.StyleKey.ScopeId);
        arena.ToggleClass(StepDownButtonNode, AntInputNumberStyles.ClassHandlerBtn, true);
        arena.ToggleClass(StepDownButtonNode, AntInputNumberStyles.ClassHandlerDown, true);
        ref var downLayout = ref LayoutStyleTable.Edit(arena, StepDownButtonNode);
        downLayout.FlexBasis = LayoutLength.Px(0f);
        downLayout.MinHeight = LayoutLength.Px(0f);
        downLayout.HasFlexShrink = true;
        downLayout.FlexShrink = 1f;
        downLayout.OverflowX = OverflowMode.Hidden;
        downLayout.OverflowY = OverflowMode.Hidden;
        arena.SetTabIndex(StepDownButtonNode, -1);
        arena.SetText(StepDownButtonNode, "▼");
        arena.AppendChild(_handlerWrapNode, StepDownButtonNode);

        ApplyVisualClasses(arena, wrapper);
        ApplyInteractionStates(arena, wrapper);
        ApplyDisplayText(arena, InputNode);
        ApplyControlsVisibility(arena, _handlerWrapNode);

        void HandleFocus(RoutedEvent evt)
        {
            _ = evt;
            if (Disabled || !arena.IsAlive(wrapper)) return;
            _focused = true;
            arena.ToggleClass(wrapper, AntInputNumberStyles.ClassFocused, true);
            arena.SetStateFlag(wrapper, ElementStateFlags.Focus, true);
            StyleResolver.ResolveNode(arena, wrapper);
            SyncCaretVisualState(arena, InputNode, forceActivityBump: true);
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
            SyncCaretVisualState(arena, InputNode);
        }

        void HandleTextInput(RoutedEvent evt)
        {
            if (Disabled || ReadOnly || string.IsNullOrEmpty(evt.Text)) return;
            if (EditModel.HandleTextInput(evt.Text))
            {
                ApplyDisplayText(arena, InputNode);
                evt.PreventDefault();
            }
        }

        void HandleKeyDown(RoutedEvent evt)
        {
            if (Disabled) return;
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

            if (EditModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
            {
                ApplyDisplayText(arena, InputNode);
                evt.PreventDefault();
            }
        }

        void HandleUpClick(RoutedEvent evt)
        {
            evt.StopPropagation();
            _ = StepUp();
            AntInputEditHelper.RefocusInput(arena, InputNode);
        }

        void HandleDownClick(RoutedEvent evt)
        {
            evt.StopPropagation();
            _ = StepDown();
            AntInputEditHelper.RefocusInput(arena, InputNode);
        }

        var inputNode = InputNode;
        var upBtnNode = StepUpButtonNode;
        var downBtnNode = StepDownButtonNode;

        void OnModelSelectionChanged() => SyncCaretVisualState(arena, inputNode, forceActivityBump: true);

        void HandleInputPointerDown(RoutedEvent evt)
        {
            if (Disabled || !arena.IsAlive(inputNode)) return;
            var fontSize = arena.GetVisualStyle(inputNode).FontSize;
            if (fontSize <= 0f) fontSize = 14f;
            var vp = OverlayPositioner.ComputeNodeViewportRect(arena, inputNode);
            ref var box = ref arena.GetBoxModel(inputNode);
            var localX = evt.PointerX - (vp.X + box.Border.Left + box.Padding.Left);
            _ = EditModel.MoveCaretToX(TextMeasurer, localX, fontSize, extendSelection: (evt.Modifiers & KeyModifiers.Shift) != 0);
            SyncCaretVisualState(arena, inputNode, forceActivityBump: true);
        }

        EditModel.SelectionChanged += OnModelSelectionChanged;
        arena.AddEventListener(inputNode, EventKind.Focus, HandleFocus);
        arena.AddEventListener(inputNode, EventKind.Blur, HandleBlur);
        arena.AddEventListener(inputNode, EventKind.TextInput, HandleTextInput);
        arena.AddEventListener(inputNode, EventKind.KeyDown, HandleKeyDown);
        arena.AddEventListener(inputNode, EventKind.PointerDown, HandleInputPointerDown);
        arena.AddEventListener(upBtnNode, EventKind.Click, HandleUpClick);
        arena.AddEventListener(downBtnNode, EventKind.Click, HandleDownClick);

        disposables.Add(new ActionDisposable(() =>
        {
            EditModel.SelectionChanged -= OnModelSelectionChanged;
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
        if (!RootNode.IsNone && arena.IsAlive(RootNode))
        {
            ApplyVisualClasses(arena, RootNode);
        }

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
        InputNode = NodeId.None;
        _handlerWrapNode = NodeId.None;
        StepUpButtonNode = NodeId.None;
        StepDownButtonNode = NodeId.None;
        _focused = false;
        base.OnUnmounting();
    }

    private bool ApplyStep(int direction)
    {
        if (Disabled || ReadOnly) return false;

        double baseVal;
        var currentText = EditModel.Text;
        var committedText = FormatValue(_value);
        var hasUncommittedText = !string.Equals(currentText, committedText, StringComparison.Ordinal);
        if (hasUncommittedText)
        {
            var raw = currentText.Trim();
            if (raw.Length == 0)
            {
                baseVal = double.IsFinite(Min) && Min > 0.0 ? Min : 0.0;
            }
            else if (double.TryParse(raw, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var parsed)
                && double.IsFinite(parsed))
            {
                baseVal = ClampAndRound(parsed);
            }
            else
            {
                return false;
            }
        }
        else
        {
            baseVal = _value ?? (double.IsFinite(Min) && Min > 0.0 ? Min : 0.0);
        }

        double next;
        try
        {
            // Use decimal arithmetic within safe range to avoid binary float drift (e.g. 0.1 + 0.2).
            if (Math.Abs(baseVal) < 1e15 && Math.Abs(Step) < 1e15)
            {
                var decNext = (decimal)baseVal + ((decimal)Step * direction);
                next = (double)decNext;
            }
            else
            {
                next = baseVal + (Step * direction);
            }
        }
        catch (OverflowException)
        {
            next = baseVal + (Step * direction);
        }

        var changed = SetValueCore(next, notify: true);
        return changed || hasUncommittedText;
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
        var formatted = FormatValue(_value);
        EditModel.SetText(formatted);
        EditModel.SetCaret(formatted.Length);
        SyncDisplayText();
        SyncStepButtonStates();

        if (changed && notify)
        {
            ValueChanged?.Invoke(_value);
        }

        return changed;
    }

    private void ResolveEffectiveBounds(out double lo, out double hi)
    {
        var rawMin = Min <= Max ? Min : Max;
        var rawMax = Min <= Max ? Max : Min;
        if (Precision is int p)
        {
            var digits = Math.Clamp(p, 0, 15);
            var gridLo = double.IsFinite(rawMin) ? RoundBoundInward(rawMin, digits, MidpointRounding.ToPositiveInfinity) : rawMin;
            var gridHi = double.IsFinite(rawMax) ? RoundBoundInward(rawMax, digits, MidpointRounding.ToNegativeInfinity) : rawMax;
            if (gridLo <= gridHi)
            {
                lo = gridLo;
                hi = gridHi;
                return;
            }
        }
        lo = rawMin;
        hi = rawMax;
    }

    private static double RoundBoundInward(double bound, int digits, MidpointRounding mode)
    {
        if (!double.IsFinite(bound) || Math.Abs(bound) > 1e27)
        {
            return bound;
        }
        var dec = (decimal)bound;
        var nearestGrid = Math.Round(dec, digits, MidpointRounding.AwayFromZero);
        if ((double)nearestGrid == bound)
        {
            return bound;
        }
        return (double)Math.Round(dec, digits, mode);
    }

    private double ClampAndRound(double raw)
    {
        ResolveEffectiveBounds(out var effectiveMin, out var effectiveMax);
        var clamped = Math.Clamp(raw, effectiveMin, effectiveMax);
        if (Precision is int p)
        {
            var digits = Math.Clamp(p, 0, 15);
            clamped = Math.Round(clamped, digits, MidpointRounding.AwayFromZero);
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

        if (Precision is int p)
        {
            var fmtDigits = Math.Clamp(p, 0, 28);
            return value.Value.ToString($"F{fmtDigits}", CultureInfo.InvariantCulture);
        }

        return value.Value.ToString("G15", CultureInfo.InvariantCulture);
    }

    private void SyncVisualClasses()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyVisualClasses(MountedArena, RootNode);
        StyleResolver.ResolveTree(MountedArena, RootNode);
    }

    private void SyncInteractionStates()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyInteractionStates(MountedArena, RootNode);
        StyleResolver.ResolveTree(MountedArena, RootNode);
    }

    private void SyncDisplayText()
    {
        if (!IsMountedAlive || MountedArena is null || InputNode.IsNone || !MountedArena.IsAlive(InputNode)) return;
        ApplyDisplayText(MountedArena, InputNode);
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
        StyleResolver.ResolveNode(MountedArena, _handlerWrapNode);
    }

    private void ApplyVisualClasses(NodeArena arena, NodeId wrapper)
    {
        var isRtl = AmbientDirection == AntDirection.Rtl || arena.GetLayoutSpec(wrapper).Direction == LayoutDirection.Rtl;
        arena.ToggleClass(wrapper, AntInputNumberStyles.ClassSm, Size == AntControlSize.Small);
        arena.ToggleClass(wrapper, AntInputNumberStyles.ClassLg, Size == AntControlSize.Large);
        arena.ToggleClass(wrapper, AntInputNumberStyles.ClassRtl, isRtl);
        arena.ToggleClass(wrapper, AntInputNumberStyles.ClassStatusWarning, Status == AntFormStatus.Warning);
        arena.ToggleClass(wrapper, AntInputNumberStyles.ClassStatusError, Status == AntFormStatus.Error);
        arena.ToggleClass(wrapper, AntInputNumberStyles.ClassFocused, _focused);
    }

    private void ApplyInteractionStates(NodeArena arena, NodeId wrapper)
    {
        arena.SetStateFlag(wrapper, ElementStateFlags.Disabled, Disabled);
        arena.ToggleClass(wrapper, AntInputNumberStyles.ClassDisabled, Disabled);
        if (Disabled)
        {
            arena.ToggleClass(wrapper, AntInputNumberStyles.ClassFocused, false);
            arena.SetStateFlag(wrapper, ElementStateFlags.Focus, false);
        }
        if (!InputNode.IsNone && arena.IsAlive(InputNode))
        {
            arena.SetStateFlag(InputNode, ElementStateFlags.Disabled, Disabled);
            arena.ToggleClass(InputNode, AntInputNumberStyles.ClassDisabled, Disabled);
            SyncCaretVisualState(arena, InputNode);
            SyncInputNumberSemantics(arena, InputNode);
        }
        ApplyStepButtonStates(arena);
    }

    private void ApplyStepButtonStates(NodeArena arena)
    {
        ResolveEffectiveBounds(out var effMin, out var effMax);
        var upDisabled = Disabled || ReadOnly || (_value.HasValue && _value.Value >= effMax);
        var downDisabled = Disabled || ReadOnly || (_value.HasValue && _value.Value <= effMin);
        if (!StepUpButtonNode.IsNone && arena.IsAlive(StepUpButtonNode))
        {
            arena.SetStateFlag(StepUpButtonNode, ElementStateFlags.Disabled, upDisabled);
            StyleResolver.ResolveNode(arena, StepUpButtonNode);
        }
        if (!StepDownButtonNode.IsNone && arena.IsAlive(StepDownButtonNode))
        {
            arena.SetStateFlag(StepDownButtonNode, ElementStateFlags.Disabled, downDisabled);
            StyleResolver.ResolveNode(arena, StepDownButtonNode);
        }
    }

    private void ApplyDisplayText(NodeArena arena, NodeId inputNode)
    {
        var hasText = !string.IsNullOrEmpty(EditModel.Text);
        arena.SetText(inputNode, hasText ? EditModel.Text : (Placeholder ?? string.Empty));
        arena.ToggleClass(inputNode, AntInputNumberStyles.ClassPlaceholder, !hasText && !string.IsNullOrEmpty(Placeholder));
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
            name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "Number Input"),
            value: EditModel.Text,
            helpText: AriaHelpText,
            isEnabled: !Disabled,
            isFocusable: !Disabled,
            isHidden: AriaHidden ? true : null);
    }

    private void SyncCaretVisualState(NodeArena arena, NodeId inputNode, bool forceActivityBump = false)
    {
        if (inputNode.IsNone || !arena.IsAlive(inputNode)) return;
        var showingPlaceholder = string.IsNullOrEmpty(EditModel.Text) && !string.IsNullOrEmpty(Placeholder);
        var caretIdx = showingPlaceholder ? 0 : EditModel.DisplayCaretIndex;
        var selStart = showingPlaceholder ? 0 : EditModel.SelectionStart;
        var selEnd = showingPlaceholder ? 0 : EditModel.SelectionEnd;
        TextInputStateTable.For(arena).UpdateCaretAndSelection(
            arena,
            inputNode,
            caretIdx,
            selStart,
            selEnd,
            showingPlaceholder,
            ReadOnly,
            hideCaret: Disabled,
            forceActivityBump: forceActivityBump);
    }

    private void ApplyControlsVisibility(NodeArena arena, NodeId wrap)
    {
        ref var handlerLayout = ref LayoutStyleTable.Edit(arena, wrap);
        handlerLayout.Display = Controls ? LayoutDisplayMode.Flex : LayoutDisplayMode.None;
        if (Controls)
        {
            StyleResolver.ClearInlineStyle(arena, wrap);
        }
        else
        {
            StyleResolver.SetInlineStyle(arena, wrap, new StyleDeclaration
            {
                Border = EdgeInsets.Zero,
                Width = 0f,
                Height = 0f,
                Opacity = 0f
            });
        }
    }
}
