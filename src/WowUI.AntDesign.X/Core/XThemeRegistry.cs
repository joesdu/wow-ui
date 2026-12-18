using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign.X;

/// <summary>
/// Zero-reflection stylesheet registry for all Ant Design X components enabling single-pass
/// <see cref="ThemeSwitchCoordinator"/> integration alongside <see cref="WowUI.AntDesign.AntdFullThemeRegistry"/>.
/// </summary>
public static class XThemeRegistry
{
    /// <summary>Registers all Ant Design X <c>.wowui</c> component stylesheets into <paramref name="coordinator"/>.</summary>
    public static void RegisterAllComponents(ThemeSwitchCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        coordinator.RegisterComponentType<XThemeToken>(XProvider.StyleKey, XProvider.GenerateStyles);
        coordinator.RegisterComponentType<XThemeToken>(XBubble.StyleKey, XBubble.GenerateStyles);
        coordinator.RegisterComponentType<XThemeToken>(XSender.StyleKey, XSender.GenerateStyles);
        coordinator.RegisterComponentType<XThemeToken>(XWelcome.StyleKey, XWelcome.GenerateStyles);
        coordinator.RegisterComponentType<XThemeToken>(XThink.StyleKey, XThink.GenerateStyles);
        coordinator.RegisterComponentType<XThemeToken>(XFileCard.StyleKey, XFileCard.GenerateStyles);
        coordinator.RegisterComponentType<XThemeToken>(XActions.StyleKey, XActions.GenerateStyles);
        coordinator.RegisterComponentType<XThemeToken>(XNotification.StyleKey, XNotification.GenerateStyles);
    }

    /// <summary>
    /// Registers all Ant Design X <c>.wowui</c> scoped stylesheets into <paramref name="arena"/> for <paramref name="theme"/>
    /// and resolves styles across <paramref name="root"/>.
    /// </summary>
    public static StyleChangeImpact ApplyTheme(
        NodeArena arena,
        NodeId root,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        in XThemeTokenPatch patch = default)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = XThemeToken.FromAlias(theme.Alias, in patch);
        var hash = patch.GetHash();

        Register(arena, in theme, in token, hash, cache, XProvider.StyleKey, XProvider.GenerateStyles);
        Register(arena, in theme, in token, hash, cache, XBubble.StyleKey, XBubble.GenerateStyles);
        Register(arena, in theme, in token, hash, cache, XSender.StyleKey, XSender.GenerateStyles);
        Register(arena, in theme, in token, hash, cache, XWelcome.StyleKey, XWelcome.GenerateStyles);
        Register(arena, in theme, in token, hash, cache, XThink.StyleKey, XThink.GenerateStyles);
        Register(arena, in theme, in token, hash, cache, XFileCard.StyleKey, XFileCard.GenerateStyles);
        Register(arena, in theme, in token, hash, cache, XActions.StyleKey, XActions.GenerateStyles);
        Register(arena, in theme, in token, hash, cache, XNotification.StyleKey, XNotification.GenerateStyles);

        return root.IsNone ? StyleChangeImpact.None : StyleResolver.ResolveTree(arena, root);
    }

    private static void Register(
        NodeArena arena,
        in ResolvedTheme theme,
        in XThemeToken token,
        uint patchHash,
        StyleSheetCache cache,
        ComponentStyleKey key,
        TokenStyleFactory<XThemeToken> factory)
    {
        var handle = cache.GetOrCreate(in theme, key, in token, patchHash, factory);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }
}
