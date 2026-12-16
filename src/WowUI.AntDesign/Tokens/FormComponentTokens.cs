using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v5 Component Token for Input and InputNumber.
/// </summary>
[DesignToken]
public readonly record struct InputToken(
    AliasToken Alias,
    float ControlHeight,
    float ControlHeightSM,
    float ControlHeightLG,
    float PaddingBlock,
    float PaddingBlockSM,
    float PaddingBlockLG,
    float PaddingInline,
    float PaddingInlineSM,
    float PaddingInlineLG,
    float InputFontSize,
    float InputFontSizeSM,
    float InputFontSizeLG,
    float BorderRadius,
    float BorderRadiusSM,
    float BorderRadiusLG,
    ColorRgba AddonBg,
    ColorRgba ActiveBorderColor,
    ColorRgba HoverBorderColor,
    ColorRgba ActiveBg,
    ColorRgba HoverBg,
    ColorRgba Bg,
    ColorRgba BorderColor,
    ColorRgba TextColor,
    ColorRgba PlaceholderColor,
    ColorRgba DisabledBg,
    ColorRgba DisabledTextColor,
    ColorRgba ActiveShadowColor,
    ColorRgba ErrorActiveShadowColor,
    ColorRgba WarningActiveShadowColor,
    float ActiveShadowSpread) : IComponentToken<InputToken>
{
    static InputToken IComponentToken<InputToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives Ant Design v5 Input defaults from <paramref name="alias"/> and applies optional overrides.</summary>
    public static InputToken FromAlias(in AliasToken alias, in InputTokenPatch patch = default)
    {
        var paddingBlock = MathF.Max(0f, MathF.Round((alias.ControlHeight - alias.FontSize * alias.LineHeight) * 0.5f, MidpointRounding.AwayFromZero) - alias.LineWidth);
        var paddingBlockSM = MathF.Max(0f, MathF.Round((alias.ControlHeightSM - alias.FontSize * alias.LineHeight) * 0.5f, MidpointRounding.AwayFromZero) - alias.LineWidth);
        var paddingBlockLG = MathF.Max(0f, MathF.Round((alias.ControlHeightLG - alias.FontSizeLG * alias.LineHeightLG) * 0.5f, MidpointRounding.AwayFromZero) - alias.LineWidth);

        var defaults = new InputToken(
            Alias: alias,
            ControlHeight: alias.ControlHeight,
            ControlHeightSM: alias.ControlHeightSM,
            ControlHeightLG: alias.ControlHeightLG,
            PaddingBlock: paddingBlock,
            PaddingBlockSM: paddingBlockSM,
            PaddingBlockLG: paddingBlockLG,
            PaddingInline: MathF.Max(0f, alias.PaddingSM - alias.LineWidth),
            PaddingInlineSM: MathF.Max(0f, alias.PaddingXS - alias.LineWidth),
            PaddingInlineLG: MathF.Max(0f, alias.PaddingSM - alias.LineWidth),
            InputFontSize: alias.FontSize,
            InputFontSizeSM: alias.FontSize,
            InputFontSizeLG: alias.FontSizeLG,
            BorderRadius: alias.BorderRadius,
            BorderRadiusSM: alias.BorderRadiusSM,
            BorderRadiusLG: alias.BorderRadiusLG,
            AddonBg: alias.ColorFillAlter,
            ActiveBorderColor: alias.ColorPrimary,
            HoverBorderColor: alias.ColorPrimaryHover,
            ActiveBg: alias.ColorBgContainer,
            HoverBg: alias.ColorBgContainer,
            Bg: alias.ColorBgContainer,
            BorderColor: alias.ColorBorder,
            TextColor: alias.ColorText,
            PlaceholderColor: alias.ColorTextPlaceholder,
            DisabledBg: alias.ColorBgContainerDisabled,
            DisabledTextColor: alias.ColorTextDisabled,
            ActiveShadowColor: alias.ControlOutline,
            ErrorActiveShadowColor: alias.ColorErrorOutline,
            WarningActiveShadowColor: alias.ColorWarningOutline,
            ActiveShadowSpread: alias.ControlOutlineWidth);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Ant Design v5 Component Token for Checkbox.
/// </summary>
[DesignToken]
public readonly record struct CheckboxToken(
    AliasToken Alias,
    float CheckboxSize,
    float BorderRadius,
    float LineWidth,
    float LabelPaddingInline,
    ColorRgba CheckedBg,
    ColorRgba CheckedHoverBg,
    ColorRgba UncheckedBg,
    ColorRgba BorderColor,
    ColorRgba HoverBorderColor,
    ColorRgba CheckmarkColor,
    ColorRgba DisabledBg,
    ColorRgba DisabledBorderColor,
    ColorRgba DisabledColor) : IComponentToken<CheckboxToken>
{
    static CheckboxToken IComponentToken<CheckboxToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives Ant Design v5 Checkbox defaults from <paramref name="alias"/> and applies optional overrides.</summary>
    public static CheckboxToken FromAlias(in AliasToken alias, in CheckboxTokenPatch patch = default)
    {
        var defaults = new CheckboxToken(
            Alias: alias,
            CheckboxSize: alias.ControlInteractiveSize,
            BorderRadius: alias.BorderRadiusSM,
            LineWidth: alias.LineWidth,
            LabelPaddingInline: alias.PaddingXS,
            CheckedBg: alias.ColorPrimary,
            CheckedHoverBg: alias.ColorPrimaryHover,
            UncheckedBg: alias.ColorBgContainer,
            BorderColor: alias.ColorBorder,
            HoverBorderColor: alias.ColorPrimary,
            CheckmarkColor: alias.ColorWhite,
            DisabledBg: alias.ColorBgContainerDisabled,
            DisabledBorderColor: alias.ColorBorder,
            DisabledColor: alias.ColorTextDisabled);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Ant Design v5 Component Token for Radio and RadioGroup.
/// </summary>
[DesignToken]
public readonly record struct RadioToken(
    AliasToken Alias,
    float RadioSize,
    float DotSize,
    ColorRgba DotColorDisabled,
    ColorRgba RadioBg,
    ColorRgba RadioColor,
    ColorRgba BorderColor,
    ColorRgba CheckedBg,
    ColorRgba CheckedBorderColor,
    ColorRgba ButtonBg,
    ColorRgba ButtonCheckedBg,
    ColorRgba ButtonColor,
    ColorRgba ButtonSolidCheckedColor,
    ColorRgba ButtonSolidCheckedBg,
    ColorRgba ButtonSolidCheckedHoverBg,
    ColorRgba ButtonSolidCheckedActiveBg,
    float ButtonPaddingInline,
    float WrapperMarginInlineEnd) : IComponentToken<RadioToken>
{
    static RadioToken IComponentToken<RadioToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives Ant Design v5 Radio defaults from <paramref name="alias"/> and applies optional overrides.</summary>
    public static RadioToken FromAlias(in AliasToken alias, in RadioTokenPatch patch = default)
    {
        var radioSize = alias.ControlInteractiveSize;
        var dotSize = MathF.Max(4f, radioSize - (4f + alias.LineWidth) * 2f);

        var defaults = new RadioToken(
            Alias: alias,
            RadioSize: radioSize,
            DotSize: dotSize,
            DotColorDisabled: alias.ColorTextDisabled,
            RadioBg: alias.ColorBgContainer,
            RadioColor: alias.ColorWhite,
            BorderColor: alias.ColorBorder,
            CheckedBg: alias.ColorPrimary,
            CheckedBorderColor: alias.ColorPrimary,
            ButtonBg: alias.ColorBgContainer,
            ButtonCheckedBg: alias.ColorBgContainer,
            ButtonColor: alias.ColorText,
            ButtonSolidCheckedColor: alias.ColorTextLightSolid,
            ButtonSolidCheckedBg: alias.ColorPrimary,
            ButtonSolidCheckedHoverBg: alias.ColorPrimaryHover,
            ButtonSolidCheckedActiveBg: alias.ColorPrimaryActive,
            ButtonPaddingInline: MathF.Max(0f, alias.Padding - alias.LineWidth),
            WrapperMarginInlineEnd: alias.MarginXS);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Ant Design v5 Component Token for Switch.
/// </summary>
[DesignToken]
public readonly record struct SwitchToken(
    AliasToken Alias,
    float TrackHeight,
    float TrackHeightSM,
    float TrackMinWidth,
    float TrackMinWidthSM,
    float TrackPadding,
    float HandleSize,
    float HandleSizeSM,
    ColorRgba HandleBg,
    ColorRgba HandleShadowColor,
    ColorRgba CheckedBg,
    ColorRgba CheckedHoverBg,
    ColorRgba UncheckedBg,
    ColorRgba UncheckedHoverBg,
    float InnerMinMargin,
    float InnerMaxMargin,
    int MotionDurationMs) : IComponentToken<SwitchToken>
{
    static SwitchToken IComponentToken<SwitchToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives Ant Design v5 Switch defaults from <paramref name="alias"/> and applies optional overrides.</summary>
    public static SwitchToken FromAlias(in AliasToken alias, in SwitchTokenPatch patch = default)
    {
        var trackHeight = MathF.Round(alias.FontSize * alias.LineHeight, MidpointRounding.AwayFromZero);
        var trackHeightSM = alias.ControlHeight * 0.5f;
        const float trackPadding = 2f;
        var handleSize = MathF.Max(8f, trackHeight - trackPadding * 2f);
        var handleSizeSM = MathF.Max(6f, trackHeightSM - trackPadding * 2f);

        var defaults = new SwitchToken(
            Alias: alias,
            TrackHeight: trackHeight,
            TrackHeightSM: trackHeightSM,
            TrackMinWidth: trackHeight * 2f,
            TrackMinWidthSM: trackHeightSM * 1.75f,
            TrackPadding: trackPadding,
            HandleSize: handleSize,
            HandleSizeSM: handleSizeSM,
            HandleBg: alias.ColorWhite,
            HandleShadowColor: new ColorRgba(0, 35, 11).WithAlpha(0.2f),
            CheckedBg: alias.ColorPrimary,
            CheckedHoverBg: alias.ColorPrimaryHover,
            UncheckedBg: alias.ColorTextQuaternary,
            UncheckedHoverBg: alias.ColorTextTertiary,
            InnerMinMargin: handleSize * 0.5f,
            InnerMaxMargin: handleSize + trackPadding * 3f,
            MotionDurationMs: alias.MotionDurationMidMs);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Ant Design v5 Component Token for Select.
/// </summary>
[DesignToken]
public readonly record struct SelectToken(
    AliasToken Alias,
    float ControlHeight,
    float ControlHeightSM,
    float ControlHeightLG,
    float OptionHeight,
    float OptionFontSize,
    float OptionLineHeight,
    float OptionPaddingVertical,
    float OptionPaddingHorizontal,
    ColorRgba OptionActiveBg,
    ColorRgba OptionSelectedBg,
    ColorRgba OptionSelectedColor,
    int OptionSelectedFontWeight,
    ColorRgba SelectorBg,
    ColorRgba ClearBg,
    ColorRgba DropdownBg,
    float BorderRadius,
    float DropdownBorderRadius,
    float DropdownMaxHeight,
    int ZIndexPopup,
    BoxShadowToken DropdownShadow) : IComponentToken<SelectToken>
{
    static SelectToken IComponentToken<SelectToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives Ant Design v5 Select defaults from <paramref name="alias"/> and applies optional overrides.</summary>
    public static SelectToken FromAlias(in AliasToken alias, in SelectTokenPatch patch = default)
    {
        var optionHeight = alias.ControlHeight;
        var optionPaddingV = MathF.Max(0f, MathF.Round((optionHeight - alias.FontSize * alias.LineHeight) * 0.5f, MidpointRounding.AwayFromZero));

        var defaults = new SelectToken(
            Alias: alias,
            ControlHeight: alias.ControlHeight,
            ControlHeightSM: alias.ControlHeightSM,
            ControlHeightLG: alias.ControlHeightLG,
            OptionHeight: optionHeight,
            OptionFontSize: alias.FontSize,
            OptionLineHeight: alias.LineHeight,
            OptionPaddingVertical: optionPaddingV,
            OptionPaddingHorizontal: alias.PaddingSM,
            OptionActiveBg: alias.ControlItemBgHover,
            OptionSelectedBg: alias.ControlItemBgActive,
            OptionSelectedColor: alias.ColorText,
            OptionSelectedFontWeight: alias.FontWeightStrong,
            SelectorBg: alias.ColorBgContainer,
            ClearBg: alias.ColorBgContainer,
            DropdownBg: alias.ColorBgElevated,
            BorderRadius: alias.BorderRadius,
            DropdownBorderRadius: alias.BorderRadiusLG,
            DropdownMaxHeight: 256f,
            ZIndexPopup: alias.ZIndexPopupBase + 50,
            DropdownShadow: alias.BoxShadowSecondary);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Ant Design v5 Component Token for Form and FormItem.
/// </summary>
[DesignToken]
public readonly record struct FormToken(
    AliasToken Alias,
    ColorRgba LabelColor,
    ColorRgba LabelRequiredMarkColor,
    float LabelFontSize,
    float LabelHeight,
    float LabelColonMarginInlineStart,
    float LabelColonMarginInlineEnd,
    float ItemMarginBottom,
    float VerticalLabelPaddingBottom,
    ColorRgba ErrorColor,
    ColorRgba WarningColor,
    ColorRgba SuccessColor,
    float ExplainFontSize,
    float ExplainMinHeight) : IComponentToken<FormToken>
{
    static FormToken IComponentToken<FormToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives Ant Design v5 Form defaults from <paramref name="alias"/> and applies optional overrides.</summary>
    public static FormToken FromAlias(in AliasToken alias, in FormTokenPatch patch = default)
    {
        var defaults = new FormToken(
            Alias: alias,
            LabelColor: alias.ColorTextHeading,
            LabelRequiredMarkColor: alias.ColorError,
            LabelFontSize: alias.FontSize,
            LabelHeight: alias.ControlHeight,
            LabelColonMarginInlineStart: alias.MarginXXS * 0.5f,
            LabelColonMarginInlineEnd: alias.MarginXS,
            ItemMarginBottom: alias.MarginLG,
            VerticalLabelPaddingBottom: alias.PaddingXS,
            ErrorColor: alias.ColorError,
            WarningColor: alias.ColorWarning,
            SuccessColor: alias.ColorSuccess,
            ExplainFontSize: alias.FontSize,
            ExplainMinHeight: MathF.Round(alias.FontSize * alias.LineHeight, MidpointRounding.AwayFromZero));
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}
