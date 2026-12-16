using System.Diagnostics;
using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Demo.Gallery;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;

var headless = args.Contains("--headless", StringComparer.OrdinalIgnoreCase);
var gallerySmoke = args.Contains("--gallery-smoke", StringComparer.OrdinalIgnoreCase);

var themeArg = GetOptionValue(args, "--theme");
var primaryArg = GetOptionValue(args, "--primary");
var motionArg = GetOptionValue(args, "--motion");
var screenshotPath = GetOptionValue(args, "--screenshot");

var initialMode = ParseThemeMode(themeArg);
var initialPrimary = ParsePrimaryColor(primaryArg, initialMode);
var initialMotion = !string.Equals(motionArg, "off", StringComparison.OrdinalIgnoreCase);

if (headless || !OperatingSystem.IsWindows())
{
    return RunHeadlessGallerySmoke(initialMode, initialPrimary, initialMotion);
}

return RunGpuGalleryWindow(initialMode, initialPrimary, initialMotion, gallerySmoke, screenshotPath);

static string? GetOptionValue(string[] arguments, string optionName)
{
    var idx = Array.FindIndex(arguments, a => string.Equals(a, optionName, StringComparison.OrdinalIgnoreCase));
    return idx >= 0 && idx + 1 < arguments.Length ? arguments[idx + 1] : null;
}

static GalleryThemeMode ParseThemeMode(string? theme)
{
    if (string.Equals(theme, "dark", StringComparison.OrdinalIgnoreCase))
    {
        return GalleryThemeMode.Dark;
    }
    if (string.Equals(theme, "compact", StringComparison.OrdinalIgnoreCase)
        || string.Equals(theme, "dark-compact", StringComparison.OrdinalIgnoreCase))
    {
        return GalleryThemeMode.DarkCompact;
    }
    return GalleryThemeMode.Light;
}

static ColorRgba ParsePrimaryColor(string? hex, GalleryThemeMode mode)
{
    if (!string.IsNullOrWhiteSpace(hex) && ColorRgba.TryParse(hex, out var parsed))
    {
        return parsed;
    }
    return mode == GalleryThemeMode.DarkCompact
        ? ColorRgba.FromHex("#722ED1")
        : ColorRgba.FromHex("#1677FF");
}

static int RunHeadlessGallerySmoke(GalleryThemeMode initialMode, ColorRgba initialPrimary, bool initialMotion)
{
    Console.WriteLine("=== WowUI AntD v5 Gallery (Headless Verification) ===");
    var arena = new NodeArena();
    var scheduler = ReactiveScheduler.Current;
    var layout = new FlexLayoutEngine();
    using var backend = new HeadlessGalleryBackend();
    var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
    var animations = new AnimationController();
    animations.AttachToArena(arena);
    pipeline.Animations = animations;

    var root = arena.CreateNode(ElementTag.Root, "GalleryRoot");
    var focus = new FocusManager(arena);
    using var overlays = PortalOverlayManager.Create(arena, root, focus);
    using var gallery = new GalleryApp(arena, root, scheduler, focus, overlays, animations, pipeline);

    gallery.SetTheme(initialMode, initialPrimary, initialMotion);
    gallery.UpdateViewport(1280f, 760f);

    var m1 = pipeline.TickFrame(root, 1280f, 760f, 1f, 16.0);
    gallery.SyncAfterLayout();
    var m2 = pipeline.TickFrame(root, 1280f, 760f, 1f, 16.0);

    var mountedRows = gallery.VirtualTable?.VirtualList?.MountedItemCount ?? 0;
    var activeNodes = arena.ActiveCount;

    // Exercise live 3-theme switch + primary color + motion toggle
    gallery.SetTheme(GalleryThemeMode.Dark, ColorRgba.FromHex("#13C2C2"), true);
    _ = pipeline.TickFrame(root, 1280f, 760f, 1f, 16.0);
    gallery.SetTheme(GalleryThemeMode.DarkCompact, ColorRgba.FromHex("#722ED1"), false);
    _ = pipeline.TickFrame(root, 1280f, 760f, 1f, 16.0);

    Console.WriteLine(
        $"[GalleryHeadless] PASS | Theme={gallery.ThemeMode} | TableRows={gallery.VirtualTable?.ProcessedRows.Count ?? 0} | MountedVirtualRows={mountedRows} | ActiveArenaNodes={activeNodes} | Frame1Cmds={m1.DrawCommands} | Frame2Cmds={m2.DrawCommands}");
    return 0;
}

static int RunGpuGalleryWindow(
    GalleryThemeMode initialMode,
    ColorRgba initialPrimary,
    bool initialMotion,
    bool gallerySmoke,
    string? screenshotPath)
{
    var tStart = Stopwatch.GetTimestamp();
    Console.WriteLine($"=== WowUI AntD v5 Gallery (Win32 + Avalonia.NImpeller Vulkan) | Mode={initialMode} | Primary={initialPrimary.ToHex()} | Motion={initialMotion} ===");

    using var platform = DesktopPlatformHost.CreateNativeWindow(
        "WowUI — Ant Design v5 Component Gallery (.NET 11 + Vulkan Impeller)",
        logicalWidth: 1280,
        logicalHeight: 760);

    var window = platform.Window!;
    using var backend = (ImpellerRenderBackend)platform.CreateRenderBackend();
    var arena = new NodeArena();
    var scheduler = ReactiveScheduler.Current;
    var layout = new FlexLayoutEngine();
    var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
    var animations = new AnimationController();
    animations.AttachToArena(arena);
    pipeline.Animations = animations;

    var root = arena.CreateNode(ElementTag.Root, "GalleryRoot");
    var focus = new FocusManager(arena);
    using var overlays = PortalOverlayManager.Create(arena, root, focus);
    using var gallery = new GalleryApp(arena, root, scheduler, focus, overlays, animations, pipeline);

    gallery.SetTheme(initialMode, initialPrimary, initialMotion);
    gallery.UpdateViewport(window.LogicalWidth, window.LogicalHeight);
    gallery.ThemeChanged = () =>
    {
        gallery.UpdateViewport(window.LogicalWidth, window.LogicalHeight);
        pipeline.RequestFrame();
    };

    NodeId hoveredNode = NodeId.None;
    NodeId pressedNode = NodeId.None;

    window.Resized += (_, _, _) =>
    {
        gallery.UpdateViewport(window.LogicalWidth, window.LogicalHeight);
        arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);
        pipeline.RequestFrame();
    };
    window.PaintRequested += pipeline.RequestFrame;

    window.PointerMoved += (lx, ly) =>
    {
        var hit = layout.HitTest(arena, root, lx, ly);
        if (hit != hoveredNode)
        {
            arena.UpdatePointerHover(hit);
            hoveredNode = hit;
            StyleResolver.ResolveDirtyTree(arena, root);
            if (!hit.IsNone && arena.IsAlive(hit))
            {
                var tag = arena.GetTag(hit);
                window.SetCursor(tag == ElementTag.Button
                    ? CursorKind.Hand
                    : tag == ElementTag.Input ? CursorKind.Text : CursorKind.Default);
            }
            else
            {
                window.SetCursor(CursorKind.Default);
            }
            pipeline.RequestFrame();
        }
    };

    window.PointerDown += (lx, ly) =>
    {
        if (overlays.HandlePointerDown(lx, ly))
        {
            StyleResolver.ResolveDirtyTree(arena, root);
            pipeline.RequestFrame();
            return;
        }

        var hit = layout.HitTest(arena, root, lx, ly);
        pressedNode = hit;
        if (!hit.IsNone && arena.IsAlive(hit))
        {
            arena.SetStateFlag(hit, ElementStateFlags.Active, true);
            if (arena.IsFocusable(hit))
            {
                focus.Focus(hit, FocusOrigin.PointerInput);
            }
            arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, hit) { PointerX = lx, PointerY = ly });
            StyleResolver.ResolveDirtyTree(arena, root);
            pipeline.RequestFrame();
        }
    };

    window.PointerUp += (lx, ly) =>
    {
        var hit = layout.HitTest(arena, root, lx, ly);
        if (!pressedNode.IsNone && arena.IsAlive(pressedNode))
        {
            arena.SetStateFlag(pressedNode, ElementStateFlags.Active, false);
            if (pressedNode == hit)
            {
                arena.DispatchEvent(new RoutedEvent(EventKind.Click, hit) { PointerX = lx, PointerY = ly });
            }
            StyleResolver.ResolveDirtyTree(arena, root);
            pipeline.RequestFrame();
        }
        pressedNode = NodeId.None;
    };

    window.MouseWheel += wheel =>
    {
        var hit = layout.HitTest(arena, root, wheel.LogicalX, wheel.LogicalY);
        if (!hit.IsNone && arena.IsAlive(hit))
        {
            var evt = new RoutedEvent(EventKind.Scroll, hit)
            {
                PointerX = wheel.LogicalX,
                PointerY = wheel.LogicalY,
                DeltaX = wheel.DeltaX,
                DeltaY = wheel.DeltaY
            };
            arena.DispatchEvent(evt);
            gallery.SyncAfterLayout();
            pipeline.RequestFrame();
        }
    };

    window.KeyDown += key =>
    {
        if (key == DesktopKey.Escape)
        {
            if (overlays.HandleKeyDown(VirtualKey.Escape))
            {
                StyleResolver.ResolveDirtyTree(arena, root);
                pipeline.RequestFrame();
                return;
            }
            window.RequestClose();
            return;
        }

        if (key == DesktopKey.KeyT)
        {
            var nextMode = gallery.ThemeMode switch
            {
                GalleryThemeMode.Light => GalleryThemeMode.Dark,
                GalleryThemeMode.Dark => GalleryThemeMode.DarkCompact,
                _ => GalleryThemeMode.Light
            };
            var nextPrimary = nextMode == GalleryThemeMode.DarkCompact
                ? ColorRgba.FromHex("#722ED1")
                : ColorRgba.FromHex("#1677FF");
            gallery.SetTheme(nextMode, nextPrimary);
        }
    };

    var autoExitFrames = gallerySmoke ? 24 : (!string.IsNullOrWhiteSpace(screenshotPath) ? 10 : 0);
    var renderedFrames = 0;
    var lastFrameTick = Stopwatch.GetTimestamp();

    while (window.PollEvents())
    {
        if (window.IsMinimized || window.LogicalWidth <= 0f || window.LogicalHeight <= 0f)
        {
            window.WaitForEvents(50);
            continue;
        }

        if (gallerySmoke)
        {
            if (renderedFrames == 8)
            {
                gallery.SetTheme(GalleryThemeMode.Dark, ColorRgba.FromHex("#1677FF"));
            }
            else if (renderedFrames == 16)
            {
                gallery.SetTheme(GalleryThemeMode.DarkCompact, ColorRgba.FromHex("#722ED1"));
            }
        }

        var now = Stopwatch.GetTimestamp();
        var deltaMs = Math.Clamp((now - lastFrameTick) * 1000.0 / Stopwatch.Frequency, 0.0, 50.0);
        lastFrameTick = now;

        StyleResolver.ResolveDirtyTree(arena, root);
        var metrics = pipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor, deltaMs);
        if (!metrics.Skipped)
        {
            renderedFrames++;
            if (renderedFrames == 1)
            {
                gallery.SyncAfterLayout();
                StyleResolver.ResolveDirtyTree(arena, root);
                pipeline.RequestFrame();
                var ttff = (Stopwatch.GetTimestamp() - tStart) * 1000.0 / Stopwatch.Frequency;
                Console.WriteLine($"[GalleryStartup] TimeToFirstFrame={ttff:F0}ms | Backend={backend.BackendName} | Window={window.PhysicalWidth}x{window.PhysicalHeight} ({window.ScaleFactor:F2}x)");
            }
            else if (renderedFrames == 2)
            {
                gallery.SyncAfterLayout();
                gallery.UpdateHeaderTelemetry($"22 Tokens | MountedRows={gallery.VirtualTable?.VirtualList?.MountedItemCount ?? 0}/10000 | Arena={arena.ActiveCount}");
                StyleResolver.ResolveDirtyTree(arena, root);
                pipeline.RequestFrame();
            }
        }

        if (autoExitFrames > 0 && renderedFrames >= autoExitFrames)
        {
            backend.Flush();
            if (!string.IsNullOrWhiteSpace(screenshotPath))
            {
                Win32NativeWindow.WaitForVsync();
                if (window.CaptureClientAreaBmp(screenshotPath))
                {
                    Console.WriteLine($"[GalleryScreenshot] Saved {initialMode} Vulkan GPU frame to {screenshotPath}");
                }
            }
            window.RequestClose();
            break;
        }

        if (autoExitFrames == 0 && !pipeline.NeedsFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor))
        {
            window.WaitForEvents(50);
        }
        else
        {
            Win32NativeWindow.WaitForVsync();
        }
    }

    backend.Flush();
    var presented = backend.GpuPresentedFrames;
    Console.WriteLine($"[GallerySummary] Mode={gallery.ThemeMode} | Rendered={renderedFrames} | Presented={presented} | TableRows={gallery.VirtualTable?.ProcessedRows.Count ?? 0} | MountedRows={gallery.VirtualTable?.VirtualList?.MountedItemCount ?? 0} | ActiveArenaNodes={arena.ActiveCount}");
    return autoExitFrames > 0 && presented < renderedFrames ? 1 : 0;
}

internal sealed class HeadlessGalleryBackend : IRenderBackend
{
    public string BackendName => "HeadlessGallery";
    public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
    public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor) { }
    public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);
    public void Dispose() { }
}
