using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Central helper for creating Ant Design Mobile v5 light/dark <see cref="ThemeConfig"/> presets
/// and applying <see cref="AdmThemeToken"/> stylesheets cleanly across individual components or mounted subtrees.
/// </summary>
public static partial class AdmThemeRegistry
{
    /// <summary>Creates the canonical Ant Design Mobile v5 light <see cref="ThemeConfig"/>.</summary>
    public static ThemeConfig CreateLightConfig(SeedTokenPatch tokenOverride = default)
    {
        var patch = tokenOverride;
        if (!patch.ColorPrimary.HasValue)
        {
            patch.ColorPrimary = AdmThemeToken.DefaultPrimary;
        }
        if (!patch.ColorSuccess.HasValue)
        {
            patch.ColorSuccess = AdmThemeToken.DefaultSuccess;
        }
        if (!patch.ColorWarning.HasValue)
        {
            patch.ColorWarning = AdmThemeToken.DefaultWarning;
        }
        if (!patch.ColorError.HasValue)
        {
            patch.ColorError = AdmThemeToken.DefaultDanger;
        }
        if (!patch.FontSize.HasValue)
        {
            patch.FontSize = 15f;
        }
        if (!patch.ControlHeight.HasValue)
        {
            patch.ControlHeight = 44f;
        }
        if (!patch.BorderRadius.HasValue)
        {
            patch.BorderRadius = 8f;
        }

        return new ThemeConfig
        {
            Token = patch,
            Algorithms = [ThemeAlgorithm.Default],
            Inherit = false
        };
    }

    /// <summary>Creates the canonical Ant Design Mobile v5 dark <see cref="ThemeConfig"/>.</summary>
    public static ThemeConfig CreateDarkConfig(SeedTokenPatch tokenOverride = default)
    {
        var baseConfig = CreateLightConfig(tokenOverride);
        return new ThemeConfig
        {
            Token = baseConfig.Token,
            Algorithms = [ThemeAlgorithm.Dark],
            Inherit = false
        };
    }

    /// <summary>Resolves the default Ant Design Mobile v5 light theme.</summary>
    public static ResolvedTheme ResolveLightTheme(SeedTokenPatch tokenOverride = default)
        => ThemeEngine.Resolve(CreateLightConfig(tokenOverride));

    /// <summary>Resolves the default Ant Design Mobile v5 dark theme.</summary>
    public static ResolvedTheme ResolveDarkTheme(SeedTokenPatch tokenOverride = default)
        => ThemeEngine.Resolve(CreateDarkConfig(tokenOverride));

    /// <summary>Applies <paramref name="theme"/> to a single mobile component using <paramref name="cache"/>.</summary>
    public static void ApplyTheme(IAdmComponent component, NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(component);
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        component.ApplyTheme(arena, in theme, cache);
    }

    /// <summary>Applies <paramref name="theme"/> to a collection of mobile components.</summary>
    public static void ApplyTheme(IEnumerable<IAdmComponent> components, NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(components);
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        foreach (var component in components)
        {
            component?.ApplyTheme(arena, in theme, cache);
        }
    }

    /// <summary>
    /// Recursively applies <paramref name="theme"/> to <paramref name="root"/> and all owned <see cref="WowComponent.MountedChildren"/>
    /// that implement <see cref="IAdmComponent"/>, then resolves the rendered subtree without reflection.
    /// </summary>
    public static void ApplyThemeTree(WowComponent root, NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        if (root is IAdmComponent adm)
        {
            adm.ApplyTheme(arena, in theme, cache);
        }

        var children = root.MountedChildren;
        for (var i = 0; i < children.Count; i++)
        {
            ApplyThemeTree(children[i], arena, in theme, cache);
        }

        if (!root.RootNode.IsNone && arena.IsAlive(root.RootNode))
        {
            StyleResolver.ResolveTree(arena, root.RootNode);
        }
    }

    /// <summary>
    /// Registers all Roslyn-compiled <c>.wowui</c> Ant Design Mobile v5 component stylesheets with
    /// <paramref name="coordinator"/> for O(mounted types) theme switching with zero reflection.
    /// </summary>
    public static void RegisterWowUiComponents(ThemeSwitchCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        coordinator.RegisterComponentType<AdmThemeToken>(AdmButton.StyleKey, AdmButton.GenerateStyles);
        coordinator.RegisterComponentType<AdmThemeToken>(AdmSafeArea.StyleKey, AdmSafeArea.GenerateStyles);
        coordinator.RegisterComponentType<AdmThemeToken>(AdmNavBar.StyleKey, AdmNavBar.GenerateStyles);
        coordinator.RegisterComponentType<AdmThemeToken>(AdmTabBar.StyleKey, AdmTabBar.GenerateStyles);
        coordinator.RegisterComponentType<AdmThemeToken>(AdmCard.StyleKey, AdmCard.GenerateStyles);
        coordinator.RegisterComponentType<AdmThemeToken>(AdmList.StyleKey, AdmList.GenerateStyles);
        coordinator.RegisterComponentType<AdmThemeToken>(AdmTag.StyleKey, AdmTag.GenerateStyles);
        coordinator.RegisterComponentType<AdmThemeToken>(AdmInput.StyleKey, AdmInput.GenerateStyles);
        coordinator.RegisterComponentType<AdmThemeToken>(AdmSwitch.StyleKey, AdmSwitch.GenerateStyles);
        coordinator.RegisterComponentType<AdmThemeToken>(AdmActionSheet.StyleKey, AdmActionSheet.GenerateStyles);
        coordinator.RegisterComponentType<AdmThemeToken>(AdmDialog.StyleKey, AdmDialog.GenerateStyles);
        coordinator.RegisterComponentType<AdmThemeToken>(AdmToast.StyleKey, AdmToast.GenerateStyles);
        coordinator.RegisterComponentType<AdmThemeToken>(AdmBadge.StyleKey, AdmBadge.GenerateStyles);
        coordinator.RegisterComponentType<AdmThemeToken>(AdmNoticeBar.StyleKey, AdmNoticeBar.GenerateStyles);
        coordinator.RegisterComponentType<AdmThemeToken>(AdmConfigProvider.StyleKey, AdmConfigProvider.GenerateStyles);
    }
}
