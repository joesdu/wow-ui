using System.Diagnostics;
using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Demo.Gallery;
using WowUI.Desktop;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Rendering.Impeller;
using WowUI.Style;

var startTimestamp = Stopwatch.GetTimestamp();
var gallerySmoke = args.Contains("--gallery-smoke", StringComparer.OrdinalIgnoreCase);
var clickSmoke = args.Contains("--click-smoke", StringComparer.OrdinalIgnoreCase);
var overlaySmoke = args.Contains("--overlay-smoke", StringComparer.OrdinalIgnoreCase);

var themeArg = GetOptionValue(args, "--theme");
var primaryArg = GetOptionValue(args, "--primary");
var motionArg = GetOptionValue(args, "--motion");
var pageArg = GetOptionValue(args, "--page");
var scrollArg = GetOptionValue(args, "--scroll");
var openOverlayArg = GetOptionValue(args, "--open-overlay");
var focusInputArg = GetOptionValue(args, "--focus-input");
var chromeStyleArg = GetOptionValue(args, "--chrome-style");
var screenshotPath = GetOptionValue(args, "--screenshot");
var screenshotDir = GetOptionValue(args, "--screenshot-dir");

var initialMode = ParseThemeMode(themeArg);
var initialPrimary = ParsePrimaryColor(primaryArg, initialMode);
var initialMotion = !string.Equals(motionArg, "off", StringComparison.OrdinalIgnoreCase);
var initialPage = GalleryApp.ParsePage(pageArg);
var initialChromeStyle = ParseChromeStyle(chromeStyleArg);
var initialScrollY = float.TryParse(scrollArg, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsedScroll)
    ? MathF.Max(0f, parsedScroll)
    : 0f;

var builder = WowUIDesktopApplication.CreateSlimBuilder(args);
// The GPU gallery and its Win32 message-driven smoke runners are Windows-only; other platforms run the headless check.
builder.Window.Headless |= !OperatingSystem.IsWindows();
builder.Window.Title = "WowUI — Ant Design v5/v6 Component Gallery (70 Components · .NET 11 + Vulkan Impeller)";
builder.Window.Width = 1360;
builder.Window.Height = 840;
builder.Window.MinWidth = 960f;
builder.Window.MinHeight = 600f;
builder.Window.ChromeMode = WindowChromeMode.Borderless;
builder.Window.UseNativeMacOsTrafficLights = initialChromeStyle == WindowChromeStyle.Auto;
// GalleryInputRouter adds gallery shortcuts (T = cycle theme) and post-scroll virtual list sync on top of default routing.
builder.Window.EnableInputRouting = false;
builder.Window.AutoExitAfterFrames = clickSmoke ? 0 : gallerySmoke ? 24 : !string.IsNullOrWhiteSpace(screenshotPath) ? 10 : 0;

using var app = builder.Build();
return app.Run(session => app.Options.Headless ? RunHeadlessGallerySmoke(session) : RunGpuGalleryWindow(session));

GalleryApp CreateGallery(WowUIDesktopSession session, bool windowed) => windowed
    ? new GalleryApp(
        session.Arena,
        session.Context.Root,
        session.Scheduler,
        session.Context.Focus,
        session.Context.Overlays,
        session.Context.Animations,
        session.Pipeline,
        clipboard: session.Platform.Clipboard,
        imeBridge: session.Platform.ImeBridge,
        initialPage: initialPage,
        windowController: session.Window,
        initialChromeStyle: initialChromeStyle)
    : new GalleryApp(
        session.Arena,
        session.Context.Root,
        session.Scheduler,
        session.Context.Focus,
        session.Context.Overlays,
        session.Context.Animations,
        session.Pipeline,
        initialPage: initialPage);

int RunHeadlessGallerySmoke(WowUIDesktopSession session)
{
    Console.WriteLine("=== WowUI AntD v5/v6 Gallery (Headless Verification) ===");
    using var gallery = CreateGallery(session, windowed: false);
    gallery.SetTheme(initialMode, initialPrimary, initialMotion);
    gallery.UpdateViewport(session.Window.LogicalWidth, session.Window.LogicalHeight);

    var m1 = session.RenderFrame(16.0);
    gallery.SyncAfterLayout();
    var m2 = session.RenderFrame(16.0);

    var tableRows = gallery.VirtualTable?.ProcessedRows.Count ?? 0;
    var mountedRows = gallery.VirtualTable?.VirtualList?.MountedItemCount ?? 0;
    var activeNodes = session.Arena.ActiveCount;

    // Exercise live 3-theme switch + primary color + motion toggle
    gallery.SetTheme(GalleryThemeMode.Dark, ColorRgba.FromHex("#13C2C2"), true);
    _ = session.RenderFrame(16.0);
    gallery.SetTheme(GalleryThemeMode.DarkCompact, ColorRgba.FromHex("#722ED1"), false);
    _ = session.RenderFrame(16.0);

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
        _ = session.RenderFrame(16.0);
        gallery.SyncAfterLayout();
    }

    Console.WriteLine(
        $"[GalleryHeadless] PASS | Page={gallery.ActivePage} | PagesVerified=7/7 | Theme={gallery.ThemeMode} | TableRows={tableRows} | MountedVirtualRows={mountedRows} | ActiveArenaNodes={activeNodes} | Frame1Cmds={m1.DrawCommands} | Frame2Cmds={m2.DrawCommands}");
    return 0;
}

int RunGpuGalleryWindow(WowUIDesktopSession session)
{
    Console.WriteLine($"=== WowUI AntD v5/v6 Gallery (Win32 + Avalonia.NImpeller Vulkan) | Page={initialPage} | Mode={initialMode} | Primary={initialPrimary.ToHex()} | Motion={initialMotion} ===");

    var window = session.Window;
    var win32 = session.Platform.Window!;
    var backend = (ImpellerRenderBackend)session.Backend;
    var arena = session.Arena;
    var root = session.Context.Root;
    var pipeline = session.Pipeline;
    var overlays = session.Context.Overlays;
    using var gallery = CreateGallery(session, windowed: true);

    gallery.SetTheme(initialMode, initialPrimary, initialMotion);
    gallery.UpdateViewport(window.LogicalWidth, window.LogicalHeight);
    gallery.ThemeChanged = () =>
    {
        gallery.UpdateViewport(window.LogicalWidth, window.LogicalHeight);
        StyleResolver.ResolveDirtyTree(arena, root);
        pipeline.RequestFrame();
    };

    var inputRouter = new GalleryInputRouter(
        arena,
        root,
        session.Context.Layout,
        pipeline,
        session.Context.Focus,
        overlays,
        gallery,
        setCursor: window.SetCursor,
        capturePointer: window.CapturePointer,
        releasePointer: window.ReleasePointer,
        requestClose: null);

    var needsPostLayoutSync = true;
    gallery.PageChanged = _ => needsPostLayoutSync = true;

    window.Resized += (_, _, _) =>
    {
        gallery.UpdateViewport(window.LogicalWidth, window.LogicalHeight);
        needsPostLayoutSync = true;
        arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);
        pipeline.RequestFrame();
    };
    window.WindowStateChanged += _ =>
    {
        StyleResolver.ResolveDirtyTree(arena, root);
        pipeline.RequestFrame();
    };
    window.MaximizeButtonNcHoverChanged += _ =>
    {
        StyleResolver.ResolveDirtyTree(arena, root);
        pipeline.RequestFrame();
    };
    inputRouter.AttachToWindow(window);

    if (overlaySmoke)
    {
        return GalleryOverlaySmokeRunner.Run(win32, backend, arena, root, pipeline, overlays, gallery, inputRouter, screenshotDir);
    }

    if (clickSmoke)
    {
        return RunClickSmoke(session, win32, backend, gallery);
    }

    // Per-frame gallery work: animation ticks, smoke theme switches and post-layout virtual list / overlay sync.
    session.FrameStarting += deltaMs =>
    {
        if (gallerySmoke)
        {
            if (session.RenderedFrames == 8)
            {
                gallery.SetTheme(GalleryThemeMode.Dark, ColorRgba.FromHex("#1677FF"));
            }
            else if (session.RenderedFrames == 16)
            {
                gallery.SetTheme(GalleryThemeMode.DarkCompact, ColorRgba.FromHex("#722ED1"));
            }
        }
        if (gallery.Tick(deltaMs))
        {
            pipeline.RequestFrame();
        }
    };
    session.FrameRendered += _ =>
    {
        var renderedFrames = session.RenderedFrames;
        if (renderedFrames == 1)
        {
            gallery.SyncAfterLayout();
            StyleResolver.ResolveDirtyTree(arena, root);
            pipeline.RequestFrame();
            var ttff = Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
            Console.WriteLine($"[GalleryStartup] TimeToFirstFrame={ttff:F0}ms | Backend={backend.BackendName} | Window={window.PhysicalWidth}x{window.PhysicalHeight} ({window.ScaleFactor:F2}x)");
        }
        else if (renderedFrames == 2 || needsPostLayoutSync)
        {
            needsPostLayoutSync = false;
            if (renderedFrames == 2 && initialScrollY > 0f && gallery.ContentScrollView is not null)
            {
                gallery.ContentScrollView.ScrollTo(0f, initialScrollY, animated: false);
            }
            gallery.SyncAfterLayout();
            gallery.UpdateHeaderTelemetry($"57 Tokens | 70 AntD | MountedRows={gallery.VirtualTable?.VirtualList?.MountedItemCount ?? 0}/10000 | Arena={arena.ActiveCount}");
            StyleResolver.ResolveDirtyTree(arena, root);
            pipeline.RequestFrame();
        }
        else if (renderedFrames == 3 && (!string.IsNullOrWhiteSpace(openOverlayArg) || !string.IsNullOrWhiteSpace(focusInputArg)))
        {
            if (!string.IsNullOrWhiteSpace(openOverlayArg))
            {
                TriggerRequestedOverlay(gallery, openOverlayArg);
            }
            if (!string.IsNullOrWhiteSpace(focusInputArg))
            {
                pipeline.CaretBlinkEnabled = false;
                TriggerRequestedInputFocus(gallery, session.Context.Focus, focusInputArg);
            }
            StyleResolver.ResolveDirtyTree(arena, root);
            pipeline.RequestFrame();
        }
    };

    var exit = session.Run();
    if (!string.IsNullOrWhiteSpace(screenshotPath) && File.Exists(screenshotPath))
    {
        Console.WriteLine($"[GalleryScreenshot] Saved {initialMode} ({initialPage}) Vulkan GPU frame to {screenshotPath}");
    }
    Console.WriteLine($"[GallerySummary] Page={gallery.ActivePage} | Mode={gallery.ThemeMode} | Rendered={session.RenderedFrames} | Presented={backend.GpuPresentedFrames} | TableRows={gallery.VirtualTable?.ProcessedRows.Count ?? 0} | MountedRows={gallery.VirtualTable?.VirtualList?.MountedItemCount ?? 0} | ActiveArenaNodes={arena.ActiveCount}");
    return exit;
}

static int RunClickSmoke(WowUIDesktopSession session, Win32NativeWindow window, ImpellerRenderBackend backend, GalleryApp gallery)
{
    var arena = session.Arena;
    var overlays = session.Context.Overlays;
    var renderedFrames = 0;
    var result = 0;

    nint PackClientPoint(float logicalX, float logicalY)
    {
        var px = (int)MathF.Round(logicalX * window.ScaleFactor);
        var py = (int)MathF.Round(logicalY * window.ScaleFactor);
        return (nint)((py << 16) | (px & 0xFFFF));
    }

    void RenderFrames(int count)
    {
        for (var i = 0; i < count; i++)
        {
            window.PollEvents();
            gallery.Tick(16.0);
            session.Pipeline.RequestFrame();
            var m = session.RenderFrame(16.0);
            if (!m.Skipped)
            {
                renderedFrames++;
                gallery.SyncAfterLayout();
            }
        }
    }

    NodeId FindByText(NodeId scope, string text)
    {
        if (scope.IsNone || !arena.IsAlive(scope)) return NodeId.None;
        if (string.Equals(arena.GetText(scope), text, StringComparison.Ordinal)) return scope;
        var ch = arena.GetTopology(scope).FirstChild;
        while (!ch.IsNone)
        {
            var found = FindByText(ch, text);
            if (!found.IsNone) return found;
            ch = arena.GetTopology(ch).NextSibling;
        }
        return NodeId.None;
    }

    void SendRealWin32Click(NodeId node, string label)
    {
        var r = OverlayPositioner.ComputeNodeViewportRect(arena, node);
        var lx = r.X + r.Width * 0.5f;
        var ly = r.Y + r.Height * 0.5f;
        var lp = PackClientPoint(lx, ly);
        _ = window.SendNativeMessage(Win32InputDecoder.WmMouseMove, 0, lp);
        _ = window.SendNativeMessage(Win32InputDecoder.WmLeftButtonDown, 1, lp);
        _ = window.SendNativeMessage(Win32InputDecoder.WmLeftButtonUp, 0, lp);
        RenderFrames(3);
        Console.WriteLine($"[ClickSmoke] Clicked '{label}' at ({lx:F1},{ly:F1}) -> Theme={gallery.ThemeMode} | Page={gallery.ActivePage} | Overlays={overlays.Count}");
    }

    RenderFrames(3);

    SendRealWin32Click(gallery.DarkThemeButton!.RootNode, "Dark");
    if (gallery.ThemeMode != GalleryThemeMode.Dark) { Console.Error.WriteLine("[ClickSmoke FAIL] Dark button did not switch theme."); result = 1; }

    SendRealWin32Click(FindByText(gallery.NavMenu!.RootNode, "General & Other"), "Menu:General");
    if (gallery.ActivePage != GalleryPage.General) { Console.Error.WriteLine("[ClickSmoke FAIL] Sidebar did not navigate to General."); result = 1; }

    SendRealWin32Click(FindByText(gallery.NavMenu.RootNode, "Data Entry"), "Menu:DataEntry");
    if (gallery.ActivePage != GalleryPage.DataEntry) { Console.Error.WriteLine("[ClickSmoke FAIL] Sidebar did not navigate to DataEntry."); result = 1; }

    SendRealWin32Click(FindByText(gallery.NavMenu.RootNode, "Feedback"), "Menu:Feedback");
    if (gallery.ActivePage != GalleryPage.Feedback) { Console.Error.WriteLine("[ClickSmoke FAIL] Sidebar did not navigate to Feedback."); result = 1; }

    SendRealWin32Click(FindByText(gallery.ShellNode, "Open Modal"), "Open Modal");
    if (!gallery.Modal!.Open) { Console.Error.WriteLine("[ClickSmoke FAIL] Open Modal button did not open Modal."); result = 1; }
    else
    {
        SendRealWin32Click(FindByText(overlays.OverlayLayerRoot, "Confirm"), "Modal:Confirm");
        if (gallery.Modal.Open) { Console.Error.WriteLine("[ClickSmoke FAIL] Confirm inside Modal did not close Modal."); result = 1; }
    }

    SendRealWin32Click(FindByText(gallery.NavMenu.RootNode, "Overview"), "Menu:Overview");
    if (gallery.ActivePage != GalleryPage.Overview) { Console.Error.WriteLine("[ClickSmoke FAIL] Sidebar did not return to Overview."); result = 1; }

    backend.Flush();
    window.RequestClose();
    Console.WriteLine($"[ClickSmoke] {(result == 0 ? "PASS" : "FAIL")} | Rendered={renderedFrames} | Presented={backend.GpuPresentedFrames}");
    return result;
}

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

static WindowChromeStyle ParseChromeStyle(string? style) => style?.Trim().ToLowerInvariant() switch
{
    "win" or "windows" => WindowChromeStyle.Windows,
    "mac" or "macos" or "darwin" => WindowChromeStyle.MacOS,
    "linux" or "gnome" or "wayland" or "x11" => WindowChromeStyle.Linux,
    _ => WindowChromeStyle.Auto
};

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

static void TriggerRequestedOverlay(GalleryApp gallery, string overlayName)
{
    switch (overlayName.Trim().ToLowerInvariant())
    {
        case "modal":
            if (gallery.Modal is not null) gallery.Modal.Open = true;
            break;
        case "drawer":
            if (gallery.Drawer is not null) gallery.Drawer.Open = true;
            break;
        case "datepicker":
            gallery.DatePicker?.OpenPanel();
            break;
        case "datetimepicker":
            gallery.DateTimePicker?.OpenPanel();
            break;
        case "timepicker":
            gallery.TimePicker?.OpenPanel();
            break;
        case "colorpicker":
            gallery.ColorPicker?.OpenPanel();
            break;
        case "select":
            gallery.BackendSelect?.OpenDropdown();
            break;
        case "cascader":
            gallery.Cascader?.OpenDropdown();
            break;
        case "treeselect":
            gallery.TreeSelect?.OpenDropdown();
            break;
        case "dropdown":
            gallery.Dropdown?.SetOpen(true);
            break;
        case "popover":
            if (gallery.Popover is not null) gallery.Popover.Open = true;
            break;
        case "popconfirm":
            gallery.Popconfirm?.SetOpen(true);
            break;
        case "tour":
            if (gallery.Tour is not null) gallery.Tour.Open = true;
            break;
        case "toast":
            gallery.AppContext?.Message.Success("AntMessage toast displayed on top of Gallery!");
            gallery.AppContext?.Notification.Info("AntNotification", "Corner notification rendered cleanly via CSS z-index.");
            break;
    }
}

static void TriggerRequestedInputFocus(GalleryApp gallery, FocusManager focus, string inputName)
{
    switch (inputName.Trim().ToLowerInvariant())
    {
        case "project":
            if (gallery.ProjectInput is { } pi)
            {
                _ = focus.Focus(pi.InputNode, FocusOrigin.PointerInput);
            }
            break;
        case "project-mid":
            if (gallery.ProjectInput is { } piMid)
            {
                _ = focus.Focus(piMid.InputNode, FocusOrigin.PointerInput);
                piMid.EditModel.SetCaret(5);
            }
            break;
        case "project-selected":
            if (gallery.ProjectInput is { } piSel)
            {
                _ = focus.Focus(piSel.InputNode, FocusOrigin.PointerInput);
                piSel.EditModel.SetSelection(0, 5);
            }
            break;
        case "project-empty":
            if (gallery.ProjectInput is { } piEmpty)
            {
                piEmpty.Value = string.Empty;
                _ = focus.Focus(piEmpty.InputNode, FocusOrigin.PointerInput);
            }
            break;
        case "textarea":
            if (gallery.TextArea is { } ta)
            {
                _ = focus.Focus(ta.InputNode, FocusOrigin.PointerInput);
            }
            break;
        case "password":
            if (gallery.PasswordInput is { } pw)
            {
                _ = focus.Focus(pw.InputNode, FocusOrigin.PointerInput);
            }
            break;
        case "search":
            if (gallery.SearchInput is { } si)
            {
                _ = focus.Focus(si.InputNode, FocusOrigin.PointerInput);
            }
            break;
        case "otp":
            if (gallery.OtpInput is { } otp)
            {
                _ = focus.Focus(otp.RootNode, FocusOrigin.PointerInput);
            }
            break;
        case "number":
            if (gallery.InputNumber is { } num)
            {
                _ = focus.Focus(num.InputNode, FocusOrigin.PointerInput);
            }
            break;
        case "autocomplete":
            if (gallery.AutoComplete is { } ac)
            {
                _ = focus.Focus(ac.InputNode, FocusOrigin.PointerInput);
            }
            break;
        case "mentions":
            if (gallery.Mentions is { } m)
            {
                _ = focus.Focus(m.InputNode, FocusOrigin.PointerInput);
            }
            break;
    }
}
