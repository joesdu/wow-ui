using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Browser;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Web;
using WowUI.Style;

namespace WowUIWasmApp;

/// <summary>Browser Skwasm host mounting <see cref="AppView"/> over <see cref="BrowserPlatformHost"/> and <see cref="SkiaWasmRenderBackend"/>.</summary>
public sealed class BrowserAppHost : IDisposable
{
    private readonly ConfigProvider _configProvider;
    private readonly ReactiveScheduler _scheduler;
    private bool _dark;
    private bool _disposed;

    public BrowserAppHost(float width = 960f, float height = 540f, float scaleFactor = 1f, IBrowserJsHost? jsHost = null)
    {
        PlatformHost = new BrowserPlatformHost(width, height, scaleFactor, jsHost);
        SkiaBackend = (SkiaWasmRenderBackend)PlatformHost.CreateRenderBackend();
        _scheduler = new ReactiveScheduler();
        using var scope = _scheduler.EnterScope();

        Arena = new NodeArena();
        Layout = new FlexLayoutEngine(SkiaBackend.TextMeasurer);
        Pipeline = new RenderFramePipeline(Arena, _scheduler, Layout, SkiaBackend);
        _configProvider = new ConfigProvider(new ThemeConfig { Algorithms = [ThemeAlgorithm.Default] });

        Root = Arena.CreateNode(ElementTag.Root, "BrowserRoot");
        View = new AppView { OnToggleTheme = ToggleTheme };
        View.Mount(Arena, Root);
        ApplyTheme(dark: false);
    }

    public BrowserPlatformHost PlatformHost { get; }
    public SkiaWasmRenderBackend SkiaBackend { get; }
    public NodeArena Arena { get; }
    public FlexLayoutEngine Layout { get; }
    public RenderFramePipeline Pipeline { get; }
    public NodeId Root { get; }
    public AppView View { get; }

    public void ToggleTheme() => ApplyTheme(!_dark);

    public void ApplyTheme(bool dark)
    {
        _dark = dark;
        using var scope = _scheduler.EnterScope();
        _configProvider.UpdateTheme(new ThemeConfig
        {
            Algorithms = [dark ? ThemeAlgorithm.Dark : ThemeAlgorithm.Default]
        });
        var theme = _configProvider.Theme.Value;
        Pipeline.ClearColorRgba = theme.Alias.ColorBgLayout.Packed;
        AntdFullThemeRegistry.RegisterAllSheets(Arena, in theme, _configProvider.StyleCache, _configProvider);
        View.ApplyTheme(Arena, in theme, _configProvider.StyleCache);
        StyleResolver.ResolveTree(Arena, Root);
        Pipeline.RequestFrame();
    }

    public FrameMetrics RenderFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var scope = _scheduler.EnterScope();
        var m = PlatformHost.CurrentMetrics;
        StyleResolver.SetInlineStyle(Arena, Root, new StyleDeclaration { Width = m.LogicalWidth, Height = m.LogicalHeight });
        if (!View.RootNode.IsNone && Arena.IsAlive(View.RootNode))
        {
            StyleResolver.SetInlineStyle(Arena, View.RootNode, new StyleDeclaration { Width = m.LogicalWidth, Height = m.LogicalHeight });
        }
        StyleResolver.ResolveDirtyTree(Arena, Root);
        Pipeline.RequestFrame();
        return Pipeline.TickFrame(Root, m.LogicalWidth, m.LogicalHeight, m.ScaleFactor);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        using var scope = _scheduler.EnterScope();
        View.Unmount(Arena);
        View.Dispose();
        SkiaBackend.Dispose();
        PlatformHost.Dispose();
    }
}
