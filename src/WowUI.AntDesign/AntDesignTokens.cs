using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v5 Component Token for Button (<see cref="AntButton"/>).
/// Preserves the original 6 fields (<c>Alias</c>, <c>PrimaryColor</c>, <c>ContentFontSize</c>,
/// <c>PaddingInline</c>, <c>BorderRadius</c>, <c>ControlHeight</c>) for 100% backward compatibility
/// while adding full AntD v5 size/variant/state defaults.
/// </summary>
[DesignToken]
public readonly record struct ButtonToken(
    AliasToken Alias,
    ColorRgba PrimaryColor,
    float ContentFontSize,
    float PaddingInline,
    float BorderRadius,
    float ControlHeight,
    float ContentFontSizeSM,
    float ContentFontSizeLG,
    float ContentLineHeight,
    float PaddingInlineSM,
    float PaddingInlineLG,
    float ControlHeightSM,
    float ControlHeightLG,
    float BorderRadiusSM,
    float BorderRadiusLG,
    int FontWeight,
    ColorRgba DefaultBg,
    ColorRgba DefaultColor,
    ColorRgba DefaultBorderColor,
    ColorRgba DefaultHoverBg,
    ColorRgba DefaultHoverColor,
    ColorRgba DefaultHoverBorderColor,
    ColorRgba DefaultActiveBg,
    ColorRgba DefaultActiveColor,
    ColorRgba DefaultActiveBorderColor,
    ColorRgba DefaultGhostColor,
    ColorRgba DefaultGhostBorderColor,
    ColorRgba DangerColor,
    ColorRgba TextHoverBg,
    ColorRgba TextActiveBg,
    ColorRgba LinkHoverBg,
    ColorRgba BorderColorDisabled,
    ColorRgba PrimaryShadowColor,
    ColorRgba DefaultShadowColor,
    ColorRgba DangerShadowColor,
    float OpacityLoading) : IComponentToken<ButtonToken>
{
    static ButtonToken IComponentToken<ButtonToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    /// <summary>Derives Ant Design v5 Button defaults from <paramref name="alias"/> and applies optional overrides.</summary>
    public static ButtonToken FromAlias(in AliasToken alias, in ButtonTokenPatch patch = default)
    {
        var defaults = new ButtonToken(
            Alias: alias,
            PrimaryColor: ColorRgba.FromHex("#FFFFFF"),
            ContentFontSize: alias.FontSize,
            PaddingInline: alias.PaddingMD - alias.LineWidth,
            BorderRadius: alias.BorderRadius,
            ControlHeight: alias.ControlHeight,
            ContentFontSizeSM: alias.FontSize,
            ContentFontSizeLG: alias.FontSizeLG,
            ContentLineHeight: alias.LineHeight,
            PaddingInlineSM: MathF.Max(0f, alias.PaddingXS - alias.LineWidth),
            PaddingInlineLG: alias.PaddingMD - alias.LineWidth,
            ControlHeightSM: alias.ControlHeightSM,
            ControlHeightLG: alias.ControlHeightLG,
            BorderRadiusSM: alias.BorderRadiusSM,
            BorderRadiusLG: alias.BorderRadiusLG,
            FontWeight: 400,
            DefaultBg: alias.ColorBgContainer,
            DefaultColor: alias.ColorText,
            DefaultBorderColor: alias.ColorBorder,
            DefaultHoverBg: alias.ColorBgContainer,
            DefaultHoverColor: alias.ColorPrimaryHover,
            DefaultHoverBorderColor: alias.ColorPrimaryHover,
            DefaultActiveBg: alias.ColorBgContainer,
            DefaultActiveColor: alias.ColorPrimaryActive,
            DefaultActiveBorderColor: alias.ColorPrimaryActive,
            DefaultGhostColor: alias.ColorBgContainer,
            DefaultGhostBorderColor: alias.ColorBgContainer,
            DangerColor: alias.ColorTextLightSolid,
            TextHoverBg: alias.ColorBgTextHover,
            TextActiveBg: alias.ColorBgTextActive,
            LinkHoverBg: new ColorRgba(0, 0, 0, 0),
            BorderColorDisabled: alias.ColorBorder,
            PrimaryShadowColor: alias.ControlOutline,
            DefaultShadowColor: new ColorRgba(0, 0, 0).WithAlpha(0.02f),
            DangerShadowColor: alias.ColorErrorOutline,
            OpacityLoading: alias.OpacityLoading);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

// ButtonTokenPatch is auto-generated at compile time by DesignTokenSourceGenerator from [DesignToken] ButtonToken.

/// <summary>
/// Ant Design ConfigProvider: supports nested theme scopes, dynamic algorithm switching, and live Token editing.
/// </summary>
public sealed class ConfigProvider
{
    private readonly Signal<ResolvedTheme> _resolvedTheme;
    private readonly ConfigProvider? _parent;
    private AntdComponentTokenPatches _componentOverrides;

    public StyleSheetCache StyleCache { get; }
    public ButtonTokenPatch ButtonOverride { get; private set; }

    /// <summary>Optional component-level token override patches applied when resolving Ant Design component styles.</summary>
    public AntdComponentTokenPatches ComponentOverrides => _componentOverrides;

    /// <summary>Reactive resolved theme signal updated on every <see cref="UpdateTheme(ThemeConfig, ButtonTokenPatch)"/> call.</summary>
    public IReadOnlySignal<ResolvedTheme> Theme => _resolvedTheme;

    /// <summary>Returns <see langword="true"/> when global motion is enabled in the active theme's <see cref="SeedToken"/>.</summary>
    public bool IsMotionEnabled => _resolvedTheme.Value.Alias.Map.Seed.Motion;

    public ConfigProvider(ThemeConfig? config = null, ConfigProvider? parent = null, StyleSheetCache? sharedCache = null)
    {
        _parent = parent;
        StyleCache = sharedCache ?? parent?.StyleCache ?? new StyleSheetCache();
        if (parent is not null)
        {
            _componentOverrides = parent._componentOverrides;
            ButtonOverride = parent.ButtonOverride;
        }
        _resolvedTheme = new Signal<ResolvedTheme>(ThemeEngine.Resolve(config, parent?.Theme.Value));
    }

    public void UpdateTheme(ThemeConfig? nextConfig, ButtonTokenPatch buttonPatch = default)
    {
        ButtonOverride = buttonPatch;
        _componentOverrides.Button = buttonPatch;
        var parentTheme = _parent is not null ? ReactiveScheduler.RunUntracked(() => _parent.Theme.Value) : (ResolvedTheme?)null;
        _resolvedTheme.Value = ThemeEngine.Resolve(nextConfig, parentTheme);
    }

    /// <summary>Updates the active theme configuration along with component-level token override patches.</summary>
    public void UpdateTheme(ThemeConfig? nextConfig, in AntdComponentTokenPatches componentPatches)
    {
        _componentOverrides = componentPatches;
        ButtonOverride = componentPatches.Button;
        var parentTheme = _parent is not null ? ReactiveScheduler.RunUntracked(() => _parent.Theme.Value) : (ResolvedTheme?)null;
        _resolvedTheme.Value = ThemeEngine.Resolve(nextConfig, parentTheme);
    }

    /// <summary>Replaces component-level token overrides without modifying the seed theme config.</summary>
    public void UpdateComponentOverrides(in AntdComponentTokenPatches componentPatches)
    {
        _componentOverrides = componentPatches;
        ButtonOverride = componentPatches.Button;
    }

    public StyleSheetHandle UseButtonStyle(out ButtonToken resolvedToken)
    {
        var theme = _resolvedTheme.Value;
        resolvedToken = ButtonToken.FromAlias(theme.Alias, ButtonOverride);
        return StyleCache.GetOrCreate(theme, ButtonStyles.StyleKey, resolvedToken, ButtonOverride.GetHash(), ButtonStyles.Generate);
    }
}

/// <summary>
/// Reference AntD CSS-in-C# style factory for <see cref="AntButton"/> covering all AntD v5 types, sizes, shapes,
/// danger, ghost, loading, focus-visible, hover, active, and disabled states with zero CSS string overhead.
/// </summary>
public static class ButtonStyles
{
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntButton");
    public static readonly ushort ClassBtn = CssAtomRegistry.Intern("ant-btn");
    public static readonly ushort ClassPrimary = CssAtomRegistry.Intern("ant-btn-primary");
    public static readonly ushort ClassDefault = CssAtomRegistry.Intern("ant-btn-default");
    public static readonly ushort ClassDashed = CssAtomRegistry.Intern("ant-btn-dashed");
    public static readonly ushort ClassText = CssAtomRegistry.Intern("ant-btn-text");
    public static readonly ushort ClassLink = CssAtomRegistry.Intern("ant-btn-link");
    public static readonly ushort ClassSm = CssAtomRegistry.Intern("ant-btn-sm");
    public static readonly ushort ClassLg = CssAtomRegistry.Intern("ant-btn-lg");
    public static readonly ushort ClassCircle = CssAtomRegistry.Intern("ant-btn-circle");
    public static readonly ushort ClassRound = CssAtomRegistry.Intern("ant-btn-round");
    public static readonly ushort ClassDanger = CssAtomRegistry.Intern("ant-btn-dangerous");
    public static readonly ushort ClassGhost = CssAtomRegistry.Intern("ant-btn-background-ghost");
    public static readonly ushort ClassBlock = CssAtomRegistry.Intern("ant-btn-block");
    public static readonly ushort ClassLoading = CssAtomRegistry.Intern("ant-btn-loading");

    private static readonly StyleSelector SelRoundSm = Classes(ClassBtn, ClassRound, ClassSm);
    private static readonly StyleSelector SelRoundLg = Classes(ClassBtn, ClassRound, ClassLg);
    private static readonly StyleSelector SelCircleSm = Classes(ClassBtn, ClassCircle, ClassSm);
    private static readonly StyleSelector SelCircleLg = Classes(ClassBtn, ClassCircle, ClassLg);
    private static readonly StyleSelector SelPrimaryDanger = Classes(ClassBtn, ClassPrimary, ClassDanger);
    private static readonly StyleSelector SelTextDanger = Classes(ClassBtn, ClassText, ClassDanger);
    private static readonly StyleSelector SelLinkDanger = Classes(ClassBtn, ClassLink, ClassDanger);
    private static readonly StyleSelector SelPrimaryGhost = Classes(ClassBtn, ClassPrimary, ClassGhost);
    private static readonly StyleSelector SelDangerGhost = Classes(ClassBtn, ClassDanger, ClassGhost);
    private static readonly StyleSelector SelPrimaryDangerGhost = Classes(ClassBtn, ClassPrimary, ClassDanger, ClassGhost);

    private static StyleSelector Classes(params ushort[] atoms)
        => new([new CompoundSelector(null, atoms, ElementStateFlags.None, null)]);

    public static ResolvedStyleSheet Generate(in ButtonToken token)
    {
        var t = token;
        var transparent = new ColorRgba(0, 0, 0, 0);
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        // Base (.ant-btn) — AntD Default button
        css.Rule(ClassBtn)
            .FlexRow().JustifyCenter().AlignCenter()
            .Gap(t.Alias.PaddingXS)
            .Height(t.ControlHeight)
            .Padding(0f, t.PaddingInline)
            .FontSize(t.ContentFontSize)
            .FontWeight(t.FontWeight)
            .LineHeight(t.ContentLineHeight)
            .BorderRadius(t.BorderRadius)
            .Background(t.DefaultBg)
            .Border(t.Alias.LineWidth, t.DefaultBorderColor)
            .Color(t.DefaultColor)
            .BoxShadow(new BoxShadowLayer(0f, 2f, 0f, 0f, t.DefaultShadowColor))
            .When(ElementStateFlags.Hover, r => r
                .Background(t.DefaultHoverBg)
                .BorderColor(t.DefaultHoverBorderColor)
                .Color(t.DefaultHoverColor))
            .When(ElementStateFlags.Active, r => r
                .Background(t.DefaultActiveBg)
                .BorderColor(t.DefaultActiveBorderColor)
                .Color(t.DefaultActiveColor))
            .When(ElementStateFlags.FocusVisible, r => r
                .BoxShadow(new BoxShadowLayer(0f, 0f, 0f, t.Alias.LineWidthFocus, t.Alias.ControlOutline)))
            .When(ElementStateFlags.Disabled, r => r
                .Background(t.Alias.ColorBgContainerDisabled)
                .BorderColor(t.BorderColorDisabled)
                .Color(t.Alias.ColorTextDisabled)
                .BoxShadow(BoxShadowToken.None));

        // Primary
        css.Rule(ClassBtn, extraClassAtom: ClassPrimary)
            .Background(t.Alias.ColorPrimary)
            .BorderColor(t.Alias.ColorPrimary)
            .Color(t.PrimaryColor)
            .BoxShadow(new BoxShadowLayer(0f, 2f, 0f, 0f, t.PrimaryShadowColor))
            .When(ElementStateFlags.Hover, r => r
                .Background(t.Alias.ColorPrimaryHover)
                .BorderColor(t.Alias.ColorPrimaryHover)
                .Color(t.PrimaryColor))
            .When(ElementStateFlags.Active, r => r
                .Background(t.Alias.ColorPrimaryActive)
                .BorderColor(t.Alias.ColorPrimaryActive)
                .Color(t.PrimaryColor))
            .When(ElementStateFlags.Disabled, r => r
                .Background(t.Alias.ColorBgContainerDisabled)
                .BorderColor(t.BorderColorDisabled)
                .Color(t.Alias.ColorTextDisabled)
                .BoxShadow(BoxShadowToken.None));

        // Dashed
        css.Rule(ClassBtn, extraClassAtom: ClassDashed)
            .Background(t.DefaultBg)
            .Border(t.Alias.LineWidth, t.DefaultBorderColor)
            .Color(t.DefaultColor)
            .When(ElementStateFlags.Hover, r => r
                .BorderColor(t.DefaultHoverBorderColor)
                .Color(t.DefaultHoverColor))
            .When(ElementStateFlags.Active, r => r
                .BorderColor(t.DefaultActiveBorderColor)
                .Color(t.DefaultActiveColor))
            .When(ElementStateFlags.Disabled, r => r
                .Background(t.Alias.ColorBgContainerDisabled)
                .BorderColor(t.BorderColorDisabled)
                .Color(t.Alias.ColorTextDisabled)
                .BoxShadow(BoxShadowToken.None));

        // Text
        css.Rule(ClassBtn, extraClassAtom: ClassText)
            .Background(transparent)
            .Border(t.Alias.LineWidth, transparent)
            .Color(t.Alias.ColorText)
            .BoxShadow(BoxShadowToken.None)
            .When(ElementStateFlags.Hover, r => r
                .Background(t.TextHoverBg)
                .BorderColor(transparent)
                .Color(t.Alias.ColorText))
            .When(ElementStateFlags.Active, r => r
                .Background(t.TextActiveBg)
                .BorderColor(transparent)
                .Color(t.Alias.ColorText))
            .When(ElementStateFlags.Disabled, r => r
                .Background(transparent)
                .BorderColor(transparent)
                .Color(t.Alias.ColorTextDisabled));

        // Link
        css.Rule(ClassBtn, extraClassAtom: ClassLink)
            .Background(transparent)
            .Border(t.Alias.LineWidth, transparent)
            .Color(t.Alias.ColorLink)
            .BoxShadow(BoxShadowToken.None)
            .When(ElementStateFlags.Hover, r => r
                .Background(t.LinkHoverBg)
                .BorderColor(transparent)
                .Color(t.Alias.ColorLinkHover))
            .When(ElementStateFlags.Active, r => r
                .Background(t.LinkHoverBg)
                .BorderColor(transparent)
                .Color(t.Alias.ColorLinkActive))
            .When(ElementStateFlags.Disabled, r => r
                .Background(transparent)
                .BorderColor(transparent)
                .Color(t.Alias.ColorTextDisabled));

        // Sizes
        css.Rule(ClassBtn, extraClassAtom: ClassSm)
            .Height(t.ControlHeightSM)
            .Padding(0f, t.PaddingInlineSM)
            .FontSize(t.ContentFontSizeSM)
            .BorderRadius(t.BorderRadiusSM);

        css.Rule(ClassBtn, extraClassAtom: ClassLg)
            .Height(t.ControlHeightLG)
            .Padding(0f, t.PaddingInlineLG)
            .FontSize(t.ContentFontSizeLG)
            .BorderRadius(t.BorderRadiusLG);

        // Shapes (Round / Circle)
        css.Rule(ClassBtn, extraClassAtom: ClassRound)
            .BorderRadius(t.ControlHeight * 0.5f)
            .Padding(0f, t.ControlHeight * 0.5f);

        css.Rule(SelRoundSm)
            .BorderRadius(t.ControlHeightSM * 0.5f)
            .Padding(0f, t.ControlHeightSM * 0.5f);

        css.Rule(SelRoundLg)
            .BorderRadius(t.ControlHeightLG * 0.5f)
            .Padding(0f, t.ControlHeightLG * 0.5f);

        css.Rule(ClassBtn, extraClassAtom: ClassCircle)
            .Width(t.ControlHeight)
            .BorderRadius(t.ControlHeight * 0.5f)
            .Padding(0f);

        css.Rule(SelCircleSm)
            .Width(t.ControlHeightSM)
            .BorderRadius(t.ControlHeightSM * 0.5f)
            .Padding(0f);

        css.Rule(SelCircleLg)
            .Width(t.ControlHeightLG)
            .BorderRadius(t.ControlHeightLG * 0.5f)
            .Padding(0f);

        // Danger variants
        css.Rule(ClassBtn, extraClassAtom: ClassDanger)
            .Color(t.Alias.ColorError)
            .BorderColor(t.Alias.ColorError)
            .When(ElementStateFlags.Hover, r => r
                .Color(t.Alias.ColorErrorBorderHover)
                .BorderColor(t.Alias.ColorErrorBorderHover))
            .When(ElementStateFlags.Active, r => r
                .Color(t.Alias.ColorErrorActive)
                .BorderColor(t.Alias.ColorErrorActive))
            .When(ElementStateFlags.Disabled, r => r
                .Background(t.Alias.ColorBgContainerDisabled)
                .BorderColor(t.BorderColorDisabled)
                .Color(t.Alias.ColorTextDisabled)
                .BoxShadow(BoxShadowToken.None));

        css.Rule(SelPrimaryDanger)
            .Background(t.Alias.ColorError)
            .BorderColor(t.Alias.ColorError)
            .Color(t.DangerColor)
            .BoxShadow(new BoxShadowLayer(0f, 2f, 0f, 0f, t.DangerShadowColor))
            .When(ElementStateFlags.Hover, r => r
                .Background(t.Alias.ColorErrorHover)
                .BorderColor(t.Alias.ColorErrorHover)
                .Color(t.DangerColor))
            .When(ElementStateFlags.Active, r => r
                .Background(t.Alias.ColorErrorActive)
                .BorderColor(t.Alias.ColorErrorActive)
                .Color(t.DangerColor))
            .When(ElementStateFlags.Disabled, r => r
                .Background(t.Alias.ColorBgContainerDisabled)
                .BorderColor(t.BorderColorDisabled)
                .Color(t.Alias.ColorTextDisabled)
                .BoxShadow(BoxShadowToken.None));

        css.Rule(SelTextDanger)
            .Background(transparent)
            .BorderColor(transparent)
            .Color(t.Alias.ColorError)
            .When(ElementStateFlags.Hover, r => r
                .Background(t.Alias.ColorErrorBg)
                .BorderColor(transparent)
                .Color(t.Alias.ColorErrorHover))
            .When(ElementStateFlags.Active, r => r
                .Background(t.Alias.ColorErrorBgHover)
                .BorderColor(transparent)
                .Color(t.Alias.ColorErrorActive))
            .When(ElementStateFlags.Disabled, r => r
                .Background(transparent)
                .BorderColor(transparent)
                .Color(t.Alias.ColorTextDisabled));

        css.Rule(SelLinkDanger)
            .Background(transparent)
            .BorderColor(transparent)
            .Color(t.Alias.ColorError)
            .When(ElementStateFlags.Hover, r => r
                .Background(t.LinkHoverBg)
                .BorderColor(transparent)
                .Color(t.Alias.ColorErrorHover))
            .When(ElementStateFlags.Active, r => r
                .Background(t.LinkHoverBg)
                .BorderColor(transparent)
                .Color(t.Alias.ColorErrorActive))
            .When(ElementStateFlags.Disabled, r => r
                .Background(transparent)
                .BorderColor(transparent)
                .Color(t.Alias.ColorTextDisabled));

        // Ghost variants
        css.Rule(ClassBtn, extraClassAtom: ClassGhost)
            .Background(transparent)
            .Color(t.DefaultGhostColor)
            .BorderColor(t.DefaultGhostBorderColor)
            .BoxShadow(BoxShadowToken.None)
            .When(ElementStateFlags.Hover, r => r
                .Background(transparent)
                .Color(t.Alias.ColorPrimaryHover)
                .BorderColor(t.Alias.ColorPrimaryHover))
            .When(ElementStateFlags.Active, r => r
                .Background(transparent)
                .Color(t.Alias.ColorPrimaryActive)
                .BorderColor(t.Alias.ColorPrimaryActive))
            .When(ElementStateFlags.Disabled, r => r
                .Background(transparent)
                .BorderColor(t.BorderColorDisabled)
                .Color(t.Alias.ColorTextDisabled));

        css.Rule(SelPrimaryGhost)
            .Background(transparent)
            .Color(t.Alias.ColorPrimary)
            .BorderColor(t.Alias.ColorPrimary)
            .BoxShadow(BoxShadowToken.None)
            .When(ElementStateFlags.Hover, r => r
                .Background(transparent)
                .Color(t.Alias.ColorPrimaryHover)
                .BorderColor(t.Alias.ColorPrimaryHover))
            .When(ElementStateFlags.Active, r => r
                .Background(transparent)
                .Color(t.Alias.ColorPrimaryActive)
                .BorderColor(t.Alias.ColorPrimaryActive))
            .When(ElementStateFlags.Disabled, r => r
                .Background(transparent)
                .BorderColor(t.BorderColorDisabled)
                .Color(t.Alias.ColorTextDisabled));

        css.Rule(SelDangerGhost)
            .Background(transparent)
            .Color(t.Alias.ColorError)
            .BorderColor(t.Alias.ColorError)
            .BoxShadow(BoxShadowToken.None)
            .When(ElementStateFlags.Hover, r => r
                .Background(transparent)
                .Color(t.Alias.ColorErrorHover)
                .BorderColor(t.Alias.ColorErrorHover))
            .When(ElementStateFlags.Active, r => r
                .Background(transparent)
                .Color(t.Alias.ColorErrorActive)
                .BorderColor(t.Alias.ColorErrorActive))
            .When(ElementStateFlags.Disabled, r => r
                .Background(transparent)
                .BorderColor(t.BorderColorDisabled)
                .Color(t.Alias.ColorTextDisabled));

        css.Rule(SelPrimaryDangerGhost)
            .Background(transparent)
            .Color(t.Alias.ColorError)
            .BorderColor(t.Alias.ColorError)
            .BoxShadow(BoxShadowToken.None)
            .When(ElementStateFlags.Hover, r => r
                .Background(transparent)
                .Color(t.Alias.ColorErrorHover)
                .BorderColor(t.Alias.ColorErrorHover))
            .When(ElementStateFlags.Active, r => r
                .Background(transparent)
                .Color(t.Alias.ColorErrorActive)
                .BorderColor(t.Alias.ColorErrorActive))
            .When(ElementStateFlags.Disabled, r => r
                .Background(transparent)
                .BorderColor(t.BorderColorDisabled)
                .Color(t.Alias.ColorTextDisabled));

        // Loading state
        css.Rule(ClassBtn, state: ElementStateFlags.Loading)
            .Opacity(t.OpacityLoading);

        css.Rule(ClassBtn, extraClassAtom: ClassLoading)
            .Opacity(t.OpacityLoading);

        return css.Build();
    }
}
