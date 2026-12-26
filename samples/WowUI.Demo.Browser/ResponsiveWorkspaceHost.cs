using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using WowUI.AntDesign;
using WowUI.Browser;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Browser;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Gpu;
using WowUI.Rendering.Web;
using WowUI.Style;

namespace WowUI.Demo.Browser;

/// <summary>
/// Hosts <see cref="ResponsiveWorkspaceApp"/> on <see cref="WowUIBrowserApplication"/> (Skwasm / SkiaSharp WASM),
/// providing full responsive Desktop / Tablet / Phone breakpoint adaptation, live Ant Design theme and primary-color
/// hot-swapping, LTR/RTL switching, keyboard shortcuts (<c>T</c>, <c>Space</c>, <c>L</c>, <c>F12</c>), and BoxModel overlay.
/// </summary>
public sealed class ResponsiveWorkspaceHost : IDisposable
{
    private readonly WowUIBrowserApplication _app;
    private readonly WowUIBrowserSession _session;
    private readonly ConfigProvider _configProvider;
    private bool _isDarkTheme;
    private string _primaryHex = "#1677FF";
    private bool _isRtl;
    private bool _isInspector;
    private bool _disposed;

    /// <summary>Creates and mounts the responsive browser workspace host for the requested viewport.</summary>
    public ResponsiveWorkspaceHost(
        float logicalWidth = 1240f,
        float logicalHeight = 640f,
        float devicePixelRatio = 1.5f,
        IBrowserJsHost? jsHost = null,
        FontRegistryOptions? fontOptions = null,
        bool useGpuRenderer = false)
    {
        var builder = WowUIBrowserApplication.CreateBuilder();
        builder.ConfigureBrowser(b =>
        {
            b.Width = logicalWidth;
            b.Height = logicalHeight;
            b.DevicePixelRatio = devicePixelRatio;
            b.UseLiveBrowserViewport = false;
            b.AccessibilityTitle = "WowUI Responsive Workspace (Skwasm)";
            b.StretchRootToViewport = true;
            b.JsHost = jsHost;
            b.Fonts = fontOptions;
        });
        if (useGpuRenderer)
        {
            builder.UseGpuRenderer();
        }
        else
        {
            builder.UseSkiaWasm();
        }

        builder.UseAntDesign(o =>
        {
            o.Theme = new ThemeConfig
            {
                Algorithms = [ThemeAlgorithm.Default],
                Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex(_primaryHex) }
            };
        });

        _app = builder.Build();
        _session = _app.CreateSession();
        _configProvider = _app.Services.GetRequiredService<ConfigProvider>();

        using (_session.EnterSchedulerScope())
        {
            App = new ResponsiveWorkspaceApp
            {
                OnToggleTheme = ToggleTheme,
                OnSelectAccent = SetAccentColor,
                OnToggleDirection = ToggleDirection,
                OnToggleInspector = ToggleInspector,
                OnInteraction = () =>
                {
                    UpdateTelemetryLine();
                    _session.RequestBrowserRender();
                }
            };
            _session.Mount(App, ownsComponent: true);
            App.SetViewport(logicalWidth, logicalHeight);
        }

        _session.RenderRequested += OnSessionRenderRequested;
        PlatformHost.ViewportResized += OnViewportResized;
        PlatformHost.Events.KeyEventReceived += OnBrowserKeyEvent;
        ApplyTheme(dark: false, primaryHex: _primaryHex);
    }

    /// <summary>Raised whenever user input, resize, theme switch, or font load requires a fresh frame.</summary>
    public event Action? RenderRequested;

    /// <summary>Underlying browser session.</summary>
    public WowUIBrowserSession Session => _session;

    /// <summary>Browser platform host managing canvas metrics, rAF, fonts, and events.</summary>
    public BrowserPlatformHost PlatformHost => _session.Platform;

    /// <summary>Active browser render backend attached to this workspace session.</summary>
    public IRenderBackend Backend => _session.Backend;

    /// <summary>Primary opt-in Skwasm / SkiaSharp render backend.</summary>
    public SkiaWasmRenderBackend SkiaBackend => _session.GetSkiaBackend();

    /// <summary>UI node arena for the mounted workspace tree.</summary>
    public NodeArena Arena => _session.Arena;

    /// <summary>Pure C# Flexbox layout engine.</summary>
    public FlexLayoutEngine Layout => _session.Layout;

    /// <summary>On-demand 6-stage frame pipeline.</summary>
    public RenderFramePipeline Pipeline => _session.Pipeline;

    /// <summary>Root node ID of the mounted scene.</summary>
    public NodeId Root => _session.Context.Root;

    /// <summary>Mounted responsive workspace component.</summary>
    public ResponsiveWorkspaceApp App { get; }

    /// <summary>True when AntD Dark theme is active.</summary>
    public bool IsDarkTheme => _isDarkTheme;

    /// <summary>True when RTL layout direction is active.</summary>
    public bool IsRtl => _isRtl;

    /// <summary>Applies AntD Light or Dark theme tokens and primary seed color.</summary>
    public void ApplyTheme(bool dark, string? primaryHex = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var scope = _session.EnterSchedulerScope();
        _isDarkTheme = dark;
        if (!string.IsNullOrWhiteSpace(primaryHex))
        {
            _primaryHex = primaryHex;
        }

        _configProvider.UpdateTheme(new ThemeConfig
        {
            Algorithms = dark ? [ThemeAlgorithm.Dark] : [ThemeAlgorithm.Default],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex(_primaryHex) }
        });

        _session.Context.Direction = _isRtl ? LayoutDirection.Rtl : LayoutDirection.Ltr;
        _session.ApplyTheme();
        App.ApplyTheme(Arena, _configProvider.Theme.Value, _configProvider.StyleCache);
        App.SyncHostState(_isDarkTheme, _primaryHex, _isRtl, _isInspector);
        UpdateTelemetryLine();
        Arena.MarkDirty(Root, DirtyFlags.Layout | DirtyFlags.Paint);
        _session.RequestBrowserRender();
    }

    /// <summary>Toggles between AntD Light and Dark themes.</summary>
    public void ToggleTheme() => ApplyTheme(!_isDarkTheme, _primaryHex);

    /// <summary>Switches the AntD primary seed color token live.</summary>
    public void SetAccentColor(string hex) => ApplyTheme(_isDarkTheme, hex);

    /// <summary>Toggles between LTR and RTL layout direction.</summary>
    public void ToggleDirection()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _isRtl = !_isRtl;
        ApplyTheme(_isDarkTheme, _primaryHex);
    }

    /// <summary>Toggles the F12 BoxModel inspection overlay.</summary>
    public void ToggleInspector()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var scope = _session.EnterSchedulerScope();
        _isInspector = !_isInspector;
        App.SyncHostState(_isDarkTheme, _primaryHex, _isRtl, _isInspector);
        UpdateTelemetryLine();
        Arena.MarkDirty(Root, DirtyFlags.Paint);
        _session.RequestBrowserRender();
    }

    /// <summary>Resizes the viewport and adapts the workspace breakpoint immediately.</summary>
    public void Resize(float logicalWidth, float logicalHeight, float devicePixelRatio = 1f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _session.Resize(logicalWidth, logicalHeight, devicePixelRatio);
    }

    /// <summary>Executes one pipeline frame tick and updates live telemetry.</summary>
    public FrameMetrics TickFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var frame = _session.RenderFrame();
        if (!frame.Skipped)
        {
            using var scope = _session.EnterSchedulerScope();
            UpdateTelemetryLine(frame);
        }
        return frame;
    }

    /// <summary>Forces a fresh frame render and refreshes live telemetry.</summary>
    public FrameMetrics RenderFrameWithLiveTelemetry()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Pipeline.RequestFrame();
        var first = TickFrame();
        var second = TickFrame();
        return second.Skipped ? first : second;
    }

    /// <summary>Saves the current Skia framebuffer as PNG.</summary>
    public bool SaveSnapshotPng(string path) => SkiaBackend.SaveSnapshotPng(path);

    /// <summary>Saves the current Skia framebuffer as BMP.</summary>
    public bool SaveSnapshotBmp(string path) => SkiaBackend.SaveSnapshotBmp(path);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _session.RenderRequested -= OnSessionRenderRequested;
        PlatformHost.ViewportResized -= OnViewportResized;
        PlatformHost.Events.KeyEventReceived -= OnBrowserKeyEvent;
        _session.Dispose();
        _app.Dispose();
    }

    private void OnSessionRenderRequested() => RenderRequested?.Invoke();

    private void OnViewportResized(WindowMetrics metrics)
    {
        if (_disposed) return;
        using var scope = _session.EnterSchedulerScope();
        App.SetViewport(metrics.LogicalWidth, metrics.LogicalHeight);
        UpdateTelemetryLine();
        _session.RequestBrowserRender();
    }

    private void OnBrowserKeyEvent(BrowserKeyEvent keyEvent)
    {
        if (_disposed || !keyEvent.IsDown) return;
        if (string.Equals(keyEvent.Code, "KeyT", StringComparison.Ordinal))
        {
            ToggleTheme();
            return;
        }
        if (string.Equals(keyEvent.Code, "Space", StringComparison.Ordinal))
        {
            using var scope = _session.EnterSchedulerScope();
            App.IncrementBuildRuns();
            return;
        }
        if (string.Equals(keyEvent.Code, "KeyL", StringComparison.Ordinal))
        {
            ToggleDirection();
            return;
        }
        if (string.Equals(keyEvent.Code, "F12", StringComparison.Ordinal))
        {
            ToggleInspector();
        }
    }

    private void UpdateTelemetryLine(FrameMetrics? lastFrame = null)
    {
        var metrics = PlatformHost.CurrentMetrics;
        var stats = SkiaBackend.GetCacheStats();
        var frameMs = lastFrame?.TotalFrameMs ?? SkiaBackend.LastRasterMs;
        var dir = _isRtl ? "RTL" : "LTR";
        var bp = App.CurrentBreakpoint.ToString();
        App.TelemetryText.Value = string.Create(
            CultureInfo.InvariantCulture,
            $"{bp} {metrics.LogicalWidth:F0}x{metrics.LogicalHeight:F0} ({dir}) · {frameMs:F2}ms · SKPicture Hits: {stats.DisplayListCacheHits}");
    }
}
