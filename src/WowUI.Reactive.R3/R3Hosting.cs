using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using R3;
using WowUI.Core;
using WowUI.Hosting;

namespace WowUI.Reactive.R3;

/// <summary>Application-wide R3 reactive hosting options applied by <see cref="R3HostingExtensions.UseR3{TBuilder}"/>.</summary>
public sealed class R3Options
{
    /// <summary>
    /// Optional <see cref="System.TimeProvider"/> registered into DI and used for time-based R3 operators
    /// (<c>Debounce</c>, <c>ThrottleFirst</c>, <c>Interval</c>). Defaults to <see cref="TimeProvider.System"/>.
    /// </summary>
    public TimeProvider? TimeProvider { get; set; }

    /// <summary>
    /// When <see langword="true"/> (default), routes R3 unhandled subscription exceptions via
    /// <see cref="ObservableSystem.RegisterUnhandledExceptionHandler"/> to <see cref="UiAsyncRuntime.ReportUnhandledException"/>.
    /// </summary>
    public bool BridgeUnhandledExceptions { get; set; } = true;

    /// <summary>
    /// When <see langword="true"/>, sets <see cref="ObservableSystem.DefaultFrameProvider"/> to the primary window's
    /// <see cref="WowUiR3FrameProvider"/> (convenient for single-window apps; defaults to <see langword="false"/> to
    /// preserve strict per-window isolation in multi-window applications).
    /// </summary>
    public bool ConfigureGlobalDefaultFrameProvider { get; set; }
}

/// <summary>
/// Per-window zero-leak ambient registry mapping each WowUI <see cref="NodeArena"/> and <see cref="ReactiveScheduler"/>
/// to its isolated <see cref="WowUiR3FrameProvider"/>.
/// </summary>
public static class R3Ambient
{
    private static readonly ConditionalWeakTable<NodeArena, WowUiR3FrameProvider> s_arenaProviders = new();
    private static readonly ConditionalWeakTable<ReactiveScheduler, WowUiR3FrameProvider> s_schedulerProviders = new();

    /// <summary>Associates <paramref name="provider"/> with <paramref name="arena"/> and its owning scheduler.</summary>
    public static IDisposable Register(NodeArena arena, WowUiR3FrameProvider provider)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(provider);

        s_arenaProviders.AddOrUpdate(arena, provider);
        s_schedulerProviders.AddOrUpdate(provider.Scheduler, provider);
        return new ActionDisposable(() =>
        {
            if (s_arenaProviders.TryGetValue(arena, out var existing) && ReferenceEquals(existing, provider))
            {
                s_arenaProviders.Remove(arena);
            }
            if (s_schedulerProviders.TryGetValue(provider.Scheduler, out var schedExisting) && ReferenceEquals(schedExisting, provider))
            {
                s_schedulerProviders.Remove(provider.Scheduler);
            }
        });
    }

    /// <summary>Returns the <see cref="WowUiR3FrameProvider"/> attached to <paramref name="arena"/>, or <see langword="null"/>.</summary>
    public static WowUiR3FrameProvider? TryGetFrameProvider(NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        return s_arenaProviders.TryGetValue(arena, out var provider) ? provider : null;
    }

    /// <summary>Returns the <see cref="WowUiR3FrameProvider"/> attached to <paramref name="scheduler"/> (or <see cref="ReactiveScheduler.Current"/>), or <see langword="null"/>.</summary>
    public static WowUiR3FrameProvider? TryGetFrameProvider(ReactiveScheduler? scheduler = null)
    {
        var target = scheduler ?? ReactiveScheduler.Current;
        return s_schedulerProviders.TryGetValue(target, out var provider) ? provider : null;
    }

    /// <summary>
    /// Gets or creates the <see cref="WowUiR3FrameProvider"/> associated with <paramref name="scheduler"/>
    /// (or <see cref="ReactiveScheduler.Current"/> when omitted).
    /// </summary>
    public static WowUiR3FrameProvider GetFrameProvider(ReactiveScheduler? scheduler = null)
    {
        var target = scheduler ?? ReactiveScheduler.Current;
        return s_schedulerProviders.GetValue(target, static s => new WowUiR3FrameProvider(s));
    }
}

/// <summary>Registers WowUI's first-class R3 reactive runtime with any <see cref="IWowUIBuilder"/> host.</summary>
public static class R3HostingExtensions
{
    /// <summary>
    /// Adds first-class R3 reactive integration to a WowUI Desktop, Mobile, or Browser application:
    /// attaches a per-window <see cref="WowUiR3FrameProvider"/> driven automatically by the host render loop
    /// (waking on demand when R3 frame operators register and sleeping at 0% CPU when idle), registers
    /// <see cref="WowUiR3FrameProvider"/>, <see cref="FrameProvider"/>, and <see cref="TimeProvider"/> in DI,
    /// publishes per-window <see cref="R3Ambient"/> scoping, and bridges unhandled R3 exceptions to <see cref="UiAsyncRuntime"/>.
    /// </summary>
    public static TBuilder UseR3<TBuilder>(this TBuilder builder, Action<R3Options>? configure = null)
        where TBuilder : IWowUIBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        var options = new R3Options();
        configure?.Invoke(options);

        builder.Services.TryAddSingleton(options);
        builder.Services.TryAddSingleton(static sp => sp.GetRequiredService<R3Options>().TimeProvider ?? TimeProvider.System);
        // Transient lookup resolves the calling window's isolated WowUiR3FrameProvider via R3Ambient[ReactiveScheduler.Current],
        // so both single-window constructor injection and multi-window secondary windows stay cleanly isolated.
        builder.Services.TryAddTransient(static _ => R3Ambient.GetFrameProvider());
        builder.Services.TryAddTransient<FrameProvider>(static sp => sp.GetRequiredService<WowUiR3FrameProvider>());
        return builder.UseDesignSystem<TBuilder, R3DesignSystem>();
    }
}

/// <summary>
/// <see cref="IWowUIDesignSystem"/> integration wiring per-window <see cref="WowUiR3FrameProvider"/> instances
/// into Desktop, Mobile, and Browser host frame loops without coupling hosts to R3.
/// </summary>
public sealed class R3DesignSystem : IWowUIDesignSystem
{
    private static readonly Lock s_unhandledGate = new();
    private static int s_unhandledBridgeRefCount;
    private static Action<Exception>? s_previousUnhandledHandler;

    private readonly R3Options _options;

    /// <summary>Creates a new <see cref="R3DesignSystem"/> using <paramref name="options"/>.</summary>
    public R3DesignSystem(R3Options? options = null)
    {
        _options = options ?? new R3Options();
    }

    /// <inheritdoc />
    public string Name => "WowUI R3 Reactive";

    /// <inheritdoc />
    public IDisposable? Attach(WowUIContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var provider = R3Ambient.GetFrameProvider(context.Scheduler);
        var ambientHandle = R3Ambient.Register(context.Arena, provider);

        void HandleWorkItemRegistered() => context.RequestFrame();
        provider.WorkItemRegistered += HandleWorkItemRegistered;

        var driverHandle = context.RegisterFrameDriver(
            onFrameTick: deltaMs => provider.AdvanceFrame(deltaMs),
            hasPendingWork: () => provider.HasActiveWorkItems);

        ActionDisposable? unhandledHandle = null;
        if (_options.BridgeUnhandledExceptions)
        {
            unhandledHandle = AcquireUnhandledExceptionBridge();
        }

        FrameProvider? previousGlobalFrameProvider = null;
        var setGlobalFrameProvider = false;
        if (_options.ConfigureGlobalDefaultFrameProvider)
        {
            previousGlobalFrameProvider = ObservableSystem.DefaultFrameProvider;
            ObservableSystem.DefaultFrameProvider = provider;
            setGlobalFrameProvider = true;
        }

        return new ActionDisposable(() =>
        {
            provider.WorkItemRegistered -= HandleWorkItemRegistered;
            driverHandle.Dispose();
            ambientHandle.Dispose();
            unhandledHandle?.Dispose();
            if (setGlobalFrameProvider && ReferenceEquals(ObservableSystem.DefaultFrameProvider, provider) && previousGlobalFrameProvider is not null)
            {
                ObservableSystem.DefaultFrameProvider = previousGlobalFrameProvider;
            }
        });
    }

    /// <inheritdoc />
    public void ApplyTheme(WowUIContext context, WowComponent? rootComponent)
    {
        // R3 runtime attachment is theme-agnostic.
    }

    private static ActionDisposable AcquireUnhandledExceptionBridge()
    {
        lock (s_unhandledGate)
        {
            if (s_unhandledBridgeRefCount++ == 0)
            {
                s_previousUnhandledHandler = ObservableSystem.GetUnhandledExceptionHandler();
                ObservableSystem.RegisterUnhandledExceptionHandler(UiAsyncRuntime.ReportUnhandledException);
            }
        }

        var released = 0;
        return new ActionDisposable(() =>
        {
            if (Interlocked.Exchange(ref released, 1) != 0) return;
            lock (s_unhandledGate)
            {
                if (--s_unhandledBridgeRefCount == 0 && s_previousUnhandledHandler is not null)
                {
                    ObservableSystem.RegisterUnhandledExceptionHandler(s_previousUnhandledHandler);
                    s_previousUnhandledHandler = null;
                }
            }
        });
    }
}
