using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Zero-reflection aggregate of optional component-level Ant Design v5 token override patches
/// for all Basic and Form components.
/// </summary>
public struct AntdComponentTokenPatches
{
    public ButtonTokenPatch Button;
    public TypographyTokenPatch Typography;
    public DividerTokenPatch Divider;
    public SpaceTokenPatch Space;
    public InputTokenPatch Input;
    public CheckboxTokenPatch Checkbox;
    public RadioTokenPatch Radio;
    public SwitchTokenPatch Switch;
    public SelectTokenPatch Select;
    public FormTokenPatch Form;

    /// <summary>Returns <see langword="true"/> when at least one component patch contains an explicit override.</summary>
    public readonly bool HasAnyOverride =>
        Button.HasAnyOverride ||
        Typography.HasAnyOverride ||
        Divider.HasAnyOverride ||
        Space.HasAnyOverride ||
        Input.HasAnyOverride ||
        Checkbox.HasAnyOverride ||
        Radio.HasAnyOverride ||
        Switch.HasAnyOverride ||
        Select.HasAnyOverride ||
        Form.HasAnyOverride;

    /// <summary>Computes a deterministic hash over all configured component patches.</summary>
    public readonly uint GetHash()
    {
        var hc = new HashCode();
        hc.Add(Button.GetHash());
        hc.Add(Typography.GetHash());
        hc.Add(Divider.GetHash());
        hc.Add(Space.GetHash());
        hc.Add(Input.GetHash());
        hc.Add(Checkbox.GetHash());
        hc.Add(Radio.GetHash());
        hc.Add(Switch.GetHash());
        hc.Add(Select.GetHash());
        hc.Add(Form.GetHash());
        return unchecked((uint)hc.ToHashCode());
    }
}

/// <summary>
/// Ergonomic zero-reflection extension methods on <see cref="ConfigProvider"/> for resolving
/// Ant Design v5 ComponentTokens and cached stylesheets.
/// </summary>
public static class AntdConfigProviderExtensions
{
    /// <summary>Resolves any <see cref="IComponentToken{TSelf}"/> from <paramref name="config"/>'s active theme without reflection.</summary>
    public static TToken ResolveToken<TToken>(this ConfigProvider config)
        where TToken : struct, IComponentToken<TToken>
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = config.Theme.Value;
        return ThemeEngine.ResolveComponentToken<TToken>(in theme);
    }

    /// <summary>Resolves <see cref="ButtonToken"/> applying any active <see cref="ConfigProvider.ButtonOverride"/>.</summary>
    public static ButtonToken ResolveButtonToken(this ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var patch = config.ButtonOverride;
        return ButtonToken.FromAlias(config.Theme.Value.Alias, in patch);
    }

    /// <summary>Resolves <see cref="TypographyToken"/> applying any active override patch.</summary>
    public static TypographyToken ResolveTypographyToken(this ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var patch = config.ComponentOverrides.Typography;
        return TypographyToken.FromAlias(config.Theme.Value.Alias, in patch);
    }

    /// <summary>Resolves <see cref="DividerToken"/> applying any active override patch.</summary>
    public static DividerToken ResolveDividerToken(this ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var patch = config.ComponentOverrides.Divider;
        return DividerToken.FromAlias(config.Theme.Value.Alias, in patch);
    }

    /// <summary>Resolves <see cref="SpaceToken"/> applying any active override patch.</summary>
    public static SpaceToken ResolveSpaceToken(this ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var patch = config.ComponentOverrides.Space;
        return SpaceToken.FromAlias(config.Theme.Value.Alias, in patch);
    }

    /// <summary>Resolves <see cref="InputToken"/> applying any active override patch.</summary>
    public static InputToken ResolveInputToken(this ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var patch = config.ComponentOverrides.Input;
        return InputToken.FromAlias(config.Theme.Value.Alias, in patch);
    }

    /// <summary>Resolves <see cref="CheckboxToken"/> applying any active override patch.</summary>
    public static CheckboxToken ResolveCheckboxToken(this ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var patch = config.ComponentOverrides.Checkbox;
        return CheckboxToken.FromAlias(config.Theme.Value.Alias, in patch);
    }

    /// <summary>Resolves <see cref="RadioToken"/> applying any active override patch.</summary>
    public static RadioToken ResolveRadioToken(this ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var patch = config.ComponentOverrides.Radio;
        return RadioToken.FromAlias(config.Theme.Value.Alias, in patch);
    }

    /// <summary>Resolves <see cref="SwitchToken"/> applying any active override patch.</summary>
    public static SwitchToken ResolveSwitchToken(this ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var patch = config.ComponentOverrides.Switch;
        return SwitchToken.FromAlias(config.Theme.Value.Alias, in patch);
    }

    /// <summary>Resolves <see cref="SelectToken"/> applying any active override patch.</summary>
    public static SelectToken ResolveSelectToken(this ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var patch = config.ComponentOverrides.Select;
        return SelectToken.FromAlias(config.Theme.Value.Alias, in patch);
    }

    /// <summary>Resolves <see cref="FormToken"/> applying any active override patch.</summary>
    public static FormToken ResolveFormToken(this ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var patch = config.ComponentOverrides.Form;
        return FormToken.FromAlias(config.Theme.Value.Alias, in patch);
    }

    /// <summary>Retrieves or builds the cached Typography stylesheet for the active theme.</summary>
    public static StyleSheetHandle UseTypographyStyle(this ConfigProvider config, out TypographyToken resolvedToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = config.Theme.Value;
        var patch = config.ComponentOverrides.Typography;
        resolvedToken = TypographyToken.FromAlias(theme.Alias, in patch);
        return config.StyleCache.GetOrCreate(in theme, AntTypographyStyles.StyleKey, in resolvedToken, patch.GetHash(), AntTypographyStyles.Generate);
    }

    /// <summary>Retrieves or builds the cached Divider stylesheet for the active theme.</summary>
    public static StyleSheetHandle UseDividerStyle(this ConfigProvider config, out DividerToken resolvedToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = config.Theme.Value;
        var patch = config.ComponentOverrides.Divider;
        resolvedToken = DividerToken.FromAlias(theme.Alias, in patch);
        return config.StyleCache.GetOrCreate(in theme, AntDividerStyles.StyleKey, in resolvedToken, patch.GetHash(), AntDividerStyles.Generate);
    }

    /// <summary>Retrieves or builds the cached Space stylesheet for the active theme.</summary>
    public static StyleSheetHandle UseSpaceStyle(this ConfigProvider config, out SpaceToken resolvedToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = config.Theme.Value;
        var patch = config.ComponentOverrides.Space;
        resolvedToken = SpaceToken.FromAlias(theme.Alias, in patch);
        return config.StyleCache.GetOrCreate(in theme, AntSpaceStyles.StyleKey, in resolvedToken, patch.GetHash(), AntSpaceStyles.Generate);
    }
}

/// <summary>
/// Central zero-reflection registry wiring Ant Design component style factories into
/// <see cref="ThemeSwitchCoordinator"/> and <see cref="NodeArena"/> for O(mounted-types) theme switching.
/// </summary>
public static class AntdThemeRegistry
{
    /// <summary>
    /// Registers all Ant Design Basic component stylesheets (<see cref="AntButton"/>, <see cref="AntTypography"/>,
    /// <see cref="AntSpace"/>, <see cref="AntDivider"/>, <see cref="AntFlex"/>, <see cref="AntRow"/>/<see cref="AntCol"/>)
    /// into <paramref name="coordinator"/>.
    /// </summary>
    public static void RegisterBasicComponents(ThemeSwitchCoordinator coordinator, ConfigProvider? config = null)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        if (config is null)
        {
            coordinator.RegisterComponentType<ButtonToken>(ButtonStyles.StyleKey, ButtonStyles.Generate);
            coordinator.RegisterComponentType<TypographyToken>(AntTypographyStyles.StyleKey, AntTypographyStyles.Generate);
            coordinator.RegisterComponentType<DividerToken>(AntDividerStyles.StyleKey, AntDividerStyles.Generate);
            coordinator.RegisterComponentType<SpaceToken>(AntSpaceStyles.StyleKey, AntSpaceStyles.Generate);
            coordinator.RegisterComponentType<SpaceToken>(AntFlexStyles.StyleKey, AntFlexStyles.Generate);
            coordinator.RegisterComponentType(AntGridStyles.StyleKey, AntGridStyles.Generate);
            return;
        }

        coordinator.RegisterComponentType<ButtonToken>(
            ButtonStyles.StyleKey,
            ButtonStyles.Generate,
            theme =>
            {
                var p = config.ButtonOverride;
                return (ButtonToken.FromAlias(theme.Alias, in p), p.GetHash());
            });

        coordinator.RegisterComponentType<TypographyToken>(
            AntTypographyStyles.StyleKey,
            AntTypographyStyles.Generate,
            theme =>
            {
                var p = config.ComponentOverrides.Typography;
                return (TypographyToken.FromAlias(theme.Alias, in p), p.GetHash());
            });

        coordinator.RegisterComponentType<DividerToken>(
            AntDividerStyles.StyleKey,
            AntDividerStyles.Generate,
            theme =>
            {
                var p = config.ComponentOverrides.Divider;
                return (DividerToken.FromAlias(theme.Alias, in p), p.GetHash());
            });

        coordinator.RegisterComponentType<SpaceToken>(
            AntSpaceStyles.StyleKey,
            AntSpaceStyles.Generate,
            theme =>
            {
                var p = config.ComponentOverrides.Space;
                return (SpaceToken.FromAlias(theme.Alias, in p), p.GetHash());
            });

        coordinator.RegisterComponentType<SpaceToken>(
            AntFlexStyles.StyleKey,
            AntFlexStyles.Generate,
            theme =>
            {
                var p = config.ComponentOverrides.Space;
                return (SpaceToken.FromAlias(theme.Alias, in p), p.GetHash());
            });

        coordinator.RegisterComponentType(AntGridStyles.StyleKey, AntGridStyles.Generate);
    }

    /// <summary>
    /// Registers and resolves all Basic Ant Design stylesheets directly on <paramref name="arena"/>
    /// for trees containing mixed Basic components.
    /// </summary>
    public static StyleChangeImpact ApplyBasicTheme(
        NodeArena arena,
        NodeId root,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        in AntdComponentTokenPatches patches = default)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, ButtonStyles.StyleKey, ButtonToken.FromAlias(theme.Alias, in patches.Button), patches.Button.GetHash(), ButtonStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, AntTypographyStyles.StyleKey, TypographyToken.FromAlias(theme.Alias, in patches.Typography), patches.Typography.GetHash(), AntTypographyStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, AntDividerStyles.StyleKey, DividerToken.FromAlias(theme.Alias, in patches.Divider), patches.Divider.GetHash(), AntDividerStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, AntSpaceStyles.StyleKey, SpaceToken.FromAlias(theme.Alias, in patches.Space), patches.Space.GetHash(), AntSpaceStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, AntFlexStyles.StyleKey, SpaceToken.FromAlias(theme.Alias, in patches.Space), patches.Space.GetHash(), AntFlexStyles.Generate));
        var alias = theme.Alias;
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, AntGridStyles.StyleKey, in alias, 0u, AntGridStyles.Generate));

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
