using Microsoft.Extensions.DependencyInjection;
using WowUI.AntDesign.Mobile;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Mobile;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;

namespace WowUI.Demo.Mobile;

/// <summary>Snapshot of the mobile showcase host state for diagnostics and deterministic verification.</summary>
public readonly record struct MobileShowcaseSummary(
    TargetPlatformKind Platform,
    string BackendName,
    long RenderedFrames,
    int LastDrawCommands,
    int ClickCount,
    bool IsDarkTheme,
    SafeAreaInsets ActiveSafeArea,
    SurfaceState SurfaceState,
    int ActiveNodeCount);

/// <summary>
/// Cross-platform mobile host mounting native <see cref="MobileShowcaseApp"/> through the unified
/// <see cref="WowUIMobileApplication"/> (<c>IWowUIBuilder</c> + <c>.UseAntDesignMobile()</c>) host model
/// across both Android (<c>SurfaceView</c>/<c>ANativeWindow</c>) and iOS (<c>UIView</c>/<c>CAMetalLayer</c>).
/// </summary>
public sealed class MobileShowcaseHost : IDisposable
{
    private readonly WowUIMobileApplication _app;
    private readonly WowUIMobileSession _session;
    private readonly AdmConfigContext _configContext;
    private bool _isDarkTheme;
    private int _lastDrawCommands;
    private bool _disposed;

    public MobileShowcaseHost(
        TargetPlatformKind platform = TargetPlatformKind.Android,
        SafeAreaInsets? safeArea = null,
        TimeProvider? timeProvider = null)
        : this(new MobilePlatformHost(platform, safeArea), ownsPlatformHost: true, timeProvider)
    {
    }

    public MobileShowcaseHost(
        MobilePlatformHost platformHost,
        bool ownsPlatformHost = false,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(platformHost);

        var initialSafeArea = platformHost.CurrentMetrics.SafeArea;
        var builder = WowUIMobileApplication.CreateBuilder();
        builder.ConfigureMobile(m =>
        {
            m.ExistingPlatformHost = platformHost;
            m.OwnsPlatformHost = ownsPlatformHost;
            m.TimeProvider = timeProvider;
        });
        builder.UseAntDesignMobile(opts =>
        {
            opts.Locale = AdmLocale.EnUS;
            opts.SafeAreaTop = initialSafeArea.Top;
            opts.SafeAreaBottom = initialSafeArea.Bottom + initialSafeArea.KeyboardHeight;
            opts.SafeAreaLeft = initialSafeArea.Left;
            opts.SafeAreaRight = initialSafeArea.Right;
        });

        _app = builder.Build();
        _session = _app.CreateSession<MobileShowcaseApp>();
        _configContext = _app.Services.GetRequiredService<AdmConfigContext>();

        App = (MobileShowcaseApp)_session.RootComponent!;
        App.OnToggleTheme = ToggleTheme;
        _session.SafeAreaUpdated += OnSafeAreaUpdated;
        SyncShowcaseThemePresentation();
    }

    /// <summary>Underlying unified <see cref="WowUIMobileSession"/> powering this showcase.</summary>
    public WowUIMobileSession Session => _session;

    /// <summary>Underlying mobile platform host (Android or iOS).</summary>
    public MobilePlatformHost PlatformHost => _session.Platform;

    /// <summary>Impeller GPU/headless render backend preserved across surface destroy/recreate cycles.</summary>
    public ImpellerRenderBackend Backend => _session.Backend;

    /// <summary>Retained SoA UI node arena preserved across surface loss and recreation.</summary>
    public NodeArena Arena => _session.Arena;

    /// <summary>Flexbox layout engine bound to Impeller text metrics.</summary>
    public FlexLayoutEngine Layout => _session.Layout;

    /// <summary>On-demand 6-stage render pipeline.</summary>
    public RenderFramePipeline Pipeline => _session.Pipeline;

    /// <summary>Root container node receiving safe-area and virtual-keyboard padding.</summary>
    public NodeId RootNode => _session.Context.Root;

    /// <summary>Native Ant Design Mobile showcase application component.</summary>
    public MobileShowcaseApp App { get; }

    /// <summary>Multi-touch gesture router wired to <see cref="Arena"/> and <see cref="RootNode"/>.</summary>
    public TouchInputRouter TouchRouter => _session.TouchRouter;

    /// <summary>True when Ant Design Mobile Dark theme is currently active.</summary>
    public bool IsDarkTheme => _isDarkTheme;

    /// <summary>Effective safe-area padding currently applied to <see cref="RootNode"/>.</summary>
    public EdgeInsets RootPadding => _session.RootPadding;

    /// <summary>Toggles between Ant Design Mobile Light and Dark theme presets.</summary>
    public void ToggleTheme()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _isDarkTheme = !_isDarkTheme;
        var config = _isDarkTheme
            ? AdmThemeRegistry.CreateDarkConfig()
            : AdmThemeRegistry.CreateLightConfig();
        _configContext.UpdateTheme(config);
        _session.ApplyTheme();
        SyncShowcaseThemePresentation();
    }

    /// <summary>Forwards a single touch point to <see cref="TouchRouter"/>.</summary>
    public void DispatchTouch(in TouchPoint touch, double? timestampMs = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _session.DispatchTouch(in touch, timestampMs);
    }

    /// <summary>Forwards a multi-touch batch to <see cref="TouchRouter"/>.</summary>
    public void DispatchTouches(ReadOnlySpan<TouchPoint> touches, double? timestampMs = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _session.DispatchTouches(touches, timestampMs);
    }

    /// <summary>
    /// Executes one frame of the WowUI pipeline using <see cref="MobilePlatformHost.CurrentMetrics"/>.
    /// Skips rendering cleanly while <see cref="SurfaceState.Lost"/> is active.
    /// </summary>
    public FrameMetrics RenderFrame(bool forceRender = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var sa = PlatformHost.CurrentMetrics.SafeArea;
        App.TelemetryLine.Value =
            $"Mobile ({PlatformHost.Platform}) | {Backend.BackendName} | SafeArea=({sa.Top:F0},{sa.Bottom:F0},KB={sa.KeyboardHeight:F0})";

        var frame = _session.RenderFrame(forceRender);
        if (frame.DrawCommands > 0)
        {
            _lastDrawCommands = frame.DrawCommands;
        }
        return frame;
    }

    /// <summary>Returns a compact diagnostic snapshot of the current showcase session.</summary>
    public MobileShowcaseSummary GetSummary() => new(
        Platform: PlatformHost.Platform,
        BackendName: Backend.BackendName,
        RenderedFrames: Pipeline.RenderedFrames,
        LastDrawCommands: _lastDrawCommands,
        ClickCount: App.ClickCount.Value,
        IsDarkTheme: _isDarkTheme,
        ActiveSafeArea: PlatformHost.CurrentMetrics.SafeArea,
        SurfaceState: PlatformHost.SurfaceState,
        ActiveNodeCount: Arena.ActiveCount);

    private void OnSafeAreaUpdated(SafeAreaInsets safeArea)
    {
        _configContext.SafeAreaTop = MathF.Max(0f, safeArea.Top);
        _configContext.SafeAreaRight = MathF.Max(0f, safeArea.Right);
        _configContext.SafeAreaBottom = MathF.Max(0f, safeArea.Bottom + safeArea.KeyboardHeight);
        _configContext.SafeAreaLeft = MathF.Max(0f, safeArea.Left);
    }

    private void SyncShowcaseThemePresentation()
    {
        Pipeline.ClearColorRgba = _configContext.ResolvedToken.ColorBox.Packed;
        App.IsDarkTheme.Value = _isDarkTheme;
        App.LiveThemeText.Value = _isDarkTheme
            ? $"Theme: AntD Mobile Dark ({PlatformHost.Platform})"
            : $"Theme: AntD Mobile Light ({PlatformHost.Platform})";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _session.SafeAreaUpdated -= OnSafeAreaUpdated;
        _session.Dispose();
        _app.Dispose();
    }
}
