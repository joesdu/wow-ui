using WowUI.Core;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Component-level Design Token for all 11 Arc Design button components
/// (<see cref="ArcButton"/>, <see cref="ArcActionButton"/>, <see cref="ArcActionSwap"/>,
/// <see cref="ArcButtonGroup"/>, <see cref="ArcConfirmMorph"/>, <see cref="ArcCopyButton"/>,
/// <see cref="ArcExpandingButtonGroup"/>, <see cref="ArcFloatingButtonGroup"/>,
/// <see cref="ArcIconMorph"/>, <see cref="ArcSplitButton"/>, and <see cref="ArcThemeSwitcher"/>).
/// Derives deterministically from <see cref="ArcGlobalToken"/> with zero reflection.
/// </summary>
[DesignToken]
public readonly record struct ArcButtonToken(
    [DesignTokenIgnore] ArcGlobalToken Global,
    float HeightSM,
    float HeightMD,
    float HeightLG,
    float PaddingXSM,
    float PaddingXMD,
    float PaddingXLG,
    float ActionSizeSM,
    float ActionSizeMD,
    float ActionSizeLG,
    float RadiusControl,
    float RadiusPanel,
    float RadiusPill,
    float FontSizeSM,
    float FontSizeMD,
    float FontSizeLG,
    int FontWeight,
    float Gap,
    float GroupGap,
    float EdgeWidth,
    float DisabledOpacity,
    ColorRgba DefaultBg,
    ColorRgba DefaultBgHover,
    ColorRgba DefaultBgActive,
    ColorRgba DefaultColor,
    ColorRgba DefaultBorder,
    ColorRgba DefaultBorderHover,
    ColorRgba PrimaryBg,
    ColorRgba PrimaryBgHover,
    ColorRgba PrimaryBgActive,
    ColorRgba PrimaryColor,
    ColorRgba SecondaryBg,
    ColorRgba SecondaryBgHover,
    ColorRgba SecondaryColor,
    ColorRgba SecondaryBorder,
    ColorRgba OutlineBorder,
    ColorRgba OutlineBgHover,
    ColorRgba OutlineColor,
    ColorRgba GhostBgHover,
    ColorRgba GhostBgActive,
    ColorRgba GhostColor,
    ColorRgba LinkColor,
    ColorRgba LinkColorHover,
    ColorRgba DangerBg,
    ColorRgba DangerBgHover,
    ColorRgba DangerColor,
    ColorRgba DangerSubtle,
    ColorRgba DangerText,
    ColorRgba ActiveBg,
    ColorRgba ActiveColor,
    ColorRgba SuccessColor,
    ColorRgba SuccessSubtle,
    ColorRgba FloatingBg,
    ColorRgba FloatingBorder,
    ColorRgba TextSecondary,
    ColorRgba TextMuted,
    BoxShadowToken RestingShadow,
    BoxShadowToken RaisedShadow,
    BoxShadowToken FloatingShadow,
    BoxShadowToken FocusShadow) : IComponentToken<ArcButtonToken>
{
    private static readonly ColorRgba White = ColorRgba.FromHex("#FFFFFF");
    private static readonly ColorRgba Black = ColorRgba.FromHex("#000000");
    private static readonly ColorRgba DarkDangerForeground = ColorRgba.FromHex("#1A0808");

    static ArcButtonToken IComponentToken<ArcButtonToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives an <see cref="ArcButtonToken"/> from <paramref name="alias"/> and optional global overrides.</summary>
    public static ArcButtonToken FromAlias(in AliasToken alias, in ArcGlobalTokenPatch globalPatch = default)
    {
        var g = ArcGlobalToken.FromAlias(in alias, in globalPatch);
        var focusShadow = new BoxShadowToken(
            new BoxShadowLayer(0f, 0f, 0f, g.FocusRingWidth, g.FocusRing),
            LayerCount: 1);

        return new ArcButtonToken(
            Global: g,
            HeightSM: g.ControlSizeSM,
            HeightMD: g.ControlSizeMD,
            HeightLG: g.ControlSizeLG,
            PaddingXSM: g.IsCompact ? 8f : 10f,
            PaddingXMD: g.IsCompact ? 10f : 14f,
            PaddingXLG: g.IsCompact ? 14f : 18f,
            ActionSizeSM: g.ControlSizeSM,
            ActionSizeMD: g.ControlSizeMD,
            ActionSizeLG: g.ControlSizeLG,
            RadiusControl: g.RadiusControl,
            RadiusPanel: g.RadiusPanel,
            RadiusPill: g.RadiusPill,
            FontSizeSM: g.TypeSM,
            FontSizeMD: g.TypeBase,
            FontSizeLG: g.TypeLG,
            FontWeight: g.WeightMedium,
            Gap: g.Space2,
            GroupGap: g.Space2,
            EdgeWidth: g.EdgeWidth,
            DisabledOpacity: 0.45f,
            DefaultBg: g.Surface,
            DefaultBgHover: g.SurfaceMuted,
            DefaultBgActive: ArcOklch.MixOklab(g.Surface, g.Foreground, g.IsDark ? 0.14 : 0.08),
            DefaultColor: g.Foreground,
            DefaultBorder: g.Border,
            DefaultBorderHover: g.BorderStrong,
            PrimaryBg: g.Accent,
            PrimaryBgHover: g.AccentStrong,
            PrimaryBgActive: ArcOklch.MixOklab(g.AccentStrong, g.Foreground, 0.12),
            PrimaryColor: g.AccentForeground,
            SecondaryBg: g.SurfaceMuted,
            SecondaryBgHover: ArcOklch.MixOklab(g.SurfaceMuted, g.Foreground, g.IsDark ? 0.10 : 0.06),
            SecondaryColor: g.Foreground,
            SecondaryBorder: g.BorderSubtle,
            OutlineBorder: g.BorderStrong,
            OutlineBgHover: g.AccentSubtle,
            OutlineColor: g.Foreground,
            GhostBgHover: ArcOklch.WithAlpha(g.Foreground, g.IsDark ? 0.10 : 0.06),
            GhostBgActive: ArcOklch.WithAlpha(g.Foreground, g.IsDark ? 0.16 : 0.10),
            GhostColor: g.Foreground,
            LinkColor: g.Accent,
            LinkColorHover: g.AccentStrong,
            DangerBg: g.Danger,
            DangerBgHover: ArcOklch.MixOklab(g.Danger, g.IsDark ? White : Black, 0.14),
            DangerColor: g.IsDark ? DarkDangerForeground : White,
            DangerSubtle: g.DangerSubtle,
            DangerText: g.Danger,
            ActiveBg: g.AccentSubtle,
            ActiveColor: g.Accent,
            SuccessColor: g.Success,
            SuccessSubtle: g.SuccessSubtle,
            FloatingBg: g.SurfaceRaised,
            FloatingBorder: g.Border,
            TextSecondary: g.TextSecondary,
            TextMuted: g.TextMuted,
            RestingShadow: g.ShadowResting,
            RaisedShadow: g.ShadowRaised,
            FloatingShadow: g.ShadowFloating,
            FocusShadow: focusShadow);
    }
}

/// <summary>
/// Component-level Design Token for all 9 Arc Design toggle &amp; selection components
/// (<see cref="ArcCheckbox"/>, <see cref="ArcSwitch"/>, <see cref="ArcRadioGroup{TValue}"/>,
/// <see cref="ArcRadioCards{TValue}"/>, <see cref="ArcSegmentedControl"/>, <see cref="ArcToggleGroup"/>,
/// <see cref="ArcBillingToggle"/>, <see cref="ArcEnumSelector{TEnum}"/>, and <see cref="ArcRating"/>).
/// Derives deterministically from <see cref="ArcGlobalToken"/> with zero reflection.
/// </summary>
[DesignToken]
public readonly record struct ArcToggleToken(
    [DesignTokenIgnore] ArcGlobalToken Global,
    float CheckboxSizeSM,
    float CheckboxSizeMD,
    float CheckboxSizeLG,
    float CheckboxRadius,
    float SwitchWidthSM,
    float SwitchHeightSM,
    float SwitchThumbSM,
    float SwitchWidthMD,
    float SwitchHeightMD,
    float SwitchThumbMD,
    float SwitchWidthLG,
    float SwitchHeightLG,
    float SwitchThumbLG,
    float SwitchPadding,
    float RadioSize,
    float RadioDotSize,
    ColorRgba TrackBg,
    float TrackPadding,
    float TrackRadius,
    float ItemRadius,
    ColorRgba ItemSelectedBg,
    ColorRgba ItemSelectedColor,
    ColorRgba ItemColor,
    ColorRgba ItemHoverColor,
    ColorRgba ItemHoverBg,
    BoxShadowToken ItemSelectedShadow,
    ColorRgba ControlOn,
    ColorRgba ControlOnHover,
    ColorRgba ControlOnSubtle,
    ColorRgba ControlGlyph,
    ColorRgba ControlTrack,
    ColorRgba ControlTrackHover,
    ColorRgba ControlThumb,
    ColorRgba ControlThumbOn,
    BoxShadowToken ControlThumbShadow,
    ColorRgba Surface,
    ColorRgba SurfaceMuted,
    ColorRgba SurfaceRaised,
    ColorRgba Border,
    ColorRgba BorderStrong,
    ColorRgba Foreground,
    ColorRgba TextSecondary,
    ColorRgba TextMuted,
    ColorRgba Accent,
    ColorRgba AccentSubtle,
    ColorRgba AccentForeground,
    ColorRgba Success,
    ColorRgba SuccessSubtle,
    ColorRgba RatingActive,
    ColorRgba RatingInactive,
    float RadiusSM,
    float RadiusControl,
    float RadiusPanel,
    float RadiusPill,
    float EdgeWidth,
    BoxShadowToken FocusShadow,
    int MotionDurationMs,
    float DisabledOpacity) : IComponentToken<ArcToggleToken>
{
    private static readonly ColorRgba LightStarColor = ColorRgba.FromHex("#F3AD20");
    private static readonly ColorRgba DarkStarColor = ColorRgba.FromHex("#FFCB62");

    static ArcToggleToken IComponentToken<ArcToggleToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives an <see cref="ArcToggleToken"/> from <paramref name="alias"/> and optional global overrides.</summary>
    public static ArcToggleToken FromAlias(in AliasToken alias, in ArcGlobalTokenPatch globalPatch = default)
    {
        var g = ArcGlobalToken.FromAlias(in alias, in globalPatch);
        var focusShadow = new BoxShadowToken(
            new BoxShadowLayer(0f, 0f, 0f, g.FocusRingWidth, g.FocusRing),
            LayerCount: 1);

        return new ArcToggleToken(
            Global: g,
            CheckboxSizeSM: g.IsCompact ? 14f : 16f,
            CheckboxSizeMD: g.IsCompact ? 16f : 18f,
            CheckboxSizeLG: g.IsCompact ? 18f : 20f,
            CheckboxRadius: g.RadiusSM,
            SwitchWidthSM: g.IsCompact ? 28f : 32f,
            SwitchHeightSM: g.IsCompact ? 16f : 18f,
            SwitchThumbSM: g.IsCompact ? 12f : 14f,
            SwitchWidthMD: g.IsCompact ? 36f : 42f,
            SwitchHeightMD: g.IsCompact ? 20f : 24f,
            SwitchThumbMD: g.IsCompact ? 16f : 20f,
            SwitchWidthLG: g.IsCompact ? 44f : 50f,
            SwitchHeightLG: g.IsCompact ? 24f : 28f,
            SwitchThumbLG: g.IsCompact ? 20f : 24f,
            SwitchPadding: 2f,
            RadioSize: g.IsCompact ? 16f : 18f,
            RadioDotSize: g.IsCompact ? 7f : 8f,
            TrackBg: g.SurfaceMuted,
            TrackPadding: g.IsCompact ? 2f : 3f,
            TrackRadius: g.RadiusControl,
            ItemRadius: g.RadiusSM,
            ItemSelectedBg: g.SurfaceRaised,
            ItemSelectedColor: g.Foreground,
            ItemColor: g.TextSecondary,
            ItemHoverColor: g.Foreground,
            ItemHoverBg: ArcOklch.WithAlpha(g.Foreground, g.IsDark ? 0.08 : 0.05),
            ItemSelectedShadow: g.ShadowResting,
            ControlOn: g.ControlOn,
            ControlOnHover: g.AccentStrong,
            ControlOnSubtle: g.ControlOnSubtle,
            ControlGlyph: g.ControlGlyph,
            ControlTrack: g.ControlTrack,
            ControlTrackHover: g.ControlTrackHover,
            ControlThumb: g.ControlThumb,
            ControlThumbOn: g.ControlThumbOn,
            ControlThumbShadow: g.ControlThumbShadow,
            Surface: g.Surface,
            SurfaceMuted: g.SurfaceMuted,
            SurfaceRaised: g.SurfaceRaised,
            Border: g.Border,
            BorderStrong: g.BorderStrong,
            Foreground: g.Foreground,
            TextSecondary: g.TextSecondary,
            TextMuted: g.TextMuted,
            Accent: g.Accent,
            AccentSubtle: g.AccentSubtle,
            AccentForeground: g.AccentForeground,
            Success: g.Success,
            SuccessSubtle: g.SuccessSubtle,
            RatingActive: g.IsDark ? DarkStarColor : LightStarColor,
            RatingInactive: g.ControlTrack,
            RadiusSM: g.RadiusSM,
            RadiusControl: g.RadiusControl,
            RadiusPanel: g.RadiusPanel,
            RadiusPill: g.RadiusPill,
            EdgeWidth: g.EdgeWidth,
            FocusShadow: focusShadow,
            MotionDurationMs: g.DurationFastMs,
            DisabledOpacity: 0.45f);
    }
}

/// <summary>
/// Zero-reflection group theme registry registering all 20 Batch 1 components
/// (11 Buttons + 9 Toggles) into <see cref="ThemeSwitchCoordinator"/> and <see cref="NodeArena"/>.
/// </summary>
internal static class ArcButtonsTogglesThemeRegistry
{
    public static void RegisterComponents(ThemeSwitchCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        // Buttons (11)
        coordinator.RegisterComponentType<ArcButtonToken>(ArcButton.StyleKey, ArcButton.GenerateStyles);
        coordinator.RegisterComponentType<ArcButtonToken>(ArcActionButton.StyleKey, ArcActionButton.GenerateStyles);
        coordinator.RegisterComponentType<ArcButtonToken>(ArcActionSwap.StyleKey, ArcActionSwap.GenerateStyles);
        coordinator.RegisterComponentType<ArcButtonToken>(ArcButtonGroup.StyleKey, ArcButtonGroup.GenerateStyles);
        coordinator.RegisterComponentType<ArcButtonToken>(ArcConfirmMorph.StyleKey, ArcConfirmMorph.GenerateStyles);
        coordinator.RegisterComponentType<ArcButtonToken>(ArcCopyButton.StyleKey, ArcCopyButton.GenerateStyles);
        coordinator.RegisterComponentType<ArcButtonToken>(ArcExpandingButtonGroup.StyleKey, ArcExpandingButtonGroup.GenerateStyles);
        coordinator.RegisterComponentType<ArcButtonToken>(ArcFloatingButtonGroup.StyleKey, ArcFloatingButtonGroup.GenerateStyles);
        coordinator.RegisterComponentType<ArcButtonToken>(ArcIconMorph.StyleKey, ArcIconMorph.GenerateStyles);
        coordinator.RegisterComponentType<ArcButtonToken>(ArcSplitButton.StyleKey, ArcSplitButton.GenerateStyles);
        coordinator.RegisterComponentType<ArcButtonToken>(ArcThemeSwitcher.StyleKey, ArcThemeSwitcher.GenerateStyles);

        // Toggles (9)
        coordinator.RegisterComponentType<ArcToggleToken>(ArcCheckbox.StyleKey, ArcCheckbox.GenerateStyles);
        coordinator.RegisterComponentType<ArcToggleToken>(ArcSwitch.StyleKey, ArcSwitch.GenerateStyles);
        coordinator.RegisterComponentType<ArcToggleToken>(ArcRadioGroupStyles.StyleKey, ArcRadioGroupStyles.GenerateStyles);
        coordinator.RegisterComponentType<ArcToggleToken>(ArcRadioCardsStyles.StyleKey, ArcRadioCardsStyles.GenerateStyles);
        coordinator.RegisterComponentType<ArcToggleToken>(ArcSegmentedControl.StyleKey, ArcSegmentedControl.GenerateStyles);
        coordinator.RegisterComponentType<ArcToggleToken>(ArcToggleGroup.StyleKey, ArcToggleGroup.GenerateStyles);
        coordinator.RegisterComponentType<ArcToggleToken>(ArcBillingToggle.StyleKey, ArcBillingToggle.GenerateStyles);
        coordinator.RegisterComponentType<ArcToggleToken>(ArcEnumSelectorStyles.StyleKey, ArcEnumSelectorStyles.GenerateStyles);
        coordinator.RegisterComponentType<ArcToggleToken>(ArcRating.StyleKey, ArcRating.GenerateStyles);
    }

    public static void RegisterSheets(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var globalPatch = config?.GlobalTokenOverride ?? default;
        if (!globalPatch.HasAnyOverride)
        {
            // Buttons (11)
            ArcStyleRegistryHelper.RegisterToken<ArcButtonToken>(arena, in theme, cache, ArcButton.StyleKey, ArcButton.GenerateStyles);
            ArcStyleRegistryHelper.RegisterToken<ArcButtonToken>(arena, in theme, cache, ArcActionButton.StyleKey, ArcActionButton.GenerateStyles);
            ArcStyleRegistryHelper.RegisterToken<ArcButtonToken>(arena, in theme, cache, ArcActionSwap.StyleKey, ArcActionSwap.GenerateStyles);
            ArcStyleRegistryHelper.RegisterToken<ArcButtonToken>(arena, in theme, cache, ArcButtonGroup.StyleKey, ArcButtonGroup.GenerateStyles);
            ArcStyleRegistryHelper.RegisterToken<ArcButtonToken>(arena, in theme, cache, ArcConfirmMorph.StyleKey, ArcConfirmMorph.GenerateStyles);
            ArcStyleRegistryHelper.RegisterToken<ArcButtonToken>(arena, in theme, cache, ArcCopyButton.StyleKey, ArcCopyButton.GenerateStyles);
            ArcStyleRegistryHelper.RegisterToken<ArcButtonToken>(arena, in theme, cache, ArcExpandingButtonGroup.StyleKey, ArcExpandingButtonGroup.GenerateStyles);
            ArcStyleRegistryHelper.RegisterToken<ArcButtonToken>(arena, in theme, cache, ArcFloatingButtonGroup.StyleKey, ArcFloatingButtonGroup.GenerateStyles);
            ArcStyleRegistryHelper.RegisterToken<ArcButtonToken>(arena, in theme, cache, ArcIconMorph.StyleKey, ArcIconMorph.GenerateStyles);
            ArcStyleRegistryHelper.RegisterToken<ArcButtonToken>(arena, in theme, cache, ArcSplitButton.StyleKey, ArcSplitButton.GenerateStyles);
            ArcStyleRegistryHelper.RegisterToken<ArcButtonToken>(arena, in theme, cache, ArcThemeSwitcher.StyleKey, ArcThemeSwitcher.GenerateStyles);

            // Toggles (9)
            ArcStyleRegistryHelper.RegisterToken<ArcToggleToken>(arena, in theme, cache, ArcCheckbox.StyleKey, ArcCheckbox.GenerateStyles);
            ArcStyleRegistryHelper.RegisterToken<ArcToggleToken>(arena, in theme, cache, ArcSwitch.StyleKey, ArcSwitch.GenerateStyles);
            ArcStyleRegistryHelper.RegisterToken<ArcToggleToken>(arena, in theme, cache, ArcRadioGroupStyles.StyleKey, ArcRadioGroupStyles.GenerateStyles);
            ArcStyleRegistryHelper.RegisterToken<ArcToggleToken>(arena, in theme, cache, ArcRadioCardsStyles.StyleKey, ArcRadioCardsStyles.GenerateStyles);
            ArcStyleRegistryHelper.RegisterToken<ArcToggleToken>(arena, in theme, cache, ArcSegmentedControl.StyleKey, ArcSegmentedControl.GenerateStyles);
            ArcStyleRegistryHelper.RegisterToken<ArcToggleToken>(arena, in theme, cache, ArcToggleGroup.StyleKey, ArcToggleGroup.GenerateStyles);
            ArcStyleRegistryHelper.RegisterToken<ArcToggleToken>(arena, in theme, cache, ArcBillingToggle.StyleKey, ArcBillingToggle.GenerateStyles);
            ArcStyleRegistryHelper.RegisterToken<ArcToggleToken>(arena, in theme, cache, ArcEnumSelectorStyles.StyleKey, ArcEnumSelectorStyles.GenerateStyles);
            ArcStyleRegistryHelper.RegisterToken<ArcToggleToken>(arena, in theme, cache, ArcRating.StyleKey, ArcRating.GenerateStyles);
            return;
        }

        var alias = theme.Alias;
        var patchHash = globalPatch.GetHash();
        var btnToken = ArcButtonToken.FromAlias(in alias, in globalPatch);
        var tglToken = ArcToggleToken.FromAlias(in alias, in globalPatch);

        // Buttons (11)
        RegisterWithToken(arena, in theme, cache, ArcButton.StyleKey, in btnToken, patchHash, ArcButton.GenerateStyles);
        RegisterWithToken(arena, in theme, cache, ArcActionButton.StyleKey, in btnToken, patchHash, ArcActionButton.GenerateStyles);
        RegisterWithToken(arena, in theme, cache, ArcActionSwap.StyleKey, in btnToken, patchHash, ArcActionSwap.GenerateStyles);
        RegisterWithToken(arena, in theme, cache, ArcButtonGroup.StyleKey, in btnToken, patchHash, ArcButtonGroup.GenerateStyles);
        RegisterWithToken(arena, in theme, cache, ArcConfirmMorph.StyleKey, in btnToken, patchHash, ArcConfirmMorph.GenerateStyles);
        RegisterWithToken(arena, in theme, cache, ArcCopyButton.StyleKey, in btnToken, patchHash, ArcCopyButton.GenerateStyles);
        RegisterWithToken(arena, in theme, cache, ArcExpandingButtonGroup.StyleKey, in btnToken, patchHash, ArcExpandingButtonGroup.GenerateStyles);
        RegisterWithToken(arena, in theme, cache, ArcFloatingButtonGroup.StyleKey, in btnToken, patchHash, ArcFloatingButtonGroup.GenerateStyles);
        RegisterWithToken(arena, in theme, cache, ArcIconMorph.StyleKey, in btnToken, patchHash, ArcIconMorph.GenerateStyles);
        RegisterWithToken(arena, in theme, cache, ArcSplitButton.StyleKey, in btnToken, patchHash, ArcSplitButton.GenerateStyles);
        RegisterWithToken(arena, in theme, cache, ArcThemeSwitcher.StyleKey, in btnToken, patchHash, ArcThemeSwitcher.GenerateStyles);

        // Toggles (9)
        RegisterWithToken(arena, in theme, cache, ArcCheckbox.StyleKey, in tglToken, patchHash, ArcCheckbox.GenerateStyles);
        RegisterWithToken(arena, in theme, cache, ArcSwitch.StyleKey, in tglToken, patchHash, ArcSwitch.GenerateStyles);
        RegisterWithToken(arena, in theme, cache, ArcRadioGroupStyles.StyleKey, in tglToken, patchHash, ArcRadioGroupStyles.GenerateStyles);
        RegisterWithToken(arena, in theme, cache, ArcRadioCardsStyles.StyleKey, in tglToken, patchHash, ArcRadioCardsStyles.GenerateStyles);
        RegisterWithToken(arena, in theme, cache, ArcSegmentedControl.StyleKey, in tglToken, patchHash, ArcSegmentedControl.GenerateStyles);
        RegisterWithToken(arena, in theme, cache, ArcToggleGroup.StyleKey, in tglToken, patchHash, ArcToggleGroup.GenerateStyles);
        RegisterWithToken(arena, in theme, cache, ArcBillingToggle.StyleKey, in tglToken, patchHash, ArcBillingToggle.GenerateStyles);
        RegisterWithToken(arena, in theme, cache, ArcEnumSelectorStyles.StyleKey, in tglToken, patchHash, ArcEnumSelectorStyles.GenerateStyles);
        RegisterWithToken(arena, in theme, cache, ArcRating.StyleKey, in tglToken, patchHash, ArcRating.GenerateStyles);
    }

    private static void RegisterWithToken<TToken>(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ComponentStyleKey key,
        in TToken token,
        uint patchHash,
        TokenStyleFactory<TToken> factory)
        where TToken : struct
    {
        var handle = cache.GetOrCreate(theme, key, in token, patchHash, factory);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }
}
