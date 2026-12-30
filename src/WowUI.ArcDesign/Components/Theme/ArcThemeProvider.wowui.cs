using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Root or nested Arc Design theme provider (<c>ArcThemeProvider.wowui</c> + <c>ArcThemeProvider.wowui.cs</c>)
/// supplying ambient Light/Dark appearance, 8 accent presets (or custom OKLCH seed), AntD-style crisp corners,
/// Default/Compact density mode, motion level, and locale cascading to descendant Arc components.
/// </summary>
public partial class ArcThemeProvider
{
    private ArcConfigProvider? _ownedProvider;
    private ArcThemeContext? _context;
    private IDisposable? _pushHandle;
    private IDisposable? _scopeHandle;

    /// <summary>Optional custom accent seed color overriding <see cref="Accent"/>.</summary>
    public ColorRgba? CustomAccentSeed { get; set; }

    /// <summary>Corner geometry preset (defaults to <see cref="ArcCornerStyle.AntD"/>: <c>2/4/6/8/10px</c>).</summary>
    public ArcCornerStyle CornerStyle { get; set; } = ArcCornerStyle.AntD;

    /// <summary>Active localization bundle (defaults to <see cref="ArcLocale.EnUS"/>).</summary>
    public ArcLocale Locale { get; set; } = ArcLocale.EnUS;

    /// <summary>Optional declarative child components mounted inside this theme provider.</summary>
    public IReadOnlyList<WowComponent>? Children { get; set; }

    /// <summary>Active underlying <see cref="ArcConfigProvider"/> exposed to descendants.</summary>
    public ArcConfigProvider ActiveProvider => _ownedProvider ?? Config ?? EnsureOwnedProvider();

    /// <summary>Builds an <see cref="ArcThemeConfig"/> matching the current provider properties.</summary>
    public ArcThemeConfig BuildThemeConfig() => new()
    {
        Appearance = Appearance,
        Accent = Accent,
        CustomAccentSeed = CustomAccentSeed,
        Density = Density,
        CornerStyle = CornerStyle,
        MotionLevel = MotionLevel
    };

    /// <summary>Applies a new <see cref="ArcThemeConfig"/> dynamically at runtime with zero node reconstruction.</summary>
    public void UpdateArcTheme(ArcThemeConfig nextConfig)
    {
        ArgumentNullException.ThrowIfNull(nextConfig);
        Appearance = nextConfig.Appearance;
        Accent = nextConfig.Accent;
        CustomAccentSeed = nextConfig.CustomAccentSeed;
        Density = nextConfig.Density;
        CornerStyle = nextConfig.CornerStyle;
        MotionLevel = nextConfig.MotionLevel;

        if (_context is not null)
        {
            _context.Density = nextConfig.Density;
            _context.CornerStyle = nextConfig.CornerStyle;
            _context.MotionLevel = nextConfig.MotionLevel;
        }

        ActiveProvider.UpdateTheme(nextConfig);
    }

    private ArcConfigProvider EnsureOwnedProvider()
    {
        _ownedProvider ??= new ArcConfigProvider(BuildThemeConfig());
        return _ownedProvider;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        var provider = Config ?? EnsureOwnedProvider();
        _context = new ArcThemeContext(
            provider,
            Density,
            CornerStyle,
            MotionLevel,
            ControlSize,
            Disabled,
            Direction,
            Locale);
        _pushHandle = ArcThemeContext.Push(ctx.Arena, _context);
        disposables.Add(new ActionDisposable(() =>
        {
            _pushHandle?.Dispose();
            _pushHandle = null;
        }));
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (_context is not null)
        {
            _scopeHandle = ArcThemeContext.RegisterSubtreeScope(arena, rootNode, _context);
            disposables.Add(new ActionDisposable(() =>
            {
                _scopeHandle?.Dispose();
                _scopeHandle = null;
                _context = null;
            }));
        }

        MountDeclarativeChildren(Children, ref ctx, rootNode, ref disposables);

        // Pop the mount-time stack frame now that subtree scope is registered on rootNode so sibling
        // ArcThemeProvider subtrees never clobber each other; retain an arena-level fallback only if outermost.
        _pushHandle?.Dispose();
        _pushHandle = null;
        if (_context is not null && ArcThemeContext.TryGetCurrent(arena) is null)
        {
            disposables.Add(ArcThemeContext.Push(arena, _context));
        }

        var provider = Config ?? _ownedProvider;
        if (provider is not null)
        {
            var scheduler = ReactiveScheduler.Current;
            var firstSync = true;
            disposables.Add(new ReactiveEffect(() =>
            {
                var nextAppearance = Appearance;
                var nextAccent = Accent;
                var nextDensity = Density;
                var nextCorner = CornerStyle;
                var nextMotion = MotionLevel;
                var nextSize = ControlSize;
                var nextDisabled = Disabled;
                var nextDir = Direction;
                var nextLocale = Locale;

                if (_context is not null)
                {
                    _context.Density = nextDensity;
                    _context.CornerStyle = nextCorner;
                    _context.MotionLevel = nextMotion;
                    _context.ControlSize = nextSize;
                    _context.Disabled = nextDisabled;
                    _context.Direction = nextDir;
                    _context.Locale = nextLocale;
                }

                if (firstSync)
                {
                    firstSync = false;
                    return;
                }

                if (_ownedProvider is not null)
                {
                    _ownedProvider.UpdateTheme(BuildThemeConfig());
                }
            }, scheduler));

            var providerScheduler = provider.Theme switch
            {
                Signal<ResolvedTheme> s => s.Scheduler,
                Computed<ResolvedTheme> c => c.Scheduler,
                _ => scheduler
            };
            if (!providerScheduler.CheckAccess())
            {
                var snapshot = PeekTheme(provider);
                RegisterThemeCascade(arena, in snapshot, provider.StyleCache, provider);
                StyleResolver.ResolveTree(arena, rootNode);
                NotifyArenaThemeApplied(arena, in snapshot, provider);
            }
            else
            {
                if (!ReferenceEquals(providerScheduler, scheduler))
                {
                    var snapshot = PeekTheme(provider);
                    RegisterThemeCascade(arena, in snapshot, provider.StyleCache, provider);
                    StyleResolver.ResolveTree(arena, rootNode);
                    NotifyArenaThemeApplied(arena, in snapshot, provider);
                }
                disposables.Add(new ReactiveEffect(() =>
                {
                    var nextTheme = provider.Theme.Value;
                    if (ReferenceEquals(providerScheduler, scheduler))
                    {
                        if (!arena.IsAlive(rootNode)) return;
                        _ = ReactiveScheduler.RunUntracked(() =>
                        {
                            RegisterThemeCascade(arena, in nextTheme, provider.StyleCache, provider);
                            StyleResolver.ResolveTree(arena, rootNode);
                            NotifyArenaThemeApplied(arena, in nextTheme, provider);
                            return 0;
                        });
                    }
                    else
                    {
                        scheduler.PostToFrame(() =>
                        {
                            using var scope = scheduler.EnterScope();
                            if (!arena.IsAlive(rootNode)) return;
                            _ = ReactiveScheduler.RunUntracked(() =>
                            {
                                RegisterThemeCascade(arena, in nextTheme, provider.StyleCache, provider);
                                StyleResolver.ResolveTree(arena, rootNode);
                                NotifyArenaThemeApplied(arena, in nextTheme, provider);
                                return 0;
                            });
                        });
                    }
                }, providerScheduler));
            }
        }
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }
}
