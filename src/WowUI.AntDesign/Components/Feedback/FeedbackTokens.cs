using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v5 Component Token for <see cref="AntModal"/>.
/// </summary>
[DesignToken]
public readonly record struct ModalToken(
    AliasToken Alias,
    ColorRgba ContentBg,
    ColorRgba HeaderBg,
    ColorRgba FooterBg,
    ColorRgba TitleColor,
    float TitleFontSize,
    float TitleLineHeight,
    float HeaderPaddingVertical,
    float HeaderPaddingHorizontal,
    float BodyPaddingVertical,
    float BodyPaddingHorizontal,
    float FooterMarginTop,
    float BorderRadiusLG,
    ColorRgba MaskBg,
    BoxShadowToken ContentShadow,
    float DefaultWidth) : IComponentToken<ModalToken>
{
    static ModalToken IComponentToken<ModalToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    /// <summary>Derives default Ant Design v5 <see cref="ModalToken"/> values from <paramref name="alias"/> and applies any overrides in <paramref name="patch"/>.</summary>
    public static ModalToken FromAlias(in AliasToken alias, in ModalTokenPatch patch = default)
    {
        var defaults = new ModalToken(
            Alias: alias,
            ContentBg: alias.ColorBgElevated,
            HeaderBg: alias.ColorBgElevated,
            FooterBg: ColorRgba.FromPacked(0),
            TitleColor: alias.ColorTextHeading,
            TitleFontSize: alias.FontSizeLG,
            TitleLineHeight: alias.LineHeightLG,
            HeaderPaddingVertical: alias.Padding,
            HeaderPaddingHorizontal: alias.PaddingLG,
            BodyPaddingVertical: alias.PaddingSM,
            BodyPaddingHorizontal: alias.PaddingLG,
            FooterMarginTop: alias.MarginSM,
            BorderRadiusLG: alias.BorderRadiusLG,
            MaskBg: alias.ColorBgMask,
            ContentShadow: alias.BoxShadow,
            DefaultWidth: 520f);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Ant Design v5 Component Token for <see cref="AntMessageHost"/> (<see cref="AntMessage"/>).
/// </summary>
[DesignToken]
public readonly record struct MessageToken(
    AliasToken Alias,
    ColorRgba ContentBg,
    float ContentPaddingVertical,
    float ContentPaddingHorizontal,
    float BorderRadiusLG,
    BoxShadowToken ContentShadow,
    float TopOffset,
    int ZIndexPopup) : IComponentToken<MessageToken>
{
    static MessageToken IComponentToken<MessageToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    /// <summary>Derives default Ant Design v5 <see cref="MessageToken"/> values from <paramref name="alias"/> and applies any overrides in <paramref name="patch"/>.</summary>
    public static MessageToken FromAlias(in AliasToken alias, in MessageTokenPatch patch = default)
    {
        var defaults = new MessageToken(
            Alias: alias,
            ContentBg: alias.ColorBgElevated,
            ContentPaddingVertical: alias.PaddingXS + 1f,
            ContentPaddingHorizontal: alias.PaddingSM,
            BorderRadiusLG: alias.BorderRadiusLG,
            ContentShadow: alias.BoxShadow,
            TopOffset: 8f,
            ZIndexPopup: alias.ZIndexPopupBase + 10);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Ant Design v5 Component Token for <see cref="AntNotificationHost"/> (<see cref="AntNotification"/>).
/// </summary>
[DesignToken]
public readonly record struct NotificationToken(
    AliasToken Alias,
    float Width,
    ColorRgba Bg,
    float PaddingVertical,
    float PaddingHorizontal,
    float MarginBottom,
    float EdgeMargin,
    float BorderRadiusLG,
    BoxShadowToken CardShadow,
    int ZIndexPopup) : IComponentToken<NotificationToken>
{
    static NotificationToken IComponentToken<NotificationToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    /// <summary>Derives default Ant Design v5 <see cref="NotificationToken"/> values from <paramref name="alias"/> and applies any overrides in <paramref name="patch"/>.</summary>
    public static NotificationToken FromAlias(in AliasToken alias, in NotificationTokenPatch patch = default)
    {
        var defaults = new NotificationToken(
            Alias: alias,
            Width: 384f,
            Bg: alias.ColorBgElevated,
            PaddingVertical: alias.PaddingMD + 4f,
            PaddingHorizontal: alias.PaddingLG,
            MarginBottom: alias.Margin,
            EdgeMargin: alias.MarginLG,
            BorderRadiusLG: alias.BorderRadiusLG,
            CardShadow: alias.BoxShadow,
            ZIndexPopup: alias.ZIndexPopupBase + 50);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Ant Design v5 Component Token for <see cref="AntTooltip"/>.
/// </summary>
[DesignToken]
public readonly record struct TooltipToken(
    AliasToken Alias,
    ColorRgba Bg,
    ColorRgba TextColor,
    float MaxWidth,
    float PaddingVertical,
    float PaddingHorizontal,
    float BorderRadius,
    float ArrowOffset,
    BoxShadowToken Shadow,
    int ZIndexPopup) : IComponentToken<TooltipToken>
{
    static TooltipToken IComponentToken<TooltipToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    /// <summary>Derives default Ant Design v5 <see cref="TooltipToken"/> values from <paramref name="alias"/> and applies any overrides in <paramref name="patch"/>.</summary>
    public static TooltipToken FromAlias(in AliasToken alias, in TooltipTokenPatch patch = default)
    {
        var defaults = new TooltipToken(
            Alias: alias,
            Bg: alias.ColorBgSpotlight,
            TextColor: alias.ColorTextLightSolid,
            MaxWidth: 250f,
            PaddingVertical: 6f,
            PaddingHorizontal: 8f,
            BorderRadius: alias.BorderRadius,
            ArrowOffset: 8f,
            Shadow: alias.BoxShadowSecondary,
            ZIndexPopup: alias.ZIndexPopupBase + 70);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Ant Design v5 Component Token for <see cref="AntPopover"/>.
/// </summary>
[DesignToken]
public readonly record struct PopoverToken(
    AliasToken Alias,
    ColorRgba Bg,
    ColorRgba TitleColor,
    ColorRgba TextColor,
    float TitleMinWidth,
    float InnerPadding,
    float BorderRadiusLG,
    BoxShadowToken Shadow,
    int ZIndexPopup) : IComponentToken<PopoverToken>
{
    static PopoverToken IComponentToken<PopoverToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    /// <summary>Derives default Ant Design v5 <see cref="PopoverToken"/> values from <paramref name="alias"/> and applies any overrides in <paramref name="patch"/>.</summary>
    public static PopoverToken FromAlias(in AliasToken alias, in PopoverTokenPatch patch = default)
    {
        var defaults = new PopoverToken(
            Alias: alias,
            Bg: alias.ColorBgElevated,
            TitleColor: alias.ColorTextHeading,
            TextColor: alias.ColorText,
            TitleMinWidth: 177f,
            InnerPadding: alias.PaddingSM,
            BorderRadiusLG: alias.BorderRadiusLG,
            Shadow: alias.BoxShadowSecondary,
            ZIndexPopup: alias.ZIndexPopupBase + 30);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Ant Design v5 Component Token for <see cref="AntSpin"/>.
/// </summary>
[DesignToken]
public readonly record struct SpinToken(
    AliasToken Alias,
    float DotSizeSM,
    float DotSize,
    float DotSizeLG,
    float ContentHeight,
    ColorRgba IndicatorColor,
    ColorRgba TipColor,
    ColorRgba MaskBg,
    float SpinDurationMs) : IComponentToken<SpinToken>
{
    static SpinToken IComponentToken<SpinToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    /// <summary>Derives default Ant Design v5 <see cref="SpinToken"/> values from <paramref name="alias"/> and applies any overrides in <paramref name="patch"/>.</summary>
    public static SpinToken FromAlias(in AliasToken alias, in SpinTokenPatch patch = default)
    {
        var defaults = new SpinToken(
            Alias: alias,
            DotSizeSM: 14f,
            DotSize: 20f,
            DotSizeLG: 32f,
            ContentHeight: 400f,
            IndicatorColor: alias.ColorPrimary,
            TipColor: alias.ColorPrimary,
            MaskBg: alias.ColorBgContainer.WithAlpha(0.55f),
            SpinDurationMs: 1200f);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Aggregate optional override patches for all M7-04 Feedback component tokens.
/// </summary>
public struct FeedbackTokenPatches
{
    public ModalTokenPatch Modal;
    public MessageTokenPatch Message;
    public NotificationTokenPatch Notification;
    public TooltipTokenPatch Tooltip;
    public PopoverTokenPatch Popover;
    public SpinTokenPatch Spin;

    /// <summary>True when at least one Feedback token patch specifies an override.</summary>
    public readonly bool HasAnyOverride =>
        Modal.HasAnyOverride ||
        Message.HasAnyOverride ||
        Notification.HasAnyOverride ||
        Tooltip.HasAnyOverride ||
        Popover.HasAnyOverride ||
        Spin.HasAnyOverride;

    /// <summary>Computes a deterministic hash over all configured Feedback patches.</summary>
    public readonly uint GetHash()
    {
        var hc = new HashCode();
        hc.Add(Modal.GetHash());
        hc.Add(Message.GetHash());
        hc.Add(Notification.GetHash());
        hc.Add(Tooltip.GetHash());
        hc.Add(Popover.GetHash());
        hc.Add(Spin.GetHash());
        return unchecked((uint)hc.ToHashCode());
    }
}

/// <summary>
/// Registers and resolves all M7-04 Feedback Ant Design v5 stylesheets against a <see cref="ThemeSwitchCoordinator"/>
/// or directly onto a <see cref="NodeArena"/>.
/// </summary>
public static class FeedbackThemeRegistry
{
    /// <summary>Registers all 6 Feedback component types with <paramref name="coordinator"/>.</summary>
    public static void RegisterFeedbackComponents(ThemeSwitchCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        coordinator.RegisterComponentType<ModalToken>(ModalStyles.StyleKey, ModalStyles.Generate);
        coordinator.RegisterComponentType<MessageToken>(MessageStyles.StyleKey, MessageStyles.Generate);
        coordinator.RegisterComponentType<NotificationToken>(NotificationStyles.StyleKey, NotificationStyles.Generate);
        coordinator.RegisterComponentType<TooltipToken>(TooltipStyles.StyleKey, TooltipStyles.Generate);
        coordinator.RegisterComponentType<PopoverToken>(PopoverStyles.StyleKey, PopoverStyles.Generate);
        coordinator.RegisterComponentType<SpinToken>(SpinStyles.StyleKey, SpinStyles.Generate);
    }

    /// <summary>Registers and resolves all 6 Feedback stylesheets on <paramref name="arena"/> in a single tree pass.</summary>
    public static StyleChangeImpact ApplyFeedbackTheme(
        NodeArena arena,
        NodeId root,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        in FeedbackTokenPatches patches = default)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, ModalStyles.StyleKey, ModalToken.FromAlias(theme.Alias, in patches.Modal), patches.Modal.GetHash(), ModalStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, MessageStyles.StyleKey, MessageToken.FromAlias(theme.Alias, in patches.Message), patches.Message.GetHash(), MessageStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, NotificationStyles.StyleKey, NotificationToken.FromAlias(theme.Alias, in patches.Notification), patches.Notification.GetHash(), NotificationStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, TooltipStyles.StyleKey, TooltipToken.FromAlias(theme.Alias, in patches.Tooltip), patches.Tooltip.GetHash(), TooltipStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, PopoverStyles.StyleKey, PopoverToken.FromAlias(theme.Alias, in patches.Popover), patches.Popover.GetHash(), PopoverStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, SpinStyles.StyleKey, SpinToken.FromAlias(theme.Alias, in patches.Spin), patches.Spin.GetHash(), SpinStyles.Generate));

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
