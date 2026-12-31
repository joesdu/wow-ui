using WowUI.Core;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Component Design Token for Arc Design selection controls (<see cref="ArcSelect{TValue}"/>,
/// <see cref="ArcSelectItem"/>, <see cref="ArcMultiSelect{TValue}"/>, <see cref="ArcCombobox"/>,
/// <see cref="ArcMorphSelect"/>, <see cref="ArcCascader"/>, <see cref="ArcTreeSelect"/>,
/// <see cref="ArcChipGroup"/>, and <see cref="ArcTransferBox"/>).
/// </summary>
[DesignToken]
public readonly record struct ArcSelectToken(
    [DesignTokenIgnore] ArcGlobalToken Global,
    float ControlHeightSM,
    float ControlHeightMD,
    float ControlHeightLG,
    float DropdownMaxHeight,
    float OptionHeight,
    float OptionPaddingX,
    float OptionPaddingY,
    float ChipHeight,
    float TransferListWidth,
    float TransferListHeight,
    ColorRgba TriggerBg,
    ColorRgba TriggerBorder,
    ColorRgba TriggerHoverBorder,
    ColorRgba TriggerFocusBorder,
    ColorRgba DropdownBg,
    ColorRgba OptionHoverBg,
    ColorRgba OptionSelectedBg,
    ColorRgba OptionSelectedFg,
    ColorRgba ChipBg,
    ColorRgba ChipFg,
    ColorRgba ChipBorder,
    float ControlRadius,
    float PanelRadius,
    BoxShadowToken DropdownShadow) : IComponentToken<ArcSelectToken>
{
    static ArcSelectToken IComponentToken<ArcSelectToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives an <see cref="ArcSelectToken"/> from <paramref name="alias"/> and optional <paramref name="patch"/>.</summary>
    public static ArcSelectToken FromAlias(in AliasToken alias, in ArcSelectTokenPatch patch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias);
        return FromGlobal(in global, in patch);
    }

    /// <summary>Derives an <see cref="ArcSelectToken"/> from an already-resolved <see cref="ArcGlobalToken"/>.</summary>
    public static ArcSelectToken FromGlobal(in ArcGlobalToken global, in ArcSelectTokenPatch patch = default)
    {
        var compact = global.IsCompact;
        var defaults = new ArcSelectToken(
            Global: global,
            ControlHeightSM: global.ControlSizeSM,
            ControlHeightMD: global.ControlSizeMD,
            ControlHeightLG: global.ControlSizeLG,
            DropdownMaxHeight: compact ? 216f : 260f,
            OptionHeight: compact ? 28f : 34f,
            OptionPaddingX: global.ListItemPaddingX,
            OptionPaddingY: global.ListItemPaddingY,
            ChipHeight: compact ? 20f : 24f,
            TransferListWidth: compact ? 200f : 228f,
            TransferListHeight: compact ? 220f : 264f,
            TriggerBg: global.Surface,
            TriggerBorder: global.Border,
            TriggerHoverBorder: global.BorderStrong,
            TriggerFocusBorder: global.Accent,
            DropdownBg: global.SurfaceRaised,
            OptionHoverBg: global.SurfaceMuted,
            OptionSelectedBg: global.AccentSubtle,
            OptionSelectedFg: global.Accent,
            ChipBg: global.SurfaceMuted,
            ChipFg: global.Foreground,
            ChipBorder: global.Border,
            ControlRadius: global.RadiusControl,
            PanelRadius: global.RadiusPanel,
            DropdownShadow: global.ShadowFloating);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Component Design Token for Arc Design slider controls (<see cref="ArcSlider"/>,
/// <see cref="ArcElasticSlider"/>, <see cref="ArcLensRange"/>, <see cref="ArcRangeHistogramSlider"/>,
/// and <see cref="ArcRulerSlider"/>).
/// </summary>
[DesignToken]
public readonly record struct ArcSliderToken(
    [DesignTokenIgnore] ArcGlobalToken Global,
    float TrackHeight,
    float ThumbSize,
    float ThumbBorderWidth,
    ColorRgba TrackBg,
    ColorRgba TrackHoverBg,
    ColorRgba FillBg,
    ColorRgba ThumbBg,
    ColorRgba ThumbBorder,
    ColorRgba ThumbActiveBorder,
    ColorRgba TickColor,
    ColorRgba TickMajorColor,
    ColorRgba HistogramBarBg,
    ColorRgba HistogramBarActiveBg,
    ColorRgba LensBg,
    ColorRgba LensBorder,
    float TrackRadius,
    float ThumbRadius,
    BoxShadowToken ThumbShadow) : IComponentToken<ArcSliderToken>
{
    /// <summary>Negative half of <see cref="ThumbSize"/> used as CSS <c>left</c> offset so thumbs center on track endpoints.</summary>
    public float ThumbOffsetLeft => -ThumbSize * 0.5f;

    /// <summary>Horizontal container padding guaranteed to fit half of <see cref="ThumbSize"/> in both Default and Compact densities.</summary>
    public float HorizontalPadding => MathF.Max(Global.Space2, ThumbSize * 0.5f);

    /// <summary>Vertical thumb offset centering <see cref="ThumbSize"/> inside the 22px slider stage.</summary>
    public float ThumbTop => (22f - ThumbSize) * 0.5f;

    static ArcSliderToken IComponentToken<ArcSliderToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives an <see cref="ArcSliderToken"/> from <paramref name="alias"/> and optional <paramref name="patch"/>.</summary>
    public static ArcSliderToken FromAlias(in AliasToken alias, in ArcSliderTokenPatch patch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias);
        return FromGlobal(in global, in patch);
    }

    /// <summary>Derives an <see cref="ArcSliderToken"/> from an already-resolved <see cref="ArcGlobalToken"/>.</summary>
    public static ArcSliderToken FromGlobal(in ArcGlobalToken global, in ArcSliderTokenPatch patch = default)
    {
        var compact = global.IsCompact;
        var defaults = new ArcSliderToken(
            Global: global,
            TrackHeight: compact ? 4f : 6f,
            ThumbSize: compact ? 14f : 16f,
            ThumbBorderWidth: 2f,
            TrackBg: global.ControlTrack,
            TrackHoverBg: global.ControlTrackHover,
            FillBg: global.ControlFill,
            ThumbBg: global.ControlThumb,
            ThumbBorder: global.ControlOn,
            ThumbActiveBorder: global.AccentStrong,
            TickColor: global.BorderStrong,
            TickMajorColor: global.TextSecondary,
            HistogramBarBg: global.ControlTrack,
            HistogramBarActiveBg: global.Accent,
            LensBg: global.AccentSubtle,
            LensBorder: global.Accent,
            TrackRadius: global.RadiusPill,
            ThumbRadius: global.RadiusPill,
            ThumbShadow: global.ControlThumbShadow);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Component Design Token for Arc Design date, time, calendar, and color pickers (<see cref="ArcCalendar"/>,
/// <see cref="ArcDatePicker"/>, <see cref="ArcDateRangePicker"/>, <see cref="ArcTimePicker"/>,
/// <see cref="ArcDateTimePicker"/>, and <see cref="ArcColorPicker"/>).
/// </summary>
[DesignToken]
public readonly record struct ArcPickerToken(
    [DesignTokenIgnore] ArcGlobalToken Global,
    float ControlHeightSM,
    float ControlHeightMD,
    float ControlHeightLG,
    float PanelWidth,
    float CellSize,
    float TimeColumnHeight,
    float SwatchSize,
    ColorRgba TriggerBg,
    ColorRgba TriggerBorder,
    ColorRgba TriggerHoverBorder,
    ColorRgba PanelBg,
    ColorRgba CellHoverBg,
    ColorRgba CellSelectedBg,
    ColorRgba CellSelectedFg,
    ColorRgba CellInRangeBg,
    ColorRgba TodayBorder,
    float ControlRadius,
    float PanelRadius,
    float CellRadius,
    BoxShadowToken PanelShadow) : IComponentToken<ArcPickerToken>
{
    /// <summary>Time column height matching the weekday + 6-row day grid span of an adjacent <see cref="ArcCalendar"/>.</summary>
    public float CalendarTimeColumnHeight => 24f + Global.Space2 + (6f * CellSize) + 10f;

    static ArcPickerToken IComponentToken<ArcPickerToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives an <see cref="ArcPickerToken"/> from <paramref name="alias"/> and optional <paramref name="patch"/>.</summary>
    public static ArcPickerToken FromAlias(in AliasToken alias, in ArcPickerTokenPatch patch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias);
        return FromGlobal(in global, in patch);
    }

    /// <summary>Derives an <see cref="ArcPickerToken"/> from an already-resolved <see cref="ArcGlobalToken"/>.</summary>
    public static ArcPickerToken FromGlobal(in ArcGlobalToken global, in ArcPickerTokenPatch patch = default)
    {
        var compact = global.IsCompact;
        var defaults = new ArcPickerToken(
            Global: global,
            ControlHeightSM: global.ControlSizeSM,
            ControlHeightMD: global.ControlSizeMD,
            ControlHeightLG: global.ControlSizeLG,
            PanelWidth: compact ? 256f : 284f,
            CellSize: compact ? 28f : 34f,
            TimeColumnHeight: compact ? 176f : 212f,
            SwatchSize: compact ? 18f : 22f,
            TriggerBg: global.Surface,
            TriggerBorder: global.Border,
            TriggerHoverBorder: global.BorderStrong,
            PanelBg: global.SurfaceRaised,
            CellHoverBg: global.SurfaceMuted,
            CellSelectedBg: global.ControlOn,
            CellSelectedFg: global.ControlGlyph,
            CellInRangeBg: global.AccentSubtle,
            TodayBorder: global.Accent,
            ControlRadius: global.RadiusControl,
            PanelRadius: global.RadiusPanel,
            CellRadius: global.RadiusSM,
            PanelShadow: global.ShadowFloating);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Zero-reflection theme registry for Batch 3 of <see cref="WowUI.ArcDesign"/>:
/// Selects (9), Sliders (5), and Pickers (6) — 20 components total.
/// </summary>
internal static class ArcSelectsPickersThemeRegistry
{
    /// <summary>Registers all 20 Selects, Sliders, and Pickers component stylesheets into <paramref name="coordinator"/>.</summary>
    public static void RegisterComponents(ThemeSwitchCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        // Selects (10)
        coordinator.RegisterComponentType<ArcSelectToken>(ArcSelectStyles.StyleKey, ArcSelectStyles.GenerateStyles);
        coordinator.RegisterComponentType<ArcSelectToken>(ArcSelectItem.StyleKey, ArcSelectItem.GenerateStyles);
        coordinator.RegisterComponentType<ArcSelectToken>(ArcMultiSelectStyles.StyleKey, ArcMultiSelectStyles.GenerateStyles);
        coordinator.RegisterComponentType<ArcSelectToken>(ArcCombobox.StyleKey, ArcCombobox.GenerateStyles);
        coordinator.RegisterComponentType<ArcSelectToken>(ArcMorphSelect.StyleKey, ArcMorphSelect.GenerateStyles);
        coordinator.RegisterComponentType<ArcSelectToken>(ArcCascader.StyleKey, ArcCascader.GenerateStyles);
        coordinator.RegisterComponentType<ArcSelectToken>(ArcTreeSelect.StyleKey, ArcTreeSelect.GenerateStyles);
        coordinator.RegisterComponentType<ArcSelectToken>(ArcChipGroup.StyleKey, ArcChipGroup.GenerateStyles);
        coordinator.RegisterComponentType<ArcSelectToken>(ArcTransferBox.StyleKey, ArcTransferBox.GenerateStyles);
        coordinator.RegisterComponentType<ArcSelectToken>(ArcLookup.StyleKey, ArcLookup.GenerateStyles);

        // Sliders (5)
        coordinator.RegisterComponentType<ArcSliderToken>(ArcSlider.StyleKey, ArcSlider.GenerateStyles);
        coordinator.RegisterComponentType<ArcSliderToken>(ArcElasticSlider.StyleKey, ArcElasticSlider.GenerateStyles);
        coordinator.RegisterComponentType<ArcSliderToken>(ArcLensRange.StyleKey, ArcLensRange.GenerateStyles);
        coordinator.RegisterComponentType<ArcSliderToken>(ArcRangeHistogramSlider.StyleKey, ArcRangeHistogramSlider.GenerateStyles);
        coordinator.RegisterComponentType<ArcSliderToken>(ArcRulerSlider.StyleKey, ArcRulerSlider.GenerateStyles);

        // Pickers (6)
        coordinator.RegisterComponentType<ArcPickerToken>(ArcCalendar.StyleKey, ArcCalendar.GenerateStyles);
        coordinator.RegisterComponentType<ArcPickerToken>(ArcDatePicker.StyleKey, ArcDatePicker.GenerateStyles);
        coordinator.RegisterComponentType<ArcPickerToken>(ArcDateRangePicker.StyleKey, ArcDateRangePicker.GenerateStyles);
        coordinator.RegisterComponentType<ArcPickerToken>(ArcTimePicker.StyleKey, ArcTimePicker.GenerateStyles);
        coordinator.RegisterComponentType<ArcPickerToken>(ArcDateTimePicker.StyleKey, ArcDateTimePicker.GenerateStyles);
        coordinator.RegisterComponentType<ArcPickerToken>(ArcColorPicker.StyleKey, ArcColorPicker.GenerateStyles);
    }

    /// <summary>Registers all 20 Selects, Sliders, and Pickers scoped stylesheets onto <paramref name="arena"/>.</summary>
    public static void RegisterSheets(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var alias = theme.Alias;
        var globalPatch = config?.GlobalTokenOverride ?? default;
        var patchHash = globalPatch.GetHash();
        var globalToken = ArcGlobalToken.FromAlias(in alias, in globalPatch);

        var selectToken = ArcSelectToken.FromGlobal(in globalToken);
        var sliderToken = ArcSliderToken.FromGlobal(in globalToken);
        var pickerToken = ArcPickerToken.FromGlobal(in globalToken);

        // Selects (10)
        RegisterSheet(arena, in theme, cache, ArcSelectStyles.StyleKey, in selectToken, patchHash, ArcSelectStyles.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcSelectItem.StyleKey, in selectToken, patchHash, ArcSelectItem.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcMultiSelectStyles.StyleKey, in selectToken, patchHash, ArcMultiSelectStyles.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcCombobox.StyleKey, in selectToken, patchHash, ArcCombobox.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcMorphSelect.StyleKey, in selectToken, patchHash, ArcMorphSelect.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcCascader.StyleKey, in selectToken, patchHash, ArcCascader.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcTreeSelect.StyleKey, in selectToken, patchHash, ArcTreeSelect.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcChipGroup.StyleKey, in selectToken, patchHash, ArcChipGroup.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcTransferBox.StyleKey, in selectToken, patchHash, ArcTransferBox.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcLookup.StyleKey, in selectToken, patchHash, ArcLookup.GenerateStyles);

        // Sliders (5)
        RegisterSheet(arena, in theme, cache, ArcSlider.StyleKey, in sliderToken, patchHash, ArcSlider.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcElasticSlider.StyleKey, in sliderToken, patchHash, ArcElasticSlider.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcLensRange.StyleKey, in sliderToken, patchHash, ArcLensRange.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcRangeHistogramSlider.StyleKey, in sliderToken, patchHash, ArcRangeHistogramSlider.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcRulerSlider.StyleKey, in sliderToken, patchHash, ArcRulerSlider.GenerateStyles);

        // Pickers (6)
        RegisterSheet(arena, in theme, cache, ArcCalendar.StyleKey, in pickerToken, patchHash, ArcCalendar.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcDatePicker.StyleKey, in pickerToken, patchHash, ArcDatePicker.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcDateRangePicker.StyleKey, in pickerToken, patchHash, ArcDateRangePicker.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcTimePicker.StyleKey, in pickerToken, patchHash, ArcTimePicker.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcDateTimePicker.StyleKey, in pickerToken, patchHash, ArcDateTimePicker.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcColorPicker.StyleKey, in pickerToken, patchHash, ArcColorPicker.GenerateStyles);
    }

    private static void RegisterSheet<TToken>(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ComponentStyleKey key,
        in TToken token,
        uint patchHash,
        TokenStyleFactory<TToken> factory)
        where TToken : struct
    {
        var handle = cache.GetOrCreate(in theme, key, in token, patchHash, factory);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }
}
