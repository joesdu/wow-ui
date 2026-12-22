using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;

namespace WowUI.Router;

/// <summary>Application-wide router defaults applied by <see cref="RouterHostingExtensions.UseRouter"/>.</summary>
public sealed class RouterOptions
{
    /// <summary>Initial route URL when the application starts (defaults to <c>"/"</c> unless overridden by the active <see cref="IHistoryAdapter"/>).</summary>
    public string? InitialPath { get; set; }

    /// <summary>Optional explicit <see cref="IHistoryAdapter"/>; falls back to any DI-registered <see cref="IHistoryAdapter"/> or <see cref="InMemoryHistoryAdapter"/>.</summary>
    public IHistoryAdapter? HistoryAdapter { get; set; }

    /// <summary>Optional hook invoked once after the singleton <see cref="WowRouter"/> is constructed on the UI thread (for registering global guards/hooks).</summary>
    public Action<WowRouter>? ConfigureRouter { get; set; }
}

/// <summary>Registers <see cref="WowRouter"/> with a WowUI application builder.</summary>
public static class RouterHostingExtensions
{
    /// <summary>
    /// Adds declarative routing: compiles the route table via <paramref name="configureRoutes"/>, registers singleton
    /// <see cref="RouteTable"/>, <see cref="WowRouter"/>, and <see cref="IMobileBackNavigationHandler"/> in DI, and
    /// attaches ambient <see cref="WowRouter"/> scoping to every hosted window so <see cref="RouterOutlet"/> and
    /// <see cref="RouterLink"/> work automatically without manual wiring.
    /// </summary>
    public static TBuilder UseRouter<TBuilder>(
        this TBuilder builder,
        Action<RouteTableBuilder> configureRoutes,
        Action<RouterOptions>? configureOptions = null)
        where TBuilder : IWowUIBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configureRoutes);

        var tableBuilder = new RouteTableBuilder();
        configureRoutes(tableBuilder);
        var routeTable = tableBuilder.Build();

        return builder.UseRouter(routeTable, configureOptions);
    }

    /// <summary>Adds declarative routing using a pre-built <paramref name="routeTable"/>.</summary>
    public static TBuilder UseRouter<TBuilder>(
        this TBuilder builder,
        RouteTable routeTable,
        Action<RouterOptions>? configureOptions = null)
        where TBuilder : IWowUIBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(routeTable);

        var options = new RouterOptions();
        configureOptions?.Invoke(options);

        builder.Services.TryAddSingleton(routeTable);
        builder.Services.TryAddSingleton(options);
        // Created lazily on the UI thread when the window resolves its design systems so signals bind to the UI scheduler.
        builder.Services.TryAddSingleton(static sp =>
        {
            var table = sp.GetRequiredService<RouteTable>();
            var opts = sp.GetRequiredService<RouterOptions>();
            var history = opts.HistoryAdapter ?? sp.GetService<IHistoryAdapter>();
            var router = new WowRouter(table, history, opts.InitialPath, sp, ReactiveScheduler.Current);
            opts.ConfigureRouter?.Invoke(router);
            return router;
        });
        builder.Services.TryAddSingleton<IMobileBackNavigationHandler>(static sp => sp.GetRequiredService<WowRouter>());
        return builder.UseDesignSystem<TBuilder, RouterDesignSystem>();
    }
}

/// <summary><see cref="IWowUIDesignSystem"/> integration publishing ambient <see cref="WowRouter"/> and host context scoping.</summary>
public sealed class RouterDesignSystem : IWowUIDesignSystem
{
    private readonly WowRouter _router;

    /// <summary>Creates a new <see cref="RouterDesignSystem"/> for <paramref name="router"/>.</summary>
    public RouterDesignSystem(WowRouter router)
    {
        ArgumentNullException.ThrowIfNull(router);
        _router = router;
    }

    /// <inheritdoc />
    public string Name => "WowUI Router";

    /// <summary>Shared application <see cref="WowRouter"/>.</summary>
    public WowRouter Router => _router;

    /// <inheritdoc />
    public IDisposable? Attach(WowUIContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var hostScope = WowRouter.AttachHostContext(context.Arena, context);
        var mountScope = WowRouter.Push(context.Arena, _router);
        var subtreeScope = WowRouter.RegisterSubtreeScope(context.Arena, context.Root, _router);
        var state = new BackAttachmentState(context);
        var afterEachScope = _router.AddAfterEach(_ => context.NotifyBackNavigationStateChanged());
        var canGoBackSignal = _router.CanGoBack as Signal<bool>;
        var backHandlerScope = context.RegisterBackNavigationHandler(
            canHandleBack: canGoBackSignal is not null
                ? () => canGoBackSignal.Peek()
                : () => _router.History.CanGoBack,
            handleBack: () => HandleContextBack(state));
        var deepLinkScope = context.RegisterDeepLinkHandler(rawUri => HandleContextDeepLink(rawUri, state));
        var previousRouteProvider = context.CurrentRoutePathProvider;
        var currentLocSignal = _router.CurrentLocation as Signal<RouteLocation>;
        Func<string?> routeProvider = () => currentLocSignal is not null
            ? currentLocSignal.Peek().FullPath
            : ReactiveScheduler.RunUntracked(() => _router.CurrentLocation.Value.FullPath);
        context.CurrentRoutePathProvider = routeProvider;

        return new ActionDisposable(() =>
        {
            Volatile.Write(ref state.Detached, true);
            if (ReferenceEquals(context.CurrentRoutePathProvider, routeProvider))
            {
                context.CurrentRoutePathProvider = previousRouteProvider;
            }
            afterEachScope.Dispose();
            deepLinkScope.Dispose();
            backHandlerScope.Dispose();
            subtreeScope.Dispose();
            mountScope.Dispose();
            hostScope.Dispose();
        });
    }

    /// <inheritdoc />
    public void ApplyTheme(WowUIContext context, WowComponent? rootComponent)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (rootComponent is RouterOutlet outlet && context.ActiveTheme is { } theme && context.ActiveStyleCache is { } cache)
        {
            outlet.ApplyTheme(context.Arena, in theme, cache);
        }
    }

    private bool HandleContextBack(BackAttachmentState state)
    {
        if (Volatile.Read(ref state.Detached))
        {
            return false;
        }

        var backTask = _router.HandleBackPressedAsync();
        if (backTask.IsCompleted)
        {
            return backTask.GetAwaiter().GetResult();
        }

        // An async navigation guard suspended BackAsync(); observe completion without blocking the UI thread.
        ObserveAsyncBackNavigation(backTask.AsTask(), state);
        return true;
    }

    private bool HandleContextDeepLink(string rawUri, BackAttachmentState state)
    {
        if (Volatile.Read(ref state.Detached))
        {
            return false;
        }

        var normalized = MobileDeepLinkNormalizer.NormalizeToRoutePath(rawUri);
        if (string.IsNullOrEmpty(normalized))
        {
            return false;
        }

        var navTask = _router.NavigateAsync(normalized);
        if (navTask.IsCompleted)
        {
            return navTask.GetAwaiter().GetResult().IsSuccess;
        }

        _ = navTask.AsTask().ContinueWith(
            static (completed, rawState) =>
            {
                _ = completed.Exception;
                var attachment = (BackAttachmentState)rawState!;
                if (Volatile.Read(ref attachment.Detached))
                {
                    return;
                }

                var ctx = attachment.Context;
                if (ctx.Scheduler.CheckAccess())
                {
                    ctx.NotifyBackNavigationStateChanged();
                    ctx.RequestFrame();
                }
                else
                {
                    ctx.Scheduler.PostToFrame(() =>
                    {
                        if (!Volatile.Read(ref attachment.Detached))
                        {
                            ctx.NotifyBackNavigationStateChanged();
                            ctx.RequestFrame();
                        }
                    });
                }
            },
            state,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        return true;
    }

    private static void ObserveAsyncBackNavigation(Task<bool> pendingTask, BackAttachmentState state)
    {
        _ = pendingTask.ContinueWith(
            static (completed, rawState) =>
            {
                // Observe any exception to avoid UnobservedTaskException.
                _ = completed.Exception;
                var attachment = (BackAttachmentState)rawState!;
                if (Volatile.Read(ref attachment.Detached))
                {
                    return;
                }

                var ctx = attachment.Context;
                if (ctx.Scheduler.CheckAccess())
                {
                    ctx.NotifyBackNavigationStateChanged();
                    ctx.RequestFrame();
                }
                else
                {
                    ctx.Scheduler.PostToFrame(() =>
                    {
                        if (!Volatile.Read(ref attachment.Detached))
                        {
                            ctx.NotifyBackNavigationStateChanged();
                            ctx.RequestFrame();
                        }
                    });
                    ctx.RequestFrame();
                }
            },
            state,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private sealed class BackAttachmentState(WowUIContext context)
    {
        public WowUIContext Context { get; } = context;
        public bool Detached;
    }
}

/// <summary>Pure C# <see cref="DeclarativeUi"/> helper entry points for mounting <see cref="RouterOutlet"/> and <see cref="RouterLink"/>.</summary>
public static class RouterUi
{
    /// <summary>Creates a <see cref="UiComponentNode{TComponent}"/> mounting a <see cref="RouterOutlet"/>.</summary>
    public static UiComponentNode<RouterOutlet> Outlet(
        WowRouter? router = null,
        string? className = null,
        WowSlot? fallbackSlot = null,
        float transitionDurationMs = 0f)
        => Ui.Component(() => new RouterOutlet
        {
            Router = router,
            ClassName = className,
            FallbackSlot = fallbackSlot,
            TransitionDurationMs = transitionDurationMs
        });

    /// <summary>Creates a <see cref="UiComponentNode{TComponent}"/> mounting a <see cref="RouterLink"/>.</summary>
    public static UiComponentNode<RouterLink> Link(
        string to,
        string text,
        bool exact = false,
        bool replace = false,
        WowRouter? router = null)
        => Ui.Component(() => new RouterLink
        {
            To = to,
            Text = text,
            Exact = exact,
            Replace = replace,
            Router = router
        });
}
