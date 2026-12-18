using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Demo.Shared;
using WowUI.Layout;
using WowUI.Platform.Browser;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Web;
using WowUI.Style;

namespace WowUI.Demo.Browser;

/// <summary>Pixel coverage statistics sampled from a rendered Skia frame.</summary>
public readonly record struct SkiaFramePixelStats(
    int PhysicalWidth,
    int PhysicalHeight,
    int TotalPixels,
    int NonBackgroundPixels,
    int DistinctColors);

/// <summary>
/// Hosts <see cref="ShowcaseApp"/> from <c>WowUI.Demo.Shared</c> over <see cref="BrowserPlatformHost"/> and
/// <see cref="SkiaWasmRenderBackend"/> (D-01: Skwasm / SkiaSharp), wiring real Skia text measurement
/// (<see cref="ITextMeasurer"/> + <see cref="IRichTextMeasurer"/>), RepaintBoundary <c>SKPicture</c> caching,
/// Light/Dark AntD theme switching, DOM pointer/wheel/key routing, and ARIA projection.
/// </summary>
public sealed class BrowserShowcaseHost : IDisposable
{
    private readonly ConfigProvider _configProvider;
    private readonly ReactiveScheduler _reactive;
    private readonly SkiaWasmRenderBackend _skiaBackend;
    private bool _isDarkTheme;
    private string _primaryHex = "#1677FF";
    private bool _disposed;

    /// <summary>Creates and mounts the browser showcase host with the requested logical viewport and DPR.</summary>
    public BrowserShowcaseHost(
        float logicalWidth = 960f,
        float logicalHeight = 540f,
        float devicePixelRatio = 1.5f,
        IBrowserJsHost? jsHost = null,
        FontRegistryOptions? fontOptions = null)
    {
        PlatformHost = new BrowserPlatformHost(logicalWidth, logicalHeight, devicePixelRatio, jsHost, fontOptions);
        _skiaBackend = (SkiaWasmRenderBackend)PlatformHost.CreateRenderBackend();
        _reactive = new ReactiveScheduler();
        using var initScope = _reactive.EnterScope();

        Arena = new NodeArena();
        Layout = new FlexLayoutEngine(_skiaBackend.TextMeasurer);
        Pipeline = new RenderFramePipeline(Arena, _reactive, Layout, _skiaBackend);

        _configProvider = new ConfigProvider(new ThemeConfig
        {
            Algorithms = [ThemeAlgorithm.Default],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex(_primaryHex) }
        });

        Root = Arena.CreateNode(ElementTag.Root, "BrowserShowcaseRoot");
        App = new ShowcaseApp
        {
            OnToggleTheme = ToggleTheme,
            OnToggleInspector = HandleToggleInspector
        };
        App.Mount(Arena, Root);

        LucideCard = new BrowserLucideCard
        {
            OnIconClicked = _ => RequestBrowserRender()
        };

        // Insert BrowserLucideCard right before the telemetry bar inside ShowcaseApp's root shell,
        // tighten the counter card height so the full showcase + 20 Lucide icons fit in 720p viewports,
        // and promote top-level cards to RepaintBoundaries so static cards reuse cached SKPicture layers.
        if (!App.RootNode.IsNone && Arena.IsAlive(App.RootNode))
        {
            var telemetryBar = NodeId.None;
            var childIdx = 0;
            var section = Arena.GetTopology(App.RootNode).FirstChild;
            while (!section.IsNone)
            {
                var next = Arena.GetTopology(section).NextSibling;
                if (childIdx == 2)
                {
                    StyleResolver.SetInlineStyle(Arena, section, new StyleDeclaration { Height = 142f });
                }
                if (next.IsNone)
                {
                    telemetryBar = section;
                }
                childIdx++;
                section = next;
            }

            LucideCard.Mount(Arena, App.RootNode, telemetryBar);

            section = Arena.GetTopology(App.RootNode).FirstChild;
            while (!section.IsNone)
            {
                Arena.SetBoundaries(section, Arena.GetBoundaries(section) | NodeBoundaryFlags.RepaintBoundary);
                section = Arena.GetTopology(section).NextSibling;
            }
        }

        PlatformHost.Events.AttachScene(Arena, Layout, Root);
        PlatformHost.Events.PointerEventReceived += OnBrowserPointerEvent;
        PlatformHost.Events.WheelEventReceived += OnBrowserWheelEvent;
        PlatformHost.Events.KeyEventReceived += OnBrowserKeyEvent;
        PlatformHost.ViewportResized += OnBrowserViewportResized;
        PlatformHost.AriaBridge.Attach(Arena, Root);
        PlatformHost.FontLoader.FontLoaded += _ =>
        {
            if (!_disposed)
            {
                Arena.MarkDirty(Root, DirtyFlags.Layout | DirtyFlags.Paint);
                RequestBrowserRender();
            }
        };

        ApplyTheme(dark: false, primaryHex: _primaryHex);
    }

    /// <summary>Raised whenever user input, theme switch, font load, or resize requires a fresh on-demand frame.</summary>
    public event Action? RenderRequested;

    /// <summary>Browser platform host managing canvas metrics, rAF, IME, clipboard, fonts, and ARIA.</summary>
    public BrowserPlatformHost PlatformHost { get; }

    /// <summary>Primary D-01 Skwasm / SkiaSharp render backend (implements <see cref="IRenderBackend"/> and <see cref="IRichTextMeasurer"/>).</summary>
    public SkiaWasmRenderBackend SkiaBackend => _skiaBackend;

    /// <summary>Rich text measurer backed directly by <see cref="SkiaWasmRenderBackend"/>.</summary>
    public IRichTextMeasurer RichTextMeasurer => _skiaBackend;

    /// <summary>UI node arena for the mounted showcase tree.</summary>
    public NodeArena Arena { get; }

    /// <summary>Pure C# Flexbox layout engine wired to Skia text measurement.</summary>
    public FlexLayoutEngine Layout { get; }

    /// <summary>On-demand 6-stage frame pipeline submitting to <see cref="SkiaBackend"/>.</summary>
    public RenderFramePipeline Pipeline { get; }

    /// <summary>Root node ID of the mounted scene.</summary>
    public NodeId Root { get; }

    /// <summary>Mounted <see cref="ShowcaseApp"/> component instance.</summary>
    public ShowcaseApp App { get; }

    /// <summary>Mounted on-demand <see cref="BrowserLucideCard"/> showcasing 20 Lucide v1.94.0 GPU icons.</summary>
    public BrowserLucideCard LucideCard { get; }

    /// <summary>True when AntD Dark theme is currently active.</summary>
    public bool IsDarkTheme => _isDarkTheme;

    /// <summary>Applies AntD Light or Dark theme tokens and marks the scene dirty for re-render.</summary>
    public void ApplyTheme(bool dark, string primaryHex = "#1677FF")
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var scope = _reactive.EnterScope();
        _isDarkTheme = dark;
        _primaryHex = string.IsNullOrWhiteSpace(primaryHex) ? "#1677FF" : primaryHex;

        _configProvider.UpdateTheme(new ThemeConfig
        {
            Algorithms = dark ? [ThemeAlgorithm.Dark] : [ThemeAlgorithm.Default],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex(_primaryHex) }
        });

        var theme = _configProvider.Theme.Value;
        Pipeline.ClearColorRgba = theme.Alias.ColorBgLayout.Packed;
        App.LiveThemeText.Value = dark
            ? $"Theme: AntD Dark ({_primaryHex}) | Skwasm / SkiaSharp 3.119.4"
            : $"Theme: AntD Light ({_primaryHex}) | Skwasm / SkiaSharp 3.119.4";
        App.ApplyTheme(Arena, theme, _configProvider.StyleCache);
        LucideCard.ApplyTheme(Arena, theme, _configProvider.StyleCache);
        UpdateTelemetryLine();
        Arena.MarkDirty(Root, DirtyFlags.Layout | DirtyFlags.Paint);
        RequestBrowserRender();
    }

    /// <summary>Toggles between AntD Light and Dark themes.</summary>
    public void ToggleTheme() => ApplyTheme(!_isDarkTheme, _primaryHex);

    /// <summary>Increments the showcase reactive counter and refreshes telemetry.</summary>
    public void IncrementCounter()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var scope = _reactive.EnterScope();
        App.HandleIncrement();
        UpdateTelemetryLine();
        RequestBrowserRender();
    }

    /// <summary>Resizes the logical browser viewport and <c>devicePixelRatio</c> and marks the scene dirty.</summary>
    public void Resize(float logicalWidth, float logicalHeight, float devicePixelRatio)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        PlatformHost.OnViewportResized(logicalWidth, logicalHeight, devicePixelRatio);
        Arena.MarkDirty(Root, DirtyFlags.Layout | DirtyFlags.Paint);
        RequestBrowserRender();
    }

    /// <summary>Executes one full pipeline tick (ReactiveFlush -> Style -> Layout -> DisplayList -> SkiaSharp raster).</summary>
    public FrameMetrics TickFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var scope = _reactive.EnterScope();
        var metrics = PlatformHost.CurrentMetrics;
        var frame = Pipeline.TickFrame(Root, metrics.LogicalWidth, metrics.LogicalHeight, metrics.ScaleFactor);
        if (!frame.Skipped)
        {
            UpdateTelemetryLine(frame);
            _ = PlatformHost.AriaBridge.SyncSemantics("WowUI Browser Showcase");
        }
        return frame;
    }

    /// <summary>Forces a fresh frame render and refreshes the displayed telemetry bar with live Skia stats.</summary>
    public FrameMetrics RenderFrameWithLiveTelemetry()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Pipeline.RequestFrame();
        var first = TickFrame();
        // Flush updated telemetry text into the displayed frame so screenshots show live Skia cache & frame telemetry.
        var finalFrame = TickFrame();
        return finalFrame.Skipped ? first : finalFrame;
    }

    /// <summary>Computes pixel coverage and distinct color statistics from the most recently rasterized RGBA buffer.</summary>
    public SkiaFramePixelStats AnalyzeCurrentFramePixels()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var pixels = _skiaBackend.PixelBufferRgba;
        var w = _skiaBackend.SurfacePhysicalWidth;
        var h = _skiaBackend.SurfacePhysicalHeight;
        if (pixels.IsEmpty || w <= 0 || h <= 0)
        {
            return new SkiaFramePixelStats(w, h, 0, 0, 0);
        }

        var bg = Pipeline.ClearColorRgba;
        var bgR = (byte)((bg >> 16) & 0xFF);
        var bgG = (byte)((bg >> 8) & 0xFF);
        var bgB = (byte)(bg & 0xFF);

        var totalPixels = w * h;
        var nonBg = 0;
        var distinct = new HashSet<uint>();
        for (var i = 0; i + 3 < pixels.Length; i += 4)
        {
            var r = pixels[i];
            var g = pixels[i + 1];
            var b = pixels[i + 2];
            var a = pixels[i + 3];
            if (Math.Abs(r - bgR) > 3 || Math.Abs(g - bgG) > 3 || Math.Abs(b - bgB) > 3)
            {
                nonBg++;
            }
            if (distinct.Count < 4096)
            {
                distinct.Add(((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b);
            }
        }

        return new SkiaFramePixelStats(w, h, totalPixels, nonBg, distinct.Count);
    }

    /// <summary>Saves the most recently rasterized Skia frame as a lossless PNG.</summary>
    public bool SaveSnapshotPng(string path) => _skiaBackend.SaveSnapshotPng(path);

    /// <summary>Saves the most recently rasterized Skia frame as an uncompressed 32-bit BI_RGB BMP.</summary>
    public bool SaveSnapshotBmp(string path) => _skiaBackend.SaveSnapshotBmp(path);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        PlatformHost.Events.PointerEventReceived -= OnBrowserPointerEvent;
        PlatformHost.Events.WheelEventReceived -= OnBrowserWheelEvent;
        PlatformHost.Events.KeyEventReceived -= OnBrowserKeyEvent;
        PlatformHost.ViewportResized -= OnBrowserViewportResized;
        LucideCard.Unmount(Arena);
        LucideCard.Dispose();
        App.Unmount(Arena);
        App.Dispose();
        PlatformHost.Dispose();
        _skiaBackend.Dispose();
    }

    private void RequestBrowserRender()
    {
        Pipeline.RequestFrame();
        RenderRequested?.Invoke();
    }

    private void HandleToggleInspector()
    {
        if (_disposed) return;
        using var scope = _reactive.EnterScope();
        UpdateTelemetryLine();
        Arena.MarkDirty(Root, DirtyFlags.Paint);
        RequestBrowserRender();
    }

    private void OnBrowserPointerEvent(
        BrowserPointerEventKind kind,
        int pointerId,
        float logicalX,
        float logicalY,
        int clickCount,
        KeyModifiers modifiers)
    {
        if (_disposed) return;
        RequestBrowserRender();
    }

    private void OnBrowserWheelEvent(WowUI.Platform.Abstractions.MouseWheelEvent wheel)
    {
        if (_disposed) return;
        RequestBrowserRender();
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
            IncrementCounter();
            return;
        }
        if (string.Equals(keyEvent.Code, "F12", StringComparison.Ordinal))
        {
            using var scope = _reactive.EnterScope();
            App.HandleToggleInspector();
            return;
        }
        RequestBrowserRender();
    }

    private void OnBrowserViewportResized(WowUI.Platform.Abstractions.WindowMetrics metrics)
    {
        if (_disposed) return;
        Arena.MarkDirty(Root, DirtyFlags.Layout | DirtyFlags.Paint);
        RequestBrowserRender();
    }

    private void UpdateTelemetryLine(FrameMetrics? lastFrame = null)
    {
        var stats = _skiaBackend.GetCacheStats();
        var metrics = PlatformHost.CurrentMetrics;
        var frameMs = lastFrame?.TotalFrameMs ?? _skiaBackend.LastRasterMs;
        App.TelemetryLine.Value =
            $"Backend: {stats.BackendName} | Viewport: {metrics.LogicalWidth:F0}x{metrics.LogicalHeight:F0} @{metrics.ScaleFactor:F1}x | Frame: {frameMs:F2}ms | SKPicture Layers: {stats.CachedDisplayLists} (Hits: {stats.DisplayListCacheHits}) | Paragraphs: {stats.CachedParagraphs}";
    }
}
