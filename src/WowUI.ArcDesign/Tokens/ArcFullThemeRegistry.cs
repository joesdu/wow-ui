using WowUI.Core;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Unified zero-reflection theme &amp; stylesheet registry covering all 276 <see cref="WowUI.ArcDesign"/>
/// C+D components across the complete <c>TKCode.Arc</c> ecosystem (Core 27 groups + AdvancedCharts + DataGrid +
/// IDE Dock + Workflow + Ribbon + Code/Diff/RichText Editors + Terminal + PDF/Audio/Video + GradientMesh + A2UI +
/// Special + AI/Agent + Page Blocks &amp; Screens + Touch-First Mobile + ThemeProvider &amp; Icon).
/// </summary>
public static class ArcFullThemeRegistry
{
    /// <summary>Total number of registered C+D component stylesheets in <see cref="WowUI.ArcDesign"/>.</summary>
    public const int TotalComponentCount = 284;

    /// <summary>Registers all 276 Arc Design component stylesheet factories into <paramref name="coordinator"/>.</summary>
    public static void RegisterAllComponents(ThemeSwitchCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        // Foundation (2)
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcThemeProvider.StyleKey, ArcThemeProvider.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcIcon.StyleKey, ArcIcon.GenerateStyles);

        // Wave 1: Core 27 groups (158 components)
        ArcButtonsTogglesThemeRegistry.RegisterComponents(coordinator);
        ArcInputsFormsThemeRegistry.RegisterComponents(coordinator);
        ArcSelectsPickersThemeRegistry.RegisterComponents(coordinator);
        ArcOverlaysNavThemeRegistry.RegisterComponents(coordinator);
        ArcCardsProgressThemeRegistry.RegisterComponents(coordinator);
        ArcTablesContentThemeRegistry.RegisterComponents(coordinator);
        ArcLayoutMediaThemeRegistry.RegisterComponents(coordinator);
        ArcChartsIllustrationsThemeRegistry.RegisterComponents(coordinator);

        // Wave 2: Extended ecosystem packages (116 components)
        ArcAdvancedChartsDataGridThemeRegistry.RegisterComponents(coordinator);
        ArcDockWorkflowRibbonThemeRegistry.RegisterComponents(coordinator);
        ArcEditorsProThemeRegistry.RegisterComponents(coordinator);
        ArcSpecialThemeRegistry.RegisterComponents(coordinator);
        ArcAiThemeRegistry.RegisterComponents(coordinator);
        ArcBlocksThemeRegistry.RegisterComponents(coordinator);
        ArcMobileThemeRegistry.RegisterComponents(coordinator);
    }

    /// <summary>Registers all 276 Arc Design scoped stylesheets into <paramref name="arena"/> without resolving yet.</summary>
    public static void RegisterAllSheets(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var alias = theme.Alias;
        var patch = config?.GlobalTokenOverride ?? default;
        var globalToken = ArcGlobalToken.FromAlias(in alias, in patch);
        var patchHash = patch.GetHash();

        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcThemeProvider.StyleKey, in globalToken, patchHash, ArcThemeProvider.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcIcon.StyleKey, in globalToken, patchHash, ArcIcon.GenerateStyles);

        // Wave 1 (158)
        ArcButtonsTogglesThemeRegistry.RegisterSheets(arena, in theme, cache, config);
        ArcInputsFormsThemeRegistry.RegisterSheets(arena, in theme, cache, config);
        ArcSelectsPickersThemeRegistry.RegisterSheets(arena, in theme, cache, config);
        ArcOverlaysNavThemeRegistry.RegisterSheets(arena, in theme, cache, config);
        ArcCardsProgressThemeRegistry.RegisterSheets(arena, in theme, cache, config);
        ArcTablesContentThemeRegistry.RegisterSheets(arena, in theme, cache, config);
        ArcLayoutMediaThemeRegistry.RegisterSheets(arena, in theme, cache, config);
        ArcChartsIllustrationsThemeRegistry.RegisterSheets(arena, in theme, cache, config);

        // Wave 2 (116)
        ArcAdvancedChartsDataGridThemeRegistry.RegisterSheets(arena, in theme, cache, config);
        ArcDockWorkflowRibbonThemeRegistry.RegisterSheets(arena, in theme, cache, config);
        ArcEditorsProThemeRegistry.RegisterSheets(arena, in theme, cache, config);
        ArcSpecialThemeRegistry.RegisterSheets(arena, in theme, cache, config);
        ArcAiThemeRegistry.RegisterSheets(arena, in theme, cache, config);
        ArcBlocksThemeRegistry.RegisterSheets(arena, in theme, cache, config);
        ArcMobileThemeRegistry.RegisterSheets(arena, in theme, cache, config);

        ArcComponentBase.NotifyArenaThemeApplied(arena, in theme, config);
    }

    /// <summary>
    /// Registers all 276 Arc Design component scoped stylesheets into <paramref name="arena"/> and resolves
    /// styles across <paramref name="root"/> in a single zero-reflection pass.
    /// </summary>
    public static StyleChangeImpact ApplyFullTheme(
        NodeArena arena,
        NodeId root,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        RegisterAllSheets(arena, in theme, cache, config);
        return StyleResolver.ResolveTree(arena, root);
    }

    /// <summary>Convenience overload resolving <paramref name="config"/>'s active theme and applying it to <paramref name="root"/>.</summary>
    public static StyleChangeImpact ApplyFullTheme(
        NodeArena arena,
        NodeId root,
        ArcConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = ArcComponentBase.PeekTheme(config);
        return ApplyFullTheme(arena, root, in theme, config.StyleCache, config);
    }
}
