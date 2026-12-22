using Microsoft.Extensions.DependencyInjection;
using WowUI.AntDesign.Charts;
using WowUI.AntDesign.Mobile;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Mobile;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;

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
/// <see cref="WowUIMobileApplication"/> (<c>IWowUIBuilder</c> + <c>.UseAntDesignMobile()</c> + <c>.UseAntDesignCharts()</c>)
/// host model across both Android (<c>SurfaceView</c>/<c>ANativeWindow</c>) and iOS (<c>UIView</c>/<c>CAMetalLayer</c>).
/// </summary>
public sealed class MobileShowcaseHost : IDisposable
{
    private readonly WowUIMobileApplication _app;
    private readonly WowUIMobileSession _session;
    private readonly AdmConfigContext _configContext;
    private readonly IMobileDeviceFeatureService _deviceService;
    private readonly bool _ownsDeviceService;
    private bool _isDarkTheme;
    private int _lastDrawCommands;
    private bool _disposed;

    public MobileShowcaseHost(
        TargetPlatformKind platform = TargetPlatformKind.Android,
        SafeAreaInsets? safeArea = null,
        TimeProvider? timeProvider = null,
        IMobilePermissionService? permissionService = null,
        IMobileDeviceFeatureService? deviceService = null)
        : this(new MobilePlatformHost(platform, safeArea), ownsPlatformHost: true, timeProvider, permissionService, deviceService)
    {
    }

    public MobileShowcaseHost(
        MobilePlatformHost platformHost,
        bool ownsPlatformHost = false,
        TimeProvider? timeProvider = null,
        IMobilePermissionService? permissionService = null,
        IMobileDeviceFeatureService? deviceService = null)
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
        builder.UseAntDesignCharts();

        _app = builder.Build();
        _session = _app.CreateSession<MobileShowcaseApp>();
        NodeImageBinding.AttachPipeline(_session.Arena, _session.Pipeline);
        _configContext = _app.Services.GetRequiredService<AdmConfigContext>();

        _ownsDeviceService = deviceService is null;
        _deviceService = deviceService ?? new HeadlessMobileDeviceFeatureService(platformHost.Notifications);

        App = (MobileShowcaseApp)_session.RootComponent!;
        App.OnToggleTheme = ToggleTheme;
        App.OnRequestRender = () => OnRenderRequested?.Invoke();
        App.OnBackStateChanged = _ => OnBackStateChanged?.Invoke(CanHandleBack);
        App.PermissionService = permissionService ?? new HeadlessMobilePermissionService();
        App.AttachDeviceService(_deviceService);
        App.RefreshPermissions();
        App.RefreshDeviceState();
        _session.OnBackRequested = App.HandleBackNavigation;
        _session.CanHandleAppBack = () => App.CanHandleBack;
        _session.SafeAreaUpdated += OnSafeAreaUpdated;
        SyncSafeAreaReadout(initialSafeArea);
        SyncChartCanvasWidth(platformHost.CurrentMetrics);
        SyncShowcaseThemePresentation();
    }

    /// <summary>Optional platform hook invoked whenever Light/Dark theme changes (e.g. to sync OS status bar icon contrast).</summary>
    public Action<bool>? OnThemeChanged { get; set; }

    /// <summary>Optional platform hook invoked when asynchronous device events (background ticks, camera capture, audio) request a frame.</summary>
    public Action? OnRenderRequested { get; set; }

    /// <summary>Optional platform hook invoked whenever system back handling availability changes (drives Android Predictive Back).</summary>
    public Action<bool>? OnBackStateChanged { get; set; }

    /// <summary>True when an overlay, toast, or tab history can consume a system back gesture instead of exiting.</summary>
    public bool CanHandleBack => _session.CanHandleBack;

    /// <summary>Routes an OS back button / swipe-back gesture into the mobile session and showcase app.</summary>
    public bool HandleBackNavigation()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var handled = _session.HandleBackNavigation();
        OnBackStateChanged?.Invoke(CanHandleBack);
        return handled;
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

    /// <summary>Active device feature service (live Android APIs on device, deterministic simulation headless).</summary>
    public IMobileDeviceFeatureService DeviceService => _deviceService;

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
        OnThemeChanged?.Invoke(_isDarkTheme);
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
    /// Skips cleanly while <see cref="SurfaceState.Lost"/> is active.
    /// </summary>
    public FrameMetrics RenderFrame(bool forceRender = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var m = PlatformHost.CurrentMetrics;
        var sa = m.SafeArea;
        SyncSafeAreaReadout(sa);
        SyncChartCanvasWidth(m);
        App.TelemetryLine.Value =
            $"Mobile ({PlatformHost.Platform}) | {Backend.BackendName} | {m.LogicalWidth:F0}x{m.LogicalHeight:F0} @{m.ScaleFactor:F1}x";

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
        SyncSafeAreaReadout(safeArea);
        SyncChartCanvasWidth(PlatformHost.CurrentMetrics);
    }

    private void SyncChartCanvasWidth(WindowMetrics metrics)
    {
        var logicalW = metrics.LogicalWidth > 0f ? metrics.LogicalWidth : 412f;
        var sa = metrics.SafeArea;
        var usable = logicalW - MathF.Max(0f, sa.Left) - MathF.Max(0f, sa.Right) - 52f;
        var clamped = MathF.Round(Math.Clamp(usable, 240f, 680f));
        if (MathF.Abs(App.ChartCanvasWidth.Peek() - clamped) > 1f)
        {
            App.ChartCanvasWidth.Value = clamped;
        }
    }

    private void SyncSafeAreaReadout(SafeAreaInsets sa)
    {
        var bottomVisible = sa.Bottom > 0.5f;
        App.IsNavBarVisible.Value = bottomVisible;
        App.IsKeyboardVisible.Value = sa.KeyboardHeight > 0.5f;
        App.NavBarStatusText.Value = bottomVisible
            ? $"Visible ({sa.Bottom:F0}dp)"
            : "Hidden (0dp)";
        App.SafeAreaDetailLine.Value =
            $"SafeArea: Top {sa.Top:F0}dp • Bottom {sa.Bottom:F0}dp • L/R {sa.Left:F0}/{sa.Right:F0}dp • IME {sa.KeyboardHeight:F0}dp";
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
        App.DetachDeviceService();
        if (_ownsDeviceService)
        {
            _deviceService.Dispose();
        }
        _session.Dispose();
        _app.Dispose();
    }
}
