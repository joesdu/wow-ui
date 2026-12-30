using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Interactive theme switcher (<c>ArcThemeSwitcher.wowui</c> + <c>ArcThemeSwitcher.wowui.cs</c>)
/// binding directly to <see cref="TargetConfig"/> (or the ambient <see cref="ArcThemeProvider"/>) to switch
/// Light/Dark appearance, Default/Compact desktop density, and the 8 Arc accent presets at runtime.
/// </summary>
public partial class ArcThemeSwitcher
{
    private static readonly ArcAccentPreset[] AccentOrder =
    [
        ArcAccentPreset.Neutral,
        ArcAccentPreset.Violet,
        ArcAccentPreset.Blue,
        ArcAccentPreset.Green,
        ArcAccentPreset.Amber,
        ArcAccentPreset.Orange,
        ArcAccentPreset.Coral,
        ArcAccentPreset.Rose
    ];

    private readonly ArcScopedState<ArcThemeConfig> _localConfig = new(ArcThemeConfig.LightDefault);

    /// <summary>Effective <see cref="ArcConfigProvider"/> controlled by this switcher.</summary>
    public ArcConfigProvider? EffectiveConfig => TargetConfig ?? Config ?? ResolveAmbientThemeContext()?.Provider;

    /// <summary>Current effective <see cref="ArcThemeConfig"/> reflected in the switcher UI.</summary>
    public ArcThemeConfig ActiveConfig => _localConfig.Value;

    /// <summary>True when the active theme appearance is Dark.</summary>
    public bool IsDark => ActiveConfig.Appearance == ArcAppearance.Dark;

    /// <summary>True when the active theme density is Compact.</summary>
    public bool IsCompact => ActiveConfig.Density == ArcDensity.Compact;

    /// <summary>True when either <see cref="Disabled"/> or the ambient <see cref="ArcThemeProvider"/> is disabled.</summary>
    public bool EffectiveDisabled => Disabled || AmbientDisabled;

    private string AccentLabel => ActiveConfig.Accent.ToString();

    private float ResolvedIconSize => Size switch
    {
        ArcControlSize.Small => 13f,
        ArcControlSize.Large => 18f,
        _ => 15f
    };

    /// <summary>Toggles Light and Dark appearance on <see cref="EffectiveConfig"/> and raises <see cref="OnAppearanceChanged"/>.</summary>
    public void ToggleAppearance()
    {
        if (EffectiveDisabled) return;
        var nextAppearance = IsDark ? ArcAppearance.Light : ArcAppearance.Dark;
        if (EffectiveConfig is { } cfg)
        {
            cfg.SetAppearance(nextAppearance);
            _localConfig.Value = cfg.CurrentConfig;
            OnAppearanceChanged?.Invoke(cfg.CurrentConfig);
            return;
        }
        var next = _localConfig.Peek() with { Appearance = nextAppearance };
        _localConfig.Value = next;
        OnAppearanceChanged?.Invoke(next);
    }

    /// <summary>Toggles Default and Compact density on <see cref="EffectiveConfig"/> and raises <see cref="OnAppearanceChanged"/>.</summary>
    public void ToggleDensity()
    {
        if (EffectiveDisabled) return;
        var nextDensity = IsCompact ? ArcDensity.Default : ArcDensity.Compact;
        if (EffectiveConfig is { } cfg)
        {
            cfg.SetDensity(nextDensity);
            _localConfig.Value = cfg.CurrentConfig;
            OnAppearanceChanged?.Invoke(cfg.CurrentConfig);
            return;
        }
        var next = _localConfig.Peek() with { Density = nextDensity };
        _localConfig.Value = next;
        OnAppearanceChanged?.Invoke(next);
    }

    /// <summary>Cycles to the next curated <see cref="ArcAccentPreset"/> on <see cref="EffectiveConfig"/>.</summary>
    public void CycleAccent()
    {
        if (EffectiveDisabled) return;
        var current = ActiveConfig.Accent;
        var idx = Array.IndexOf(AccentOrder, current);
        var nextAccent = AccentOrder[(idx + 1) % AccentOrder.Length];
        if (EffectiveConfig is { } cfg)
        {
            cfg.SetAccent(nextAccent);
            _localConfig.Value = cfg.CurrentConfig;
            OnAppearanceChanged?.Invoke(cfg.CurrentConfig);
            return;
        }
        var next = _localConfig.Peek() with { Accent = nextAccent, CustomAccentSeed = null };
        _localConfig.Value = next;
        OnAppearanceChanged?.Invoke(next);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        var initial = (TargetConfig ?? Config ?? ArcThemeContext.TryGetCurrent(ctx.Arena)?.Provider)?.CurrentConfig
            ?? ArcThemeConfig.LightDefault;
        _localConfig.Value = initial;
        _localConfig.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        var initialCfg = EffectiveConfig;
        var initialCfgScheduler = initialCfg?.Theme switch
        {
            Signal<ResolvedTheme> s => s.Scheduler,
            Computed<ResolvedTheme> c => c.Scheduler,
            _ => null
        };
        if (initialCfg is not null && initialCfgScheduler is not null && !ReferenceEquals(initialCfgScheduler, scheduler) && initialCfgScheduler.CheckAccess())
        {
            var bridgeInitialized = false;
            disposables.Add(new ReactiveEffect(() =>
            {
                var bridgedTheme = initialCfg.Theme.Value;
                var bridgedCfg = initialCfg.CurrentConfig;
                if (!bridgeInitialized)
                {
                    bridgeInitialized = true;
                    return;
                }
                scheduler.PostToFrame(() =>
                {
                    using var scope = scheduler.EnterScope();
                    if (!arena.IsAlive(rootNode)) return;
                    if (_localConfig.Peek() != bridgedCfg)
                    {
                        _localConfig.Value = bridgedCfg;
                    }
                    if (TargetConfig is not null && Config is null && ArcThemeContext.TryGetForNode(arena, rootNode) is null)
                    {
                        _ = ReactiveScheduler.RunUntracked(() =>
                        {
                            RegisterThemeCascade(arena, in bridgedTheme, initialCfg.StyleCache, initialCfg);
                            StyleResolver.ResolveTree(arena, rootNode);
                            return 0;
                        });
                    }
                });
            }, initialCfgScheduler));
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            var cfg = EffectiveConfig;
            if (cfg is not null)
            {
                var cfgScheduler = cfg.Theme switch
                {
                    Signal<ResolvedTheme> s => s.Scheduler,
                    Computed<ResolvedTheme> c => c.Scheduler,
                    _ => null
                };
                var nextTheme = ReferenceEquals(cfgScheduler, scheduler) ? cfg.Theme.Value : PeekTheme(cfg);
                var latest = cfg.CurrentConfig;
                if (_localConfig.Peek() != latest)
                {
                    _localConfig.Value = latest;
                }
                if (TargetConfig is not null && Config is null && ArcThemeContext.TryGetForNode(arena, rootNode) is null)
                {
                    _ = ReactiveScheduler.RunUntracked(() =>
                    {
                        RegisterThemeCascade(arena, in nextTheme, cfg.StyleCache, cfg);
                        StyleResolver.ResolveTree(arena, rootNode);
                        return 0;
                    });
                }
            }

            var current = _localConfig.Value;
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: "Theme Switcher",
                value: $"{current.Appearance}/{current.Density}/{current.Accent}",
                isEnabled: !EffectiveDisabled);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var patch = config?.GlobalTokenOverride ?? default;
        var token = ArcButtonToken.FromAlias(theme.Alias, in patch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
    }

    private void HandleAppearanceKeyDown(RoutedEvent evt)
    {
        if ((VirtualKey)evt.KeyCode is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            ToggleAppearance();
        }
    }

    private void HandleDensityKeyDown(RoutedEvent evt)
    {
        if ((VirtualKey)evt.KeyCode is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            ToggleDensity();
        }
    }

    private void HandleAccentKeyDown(RoutedEvent evt)
    {
        if ((VirtualKey)evt.KeyCode is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            CycleAccent();
        }
    }
}
