using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Component Token for <see cref="AntAnchor"/>.</summary>
[DesignToken]
public readonly record struct AnchorToken(
    AliasToken Alias,
    float LinkPaddingBlock,
    float LinkPaddingInlineStart,
    ColorRgba IndicatorColor,
    ColorRgba TextColor,
    ColorRgba ActiveColor,
    ColorRgba RailColor) : IComponentToken<AnchorToken>
{
    static AnchorToken IComponentToken<AnchorToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static AnchorToken FromAlias(in AliasToken alias, in AnchorTokenPatch patch = default)
    {
        var defaults = new AnchorToken(
            Alias: alias,
            LinkPaddingBlock: alias.PaddingXXS,
            LinkPaddingInlineStart: alias.Padding,
            IndicatorColor: alias.ColorPrimary,
            TextColor: alias.ColorText,
            ActiveColor: alias.ColorPrimary,
            RailColor: alias.ColorSplit);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntBreadcrumb"/>.</summary>
[DesignToken]
public readonly record struct BreadcrumbToken(
    AliasToken Alias,
    ColorRgba ItemColor,
    ColorRgba LastItemColor,
    ColorRgba LinkColor,
    ColorRgba LinkHoverColor,
    ColorRgba SeparatorColor,
    float SeparatorMargin,
    float FontSize,
    float IconFontSize) : IComponentToken<BreadcrumbToken>
{
    static BreadcrumbToken IComponentToken<BreadcrumbToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static BreadcrumbToken FromAlias(in AliasToken alias, in BreadcrumbTokenPatch patch = default)
    {
        var defaults = new BreadcrumbToken(
            Alias: alias,
            ItemColor: alias.ColorTextDescription,
            LastItemColor: alias.ColorText,
            LinkColor: alias.ColorTextDescription,
            LinkHoverColor: alias.ColorText,
            SeparatorColor: alias.ColorTextDescription,
            SeparatorMargin: alias.MarginXS,
            FontSize: alias.FontSize,
            IconFontSize: alias.FontSize);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntDropdown"/> and <see cref="AntDropdownButton"/>.</summary>
[DesignToken]
public readonly record struct DropdownToken(
    AliasToken Alias,
    float PaddingBlock,
    int ZIndexPopup,
    ColorRgba Bg,
    float BorderRadius,
    BoxShadowToken Shadow,
    ColorRgba ItemHoverBg,
    ColorRgba ItemSelectedBg,
    ColorRgba ItemSelectedColor) : IComponentToken<DropdownToken>
{
    static DropdownToken IComponentToken<DropdownToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static DropdownToken FromAlias(in AliasToken alias, in DropdownTokenPatch patch = default)
    {
        var defaults = new DropdownToken(
            Alias: alias,
            PaddingBlock: 5f,
            ZIndexPopup: alias.ZIndexPopupBase + 50,
            Bg: alias.ColorBgElevated,
            BorderRadius: alias.BorderRadiusLG,
            Shadow: alias.BoxShadowSecondary,
            ItemHoverBg: alias.ControlItemBgHover,
            ItemSelectedBg: alias.ControlItemBgActive,
            ItemSelectedColor: alias.ColorPrimary);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntMenu"/>.</summary>
[DesignToken]
public readonly record struct MenuToken(
    AliasToken Alias,
    float ItemHeight,
    float HorizontalLineHeight,
    float ItemPaddingInline,
    float ItemMarginInline,
    float ItemBorderRadius,
    ColorRgba ItemColor,
    ColorRgba ItemHoverColor,
    ColorRgba ItemHoverBg,
    ColorRgba ItemSelectedColor,
    ColorRgba ItemSelectedBg,
    ColorRgba ItemBg,
    ColorRgba SubMenuItemBg,
    ColorRgba DarkItemBg,
    ColorRgba DarkSubMenuItemBg,
    ColorRgba DarkItemColor,
    ColorRgba DarkItemHoverColor,
    ColorRgba DarkItemSelectedBg,
    ColorRgba DarkItemSelectedColor,
    float CollapsedWidth,
    ColorRgba GroupTitleColor,
    ColorRgba PopupBg) : IComponentToken<MenuToken>
{
    static MenuToken IComponentToken<MenuToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static MenuToken FromAlias(in AliasToken alias, in MenuTokenPatch patch = default)
    {
        var defaults = new MenuToken(
            Alias: alias,
            ItemHeight: 40f,
            HorizontalLineHeight: 46f,
            ItemPaddingInline: 16f,
            ItemMarginInline: 4f,
            ItemBorderRadius: alias.BorderRadiusLG,
            ItemColor: alias.ColorText,
            ItemHoverColor: alias.ColorText,
            ItemHoverBg: alias.ColorBgTextHover,
            ItemSelectedColor: alias.ColorPrimary,
            ItemSelectedBg: alias.ControlItemBgActive,
            ItemBg: alias.ColorBgContainer,
            SubMenuItemBg: alias.ColorFillAlter,
            DarkItemBg: ColorRgba.FromHex("#001529"),
            DarkSubMenuItemBg: ColorRgba.FromHex("#000C17"),
            DarkItemColor: ColorRgba.FromHex("#FFFFFF").WithAlpha(0.65f),
            DarkItemHoverColor: ColorRgba.FromHex("#FFFFFF"),
            DarkItemSelectedBg: alias.ColorPrimary,
            DarkItemSelectedColor: ColorRgba.FromHex("#FFFFFF"),
            CollapsedWidth: 80f,
            GroupTitleColor: alias.ColorTextDescription,
            PopupBg: alias.ColorBgElevated);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntPagination"/>.</summary>
[DesignToken]
public readonly record struct PaginationToken(
    AliasToken Alias,
    float ItemSize,
    float ItemSizeSM,
    ColorRgba ItemBg,
    ColorRgba ItemActiveBg,
    ColorRgba ItemActiveColor,
    ColorRgba ItemActiveBorderColor,
    ColorRgba ItemHoverBg) : IComponentToken<PaginationToken>
{
    static PaginationToken IComponentToken<PaginationToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static PaginationToken FromAlias(in AliasToken alias, in PaginationTokenPatch patch = default)
    {
        var defaults = new PaginationToken(
            Alias: alias,
            ItemSize: alias.ControlHeight,
            ItemSizeSM: alias.ControlHeightSM,
            ItemBg: alias.ColorBgContainer,
            ItemActiveBg: alias.ColorBgContainer,
            ItemActiveColor: alias.ColorPrimary,
            ItemActiveBorderColor: alias.ColorPrimary,
            ItemHoverBg: alias.ColorBgTextHover);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntSteps"/>.</summary>
[DesignToken]
public readonly record struct StepsToken(
    AliasToken Alias,
    float IconSize,
    float IconSizeSM,
    float DotSize,
    float DotCurrentSize,
    ColorRgba FinishColor,
    ColorRgba ProcessColor,
    ColorRgba WaitColor,
    ColorRgba ErrorColor,
    ColorRgba TailColor,
    ColorRgba WaitBg,
    ColorRgba FinishBg) : IComponentToken<StepsToken>
{
    static StepsToken IComponentToken<StepsToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static StepsToken FromAlias(in AliasToken alias, in StepsTokenPatch patch = default)
    {
        var defaults = new StepsToken(
            Alias: alias,
            IconSize: 32f,
            IconSizeSM: 24f,
            DotSize: 8f,
            DotCurrentSize: 10f,
            FinishColor: alias.ColorPrimary,
            ProcessColor: alias.ColorPrimary,
            WaitColor: alias.ColorTextDescription,
            ErrorColor: alias.ColorError,
            TailColor: alias.ColorSplit,
            WaitBg: alias.ColorFillContent,
            FinishBg: alias.ControlItemBgActive);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}
