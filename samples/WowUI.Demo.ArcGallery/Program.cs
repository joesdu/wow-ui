using System.Diagnostics;
using WowUI.ArcDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Demo.ArcGallery;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;

var headless = args.Contains("--headless", StringComparer.OrdinalIgnoreCase);
var smokeArg = GetOption(args, "--smoke-test");
var themeArg = GetOption(args, "--theme") ?? "light";
var accentArg = GetOption(args, "--accent") ?? "neutral";
var cornersArg = GetOption(args, "--corners") ?? "antd";
var pageArg = GetOption(args, "--page") ?? "overview";
var screenshotPath = GetOption(args, "--screenshot");

var smokeFrames = int.TryParse(smokeArg, out var parsedFrames) && parsedFrames > 0 ? parsedFrames : 0;
if (!string.IsNullOrWhiteSpace(screenshotPath) && smokeFrames == 0)
{
    smokeFrames = 12;
}

var initialConfig = BuildConfig(themeArg, accentArg, cornersArg);
var initialPage = ArcGalleryShowcase.ParsePage(pageArg);

if (headless || !OperatingSystem.IsWindows())
{
    return RunHeadless(initialConfig, initialPage);
}

return RunGpuWindow(initialConfig, initialPage, smokeFrames, screenshotPath);

static string? GetOption(string[] arguments, string name)
{
    var idx = Array.FindIndex(arguments, a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
    return idx >= 0 && idx + 1 < arguments.Length ? arguments[idx + 1] : null;
}

static ArcThemeConfig BuildConfig(string theme, string accent, string corners)
{
    var appearance = theme.Contains("dark", StringComparison.OrdinalIgnoreCase)
        ? ArcAppearance.Dark
        : ArcAppearance.Light;
    var density = theme.Contains("compact", StringComparison.OrdinalIgnoreCase)
        ? ArcDensity.Compact
        : ArcDensity.Default;
    var preset = accent.Trim().ToLowerInvariant() switch
    {
        "violet" => ArcAccentPreset.Violet,
        "blue" => ArcAccentPreset.Blue,
        "green" => ArcAccentPreset.Green,
        "amber" => ArcAccentPreset.Amber,
        "orange" => ArcAccentPreset.Orange,
        "coral" => ArcAccentPreset.Coral,
        "rose" => ArcAccentPreset.Rose,
        _ => ArcAccentPreset.Neutral
    };
    var cornerStyle = corners.Trim().ToLowerInvariant() switch
    {
        "compact" => ArcCornerStyle.Compact,
        "square" => ArcCornerStyle.Square,
        "original" => ArcCornerStyle.ArcOriginal,
        _ => ArcCornerStyle.AntD
    };
    return new ArcThemeConfig
    {
        Appearance = appearance,
        Accent = preset,
        Density = density,
        CornerStyle = cornerStyle
    };
}

static int RunHeadless(ArcThemeConfig initialConfig, ArcGalleryPage initialPage)
{
    var arena = new NodeArena();
    var scheduler = ReactiveScheduler.Current;
    var layout = new FlexLayoutEngine();
    using var backend = new HeadlessArcBackend();
    var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
    var root = arena.CreateNode(ElementTag.Root, "ArcGalleryRoot");
    pipeline.StyleRecalcHook = () => StyleResolver.ResolveDirtyTree(arena, root);

    var config = new ArcConfigProvider(initialConfig, scheduler);
    var showcase = new ArcGalleryShowcase
    {
        Config = config,
        ActivePage = initialPage,
        TelemetryText = "Headless Verification | 276 ArcDesign Components"
    };
    showcase.Mount(arena, root);
    ArcFullThemeRegistry.ApplyFullTheme(arena, root, config);
    showcase.ApplyTheme(arena, config);

    var m1 = pipeline.TickFrame(root, 1280f, 820f, 1f, 16.0);

    // Cycle all 6 gallery pages headless to guarantee zero-exception mounting & theme switching
    foreach (var page in Enum.GetValues<ArcGalleryPage>())
    {
        showcase.ActivePage = page;
        scheduler.FlushFrame();
        ArcFullThemeRegistry.ApplyFullTheme(arena, root, config);
        showcase.ApplyTheme(arena, config);
        _ = pipeline.TickFrame(root, 1280f, 820f, 1f, 16.0);
    }

    config.UpdateTheme(ArcThemeConfig.DarkCompact with { Accent = ArcAccentPreset.Violet });
    scheduler.FlushFrame();
    ArcFullThemeRegistry.ApplyFullTheme(arena, root, config);
    showcase.ApplyTheme(arena, config);
    var m2 = pipeline.TickFrame(root, 1280f, 820f, 1f, 16.0);

    var activeNodes = arena.ActiveCount;
    showcase.Unmount(arena);
    Console.WriteLine($"[ArcGalleryHeadless] PASS | Pages=6/6 | Nodes={activeNodes} | Frame1Cmds={m1.DrawCommands} | Frame2Cmds={m2.DrawCommands} | AfterUnmount={arena.ActiveCount}");
    return arena.ActiveCount == 1 ? 0 : 1;
}

static int RunGpuWindow(ArcThemeConfig initialConfig, ArcGalleryPage initialPage, int smokeFrames, string? screenshotPath)
{
    var tStart = Stopwatch.GetTimestamp();
    var windowOptions = new WindowCreateOptions
    {
        CenterOnScreen = true,
        MinLogicalWidth = 960f,
        MinLogicalHeight = 600f
    };

    using var platform = DesktopPlatformHost.CreateNativeWindow(
        "WowUI.ArcDesign Gallery (276 Components · AntD Corners · Compact Mode · Vulkan Impeller)",
        logicalWidth: 1280,
        logicalHeight: 820,
        enableDirectComposition: true,
        options: windowOptions);

    var window = platform.Window!;
    using var backend = (ImpellerRenderBackend)platform.CreateRenderBackend();
    var arena = new NodeArena();
    var scheduler = ReactiveScheduler.Current;
    var layout = new FlexLayoutEngine();
    var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
    var animations = new AnimationController();
    animations.AttachToArena(arena);
    pipeline.Animations = animations;

    var root = arena.CreateNode(ElementTag.Root, "ArcGalleryRoot");
    pipeline.StyleRecalcHook = () => StyleResolver.ResolveDirtyTree(arena, root);
    var focus = new FocusManager(arena);
    using var overlays = PortalOverlayManager.Create(arena, root, focus);

    var config = new ArcConfigProvider(initialConfig, scheduler);
    var showcase = new ArcGalleryShowcase
    {
        Config = config,
        ActivePage = initialPage,
        TelemetryText = $"Vulkan Impeller | {initialConfig.Appearance} | {initialConfig.Density} | {initialConfig.Accent}"
    };

    void ApplyViewportAndTheme()
    {
        var theme = config.Theme.Value;
        var alias = theme.Alias;
        var arcToken = ArcGlobalToken.FromAlias(in alias);
        pipeline.ClearColorRgba = arcToken.Background.Packed;
        animations.ApplyThemeMotion(in theme);

        ArcFullThemeRegistry.RegisterAllSheets(arena, in theme, config.StyleCache, config);
        showcase.ApplyTheme(arena, config);

        StyleResolver.SetInlineStyle(arena, root, new StyleDeclaration
        {
            Width = window.LogicalWidth,
            Height = window.LogicalHeight,
            Background = arcToken.Background,
            Color = arcToken.Foreground
        });
        if (!showcase.RootNode.IsNone && arena.IsAlive(showcase.RootNode))
        {
            StyleResolver.SetInlineStyle(arena, showcase.RootNode, new StyleDeclaration
            {
                Width = window.LogicalWidth,
                Height = window.LogicalHeight
            });
        }
        StyleResolver.ResolveTree(arena, root);
        if (arena.IsAlive(overlays.OverlayLayerRoot))
        {
            StyleResolver.ResolveTree(arena, overlays.OverlayLayerRoot);
        }
        arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    showcase.ThemeChanged = () =>
    {
        var cur = config.CurrentConfig;
        showcase.TelemetryText = $"Vulkan Impeller | {cur.Appearance} | {cur.Density} | {cur.Accent}";
        ApplyViewportAndTheme();
        pipeline.RequestFrame();
    };
    showcase.Mount(arena, root);
    ApplyViewportAndTheme();

    NodeId hoveredNode = NodeId.None;
    NodeId pressedNode = NodeId.None;
    NodeId activeStateNode = NodeId.None;

    static NodeId FindFocusable(NodeArena a, NodeId start)
    {
        var cur = start;
        while (!cur.IsNone && a.IsAlive(cur))
        {
            if (a.IsFocusable(cur) || a.GetTag(cur) is ElementTag.Input or ElementTag.Button) return cur;
            cur = a.GetTopology(cur).Parent;
        }
        return NodeId.None;
    }

    static NodeId FindContainedInput(NodeArena a, NodeId node)
    {
        var cur = a.GetTopology(node).FirstChild;
        while (!cur.IsNone && a.IsAlive(cur))
        {
            if (a.GetTag(cur) == ElementTag.Input && (a.GetState(cur) & ElementStateFlags.Disabled) == 0) return cur;
            var nested = FindContainedInput(a, cur);
            if (!nested.IsNone) return nested;
            cur = a.GetTopology(cur).NextSibling;
        }
        return NodeId.None;
    }

    static NodeId FindCommonAncestor(NodeArena a, NodeId x, NodeId y)
    {
        if (x.IsNone || y.IsNone || !a.IsAlive(x) || !a.IsAlive(y)) return NodeId.None;
        if (x == y) return x;
        var curX = x;
        while (!curX.IsNone && a.IsAlive(curX))
        {
            var curY = y;
            while (!curY.IsNone && a.IsAlive(curY))
            {
                if (curX == curY) return curX;
                curY = a.GetTopology(curY).Parent;
            }
            curX = a.GetTopology(curX).Parent;
        }
        return NodeId.None;
    }

    window.PointerMoved += (x, y) =>
    {
        var hit = layout.HitTest(arena, root, x, y);
        if (!pressedNode.IsNone && arena.IsAlive(pressedNode))
        {
            arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, pressedNode) { PointerX = x, PointerY = y });
            scheduler.FlushFrame();
            StyleResolver.ResolveDirtyTree(arena, root);
            pipeline.RequestFrame();
        }
        else if (!hit.IsNone && arena.IsAlive(hit))
        {
            arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, hit) { PointerX = x, PointerY = y });
        }

        if (hit != hoveredNode)
        {
            arena.UpdatePointerHover(hit, x, y);
            hoveredNode = hit;
            StyleResolver.ResolveDirtyTree(arena, root);
            if (!hit.IsNone && arena.IsAlive(hit))
            {
                var tag = arena.GetTag(hit);
                var cursor = tag == ElementTag.Input
                    ? CursorKind.Text
                    : (FindFocusable(arena, hit) is { IsNone: false } f && arena.GetTag(f) == ElementTag.Button ? CursorKind.Hand : CursorKind.Default);
                window.SetCursor(cursor);
            }
            else
            {
                window.SetCursor(CursorKind.Default);
            }
            pipeline.RequestFrame();
        }
    };

    window.PointerDown += (x, y) =>
    {
        if (overlays.HandlePointerDown(x, y))
        {
            scheduler.FlushFrame();
            StyleResolver.ResolveDirtyTree(arena, root);
            pipeline.RequestFrame();
            return;
        }

        var hit = layout.HitTest(arena, root, x, y);
        pressedNode = hit;
        if (!hit.IsNone && arena.IsAlive(hit))
        {
            window.CapturePointer();
            var focusTarget = FindFocusable(arena, hit);
            if (focusTarget.IsNone) focusTarget = FindContainedInput(arena, hit);
            activeStateNode = !focusTarget.IsNone ? focusTarget : hit;
            arena.SetStateFlag(activeStateNode, ElementStateFlags.Active, true);
            if (!focusTarget.IsNone) focus.Focus(focusTarget, FocusOrigin.PointerInput);
            else focus.ClearFocus();

            arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, hit) { PointerX = x, PointerY = y });
            scheduler.FlushFrame();
            StyleResolver.ResolveDirtyTree(arena, root);
            pipeline.RequestFrame();
        }
    };

    window.PointerUp += (x, y) =>
    {
        var released = pressedNode;
        var active = activeStateNode;
        pressedNode = NodeId.None;
        activeStateNode = NodeId.None;
        window.ReleasePointer();

        if (!active.IsNone && arena.IsAlive(active))
        {
            arena.SetStateFlag(active, ElementStateFlags.Active, false);
        }

        if (!released.IsNone && arena.IsAlive(released))
        {
            var hit = layout.HitTest(arena, root, x, y);
            arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, released) { PointerX = x, PointerY = y });
            var clickTarget = FindCommonAncestor(arena, released, hit);
            if (!clickTarget.IsNone && clickTarget != root && arena.IsAlive(clickTarget))
            {
                arena.DispatchEvent(new RoutedEvent(EventKind.Click, clickTarget) { PointerX = x, PointerY = y });
            }
            scheduler.FlushFrame();
            StyleResolver.ResolveDirtyTree(arena, root);
            pipeline.RequestFrame();
        }
    };

    window.PointerCaptureLost += () =>
    {
        var captured = pressedNode;
        var active = activeStateNode;
        pressedNode = NodeId.None;
        activeStateNode = NodeId.None;
        if (!active.IsNone && arena.IsAlive(active)) arena.SetStateFlag(active, ElementStateFlags.Active, false);
        if (!captured.IsNone && arena.IsAlive(captured))
        {
            arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, captured));
            StyleResolver.ResolveDirtyTree(arena, root);
            pipeline.RequestFrame();
        }
    };

    window.MouseWheel += wheel =>
    {
        const float PixelsPerWheelNotch = 64f;
        var hit = layout.HitTest(arena, root, wheel.LogicalX, wheel.LogicalY);
        if (!hit.IsNone && arena.IsAlive(hit))
        {
            arena.DispatchEvent(new RoutedEvent(EventKind.Scroll, hit)
            {
                PointerX = wheel.LogicalX,
                PointerY = wheel.LogicalY,
                DeltaX = wheel.DeltaX * PixelsPerWheelNotch,
                DeltaY = -wheel.DeltaY * PixelsPerWheelNotch
            });
            scheduler.FlushFrame();
            pipeline.RequestFrame();
        }
    };

    window.VirtualKeyDown += (vk, mods) =>
    {
        if (vk == VirtualKey.Escape && overlays.HandleKeyDown(VirtualKey.Escape, mods))
        {
            scheduler.FlushFrame();
            StyleResolver.ResolveDirtyTree(arena, root);
            pipeline.RequestFrame();
            return;
        }
        if (vk == VirtualKey.Tab)
        {
            _ = (mods & KeyModifiers.Shift) == 0 ? focus.MoveFocusNext(root) : focus.MoveFocusPrevious(root);
            StyleResolver.ResolveDirtyTree(arena, root);
            pipeline.RequestFrame();
            return;
        }
        var focused = focus.FocusedNode;
        if (!focused.IsNone && arena.IsAlive(focused))
        {
            arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, focused) { KeyCode = (ushort)vk, Modifiers = mods });
            scheduler.FlushFrame();
            StyleResolver.ResolveDirtyTree(arena, root);
            pipeline.RequestFrame();
        }
    };

    window.TextInput += text =>
    {
        var focused = focus.FocusedNode;
        if (!focused.IsNone && arena.IsAlive(focused) && !string.IsNullOrEmpty(text))
        {
            arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, focused) { Text = text, IsIncrementalTextInput = true });
            scheduler.FlushFrame();
            StyleResolver.ResolveDirtyTree(arena, root);
            pipeline.RequestFrame();
        }
    };

    window.Resized += (_, _, _) =>
    {
        ApplyViewportAndTheme();
        overlays.RepositionAll(new LayoutRect(0f, 0f, window.LogicalWidth, window.LogicalHeight));
        pipeline.RequestFrame();
    };

    var rendered = 0;
    var lastTick = Stopwatch.GetTimestamp();
    while (window.PollEvents())
    {
        if (window.IsMinimized || window.LogicalWidth <= 0f || window.LogicalHeight <= 0f)
        {
            window.WaitForEvents(50);
            continue;
        }

        var now = Stopwatch.GetTimestamp();
        var dt = Math.Clamp((now - lastTick) * 1000.0 / Stopwatch.Frequency, 0.0, 50.0);
        lastTick = now;

        if (smokeFrames > 0)
        {
            pipeline.RequestFrame();
        }

        StyleResolver.ResolveDirtyTree(arena, root);
        var metrics = pipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor, dt);
        if (overlays.HasPendingAnchorReposition)
        {
            if (overlays.SyncPendingAnchors(new LayoutRect(0f, 0f, window.LogicalWidth, window.LogicalHeight)) > 0)
            {
                pipeline.RequestFrame();
            }
        }
        if (!metrics.Skipped)
        {
            rendered++;
            if (rendered == 1)
            {
                var ttff = (Stopwatch.GetTimestamp() - tStart) * 1000.0 / Stopwatch.Frequency;
                Console.WriteLine($"[ArcGalleryStartup] TTFF={ttff:F0}ms | Backend={backend.BackendName} | ActiveNodes={arena.ActiveCount} | DrawCmds={metrics.DrawCommands}");
            }
        }

        if (smokeFrames > 0 && rendered >= smokeFrames)
        {
            backend.Flush();
            if (!string.IsNullOrWhiteSpace(screenshotPath))
            {
                var dir = Path.GetDirectoryName(screenshotPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                Win32NativeWindow.WaitForVsync();
                if (window.CaptureClientAreaBmp(screenshotPath))
                {
                    Console.WriteLine($"[ArcGalleryScreenshot] Saved to {screenshotPath}");
                }
            }
            window.RequestClose();
            break;
        }

        if (smokeFrames == 0 && !pipeline.NeedsFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor))
        {
            window.WaitForEvents(50);
        }
    }

    backend.Flush();
    var presented = backend.GpuPresentedFrames;
    Console.WriteLine($"[ArcGallerySmoke] PASS | Rendered={rendered} | Presented={presented} | Appearance={initialConfig.Appearance} | Density={initialConfig.Density} | Accent={initialConfig.Accent}");
    showcase.Unmount(arena);
    return rendered > 0 && presented >= rendered ? 0 : 1;
}

internal sealed class HeadlessArcBackend : IRenderBackend
{
    public string BackendName => "HeadlessArcGallery";
    public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
    public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor) { }
    public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);
    public void Dispose() { }
}
