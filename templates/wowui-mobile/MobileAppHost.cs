using WowUI.AntDesign.Mobile;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;

namespace WowUIMobileApp;

/// <summary>Cross-platform mobile host mounting <see cref="MobileHomeView"/> over <see cref="MobilePlatformHost"/>.</summary>
public sealed class MobileAppHost : IDisposable
{
    private readonly AdmConfigContext _config;
    private bool _dark;
    private bool _disposed;

    public MobileAppHost(TargetPlatformKind platform = TargetPlatformKind.Android, SafeAreaInsets? safeArea = null)
    {
        PlatformHost = new MobilePlatformHost(platform, safeArea);
        Backend = (ImpellerRenderBackend)PlatformHost.CreateRenderBackend();
        Arena = new NodeArena();
        Layout = new FlexLayoutEngine(Backend.TextMeasurer);
        Pipeline = new RenderFramePipeline(Arena, ReactiveScheduler.Current, Layout, Backend);

        var metrics = PlatformHost.CurrentMetrics;
        var insets = metrics.SafeArea;
        _config = new AdmConfigContext(
            theme: AdmThemeRegistry.ResolveLightTheme(),
            locale: AdmLocale.EnUS,
            safeAreaTop: insets.Top,
            safeAreaBottom: insets.Bottom + insets.KeyboardHeight,
            safeAreaLeft: insets.Left,
            safeAreaRight: insets.Right);
        AdmConfigContext.SetForArena(Arena, _config);

        var contentW = MathF.Max(1f, (metrics.LogicalWidth > 0f ? metrics.LogicalWidth : 393f) - insets.Left - insets.Right);
        var contentH = MathF.Max(1f, (metrics.LogicalHeight > 0f ? metrics.LogicalHeight : 852f) - insets.Top - insets.Bottom);
        StyleResolver.SetViewportSize(Arena, contentW, contentH);

        RootNode = Arena.CreateNode(ElementTag.Root, "MobileRoot");
        View = new MobileHomeView { OnToggleTheme = ToggleTheme };
        using (_config.EnterScope())
        {
            View.Mount(Arena, RootNode);
        }

        ApplyTheme();
    }

    public MobilePlatformHost PlatformHost { get; }
    public ImpellerRenderBackend Backend { get; }
    public NodeArena Arena { get; }
    public FlexLayoutEngine Layout { get; }
    public RenderFramePipeline Pipeline { get; }
    public NodeId RootNode { get; }
    public MobileHomeView View { get; }

    public void ToggleTheme()
    {
        _dark = !_dark;
        ApplyTheme();
    }

    public FrameMetrics RenderFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var m = PlatformHost.CurrentMetrics;
        var w = m.LogicalWidth > 0f ? m.LogicalWidth : 393f;
        var h = m.LogicalHeight > 0f ? m.LogicalHeight : 852f;
        StyleResolver.SetViewportSize(Arena, w, h);
        StyleResolver.SetInlineStyle(Arena, RootNode, new StyleDeclaration { Width = w, Height = h });
        StyleResolver.ResolveDirtyTree(Arena, RootNode);
        Pipeline.RequestFrame();
        return Pipeline.TickFrame(RootNode, w, h, m.ScaleFactor);
    }

    private void ApplyTheme()
    {
        var theme = _config.UpdateTheme(_dark ? AdmThemeRegistry.CreateDarkConfig() : AdmThemeRegistry.CreateLightConfig());
        AdmThemeRegistry.RegisterAllWowUiSheets(Arena, in theme, _config.StyleCache);
        AdmThemeRegistry.ApplyThemeTree(View, Arena, in theme, _config.StyleCache);
        Pipeline.ClearColorRgba = theme.Alias.ColorBgLayout.Packed;
        StyleResolver.ResolveTree(Arena, RootNode);
        Pipeline.RequestFrame();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        View.Unmount(Arena);
        View.Dispose();
        Backend.Dispose();
        PlatformHost.Dispose();
    }
}
