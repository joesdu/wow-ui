using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v5 Component Token for <see cref="AntCard"/>.
/// </summary>
[DesignToken]
public readonly record struct CardToken(
    AliasToken Alias,
    ColorRgba HeaderBg,
    float HeaderFontSize,
    float HeaderFontSizeSM,
    float HeaderHeight,
    float HeaderHeightSM,
    float HeaderPadding,
    float HeaderPaddingSM,
    float BodyPadding,
    float BodyPaddingSM,
    ColorRgba ActionsBg,
    ColorRgba ExtraColor,
    float BorderRadiusLG,
    BoxShadowToken HoverShadow) : IComponentToken<CardToken>
{
    static CardToken IComponentToken<CardToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    /// <summary>Derives default Ant Design v5 <see cref="CardToken"/> values from <paramref name="alias"/> and applies any overrides in <paramref name="patch"/>.</summary>
    public static CardToken FromAlias(in AliasToken alias, in CardTokenPatch patch = default)
    {
        var defaults = new CardToken(
            Alias: alias,
            HeaderBg: ColorRgba.FromPacked(0),
            HeaderFontSize: alias.FontSizeLG,
            HeaderFontSizeSM: alias.FontSize,
            HeaderHeight: MathF.Round(alias.FontSizeLG * alias.LineHeightLG) + alias.Padding * 2f,
            HeaderHeightSM: MathF.Round(alias.FontSize * alias.LineHeight) + alias.PaddingXS * 2f,
            HeaderPadding: alias.PaddingLG,
            HeaderPaddingSM: alias.PaddingSM,
            BodyPadding: alias.PaddingLG,
            BodyPaddingSM: alias.PaddingSM,
            ActionsBg: alias.ColorBgContainer,
            ExtraColor: alias.ColorText,
            BorderRadiusLG: alias.BorderRadiusLG,
            HoverShadow: alias.BoxShadowTertiary);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Ant Design v5 Component Token for <see cref="AntTag"/> and <see cref="AntCheckableTag"/>.
/// </summary>
[DesignToken]
public readonly record struct TagToken(
    AliasToken Alias,
    ColorRgba DefaultBg,
    ColorRgba DefaultColor,
    float FontSize,
    float LineHeight,
    float PaddingInline,
    float BorderRadius,
    float CloseIconMarginInlineStart) : IComponentToken<TagToken>
{
    static TagToken IComponentToken<TagToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    /// <summary>Derives default Ant Design v5 <see cref="TagToken"/> values from <paramref name="alias"/> and applies any overrides in <paramref name="patch"/>.</summary>
    public static TagToken FromAlias(in AliasToken alias, in TagTokenPatch patch = default)
    {
        var defaults = new TagToken(
            Alias: alias,
            DefaultBg: alias.ColorFillQuaternary,
            DefaultColor: alias.ColorText,
            FontSize: alias.FontSizeSM,
            LineHeight: alias.LineHeightSM,
            PaddingInline: MathF.Max(4f, alias.PaddingXS - alias.LineWidth),
            BorderRadius: alias.BorderRadiusSM,
            CloseIconMarginInlineStart: alias.PaddingXXS);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Ant Design v5 Component Token for <see cref="AntBadge"/>.
/// </summary>
[DesignToken]
public readonly record struct BadgeToken(
    AliasToken Alias,
    float IndicatorHeight,
    float IndicatorHeightSM,
    float DotSize,
    float TextFontSize,
    float TextFontSizeSM,
    int TextFontWeight,
    float StatusSize,
    ColorRgba IndicatorBg,
    ColorRgba TextColor,
    int IndicatorZIndex) : IComponentToken<BadgeToken>
{
    static BadgeToken IComponentToken<BadgeToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    /// <summary>Derives default Ant Design v5 <see cref="BadgeToken"/> values from <paramref name="alias"/> and applies any overrides in <paramref name="patch"/>.</summary>
    public static BadgeToken FromAlias(in AliasToken alias, in BadgeTokenPatch patch = default)
    {
        var defaults = new BadgeToken(
            Alias: alias,
            IndicatorHeight: MathF.Round(alias.FontSize * alias.LineHeight) - 2f,
            IndicatorHeightSM: alias.FontSize,
            DotSize: 6f,
            TextFontSize: alias.FontSizeSM,
            TextFontSizeSM: alias.FontSizeSM,
            TextFontWeight: 400,
            StatusSize: 6f,
            IndicatorBg: alias.ColorError,
            TextColor: alias.ColorTextLightSolid,
            IndicatorZIndex: 10);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Ant Design v5 Component Token for <see cref="AntTabs"/>.
/// </summary>
[DesignToken]
public readonly record struct TabsToken(
    AliasToken Alias,
    ColorRgba InkBarColor,
    ColorRgba ItemColor,
    ColorRgba ItemHoverColor,
    ColorRgba ItemSelectedColor,
    ColorRgba ItemActiveColor,
    ColorRgba CardBg,
    float CardHeight,
    float CardGutter,
    float CardPaddingVertical,
    float CardPaddingHorizontal,
    float HorizontalItemGutter,
    float HorizontalItemPaddingVertical,
    float HorizontalMarginBottom,
    float TitleFontSize,
    float TitleFontSizeLG,
    float TitleFontSizeSM,
    float InkBarThickness) : IComponentToken<TabsToken>
{
    static TabsToken IComponentToken<TabsToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    /// <summary>Derives default Ant Design v5 <see cref="TabsToken"/> values from <paramref name="alias"/> and applies any overrides in <paramref name="patch"/>.</summary>
    public static TabsToken FromAlias(in AliasToken alias, in TabsTokenPatch patch = default)
    {
        var defaults = new TabsToken(
            Alias: alias,
            InkBarColor: alias.ColorPrimary,
            ItemColor: alias.ColorText,
            ItemHoverColor: alias.ColorPrimaryHover,
            ItemSelectedColor: alias.ColorPrimary,
            ItemActiveColor: alias.ColorPrimaryActive,
            CardBg: alias.ColorFillAlter,
            CardHeight: alias.ControlHeightLG,
            CardGutter: 2f,
            CardPaddingVertical: alias.PaddingXS,
            CardPaddingHorizontal: alias.Padding,
            HorizontalItemGutter: 32f,
            HorizontalItemPaddingVertical: alias.PaddingSM,
            HorizontalMarginBottom: alias.Margin,
            TitleFontSize: alias.FontSize,
            TitleFontSizeLG: alias.FontSizeLG,
            TitleFontSizeSM: alias.FontSize,
            InkBarThickness: alias.LineWidthBold);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Ant Design v5 Component Token for <see cref="AntList{TItem, TKey}"/>.
/// </summary>
[DesignToken]
public readonly record struct ListToken(
    AliasToken Alias,
    float ContentWidth,
    float ItemPaddingVertical,
    float ItemPaddingHorizontal,
    float ItemPaddingSMVertical,
    float ItemPaddingSMHorizontal,
    float ItemPaddingLGVertical,
    float ItemPaddingLGHorizontal,
    ColorRgba HeaderBg,
    ColorRgba FooterBg,
    ColorRgba EmptyTextColor,
    float TitleMarginBottom,
    float BorderRadiusLG) : IComponentToken<ListToken>
{
    static ListToken IComponentToken<ListToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    /// <summary>Derives default Ant Design v5 <see cref="ListToken"/> values from <paramref name="alias"/> and applies any overrides in <paramref name="patch"/>.</summary>
    public static ListToken FromAlias(in AliasToken alias, in ListTokenPatch patch = default)
    {
        var defaults = new ListToken(
            Alias: alias,
            ContentWidth: 220f,
            ItemPaddingVertical: alias.PaddingContentVertical,
            ItemPaddingHorizontal: alias.PaddingLG,
            ItemPaddingSMVertical: alias.PaddingXS,
            ItemPaddingSMHorizontal: alias.Padding,
            ItemPaddingLGVertical: alias.Padding,
            ItemPaddingLGHorizontal: alias.PaddingLG,
            HeaderBg: ColorRgba.FromPacked(0),
            FooterBg: ColorRgba.FromPacked(0),
            EmptyTextColor: alias.ColorTextDisabled,
            TitleMarginBottom: alias.MarginSM,
            BorderRadiusLG: alias.BorderRadiusLG);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Ant Design v5 Component Token for <see cref="AntTable{TRow, TKey}"/>.
/// </summary>
[DesignToken]
public readonly record struct TableToken(
    AliasToken Alias,
    ColorRgba HeaderBg,
    ColorRgba HeaderColor,
    ColorRgba HeaderSortActiveBg,
    ColorRgba HeaderSortHoverBg,
    ColorRgba HeaderSplitColor,
    ColorRgba BodyBg,
    ColorRgba RowHoverBg,
    ColorRgba RowZebraBg,
    ColorRgba RowSelectedBg,
    ColorRgba RowSelectedHoverBg,
    ColorRgba BorderColor,
    ColorRgba FooterBg,
    ColorRgba FooterColor,
    float CellPaddingBlock,
    float CellPaddingInline,
    float CellPaddingBlockMD,
    float CellPaddingInlineMD,
    float CellPaddingBlockSM,
    float CellPaddingInlineSM,
    float HeaderBorderRadius,
    float CellFontSize,
    float CellFontSizeMD,
    float CellFontSizeSM,
    float RowHeight) : IComponentToken<TableToken>
{
    static TableToken IComponentToken<TableToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    /// <summary>Derives default Ant Design v5 <see cref="TableToken"/> values from <paramref name="alias"/> and applies any overrides in <paramref name="patch"/>.</summary>
    public static TableToken FromAlias(in AliasToken alias, in TableTokenPatch patch = default)
    {
        var defaults = new TableToken(
            Alias: alias,
            HeaderBg: alias.ColorFillAlter,
            HeaderColor: alias.ColorTextHeading,
            HeaderSortActiveBg: alias.ColorFillSecondary,
            HeaderSortHoverBg: alias.ColorFillSecondary,
            HeaderSplitColor: alias.ColorBorderSecondary,
            BodyBg: alias.ColorBgContainer,
            RowHoverBg: alias.ColorFillAlter,
            RowZebraBg: alias.ColorFillQuaternary,
            RowSelectedBg: alias.ControlItemBgActive,
            RowSelectedHoverBg: alias.ControlItemBgActiveHover,
            BorderColor: alias.ColorBorderSecondary,
            FooterBg: alias.ColorFillAlter,
            FooterColor: alias.ColorTextHeading,
            CellPaddingBlock: alias.Padding,
            CellPaddingInline: alias.Padding,
            CellPaddingBlockMD: alias.PaddingSM,
            CellPaddingInlineMD: alias.PaddingXS,
            CellPaddingBlockSM: alias.PaddingXS,
            CellPaddingInlineSM: alias.PaddingXS,
            HeaderBorderRadius: alias.BorderRadiusLG,
            CellFontSize: alias.FontSize,
            CellFontSizeMD: alias.FontSize,
            CellFontSizeSM: alias.FontSize,
            RowHeight: alias.ControlHeight + alias.Padding);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Aggregate optional override patches for all M7-05 Data Display component tokens.
/// </summary>
public struct DataDisplayTokenPatches
{
    public CardTokenPatch Card;
    public TagTokenPatch Tag;
    public BadgeTokenPatch Badge;
    public TabsTokenPatch Tabs;
    public ListTokenPatch List;
    public TableTokenPatch Table;

    /// <summary>True when at least one Data Display token patch specifies an override.</summary>
    public readonly bool HasAnyOverride =>
        Card.HasAnyOverride ||
        Tag.HasAnyOverride ||
        Badge.HasAnyOverride ||
        Tabs.HasAnyOverride ||
        List.HasAnyOverride ||
        Table.HasAnyOverride;

    /// <summary>Computes a deterministic hash over all configured Data Display patches.</summary>
    public readonly uint GetHash()
    {
        var hc = new HashCode();
        hc.Add(Card.GetHash());
        hc.Add(Tag.GetHash());
        hc.Add(Badge.GetHash());
        hc.Add(Tabs.GetHash());
        hc.Add(List.GetHash());
        hc.Add(Table.GetHash());
        return unchecked((uint)hc.ToHashCode());
    }
}

/// <summary>
/// Registers and resolves all M7-05 Data Display Ant Design v5 stylesheets against a <see cref="ThemeSwitchCoordinator"/>
/// or directly onto a <see cref="NodeArena"/>.
/// </summary>
public static class DataDisplayThemeRegistry
{
    /// <summary>Registers all 6 Data Display component types with <paramref name="coordinator"/>.</summary>
    public static void RegisterDataDisplayComponents(ThemeSwitchCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        coordinator.RegisterComponentType<CardToken>(CardStyles.StyleKey, CardStyles.Generate);
        coordinator.RegisterComponentType<TagToken>(TagStyles.StyleKey, TagStyles.Generate);
        coordinator.RegisterComponentType<BadgeToken>(BadgeStyles.StyleKey, BadgeStyles.Generate);
        coordinator.RegisterComponentType<TabsToken>(TabsStyles.StyleKey, TabsStyles.Generate);
        coordinator.RegisterComponentType<ListToken>(ListStyles.StyleKey, ListStyles.Generate);
        coordinator.RegisterComponentType<TableToken>(TableStyles.StyleKey, TableStyles.Generate);
    }

    /// <summary>Registers and resolves all 6 Data Display stylesheets on <paramref name="arena"/> in a single tree pass.</summary>
    public static StyleChangeImpact ApplyDataDisplayTheme(
        NodeArena arena,
        NodeId root,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        in DataDisplayTokenPatches patches = default)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, CardStyles.StyleKey, CardToken.FromAlias(theme.Alias, in patches.Card), patches.Card.GetHash(), CardStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, TagStyles.StyleKey, TagToken.FromAlias(theme.Alias, in patches.Tag), patches.Tag.GetHash(), TagStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, BadgeStyles.StyleKey, BadgeToken.FromAlias(theme.Alias, in patches.Badge), patches.Badge.GetHash(), BadgeStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, TabsStyles.StyleKey, TabsToken.FromAlias(theme.Alias, in patches.Tabs), patches.Tabs.GetHash(), TabsStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, ListStyles.StyleKey, ListToken.FromAlias(theme.Alias, in patches.List), patches.List.GetHash(), ListStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, TableStyles.StyleKey, TableToken.FromAlias(theme.Alias, in patches.Table), patches.Table.GetHash(), TableStyles.Generate));

        return StyleResolver.ResolveTree(arena, root);
    }

    private static void RegisterSheet(NodeArena arena, StyleSheetCache cache, StyleSheetHandle handle)
    {
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }
}
