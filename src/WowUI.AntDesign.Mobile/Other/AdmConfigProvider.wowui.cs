using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 ConfigProvider (C+D <c>@component</c>) isolating subtree theme, locale, layout direction,
/// safe-area insets, and <see cref="Controls.PortalOverlayManager"/> context for all descendant mobile components
/// without leaking into sibling subtrees.
/// </summary>
public partial class AdmConfigProvider
{
    private AdmConfigContext? _providedContext;
    private AdmConfigContext.ScopeGuard _mountScopeGuard;

    /// <summary>The isolated <see cref="AdmConfigContext"/> provided to descendant mobile components.</summary>
    public AdmConfigContext ProvidedContext => _providedContext ?? EnsureContext();

    /// <inheritdoc />
    public override ComponentStyleKey EffectiveStyleKey => StyleKey;

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var parent = AdmConfigContext.CurrentAmbient;
        var context = EnsureContext(parent);
        SyncParametersToContext(context);

        // Push ambient scope BEFORE child <slot /> builds so every descendant resolves this isolated context.
        _mountScopeGuard = context.EnterScope();

        // Rollback guard in case Build throws before OnBuilt runs.
        disposables.Add(new ActionDisposable(() => _mountScopeGuard.Dispose()));
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        // Pop ambient mount scope immediately after descendants have mounted so siblings remain isolated!
        _mountScopeGuard.Dispose();

        var context = ProvidedContext;
        Config = context;
        var arena = ctx.Arena;
        AdmConfigContext.RegisterProviderNode(arena, rootNode, context);
        disposables.Add(new ActionDisposable(() => AdmConfigContext.UnregisterProviderNode(arena, rootNode)));

        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            SyncParametersToContext(context);
        }, scheduler));

        InitializeAdmRoot(
            ctx.Arena,
            rootNode,
            ref disposables,
            defaultRole: SemanticsRole.None);
    }

    /// <inheritdoc />
    public override void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = ResolveThemeToken(in theme, out var patchHash);
        var sheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        if (sheet is not null)
        {
            ActiveStyleSheet = sheet;
            var root = ActiveRootNode;
            if (!root.IsNone && arena.IsAlive(root))
            {
                StyleResolver.ResolveTree(arena, root);
            }
        }
    }

    private AdmConfigContext EnsureContext(AdmConfigContext? parent = null)
    {
        if (_providedContext is not null)
        {
            return _providedContext;
        }

        _providedContext = new AdmConfigContext(
            theme: Theme,
            tokenPatch: TokenOverride,
            locale: Locale,
            safeAreaTop: SafeAreaTop,
            safeAreaBottom: SafeAreaBottom,
            safeAreaLeft: SafeAreaLeft,
            safeAreaRight: SafeAreaRight,
            portalManager: PortalManager,
            parent: parent);
        return _providedContext;
    }

    private void SyncParametersToContext(AdmConfigContext context)
    {
        if (Theme is { } t)
        {
            context.Theme = t;
        }
        context.TokenPatch = TokenOverride;
        context.Locale = Locale;
        context.SafeAreaTop = SafeAreaTop;
        context.SafeAreaBottom = SafeAreaBottom;
        context.SafeAreaLeft = SafeAreaLeft;
        context.SafeAreaRight = SafeAreaRight;
        if (PortalManager is not null)
        {
            context.PortalManager = PortalManager;
        }
    }
}
