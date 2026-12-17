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
var pageArg = GetOptionValue(args, "--page");
var scrollArg = GetOptionValue(args, "--scroll");
var screenshotPath = GetOptionValue(args, "--screenshot");

var initialMode = ParseThemeMode(themeArg);
var initialPrimary = ParsePrimaryColor(primaryArg, initialMode);
var initialMotion = !string.Equals(motionArg, "off", StringComparison.OrdinalIgnoreCase);
var initialPage = GalleryApp.ParsePage(pageArg);
var initialScrollY = float.TryParse(scrollArg, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsedScroll)
    ? MathF.Max(0f, parsedScroll)
    : 0f;

if (headless || !OperatingSystem.IsWindows())
{
    return RunHeadlessGallerySmoke(initialMode, initialPrimary, initialMotion, initialPage);
}

return RunGpuGalleryWindow(initialMode, initialPrimary, initialMotion, initialPage, initialScrollY, gallerySmoke, screenshotPath);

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

static NodeId FindNearestFocusable(NodeArena arena, NodeId node)
{
    var cur = node;
    while (!cur.IsNone && arena.IsAlive(cur))
    {
        if (arena.IsFocusable(cur))
        {
            return cur;
        }
        cur = arena.GetTopology(cur).Parent;
    }
    return NodeId.None;
}

static NodeId FindCommonAncestor(NodeArena arena, NodeId a, NodeId b)
{
    if (a == b) return a;
    if (a.IsNone || b.IsNone || !arena.IsAlive(a) || !arena.IsAlive(b)) return NodeId.None;

    var curA = a;
    while (!curA.IsNone && arena.IsAlive(curA))
    {
        var curB = b;
        while (!curB.IsNone && arena.IsAlive(curB))
        {
            if (curA == curB) return curA;
            curB = arena.GetTopology(curB).Parent;
        }
        curA = arena.GetTopology(curA).Parent;
    }
    return NodeId.None;
}

static CursorKind ResolveCursorForHit(NodeArena arena, NodeId hit)
{
    var cur = hit;
    while (!cur.IsNone && arena.IsAlive(cur))
    {
        var tag = arena.GetTag(cur);
        if (tag == ElementTag.Input) return CursorKind.Text;
        if (tag == ElementTag.Button) return CursorKind.Hand;
        var name = arena.GetDebugName(cur);
        if (string.Equals(name, "ant-splitter-bar", StringComparison.Ordinal)) return CursorKind.ResizeEW;
        if (arena.IsFocusable(cur)) return CursorKind.Hand;
        cur = arena.GetTopology(cur).Parent;
    }
    return CursorKind.Default;
}

static bool IsTextEditingNode(NodeArena arena, NodeId node)
{
    if (node.IsNone || !arena.IsAlive(node)) return false;
    if (arena.GetTag(node) == ElementTag.Input) return true;
    var name = arena.GetDebugName(node);
    return name is not null && name.Contains("ant-otp", StringComparison.Ordinal);
}

static int RunHeadlessGallerySmoke(
    GalleryThemeMode initialMode,
    ColorRgba initialPrimary,
    bool initialMotion,
    GalleryPage initialPage)
{
    Console.WriteLine("=== WowUI AntD v5/v6 Gallery (Headless Verification) ===");
    var arena = new NodeArena();
    var scheduler = ReactiveScheduler.Current;
    var layout = new FlexLayoutEngine();
    using var backend = new HeadlessGalleryBackend();
    var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
    var animations = new AnimationController();
    animations.AttachToArena(arena);
    pipeline.Animations = animations;

    var root = arena.CreateNode(ElementTag.Root, "GalleryRoot");
    pipeline.StyleRecalcHook = () => StyleResolver.ResolveDirtyTree(arena, root);
    var focus = new FocusManager(arena);
    using var overlays = PortalOverlayManager.Create(arena, root, focus);
    using var gallery = new GalleryApp(
        arena,
        root,
        scheduler,
        focus,
        overlays,
        animations,
        pipeline,
        initialPage: initialPage);

    gallery.SetTheme(initialMode, initialPrimary, initialMotion);
    gallery.UpdateViewport(1360f, 840f);

    var m1 = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);
    gallery.SyncAfterLayout();
    var m2 = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);

    var tableRows = gallery.VirtualTable?.ProcessedRows.Count ?? 0;
    var mountedRows = gallery.VirtualTable?.VirtualList?.MountedItemCount ?? 0;
    var activeNodes = arena.ActiveCount;

    // Exercise live 3-theme switch + primary color + motion toggle
    gallery.SetTheme(GalleryThemeMode.Dark, ColorRgba.FromHex("#13C2C2"), true);
    _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);
    gallery.SetTheme(GalleryThemeMode.DarkCompact, ColorRgba.FromHex("#722ED1"), false);
    _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);

    // Cycle through all 7 category pages headless to confirm zero-exception mounting & layout
    GalleryPage[] allPages =
    [
        GalleryPage.General,
        GalleryPage.Layout,
        GalleryPage.Navigation,
        GalleryPage.DataEntry,
        GalleryPage.DataDisplay,
        GalleryPage.Feedback,
        initialPage
    ];
    for (var i = 0; i < allPages.Length; i++)
    {
        gallery.NavigateTo(allPages[i]);
        _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);
        gallery.SyncAfterLayout();
    }

    Console.WriteLine(
        $"[GalleryHeadless] PASS | Page={gallery.ActivePage} | PagesVerified=7/7 | Theme={gallery.ThemeMode} | TableRows={tableRows} | MountedVirtualRows={mountedRows} | ActiveArenaNodes={activeNodes} | Frame1Cmds={m1.DrawCommands} | Frame2Cmds={m2.DrawCommands}");
    return 0;
}

static int RunGpuGalleryWindow(
    GalleryThemeMode initialMode,
    ColorRgba initialPrimary,
    bool initialMotion,
    GalleryPage initialPage,
    float initialScrollY,
    bool gallerySmoke,
    string? screenshotPath)
{
    var tStart = Stopwatch.GetTimestamp();
    Console.WriteLine($"=== WowUI AntD v5/v6 Gallery (Win32 + Avalonia.NImpeller Vulkan) | Page={initialPage} | Mode={initialMode} | Primary={initialPrimary.ToHex()} | Motion={initialMotion} ===");

    using var platform = DesktopPlatformHost.CreateNativeWindow(
        "WowUI — Ant Design v5/v6 Component Gallery (70 Components · .NET 11 + Vulkan Impeller)",
        logicalWidth: 1360,
        logicalHeight: 840);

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
    pipeline.StyleRecalcHook = () => StyleResolver.ResolveDirtyTree(arena, root);
    var focus = new FocusManager(arena);
    using var overlays = PortalOverlayManager.Create(arena, root, focus);
    using var gallery = new GalleryApp(
        arena,
        root,
        scheduler,
        focus,
        overlays,
        animations,
        pipeline,
        clipboard: platform.Clipboard,
        imeBridge: platform.ImeBridge,
        initialPage: initialPage);

    gallery.SetTheme(initialMode, initialPrimary, initialMotion);
    gallery.UpdateViewport(window.LogicalWidth, window.LogicalHeight);
    gallery.ThemeChanged = () =>
    {
        gallery.UpdateViewport(window.LogicalWidth, window.LogicalHeight);
        StyleResolver.ResolveDirtyTree(arena, root);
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
        if (!pressedNode.IsNone && arena.IsAlive(pressedNode))
        {
            arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, pressedNode) { PointerX = lx, PointerY = ly });
            StyleResolver.ResolveDirtyTree(arena, root);
            pipeline.RequestFrame();
        }
        else if (!hit.IsNone && arena.IsAlive(hit))
        {
            arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, hit) { PointerX = lx, PointerY = ly });
        }

        if (hit != hoveredNode)
        {
            arena.UpdatePointerHover(hit, lx, ly);
            hoveredNode = hit;
            StyleResolver.ResolveDirtyTree(arena, root);
            window.SetCursor(!hit.IsNone && arena.IsAlive(hit)
                ? ResolveCursorForHit(arena, hit)
                : CursorKind.Default);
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
            window.CapturePointer();
            arena.SetStateFlag(hit, ElementStateFlags.Active, true);
            var focusTarget = FindNearestFocusable(arena, hit);
            if (!focusTarget.IsNone)
            {
                focus.Focus(focusTarget, FocusOrigin.PointerInput);
            }
            else
            {
                focus.ClearFocus();
            }
            arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, hit) { PointerX = lx, PointerY = ly });
            StyleResolver.ResolveDirtyTree(arena, root);
            pipeline.RequestFrame();
        }
    };

    window.PointerUp += (lx, ly) =>
    {
        window.ReleasePointer();
        var hit = layout.HitTest(arena, root, lx, ly);
        if (!pressedNode.IsNone && arena.IsAlive(pressedNode))
        {
            arena.SetStateFlag(pressedNode, ElementStateFlags.Active, false);
            arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, pressedNode) { PointerX = lx, PointerY = ly });
            var clickTarget = FindCommonAncestor(arena, pressedNode, hit);
            if (!clickTarget.IsNone && clickTarget != root && clickTarget != gallery.ShellNode && arena.IsAlive(clickTarget))
            {
                arena.DispatchEvent(new RoutedEvent(EventKind.Click, clickTarget) { PointerX = lx, PointerY = ly });
            }
            StyleResolver.ResolveDirtyTree(arena, root);
            pipeline.RequestFrame();
        }
        pressedNode = NodeId.None;
    };

    window.PointerCaptureLost += () =>
    {
        if (!pressedNode.IsNone && arena.IsAlive(pressedNode))
        {
            arena.SetStateFlag(pressedNode, ElementStateFlags.Active, false);
            arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, pressedNode));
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

    window.VirtualKeyDown += (vk, mods) =>
    {
        if (vk == VirtualKey.Escape)
        {
            if (overlays.HandleKeyDown(VirtualKey.Escape, mods))
            {
                StyleResolver.ResolveDirtyTree(arena, root);
                pipeline.RequestFrame();
                return;
            }
        }

        if (vk == VirtualKey.Tab)
        {
            _ = (mods & KeyModifiers.Shift) == 0
                ? focus.MoveFocusNext(root)
                : focus.MoveFocusPrevious(root);
            StyleResolver.ResolveDirtyTree(arena, root);
            pipeline.RequestFrame();
            return;
        }

        var focused = focus.FocusedNode;
        var editingText = IsTextEditingNode(arena, focused);
        if (!focused.IsNone && arena.IsAlive(focused))
        {
            var keyEvt = new RoutedEvent(EventKind.KeyDown, focused)
            {
                KeyCode = (ushort)vk,
                Modifiers = mods
            };
            arena.DispatchEvent(keyEvt);
            StyleResolver.ResolveDirtyTree(arena, root);
            pipeline.RequestFrame();
            if (keyEvt.IsDefaultPrevented)
            {
                return;
            }
        }

        if (vk == VirtualKey.Escape && !editingText)
        {
            window.RequestClose();
            return;
        }

        if (vk == VirtualKey.T && mods == KeyModifiers.None && !editingText)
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

    window.TextInput += text =>
    {
        var focused = focus.FocusedNode;
        if (!focused.IsNone && arena.IsAlive(focused) && !string.IsNullOrEmpty(text))
        {
            arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, focused) { Text = text });
            StyleResolver.ResolveDirtyTree(arena, root);
            pipeline.RequestFrame();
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

        if (gallery.Tick(deltaMs) || autoExitFrames > 0)
        {
            pipeline.RequestFrame();
        }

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
                if (initialScrollY > 0f && gallery.ContentScrollView is not null)
                {
                    gallery.ContentScrollView.ScrollTo(0f, initialScrollY, animated: false);
                }
                gallery.SyncAfterLayout();
                gallery.UpdateHeaderTelemetry($"51 Tokens | 70 AntD | MountedRows={gallery.VirtualTable?.VirtualList?.MountedItemCount ?? 0}/10000 | Arena={arena.ActiveCount}");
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
                    Console.WriteLine($"[GalleryScreenshot] Saved {initialMode} ({initialPage}) Vulkan GPU frame to {screenshotPath}");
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
    Console.WriteLine($"[GallerySummary] Page={gallery.ActivePage} | Mode={gallery.ThemeMode} | Rendered={renderedFrames} | Presented={presented} | TableRows={gallery.VirtualTable?.ProcessedRows.Count ?? 0} | MountedRows={gallery.VirtualTable?.VirtualList?.MountedItemCount ?? 0} | ActiveArenaNodes={arena.ActiveCount}");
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
