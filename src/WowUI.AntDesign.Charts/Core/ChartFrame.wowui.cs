using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// C+D <c>.wowui</c> chart card wrapper component (<c>ChartFrame.wowui</c>) demonstrating
/// seamless <c>.wowui</c> ↔ pure C# <see cref="ChartCanvasBase"/> interop with scoped
/// <see cref="ChartThemeToken"/> styling and header/extra slot projection.
/// </summary>
public partial class ChartContainer : IThemeableComponent
{
    private NodeArena? _mountedArena;
    private ReactiveEffect? _themeSubscription;
    private bool _hasAppliedTheme;

    void IThemeableComponent.ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
        => ApplyTheme(arena, in theme, cache);

    /// <summary>
    /// Applies <paramref name="theme"/> by deriving <see cref="ChartThemeToken"/> from
    /// <see cref="ResolvedTheme.Alias"/> and registering the scoped stylesheet in <paramref name="cache"/>.
    /// </summary>
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, in ChartThemeTokenPatch patch = default)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        _hasAppliedTheme = true;
        var token = ChartThemeToken.FromAlias(theme.Alias, in patch);
        ApplyTheme(arena, in theme, in token, cache, patch.GetHash());
        var children = MountedChildren;
        for (var i = 0; i < children.Count; i++)
        {
            if (children[i] is IThemeableComponent themeable)
            {
                themeable.ApplyTheme(arena, in theme, cache);
            }
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        _mountedArena = ctx.Arena;
    }

    /// <inheritdoc />
    protected override void OnMounted()
    {
        base.OnMounted();
        if (_mountedArena is not { } arena || RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            return;
        }

        _themeSubscription?.Dispose();
        _themeSubscription = null;

        if (ChartConfigContext.TryGetForNode(arena, RootNode) is { } cfg)
        {
            var targetScheduler = ReactiveScheduler.Current;
            var themeScheduler = cfg.ThemeSignal switch
            {
                Signal<ResolvedTheme> sig => sig.Scheduler,
                Computed<ResolvedTheme> comp => comp.Scheduler,
                _ => targetScheduler
            };
            var patchScheduler = cfg.TokenPatchSignal switch
            {
                Signal<ChartThemeTokenPatch> pSig => pSig.Scheduler,
                Computed<ChartThemeTokenPatch> pComp => pComp.Scheduler,
                _ => null
            };
            if (!themeScheduler.CheckAccess())
            {
                var snapshot = cfg.CurrentTheme;
                var patchSnapshot = cfg.TokenPatch;
                ApplyTheme(arena, in snapshot, cfg.StyleCache, in patchSnapshot);
                return;
            }
            if (!ReferenceEquals(themeScheduler, targetScheduler) && !_hasAppliedTheme)
            {
                var snapshot = cfg.CurrentTheme;
                var patchSnapshot = cfg.TokenPatch;
                ApplyTheme(arena, in snapshot, cfg.StyleCache, in patchSnapshot);
            }
            _themeSubscription = new ReactiveEffect(() =>
            {
                var nextTheme = cfg.ThemeSignal.Value;
                var nextPatch = ReferenceEquals(patchScheduler, themeScheduler)
                    ? cfg.TokenPatchSignal.Value
                    : cfg.TokenPatch;
                if (ReferenceEquals(themeScheduler, targetScheduler))
                {
                    if (arena.IsAlive(RootNode))
                    {
                        _ = ReactiveScheduler.RunUntracked(() =>
                        {
                            ApplyTheme(arena, in nextTheme, cfg.StyleCache, in nextPatch);
                            return (byte)0;
                        });
                    }
                }
                else
                {
                    targetScheduler.PostToFrame(() =>
                    {
                        using var scope = targetScheduler.EnterScope();
                        if (arena.IsAlive(RootNode))
                        {
                            _ = ReactiveScheduler.RunUntracked(() =>
                            {
                                ApplyTheme(arena, in nextTheme, cfg.StyleCache, in nextPatch);
                                return (byte)0;
                            });
                        }
                    });
                }
            }, themeScheduler);
        }
        else if (!_hasAppliedTheme)
        {
            if (ThemeAmbient.TryGet(arena, out var ambientTheme, out var ambientCache) && ambientCache is not null)
            {
                ApplyTheme(arena, in ambientTheme, ambientCache);
            }
            else
            {
                var fallback = ThemeEngine.Resolve();
                ApplyTheme(arena, in fallback, new StyleSheetCache());
            }
        }
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        _themeSubscription?.Dispose();
        _themeSubscription = null;
        _mountedArena = null;
        _hasAppliedTheme = false;
        base.OnUnmounting();
    }

    /// <summary>
    /// Creates a declarative <see cref="UiNode"/> wrapping a pure C# <see cref="ChartCanvasBase"/>
    /// inside a C+D <see cref="ChartContainer"/> card.
    /// </summary>
    public static UiComponentNode<ChartContainer> Wrap(
        ChartCanvasBase chart,
        string? title = null,
        string? subtitle = null,
        bool bordered = true)
    {
        ArgumentNullException.ThrowIfNull(chart);
        return Ui.Component(() => new ChartContainer
            {
                Title = title ?? chart.Title ?? string.Empty,
                Subtitle = subtitle ?? string.Empty,
                Bordered = bordered
            })
            .Children(Ui.Component(chart));
    }
}
