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
    private static ResolvedTheme ReadThemeSafe(ConfigProvider config)
        => config.Theme switch
        {
            WowUI.Reactive.Signal<ResolvedTheme> sig => ReferenceEquals(sig.Scheduler, WowUI.Reactive.ReactiveScheduler.Current)
                ? sig.Value
                : sig.Peek(),
            WowUI.Reactive.Computed<ResolvedTheme> comp => ReferenceEquals(comp.Scheduler, WowUI.Reactive.ReactiveScheduler.Current)
                ? comp.Value
                : comp.Peek(),
            _ => config.Theme.Value
        };

    /// <summary>Resolves any <see cref="IComponentToken{TSelf}"/> from <paramref name="config"/>'s active theme without reflection.</summary>
    public static TToken ResolveToken<TToken>(this ConfigProvider config)
        where TToken : struct, IComponentToken<TToken>
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = ReadThemeSafe(config);
        return ThemeEngine.ResolveComponentToken<TToken>(in theme);
    }

    /// <summary>Resolves <see cref="ButtonToken"/> applying any active <see cref="ConfigProvider.ButtonOverride"/>.</summary>
    public static ButtonToken ResolveButtonToken(this ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var patch = config.ButtonOverride;
        return ButtonToken.FromAlias(ReadThemeSafe(config).Alias, in patch);
    }

    /// <summary>Resolves <see cref="TypographyToken"/> applying any active override patch.</summary>
    public static TypographyToken ResolveTypographyToken(this ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var patch = config.ComponentOverrides.Typography;
        return TypographyToken.FromAlias(ReadThemeSafe(config).Alias, in patch);
    }

    /// <summary>Resolves <see cref="DividerToken"/> applying any active override patch.</summary>
    public static DividerToken ResolveDividerToken(this ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var patch = config.ComponentOverrides.Divider;
        return DividerToken.FromAlias(ReadThemeSafe(config).Alias, in patch);
    }

    /// <summary>Resolves <see cref="SpaceToken"/> applying any active override patch.</summary>
    public static SpaceToken ResolveSpaceToken(this ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var patch = config.ComponentOverrides.Space;
        return SpaceToken.FromAlias(ReadThemeSafe(config).Alias, in patch);
    }

    /// <summary>Resolves <see cref="InputToken"/> applying any active override patch.</summary>
    public static InputToken ResolveInputToken(this ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var patch = config.ComponentOverrides.Input;
        return InputToken.FromAlias(ReadThemeSafe(config).Alias, in patch);
    }

    /// <summary>Resolves <see cref="CheckboxToken"/> applying any active override patch.</summary>
    public static CheckboxToken ResolveCheckboxToken(this ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var patch = config.ComponentOverrides.Checkbox;
        return CheckboxToken.FromAlias(ReadThemeSafe(config).Alias, in patch);
    }

    /// <summary>Resolves <see cref="RadioToken"/> applying any active override patch.</summary>
    public static RadioToken ResolveRadioToken(this ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var patch = config.ComponentOverrides.Radio;
        return RadioToken.FromAlias(ReadThemeSafe(config).Alias, in patch);
    }

    /// <summary>Resolves <see cref="SwitchToken"/> applying any active override patch.</summary>
    public static SwitchToken ResolveSwitchToken(this ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var patch = config.ComponentOverrides.Switch;
        return SwitchToken.FromAlias(ReadThemeSafe(config).Alias, in patch);
    }

    /// <summary>Resolves <see cref="SelectToken"/> applying any active override patch.</summary>
    public static SelectToken ResolveSelectToken(this ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var patch = config.ComponentOverrides.Select;
        return SelectToken.FromAlias(ReadThemeSafe(config).Alias, in patch);
    }

    /// <summary>Resolves <see cref="FormToken"/> applying any active override patch.</summary>
    public static FormToken ResolveFormToken(this ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var patch = config.ComponentOverrides.Form;
        return FormToken.FromAlias(ReadThemeSafe(config).Alias, in patch);
    }

    /// <summary>Retrieves or builds the cached Typography stylesheet for the active theme.</summary>
    public static StyleSheetHandle UseTypographyStyle(this ConfigProvider config, out TypographyToken resolvedToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = ReadThemeSafe(config);
        var patch = config.ComponentOverrides.Typography;
        resolvedToken = TypographyToken.FromAlias(theme.Alias, in patch);
        return config.StyleCache.GetOrCreate(in theme, AntTypographyStyles.StyleKey, in resolvedToken, patch.GetHash(), AntTypographyStyles.Generate);
    }

    /// <summary>Retrieves or builds the cached Divider stylesheet for the active theme.</summary>
    public static StyleSheetHandle UseDividerStyle(this ConfigProvider config, out DividerToken resolvedToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = ReadThemeSafe(config);
        var patch = config.ComponentOverrides.Divider;
        resolvedToken = DividerToken.FromAlias(theme.Alias, in patch);
        return config.StyleCache.GetOrCreate(in theme, AntDividerStyles.StyleKey, in resolvedToken, patch.GetHash(), AntDividerStyles.Generate);
    }

    /// <summary>Retrieves or builds the cached Space stylesheet for the active theme.</summary>
    public static StyleSheetHandle UseSpaceStyle(this ConfigProvider config, out SpaceToken resolvedToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = ReadThemeSafe(config);
        var patch = config.ComponentOverrides.Space;
        resolvedToken = SpaceToken.FromAlias(theme.Alias, in patch);
        return config.StyleCache.GetOrCreate(in theme, AntSpaceStyles.StyleKey, in resolvedToken, patch.GetHash(), AntSpaceStyles.Generate);
    }

    /// <summary>Retrieves or builds the cached Input stylesheet for the active theme.</summary>
    public static StyleSheetHandle UseInputStyle(this ConfigProvider config, out InputToken resolvedToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = ReadThemeSafe(config);
        var patch = config.ComponentOverrides.Input;
        resolvedToken = InputToken.FromAlias(theme.Alias, in patch);
        return config.StyleCache.GetOrCreate(in theme, AntInputStyles.StyleKey, in resolvedToken, patch.GetHash(), AntInputStyles.Generate);
    }

    /// <summary>Retrieves or builds the cached InputNumber stylesheet for the active theme.</summary>
    public static StyleSheetHandle UseInputNumberStyle(this ConfigProvider config, out InputToken resolvedToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = ReadThemeSafe(config);
        var patch = config.ComponentOverrides.Input;
        resolvedToken = InputToken.FromAlias(theme.Alias, in patch);
        return config.StyleCache.GetOrCreate(in theme, AntInputNumberStyles.StyleKey, in resolvedToken, patch.GetHash(), AntInputNumberStyles.Generate);
    }

    /// <summary>Retrieves or builds the cached Checkbox stylesheet for the active theme.</summary>
    public static StyleSheetHandle UseCheckboxStyle(this ConfigProvider config, out CheckboxToken resolvedToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = ReadThemeSafe(config);
        var patch = config.ComponentOverrides.Checkbox;
        resolvedToken = CheckboxToken.FromAlias(theme.Alias, in patch);
        return config.StyleCache.GetOrCreate(in theme, AntCheckboxStyles.StyleKey, in resolvedToken, patch.GetHash(), AntCheckboxStyles.Generate);
    }

    /// <summary>Retrieves or builds the cached Radio stylesheet for the active theme.</summary>
    public static StyleSheetHandle UseRadioStyle(this ConfigProvider config, out RadioToken resolvedToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = ReadThemeSafe(config);
        var patch = config.ComponentOverrides.Radio;
        resolvedToken = RadioToken.FromAlias(theme.Alias, in patch);
        return config.StyleCache.GetOrCreate(in theme, AntRadioStyles.StyleKey, in resolvedToken, patch.GetHash(), AntRadioStyles.Generate);
    }

    /// <summary>Retrieves or builds the cached Switch stylesheet for the active theme.</summary>
    public static StyleSheetHandle UseSwitchStyle(this ConfigProvider config, out SwitchToken resolvedToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = ReadThemeSafe(config);
        var patch = config.ComponentOverrides.Switch;
        resolvedToken = SwitchToken.FromAlias(theme.Alias, in patch);
        return config.StyleCache.GetOrCreate(in theme, AntSwitchStyles.StyleKey, in resolvedToken, patch.GetHash(), AntSwitchStyles.Generate);
    }

    /// <summary>Retrieves or builds the cached Select stylesheet for the active theme.</summary>
    public static StyleSheetHandle UseSelectStyle(this ConfigProvider config, out SelectToken resolvedToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = ReadThemeSafe(config);
        var patch = config.ComponentOverrides.Select;
        resolvedToken = SelectToken.FromAlias(theme.Alias, in patch);
        return config.StyleCache.GetOrCreate(in theme, AntSelectStyles.StyleKey, in resolvedToken, patch.GetHash(), AntSelectStyles.Generate);
    }

    /// <summary>Retrieves or builds the cached Form stylesheet for the active theme.</summary>
    public static StyleSheetHandle UseFormStyle(this ConfigProvider config, out FormToken resolvedToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = ReadThemeSafe(config);
        var patch = config.ComponentOverrides.Form;
        resolvedToken = FormToken.FromAlias(theme.Alias, in patch);
        return config.StyleCache.GetOrCreate(in theme, AntFormStyles.StyleKey, in resolvedToken, patch.GetHash(), AntFormStyles.Generate);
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
    /// Registers all Ant Design Form component stylesheets (<see cref="AntInput"/>, <see cref="AntInputNumber"/>,
    /// <see cref="AntCheckbox"/>, <see cref="AntRadio"/>, <see cref="AntSwitch"/>, <see cref="AntSelect{TValue}"/>,
    /// <see cref="AntForm"/>) into <paramref name="coordinator"/>.
    /// </summary>
    public static void RegisterFormComponents(ThemeSwitchCoordinator coordinator, ConfigProvider? config = null)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        if (config is null)
        {
            coordinator.RegisterComponentType<InputToken>(AntInputStyles.StyleKey, AntInputStyles.Generate);
            coordinator.RegisterComponentType<InputToken>(AntInputNumberStyles.StyleKey, AntInputNumberStyles.Generate);
            coordinator.RegisterComponentType<CheckboxToken>(AntCheckboxStyles.StyleKey, AntCheckboxStyles.Generate);
            coordinator.RegisterComponentType<RadioToken>(AntRadioStyles.StyleKey, AntRadioStyles.Generate);
            coordinator.RegisterComponentType<SwitchToken>(AntSwitchStyles.StyleKey, AntSwitchStyles.Generate);
            coordinator.RegisterComponentType<SelectToken>(AntSelectStyles.StyleKey, AntSelectStyles.Generate);
            coordinator.RegisterComponentType<FormToken>(AntFormStyles.StyleKey, AntFormStyles.Generate);
            return;
        }

        coordinator.RegisterComponentType<InputToken>(
            AntInputStyles.StyleKey,
            AntInputStyles.Generate,
            theme =>
            {
                var p = config.ComponentOverrides.Input;
                return (InputToken.FromAlias(theme.Alias, in p), p.GetHash());
            });

        coordinator.RegisterComponentType<InputToken>(
            AntInputNumberStyles.StyleKey,
            AntInputNumberStyles.Generate,
            theme =>
            {
                var p = config.ComponentOverrides.Input;
                return (InputToken.FromAlias(theme.Alias, in p), p.GetHash());
            });

        coordinator.RegisterComponentType<CheckboxToken>(
            AntCheckboxStyles.StyleKey,
            AntCheckboxStyles.Generate,
            theme =>
            {
                var p = config.ComponentOverrides.Checkbox;
                return (CheckboxToken.FromAlias(theme.Alias, in p), p.GetHash());
            });

        coordinator.RegisterComponentType<RadioToken>(
            AntRadioStyles.StyleKey,
            AntRadioStyles.Generate,
            theme =>
            {
                var p = config.ComponentOverrides.Radio;
                return (RadioToken.FromAlias(theme.Alias, in p), p.GetHash());
            });

        coordinator.RegisterComponentType<SwitchToken>(
            AntSwitchStyles.StyleKey,
            AntSwitchStyles.Generate,
            theme =>
            {
                var p = config.ComponentOverrides.Switch;
                return (SwitchToken.FromAlias(theme.Alias, in p), p.GetHash());
            });

        coordinator.RegisterComponentType<SelectToken>(
            AntSelectStyles.StyleKey,
            AntSelectStyles.Generate,
            theme =>
            {
                var p = config.ComponentOverrides.Select;
                return (SelectToken.FromAlias(theme.Alias, in p), p.GetHash());
            });

        coordinator.RegisterComponentType<FormToken>(
            AntFormStyles.StyleKey,
            AntFormStyles.Generate,
            theme =>
            {
                var p = config.ComponentOverrides.Form;
                return (FormToken.FromAlias(theme.Alias, in p), p.GetHash());
            });
    }

    /// <summary>Registers both Basic and Form Ant Design component stylesheets into <paramref name="coordinator"/>.</summary>
    public static void RegisterFoundationComponents(ThemeSwitchCoordinator coordinator, ConfigProvider? config = null)
    {
        RegisterBasicComponents(coordinator, config);
        RegisterFormComponents(coordinator, config);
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

        RegisterBasicSheets(arena, in theme, cache, in patches);
        return StyleResolver.ResolveTree(arena, root);
    }

    /// <summary>Registers and resolves all Form Ant Design stylesheets directly on <paramref name="arena"/>.</summary>
    public static StyleChangeImpact ApplyFormTheme(
        NodeArena arena,
        NodeId root,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        in AntdComponentTokenPatches patches = default)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        RegisterFormSheets(arena, in theme, cache, in patches);
        return StyleResolver.ResolveTree(arena, root);
    }

    /// <summary>Registers and resolves both Basic and Form Ant Design stylesheets directly on <paramref name="arena"/>.</summary>
    public static StyleChangeImpact ApplyFoundationTheme(
        NodeArena arena,
        NodeId root,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        in AntdComponentTokenPatches patches = default)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        RegisterBasicSheets(arena, in theme, cache, in patches);
        RegisterFormSheets(arena, in theme, cache, in patches);
        return StyleResolver.ResolveTree(arena, root);
    }

    private static void RegisterBasicSheets(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        in AntdComponentTokenPatches patches)
    {
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, ButtonStyles.StyleKey, ButtonToken.FromAlias(theme.Alias, in patches.Button), patches.Button.GetHash(), ButtonStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, AntTypographyStyles.StyleKey, TypographyToken.FromAlias(theme.Alias, in patches.Typography), patches.Typography.GetHash(), AntTypographyStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, AntDividerStyles.StyleKey, DividerToken.FromAlias(theme.Alias, in patches.Divider), patches.Divider.GetHash(), AntDividerStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, AntSpaceStyles.StyleKey, SpaceToken.FromAlias(theme.Alias, in patches.Space), patches.Space.GetHash(), AntSpaceStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, AntFlexStyles.StyleKey, SpaceToken.FromAlias(theme.Alias, in patches.Space), patches.Space.GetHash(), AntFlexStyles.Generate));
        var alias = theme.Alias;
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, AntGridStyles.StyleKey, in alias, 0u, AntGridStyles.Generate));
    }

    private static void RegisterFormSheets(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        in AntdComponentTokenPatches patches)
    {
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, AntInputStyles.StyleKey, InputToken.FromAlias(theme.Alias, in patches.Input), patches.Input.GetHash(), AntInputStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, AntInputNumberStyles.StyleKey, InputToken.FromAlias(theme.Alias, in patches.Input), patches.Input.GetHash(), AntInputNumberStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, AntCheckboxStyles.StyleKey, CheckboxToken.FromAlias(theme.Alias, in patches.Checkbox), patches.Checkbox.GetHash(), AntCheckboxStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, AntRadioStyles.StyleKey, RadioToken.FromAlias(theme.Alias, in patches.Radio), patches.Radio.GetHash(), AntRadioStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, AntSwitchStyles.StyleKey, SwitchToken.FromAlias(theme.Alias, in patches.Switch), patches.Switch.GetHash(), AntSwitchStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, AntSelectStyles.StyleKey, SelectToken.FromAlias(theme.Alias, in patches.Select), patches.Select.GetHash(), AntSelectStyles.Generate));
        RegisterSheet(arena, cache, cache.GetOrCreate(in theme, AntFormStyles.StyleKey, FormToken.FromAlias(theme.Alias, in patches.Form), patches.Form.GetHash(), AntFormStyles.Generate));
    }

    private static void RegisterSheet(NodeArena arena, StyleSheetCache cache, StyleSheetHandle handle)
    {
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }
}
