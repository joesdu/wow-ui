using WowUI.Core;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Component Design Token for all Arc Design text fields and specialized input controls
/// (<see cref="ArcInput"/>, <see cref="ArcTextarea"/>, <see cref="ArcPasswordField"/>, <see cref="ArcPasswordStrength"/>,
/// <see cref="ArcSearchBox"/>, <see cref="ArcSearchField"/>, <see cref="ArcExpandingSearch"/>, <see cref="ArcInlineEdit"/>,
/// <see cref="ArcLazyValueField"/>, <see cref="ArcNumberField"/>, <see cref="ArcMoneyInput"/>, <see cref="ArcPhoneInput"/>,
/// <see cref="ArcScrubInput"/>, <see cref="ArcTagInput"/>, <see cref="ArcMentionInput"/>, <see cref="ArcShortcutRecorder"/>,
/// <see cref="ArcTokenTextEditor"/>, and <see cref="ArcOnScreenKeyboard"/>).
/// Derived deterministically from <see cref="ArcGlobalToken"/> with crisp AntD-calibrated corners and Compact density scaling.
/// </summary>
[DesignToken]
public readonly record struct ArcFieldToken(
    AliasToken Alias,
    bool IsDark,
    bool IsCompact,
    // Control heights
    float ControlHeightSM,
    float ControlHeightMD,
    float ControlHeightLG,
    // Padding & spacing
    float PaddingXSM,
    float PaddingXMD,
    float PaddingXLG,
    float PaddingYSM,
    float PaddingYMD,
    float PaddingYLG,
    float GapSM,
    float GapMD,
    float Space1,
    float Space2,
    float Space3,
    float Space4,
    // Calibrated radii (AntD 2/4/6/8px default, 2/4/4/6px compact)
    float RadiusXS,
    float RadiusSM,
    float RadiusControl,
    float RadiusPanel,
    float RadiusPill,
    // Borders
    float EdgeWidth,
    ColorRgba Border,
    ColorRgba BorderSubtle,
    ColorRgba BorderHover,
    ColorRgba BorderFocus,
    // Surfaces & backgrounds
    ColorRgba Background,
    ColorRgba Surface,
    ColorRgba SurfaceRaised,
    ColorRgba SurfaceMuted,
    ColorRgba SurfaceHover,
    ColorRgba DisabledBg,
    // Text & icons
    ColorRgba Foreground,
    ColorRgba TextSecondary,
    ColorRgba PlaceholderColor,
    ColorRgba IconColor,
    ColorRgba IconHoverColor,
    ColorRgba DisabledText,
    // Accent & interactive
    ColorRgba Accent,
    ColorRgba AccentStrong,
    ColorRgba AccentSubtle,
    ColorRgba AccentForeground,
    ColorRgba ControlFill,
    ColorRgba ControlTrack,
    ColorRgba ControlTrackHover,
    // Semantic status tones
    ColorRgba Info,
    ColorRgba Success,
    ColorRgba Warning,
    ColorRgba Danger,
    ColorRgba InfoSubtle,
    ColorRgba SuccessSubtle,
    ColorRgba WarningSubtle,
    ColorRgba DangerSubtle,
    // Typography
    float FontSizeXS,
    float FontSizeSM,
    float FontSizeMD,
    float FontSizeLG,
    int WeightRegular,
    int WeightMedium,
    int WeightSemibold,
    float LineHeight,
    // Focus rings & elevation shadows
    BoxShadowToken FocusShadow,
    BoxShadowToken DangerFocusShadow,
    BoxShadowToken WarningFocusShadow,
    BoxShadowToken SuccessFocusShadow,
    BoxShadowToken ShadowResting,
    BoxShadowToken ShadowFloating) : IComponentToken<ArcFieldToken>
{
    static ArcFieldToken IComponentToken<ArcFieldToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives an <see cref="ArcFieldToken"/> from <paramref name="alias"/> and applies optional overrides.</summary>
    public static ArcFieldToken FromAlias(in AliasToken alias, in ArcFieldTokenPatch patch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias);
        return FromGlobal(in global, in patch);
    }

    /// <summary>Derives an <see cref="ArcFieldToken"/> from an already-resolved <see cref="ArcGlobalToken"/>.</summary>
    public static ArcFieldToken FromGlobal(in ArcGlobalToken g, in ArcFieldTokenPatch patch = default)
    {
        var focusAlpha = g.IsDark ? 0.28 : 0.18;
        var statusAlpha = g.IsDark ? 0.30 : 0.20;
        var ringWidth = MathF.Max(1.5f, g.FocusRingWidth);

        var defaults = new ArcFieldToken(
            Alias: g.Alias,
            IsDark: g.IsDark,
            IsCompact: g.IsCompact,
            ControlHeightSM: g.ControlSizeSM,
            ControlHeightMD: g.ControlSizeMD,
            ControlHeightLG: g.ControlSizeLG,
            PaddingXSM: g.Space2,
            PaddingXMD: g.Space3,
            PaddingXLG: g.Space4,
            PaddingYSM: g.Space1,
            PaddingYMD: g.IsCompact ? 4f : 6f,
            PaddingYLG: g.Space2,
            GapSM: g.Space1,
            GapMD: g.Space2,
            Space1: g.Space1,
            Space2: g.Space2,
            Space3: g.Space3,
            Space4: g.Space4,
            RadiusXS: g.RadiusXS,
            RadiusSM: g.RadiusSM,
            RadiusControl: g.RadiusControl,
            RadiusPanel: g.RadiusPanel,
            RadiusPill: g.RadiusPill,
            EdgeWidth: g.EdgeWidth,
            Border: g.Border,
            BorderSubtle: g.BorderSubtle,
            BorderHover: g.BorderStrong,
            BorderFocus: g.Accent,
            Background: g.Background,
            Surface: g.Surface,
            SurfaceRaised: g.SurfaceRaised,
            SurfaceMuted: g.SurfaceMuted,
            SurfaceHover: g.ControlTrack,
            DisabledBg: g.SurfaceMuted,
            Foreground: g.Foreground,
            TextSecondary: g.TextSecondary,
            PlaceholderColor: g.TextMuted,
            IconColor: g.TextSecondary,
            IconHoverColor: g.Foreground,
            DisabledText: g.TextMuted,
            Accent: g.Accent,
            AccentStrong: g.AccentStrong,
            AccentSubtle: g.AccentSubtle,
            AccentForeground: g.AccentForeground,
            ControlFill: g.ControlFill,
            ControlTrack: g.ControlTrack,
            ControlTrackHover: g.ControlTrackHover,
            Info: g.Info,
            Success: g.Success,
            Warning: g.Warning,
            Danger: g.Danger,
            InfoSubtle: g.InfoSubtle,
            SuccessSubtle: g.SuccessSubtle,
            WarningSubtle: g.WarningSubtle,
            DangerSubtle: g.DangerSubtle,
            FontSizeXS: g.TypeXS,
            FontSizeSM: g.TypeSM,
            FontSizeMD: g.TypeBase,
            FontSizeLG: g.TypeLG,
            WeightRegular: g.WeightRegular,
            WeightMedium: g.WeightMedium,
            WeightSemibold: g.WeightSemibold,
            LineHeight: g.LeadingBody,
            FocusShadow: new BoxShadowToken(
                new BoxShadowLayer(0f, 0f, 0f, ringWidth, ArcOklch.WithAlpha(g.Accent, focusAlpha)),
                LayerCount: 1),
            DangerFocusShadow: new BoxShadowToken(
                new BoxShadowLayer(0f, 0f, 0f, ringWidth, ArcOklch.WithAlpha(g.Danger, statusAlpha)),
                LayerCount: 1),
            WarningFocusShadow: new BoxShadowToken(
                new BoxShadowLayer(0f, 0f, 0f, ringWidth, ArcOklch.WithAlpha(g.Warning, statusAlpha)),
                LayerCount: 1),
            SuccessFocusShadow: new BoxShadowToken(
                new BoxShadowLayer(0f, 0f, 0f, ringWidth, ArcOklch.WithAlpha(g.Success, statusAlpha)),
                LayerCount: 1),
            ShadowResting: g.ShadowResting,
            ShadowFloating: g.ShadowFloating);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Component Design Token for <see cref="ArcForm"/> and <see cref="ArcFormItem{TValue}"/>.
/// Tracks compact-responsive <see cref="ArcGlobalToken.FormItemGap"/>, label typography, and validation feedback colors.
/// </summary>
[DesignToken]
public readonly record struct ArcFormToken(
    AliasToken Alias,
    bool IsDark,
    bool IsCompact,
    float ItemGap,
    float InlineGap,
    float LabelGap,
    float LabelGapHorizontal,
    float LabelHeight,
    float LabelFontSize,
    int LabelFontWeight,
    float HelpFontSize,
    float LineHeight,
    ColorRgba LabelColor,
    ColorRgba RequiredColor,
    ColorRgba HelpColor,
    ColorRgba ErrorColor,
    ColorRgba WarningColor,
    ColorRgba SuccessColor,
    ColorRgba InfoColor,
    ColorRgba Foreground,
    float RadiusControl) : IComponentToken<ArcFormToken>
{
    static ArcFormToken IComponentToken<ArcFormToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives an <see cref="ArcFormToken"/> from <paramref name="alias"/> and applies optional overrides.</summary>
    public static ArcFormToken FromAlias(in AliasToken alias, in ArcFormTokenPatch patch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias);
        return FromGlobal(in global, in patch);
    }

    /// <summary>Derives an <see cref="ArcFormToken"/> from an already-resolved <see cref="ArcGlobalToken"/>.</summary>
    public static ArcFormToken FromGlobal(in ArcGlobalToken g, in ArcFormTokenPatch patch = default)
    {
        var defaults = new ArcFormToken(
            Alias: g.Alias,
            IsDark: g.IsDark,
            IsCompact: g.IsCompact,
            ItemGap: g.FormItemGap,
            InlineGap: g.Space4,
            LabelGap: g.IsCompact ? 4f : 6f,
            LabelGapHorizontal: g.Space3,
            LabelHeight: g.ControlSizeMD,
            LabelFontSize: g.TypeSM,
            LabelFontWeight: g.WeightMedium,
            HelpFontSize: g.TypeXS,
            LineHeight: g.LeadingBody,
            LabelColor: g.Foreground,
            RequiredColor: g.Danger,
            HelpColor: g.TextSecondary,
            ErrorColor: g.Danger,
            WarningColor: g.Warning,
            SuccessColor: g.Success,
            InfoColor: g.Info,
            Foreground: g.Foreground,
            RadiusControl: g.RadiusControl);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Zero-reflection theme registry covering all 20 Batch 2 Arc Design components across
/// TextFields (9), SpecialInputs (9), and Forms (2).
/// </summary>
internal static class ArcInputsFormsThemeRegistry
{
    /// <summary>Registers all 20 TextFields, SpecialInputs, and Forms stylesheets into <paramref name="coordinator"/>.</summary>
    public static void RegisterComponents(ThemeSwitchCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        // TextFields (9)
        coordinator.RegisterComponentType<ArcFieldToken>(ArcInput.StyleKey, ArcInput.GenerateStyles);
        coordinator.RegisterComponentType<ArcFieldToken>(ArcTextarea.StyleKey, ArcTextarea.GenerateStyles);
        coordinator.RegisterComponentType<ArcFieldToken>(ArcPasswordField.StyleKey, ArcPasswordField.GenerateStyles);
        coordinator.RegisterComponentType<ArcFieldToken>(ArcPasswordStrength.StyleKey, ArcPasswordStrength.GenerateStyles);
        coordinator.RegisterComponentType<ArcFieldToken>(ArcSearchBox.StyleKey, ArcSearchBox.GenerateStyles);
        coordinator.RegisterComponentType<ArcFieldToken>(ArcSearchField.StyleKey, ArcSearchField.GenerateStyles);
        coordinator.RegisterComponentType<ArcFieldToken>(ArcExpandingSearch.StyleKey, ArcExpandingSearch.GenerateStyles);
        coordinator.RegisterComponentType<ArcFieldToken>(ArcInlineEdit.StyleKey, ArcInlineEdit.GenerateStyles);
        coordinator.RegisterComponentType<ArcFieldToken>(ArcLazyValueField.StyleKey, ArcLazyValueField.GenerateStyles);
        coordinator.RegisterComponentType<ArcFieldToken>(ArcBarcodeScannerInput.StyleKey, ArcBarcodeScannerInput.GenerateStyles);

        // SpecialInputs (9)
        coordinator.RegisterComponentType<ArcFieldToken>(ArcNumberField.StyleKey, ArcNumberField.GenerateStyles);
        coordinator.RegisterComponentType<ArcFieldToken>(ArcMoneyInput.StyleKey, ArcMoneyInput.GenerateStyles);
        coordinator.RegisterComponentType<ArcFieldToken>(ArcPhoneInput.StyleKey, ArcPhoneInput.GenerateStyles);
        coordinator.RegisterComponentType<ArcFieldToken>(ArcScrubInput.StyleKey, ArcScrubInput.GenerateStyles);
        coordinator.RegisterComponentType<ArcFieldToken>(ArcTagInput.StyleKey, ArcTagInput.GenerateStyles);
        coordinator.RegisterComponentType<ArcFieldToken>(ArcMentionInput.StyleKey, ArcMentionInput.GenerateStyles);
        coordinator.RegisterComponentType<ArcFieldToken>(ArcShortcutRecorder.StyleKey, ArcShortcutRecorder.GenerateStyles);
        coordinator.RegisterComponentType<ArcFieldToken>(ArcTokenTextEditor.StyleKey, ArcTokenTextEditor.GenerateStyles);
        coordinator.RegisterComponentType<ArcFieldToken>(ArcOnScreenKeyboard.StyleKey, ArcOnScreenKeyboard.GenerateStyles);

        // Forms (5) — generic ArcFormItem<TValue> emits ArcFormItemStyles
        coordinator.RegisterComponentType<ArcFormToken>(ArcForm.StyleKey, ArcForm.GenerateStyles);
        coordinator.RegisterComponentType<ArcFormToken>(ArcFormItemStyles.StyleKey, ArcFormItemStyles.GenerateStyles);
        coordinator.RegisterComponentType<ArcFormToken>(ArcFormSchemaRenderer.StyleKey, ArcFormSchemaRenderer.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcFormDesigner.StyleKey, ArcFormDesigner.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcRecordEditor.StyleKey, ArcRecordEditor.GenerateStyles);
    }

    /// <summary>Registers all 20 scoped stylesheets for <paramref name="theme"/> into <paramref name="arena"/>.</summary>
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
        var global = ArcGlobalToken.FromAlias(in alias, in globalPatch);
        var fieldToken = ArcFieldToken.FromGlobal(in global);
        var formToken = ArcFormToken.FromGlobal(in global);

        // TextFields (9)
        RegisterSheet(arena, in theme, cache, ArcInput.StyleKey, in fieldToken, patchHash, ArcInput.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcTextarea.StyleKey, in fieldToken, patchHash, ArcTextarea.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcPasswordField.StyleKey, in fieldToken, patchHash, ArcPasswordField.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcPasswordStrength.StyleKey, in fieldToken, patchHash, ArcPasswordStrength.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcSearchBox.StyleKey, in fieldToken, patchHash, ArcSearchBox.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcSearchField.StyleKey, in fieldToken, patchHash, ArcSearchField.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcExpandingSearch.StyleKey, in fieldToken, patchHash, ArcExpandingSearch.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcInlineEdit.StyleKey, in fieldToken, patchHash, ArcInlineEdit.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcLazyValueField.StyleKey, in fieldToken, patchHash, ArcLazyValueField.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcBarcodeScannerInput.StyleKey, in fieldToken, patchHash, ArcBarcodeScannerInput.GenerateStyles);

        // SpecialInputs (9)
        RegisterSheet(arena, in theme, cache, ArcNumberField.StyleKey, in fieldToken, patchHash, ArcNumberField.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcMoneyInput.StyleKey, in fieldToken, patchHash, ArcMoneyInput.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcPhoneInput.StyleKey, in fieldToken, patchHash, ArcPhoneInput.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcScrubInput.StyleKey, in fieldToken, patchHash, ArcScrubInput.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcTagInput.StyleKey, in fieldToken, patchHash, ArcTagInput.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcMentionInput.StyleKey, in fieldToken, patchHash, ArcMentionInput.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcShortcutRecorder.StyleKey, in fieldToken, patchHash, ArcShortcutRecorder.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcTokenTextEditor.StyleKey, in fieldToken, patchHash, ArcTokenTextEditor.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcOnScreenKeyboard.StyleKey, in fieldToken, patchHash, ArcOnScreenKeyboard.GenerateStyles);

        // Forms (5)
        RegisterSheet(arena, in theme, cache, ArcForm.StyleKey, in formToken, patchHash, ArcForm.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcFormItemStyles.StyleKey, in formToken, patchHash, ArcFormItemStyles.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcFormSchemaRenderer.StyleKey, in formToken, patchHash, ArcFormSchemaRenderer.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcFormDesigner.StyleKey, in global, patchHash, ArcFormDesigner.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcRecordEditor.StyleKey, in global, patchHash, ArcRecordEditor.GenerateStyles);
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
