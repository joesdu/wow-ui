using Microsoft.Extensions.DependencyInjection;
using WowUI.AntDesign;
using WowUI.Browser;
using WowUI.Core;
using WowUI.Demo.Shared;
using WowUI.Layout;
using WowUI.Platform.Browser;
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
/// Hosts <see cref="ShowcaseApp"/> from <c>WowUI.Demo.Shared</c> through the unified
/// <see cref="WowUIBrowserApplication"/> (<c>IWowUIBuilder</c> + <c>.UseAntDesign()</c>) Skwasm / SkiaSharp host.
/// </summary>
public sealed class BrowserShowcaseHost : IDisposable
{
    private readonly WowUIBrowserApplication _app;
    private readonly WowUIBrowserSession _session;
    private readonly ConfigProvider _configProvider;
    private readonly bool _deterministicTelemetry;
    private bool _isDarkTheme;
    private string _primaryHex = "#1677FF";
    private bool _disposed;

    /// <summary>Creates and mounts the browser showcase host with the requested logical viewport and DPR.</summary>
    public BrowserShowcaseHost(
        float logicalWidth = 960f,
        float logicalHeight = 540f,
        float devicePixelRatio = 1.5f,
        IBrowserJsHost? jsHost = null,
        FontRegistryOptions? fontOptions = null,
        bool deterministicTelemetry = false)
    {
        _deterministicTelemetry = deterministicTelemetry;
        var builder = WowUIBrowserApplication.CreateBuilder();
        builder.ConfigureBrowser(b =>
        {
            b.Width = logicalWidth;
            b.Height = logicalHeight;
            b.DevicePixelRatio = devicePixelRatio;
            b.UseLiveBrowserViewport = false;
            b.AccessibilityTitle = "WowUI Browser Showcase";
            b.StretchRootToViewport = false;
            b.JsHost = jsHost;
            b.Fonts = fontOptions;
        });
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
            App = new ShowcaseApp
            {
                OnToggleTheme = ToggleTheme,
                OnToggleInspector = HandleToggleInspector
            };
            _session.Mount(App, ownsComponent: true);

            LucideCard = new BrowserLucideCard
            {
                OnIconClicked = _ => _session.RequestBrowserRender()
            };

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
        }

        _session.RenderRequested += OnSessionRenderRequested;
        PlatformHost.Events.KeyEventReceived += OnBrowserKeyEvent;
        ApplyTheme(dark: false, primaryHex: _primaryHex);
    }

    /// <summary>Raised whenever user input, theme switch, font load, or resize requires a fresh on-demand frame.</summary>
    public event Action? RenderRequested;

    /// <summary>Underlying unified <see cref="WowUIBrowserSession"/> powering this showcase.</summary>
    public WowUIBrowserSession Session => _session;

    /// <summary>Browser platform host managing canvas metrics, rAF, IME, clipboard, fonts, and ARIA.</summary>
    public BrowserPlatformHost PlatformHost => _session.Platform;

    /// <summary>Primary D-01 Skwasm / SkiaSharp render backend (implements <see cref="IRenderBackend"/> and <see cref="IRichTextMeasurer"/>).</summary>
    public SkiaWasmRenderBackend SkiaBackend => _session.SkiaBackend;

    /// <summary>Rich text measurer backed directly by <see cref="SkiaWasmRenderBackend"/>.</summary>
    public IRichTextMeasurer RichTextMeasurer => _session.SkiaBackend;

    /// <summary>UI node arena for the mounted showcase tree.</summary>
    public NodeArena Arena => _session.Arena;

    /// <summary>Pure C# Flexbox layout engine wired to Skia text measurement.</summary>
    public FlexLayoutEngine Layout => _session.Layout;

    /// <summary>On-demand 6-stage frame pipeline submitting to <see cref="SkiaBackend"/>.</summary>
    public RenderFramePipeline Pipeline => _session.Pipeline;

    /// <summary>Root node ID of the mounted scene.</summary>
    public NodeId Root => _session.Context.Root;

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
        using var scope = _session.EnterSchedulerScope();
        _isDarkTheme = dark;
        _primaryHex = string.IsNullOrWhiteSpace(primaryHex) ? "#1677FF" : primaryHex;

        _configProvider.UpdateTheme(new ThemeConfig
        {
            Algorithms = dark ? [ThemeAlgorithm.Dark] : [ThemeAlgorithm.Default],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex(_primaryHex) }
        });

        var theme = _configProvider.Theme.Value;
        App.LiveThemeText.Value = dark
            ? $"Theme: AntD Dark ({_primaryHex}) | Skwasm / SkiaSharp"
            : $"Theme: AntD Light ({_primaryHex}) | Skwasm / SkiaSharp";
        _session.ApplyTheme();
        LucideCard.ApplyTheme(Arena, theme, _configProvider.StyleCache);
        UpdateTelemetryLine();
        Arena.MarkDirty(Root, DirtyFlags.Layout | DirtyFlags.Paint);
        _session.RequestBrowserRender();
    }

    /// <summary>Toggles between AntD Light and Dark themes.</summary>
    public void ToggleTheme() => ApplyTheme(!_isDarkTheme, _primaryHex);

    /// <summary>Increments the showcase reactive counter and refreshes telemetry.</summary>
    public void IncrementCounter()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var scope = _session.EnterSchedulerScope();
        App.HandleIncrement();
        UpdateTelemetryLine();
        _session.RequestBrowserRender();
    }

    /// <summary>Resizes the logical browser viewport and <c>devicePixelRatio</c> and marks the scene dirty.</summary>
    public void Resize(float logicalWidth, float logicalHeight, float devicePixelRatio)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _session.Resize(logicalWidth, logicalHeight, devicePixelRatio);
    }

    /// <summary>Executes one full pipeline tick (ReactiveFlush -> Style -> Layout -> DisplayList -> SkiaSharp raster).</summary>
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

    /// <summary>Forces a fresh frame render and refreshes the displayed telemetry bar with live Skia stats.</summary>
    public FrameMetrics RenderFrameWithLiveTelemetry()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Pipeline.RequestFrame();
        var first = TickFrame();
        var finalFrame = TickFrame();
        return finalFrame.Skipped ? first : finalFrame;
    }

    /// <summary>Computes pixel coverage and distinct color statistics from the most recently rasterized RGBA buffer.</summary>
    public SkiaFramePixelStats AnalyzeCurrentFramePixels()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var pixels = SkiaBackend.PixelBufferRgba;
        var w = SkiaBackend.SurfacePhysicalWidth;
        var h = SkiaBackend.SurfacePhysicalHeight;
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
    public bool SaveSnapshotPng(string path) => SkiaBackend.SaveSnapshotPng(path);

    /// <summary>Saves the most recently rasterized Skia frame as an uncompressed 32-bit BI_RGB BMP.</summary>
    public bool SaveSnapshotBmp(string path) => SkiaBackend.SaveSnapshotBmp(path);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _session.RenderRequested -= OnSessionRenderRequested;
        PlatformHost.Events.KeyEventReceived -= OnBrowserKeyEvent;
        using (_session.EnterSchedulerScope())
        {
            LucideCard.Unmount(Arena);
            LucideCard.Dispose();
        }
        _session.Dispose();
        _app.Dispose();
    }

    private void OnSessionRenderRequested() => RenderRequested?.Invoke();

    private void HandleToggleInspector()
    {
        if (_disposed) return;
        using var scope = _session.EnterSchedulerScope();
        UpdateTelemetryLine();
        Arena.MarkDirty(Root, DirtyFlags.Paint);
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
            IncrementCounter();
            return;
        }
        if (string.Equals(keyEvent.Code, "F12", StringComparison.Ordinal))
        {
            using var scope = _session.EnterSchedulerScope();
            App.HandleToggleInspector();
        }
    }

    private void UpdateTelemetryLine(FrameMetrics? lastFrame = null)
    {
        var metrics = PlatformHost.CurrentMetrics;
        if (_deterministicTelemetry)
        {
            App.TelemetryLine.Value =
                $"Backend: {SkiaBackend.BackendName} | Viewport: {metrics.LogicalWidth:F0}x{metrics.LogicalHeight:F0} @{metrics.ScaleFactor:F1}x | Deterministic Visual Regression";
            return;
        }
        var stats = SkiaBackend.GetCacheStats();
        var frameMs = lastFrame?.TotalFrameMs ?? SkiaBackend.LastRasterMs;
        App.TelemetryLine.Value =
            $"Backend: {stats.BackendName} | Viewport: {metrics.LogicalWidth:F0}x{metrics.LogicalHeight:F0} @{metrics.ScaleFactor:F1}x | Frame: {frameMs:F2}ms | SKPicture Layers: {stats.CachedDisplayLists} (Hits: {stats.DisplayListCacheHits}) | Paragraphs: {stats.CachedParagraphs}";
    }
}
