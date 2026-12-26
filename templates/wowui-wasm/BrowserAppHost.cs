using Microsoft.Extensions.DependencyInjection;
using WowUI.AntDesign;
using WowUI.Browser;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Browser;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUIWasmApp;

/// <summary>
/// Browser WebAssembly host mounting <see cref="AppView"/> over <see cref="WowUIBrowserApplication"/>
/// (WebGL 2.0 analytical SDF hardware GPU backend + native OS Canvas2D typography + Ant Design).
/// </summary>
public sealed class BrowserAppHost : IDisposable
{
    private readonly WowUIBrowserApplication _app;
    private readonly WowUIBrowserSession _session;
    private readonly ConfigProvider _configProvider;
    private bool _dark;
    private bool _disposed;

    public BrowserAppHost(float width = 960f, float height = 540f, float scaleFactor = 1f, IBrowserJsHost? jsHost = null)
    {
        var builder = WowUIBrowserApplication.CreateBuilder();
        builder.ConfigureBrowser(b =>
        {
            b.Width = width;
            b.Height = height;
            b.DevicePixelRatio = scaleFactor;
            b.UseLiveBrowserViewport = false;
            b.AccessibilityTitle = "WowUI WebAssembly App";
            b.StretchRootToViewport = true;
            b.JsHost = jsHost;
        });
        builder.UseAntDesign(o =>
        {
            o.Theme = new ThemeConfig { Algorithms = [ThemeAlgorithm.Default] };
        });

        _app = builder.Build();
        _session = _app.CreateSession();
        _configProvider = _app.Services.GetRequiredService<ConfigProvider>();

        using (_session.EnterSchedulerScope())
        {
            View = new AppView { OnToggleTheme = ToggleTheme };
            _session.Mount(View, ownsComponent: true);
        }

        ApplyTheme(dark: false);
    }

    public WowUIBrowserSession Session => _session;
    public BrowserPlatformHost PlatformHost => _session.Platform;
    public IRenderBackend Backend => _session.Backend;
    public NodeArena Arena => _session.Arena;
    public FlexLayoutEngine Layout => _session.Layout;
    public RenderFramePipeline Pipeline => _session.Pipeline;
    public NodeId Root => _session.Context.Root;
    public AppView View { get; }

    public void ToggleTheme() => ApplyTheme(!_dark);

    public void ApplyTheme(bool dark)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _dark = dark;
        using (_session.EnterSchedulerScope())
        {
            _configProvider.UpdateTheme(new ThemeConfig
            {
                Algorithms = [dark ? ThemeAlgorithm.Dark : ThemeAlgorithm.Default]
            });
        }
        _session.ApplyTheme();
    }

    public FrameMetrics RenderFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _session.RenderFrame(forceRender: true);
    }

    public FrameCaptureResult CaptureRenderedFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _session.CaptureRenderedFrame();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _session.Dispose();
        _app.Dispose();
    }
}
