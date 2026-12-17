using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Theme tone for <see cref="AntLayoutSider"/> and <see cref="AntMenu"/>.</summary>
public enum AntSiderTheme : byte
{
    Dark = 0,
    Light = 1
}

/// <summary>Reason why <see cref="AntLayoutSider"/> changed its collapsed state.</summary>
public enum AntSiderCollapseType : byte
{
    ClickTrigger = 0,
    Responsive = 1
}

/// <summary>Responsive breakpoint presets matching Ant Design v5 grid/sider breakpoints.</summary>
public enum AntBreakpoint : byte
{
    Xs = 0, // 480
    Sm = 1, // 576
    Md = 2, // 768
    Lg = 3, // 992
    Xl = 4, // 1200
    Xxl = 5 // 1600
}

/// <summary>Orientation of <see cref="AntSplitter"/> panes.</summary>
public enum AntSplitterLayout : byte
{
    Horizontal = 0,
    Vertical = 1
}

/// <summary>
/// Ant Design v5 Component Token for <see cref="AntLayout"/>, <see cref="AntLayoutHeader"/>,
/// <see cref="AntLayoutSider"/>, <see cref="AntLayoutContent"/>, and <see cref="AntLayoutFooter"/>.
/// </summary>
[DesignToken]
public readonly record struct LayoutToken(
    AliasToken Alias,
    ColorRgba BodyBg,
    ColorRgba HeaderBg,
    float HeaderHeight,
    float HeaderPaddingInline,
    ColorRgba HeaderColor,
    ColorRgba FooterBg,
    float FooterPaddingVertical,
    float FooterPaddingHorizontal,
    ColorRgba SiderBg,
    ColorRgba LightSiderBg,
    ColorRgba TriggerBg,
    ColorRgba LightTriggerBg,
    ColorRgba TriggerColor,
    ColorRgba LightTriggerColor,
    float TriggerHeight) : IComponentToken<LayoutToken>
{
    static LayoutToken IComponentToken<LayoutToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static LayoutToken FromAlias(in AliasToken alias, in LayoutTokenPatch patch = default)
    {
        var defaults = new LayoutToken(
            Alias: alias,
            BodyBg: alias.ColorBgLayout,
            HeaderBg: ColorRgba.FromHex("#001529"),
            HeaderHeight: 64f,
            HeaderPaddingInline: 50f,
            HeaderColor: ColorRgba.FromHex("#FFFFFF").WithAlpha(0.85f),
            FooterBg: alias.ColorBgLayout,
            FooterPaddingVertical: 24f,
            FooterPaddingHorizontal: 50f,
            SiderBg: ColorRgba.FromHex("#001529"),
            LightSiderBg: alias.ColorBgContainer,
            TriggerBg: ColorRgba.FromHex("#002140"),
            LightTriggerBg: alias.ColorBgContainer,
            TriggerColor: ColorRgba.FromHex("#FFFFFF"),
            LightTriggerColor: alias.ColorText,
            TriggerHeight: 48f);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntSplitter"/>.</summary>
[DesignToken]
public readonly record struct SplitterToken(
    AliasToken Alias,
    float SplitBarSize,
    float SplitBarDraggableSize,
    float SplitTriggerSize,
    ColorRgba BarBg,
    ColorRgba BarHoverBg,
    ColorRgba BarActiveBg,
    ColorRgba CollapseBg,
    ColorRgba CollapseColor) : IComponentToken<SplitterToken>
{
    static SplitterToken IComponentToken<SplitterToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static SplitterToken FromAlias(in AliasToken alias, in SplitterTokenPatch patch = default)
    {
        var defaults = new SplitterToken(
            Alias: alias,
            SplitBarSize: 2f,
            SplitBarDraggableSize: 8f,
            SplitTriggerSize: 6f,
            BarBg: alias.ColorFillTertiary,
            BarHoverBg: alias.ColorPrimaryBorderHover,
            BarActiveBg: alias.ColorPrimary,
            CollapseBg: alias.ColorBgElevated,
            CollapseColor: alias.ColorTextSecondary);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}
