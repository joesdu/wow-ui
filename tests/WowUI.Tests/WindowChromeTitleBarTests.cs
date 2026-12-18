using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Platform.Desktop.Linux;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class WindowChromeTitleBarTests
{
    [Fact]
    public void Win32BorderlessHitTest_DetectsEdgesCornersMaximizeButtonAndClientArea()
    {
        const float w = 1280f;
        const float h = 720f;
        const float border = 5f;
        const float corner = 10f;
        var maxRect = new LayoutRect(1200f, 0f, 40f, 35f);

        // Edges & corners when Normal
        Assert.Equal(13u, Win32NativeWindow.EvaluateBorderlessHitTest(2f, 2f, w, h, false, border, corner, maxRect));     // HTTOPLEFT
        Assert.Equal(14u, Win32NativeWindow.EvaluateBorderlessHitTest(1278f, 2f, w, h, false, border, corner, maxRect));  // HTTOPRIGHT
        Assert.Equal(16u, Win32NativeWindow.EvaluateBorderlessHitTest(2f, 718f, w, h, false, border, corner, maxRect));   // HTBOTTOMLEFT
        Assert.Equal(17u, Win32NativeWindow.EvaluateBorderlessHitTest(1278f, 718f, w, h, false, border, corner, maxRect));// HTBOTTOMRIGHT
        Assert.Equal(12u, Win32NativeWindow.EvaluateBorderlessHitTest(500f, 2f, w, h, false, border, corner, maxRect));   // HTTOP
        Assert.Equal(15u, Win32NativeWindow.EvaluateBorderlessHitTest(500f, 718f, w, h, false, border, corner, maxRect)); // HTBOTTOM
        Assert.Equal(10u, Win32NativeWindow.EvaluateBorderlessHitTest(2f, 300f, w, h, false, border, corner, maxRect));   // HTLEFT
        Assert.Equal(11u, Win32NativeWindow.EvaluateBorderlessHitTest(1278f, 300f, w, h, false, border, corner, maxRect));// HTRIGHT

        // Win11 Snap Layout HTMAXBUTTON hit inside maximize button rect (below 5px top edge)
        Assert.Equal(9u, Win32NativeWindow.EvaluateBorderlessHitTest(1220f, 18f, w, h, false, border, corner, maxRect));

        // Normal client interior (including custom titlebar buttons and close button interior)
        Assert.Equal(1u, Win32NativeWindow.EvaluateBorderlessHitTest(1255f, 18f, w, h, false, border, corner, maxRect));
        Assert.Equal(1u, Win32NativeWindow.EvaluateBorderlessHitTest(640f, 360f, w, h, false, border, corner, maxRect));

        // When Maximized: resize borders are disabled (return HTCLIENT), while HTMAXBUTTON still works
        Assert.Equal(1u, Win32NativeWindow.EvaluateBorderlessHitTest(2f, 2f, w, h, true, border, corner, maxRect));
        Assert.Equal(1u, Win32NativeWindow.EvaluateBorderlessHitTest(1278f, 718f, w, h, true, border, corner, maxRect));
        Assert.Equal(9u, Win32NativeWindow.EvaluateBorderlessHitTest(1220f, 2f, w, h, true, border, corner, maxRect));
    }

    [Fact]
    public void LinuxWaylandAndX11_MapAllResizeEdgesAccurately()
    {
        Assert.Equal(1u, LinuxWaylandWindow.MapWaylandResizeEdge(WindowResizeEdge.Top));
        Assert.Equal(2u, LinuxWaylandWindow.MapWaylandResizeEdge(WindowResizeEdge.Bottom));
        Assert.Equal(4u, LinuxWaylandWindow.MapWaylandResizeEdge(WindowResizeEdge.Left));
        Assert.Equal(8u, LinuxWaylandWindow.MapWaylandResizeEdge(WindowResizeEdge.Right));
        Assert.Equal(5u, LinuxWaylandWindow.MapWaylandResizeEdge(WindowResizeEdge.TopLeft));
        Assert.Equal(9u, LinuxWaylandWindow.MapWaylandResizeEdge(WindowResizeEdge.TopRight));
        Assert.Equal(6u, LinuxWaylandWindow.MapWaylandResizeEdge(WindowResizeEdge.BottomLeft));
        Assert.Equal(10u, LinuxWaylandWindow.MapWaylandResizeEdge(WindowResizeEdge.BottomRight));

        Assert.Equal(0, LinuxX11Window.MapX11MoveResizeDirection(WindowResizeEdge.TopLeft));
        Assert.Equal(1, LinuxX11Window.MapX11MoveResizeDirection(WindowResizeEdge.Top));
        Assert.Equal(2, LinuxX11Window.MapX11MoveResizeDirection(WindowResizeEdge.TopRight));
        Assert.Equal(3, LinuxX11Window.MapX11MoveResizeDirection(WindowResizeEdge.Right));
        Assert.Equal(4, LinuxX11Window.MapX11MoveResizeDirection(WindowResizeEdge.BottomRight));
        Assert.Equal(5, LinuxX11Window.MapX11MoveResizeDirection(WindowResizeEdge.Bottom));
        Assert.Equal(6, LinuxX11Window.MapX11MoveResizeDirection(WindowResizeEdge.BottomLeft));
        Assert.Equal(7, LinuxX11Window.MapX11MoveResizeDirection(WindowResizeEdge.Left));
        Assert.Equal(-1, LinuxX11Window.MapX11MoveResizeDirection(WindowResizeEdge.None));
    }

    [Fact]
    public void AntWindowTitleBar_AdaptsWindowsMacOsLinuxStyles_ExtensibleLeftOfMinimize_AndNativeActions()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        var cache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();

        var root = arena.CreateNode(ElementTag.Root, "ChromeTestRoot");
        ref var rootSpec = ref arena.GetLayoutSpec(root);
        rootSpec.Width = 1200f;
        rootSpec.Height = 600f;
        rootSpec.HasExplicitWidth = true;
        rootSpec.HasExplicitHeight = true;

        var controller = new InMemoryWindowChromeController(TargetPlatformKind.Windows, WindowChromeMode.Borderless);
        var extButtonClicks = 0;
        AntButton? extBtn = null;

        AntWindowTitleBar titleBar;
        using (scheduler.EnterScope())
        {
            AntdFullThemeRegistry.RegisterAllSheets(arena, in theme, cache);
            titleBar = new AntWindowTitleBar
            {
                Title = "VelaShell Style Window",
                Icon = AntIconName.Appstore,
                Height = 32f,
                ChromeStyle = WindowChromeStyle.Auto,
                WindowController = controller,
                ActionsSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                {
                    extBtn = new AntButton
                    {
                        Text = "Quick Action",
                        Size = AntButtonSize.Small,
                        OnClick = () => extButtonClicks++
                    };
                    extBtn.Mount(ctx.Arena, parent, before);
                }
            };
            titleBar.Mount(arena, root);
            titleBar.ApplyTheme(arena, in theme, cache);
            scheduler.FlushFrame();
        }

        void ResolveAndLayout()
        {
            using (scheduler.EnterScope()) { scheduler.FlushFrame(); }
            StyleResolver.ResolveTree(arena, root);
            _ = layout.ComputeLayout(arena, root, 1200f, 600f);
        }

        // 1. Windows mode: actions sit strictly to the left of Minimize, and Min < Max < Close on the right.
        ResolveAndLayout();
        Assert.Equal(WindowChromeStyle.Windows, titleBar.EffectiveChromeStyle);
        Assert.NotNull(extBtn);
        var extBox = arena.GetBoxModel(extBtn!.RootNode).BorderBox;
        var minBox = arena.GetBoxModel(titleBar.MinimizeButtonNode).BorderBox;
        var maxBox = arena.GetBoxModel(titleBar.MaximizeButtonNode).BorderBox;
        var closeBox = arena.GetBoxModel(titleBar.CloseButtonNode).BorderBox;
        Assert.True(extBox.Right <= minBox.X, $"Expected extensible button right ({extBox.Right}) <= Minimize left ({minBox.X}).");
        Assert.True(minBox.X < maxBox.X && maxBox.X < closeBox.X);
        Assert.True(closeBox.Right >= 1195f);

        // Win11 MaximizeButtonRectProvider returns the live Maximize button box & NC hover toggles style class.
        var providedMaxRect = controller.MaximizeButtonRectProvider?.Invoke();
        Assert.True(providedMaxRect.HasValue);
        Assert.Equal(maxBox.X, providedMaxRect!.Value.X, precision: 1);
        controller.SimulateMaximizeNcHover(true);
        ResolveAndLayout();
        Assert.Contains(CssAtomRegistry.Intern("ant-titlebar-caption-nc-hover"), arena.GetClassAtoms(titleBar.MaximizeButtonNode));
        controller.SimulateMaximizeNcHover(false);
        ResolveAndLayout();
        Assert.DoesNotContain(CssAtomRegistry.Intern("ant-titlebar-caption-nc-hover"), arena.GetClassAtoms(titleBar.MaximizeButtonNode));

        // Clicking interactive button inside ActionsSlot fires OnClick and does NOT trigger window drag.
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, extBtn.RootNode) { PointerX = extBox.X + 5f, PointerY = 16f });
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, extBtn.RootNode));
        Assert.Equal(1, extButtonClicks);
        Assert.Equal(0, controller.MoveDragCount);

        // Dragging blank title bar starts native move drag; double-clicking toggles maximize.
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, titleBar.BarNode) { PointerX = 500f, PointerY = 16f });
        Assert.Equal(1, controller.MoveDragCount);
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, titleBar.BarNode) { PointerX = 500f, PointerY = 16f });
        ResolveAndLayout();
        Assert.Equal(WindowVisualState.Maximized, controller.WindowState);
        Assert.True(titleBar.IsWindowMaximized);

        // Caption button clicks: Maximize (restore) -> Minimize -> Close
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, titleBar.MaximizeButtonNode));
        ResolveAndLayout();
        Assert.Equal(WindowVisualState.Normal, controller.WindowState);
        Assert.False(titleBar.IsWindowMaximized);

        arena.DispatchEvent(new RoutedEvent(EventKind.Click, titleBar.MinimizeButtonNode));
        Assert.Equal(WindowVisualState.Minimized, controller.WindowState);

        arena.DispatchEvent(new RoutedEvent(EventKind.Click, titleBar.CloseButtonNode));
        Assert.True(controller.CloseRequested);

        // 2. macOS mode (custom traffic lights): Close < Min < Max on the LEFT, extensible actions on the RIGHT.
        titleBar.SetChromeStyle(WindowChromeStyle.MacOS);
        ResolveAndLayout();
        Assert.Equal(WindowChromeStyle.MacOS, titleBar.EffectiveChromeStyle);
        var macCloseBox = arena.GetBoxModel(titleBar.CloseButtonNode).BorderBox;
        var macMinBox = arena.GetBoxModel(titleBar.MinimizeButtonNode).BorderBox;
        var macMaxBox = arena.GetBoxModel(titleBar.MaximizeButtonNode).BorderBox;
        var macExtBox = arena.GetBoxModel(extBtn.RootNode).BorderBox;
        Assert.True(macCloseBox.X < macMinBox.X && macMinBox.X < macMaxBox.X);
        Assert.True(macMaxBox.Right < 100f, $"macOS traffic lights should sit on the left edge (actual right={macMaxBox.Right}).");
        Assert.True(macExtBox.X > 900f, $"Actions slot should sit on the right side in macOS style (actual x={macExtBox.X}).");
        Assert.Null(controller.MaximizeButtonRectProvider);

        // 3. Linux mode: circular caption buttons on the right, extensible actions still immediately left of Minimize.
        titleBar.SetChromeStyle(WindowChromeStyle.Linux);
        ResolveAndLayout();
        Assert.Equal(WindowChromeStyle.Linux, titleBar.EffectiveChromeStyle);
        var linuxExtBox = arena.GetBoxModel(extBtn.RootNode).BorderBox;
        var linuxMinBox = arena.GetBoxModel(titleBar.MinimizeButtonNode).BorderBox;
        var linuxCloseBox = arena.GetBoxModel(titleBar.CloseButtonNode).BorderBox;
        Assert.True(linuxExtBox.Right <= linuxMinBox.X);
        Assert.True(linuxMinBox.X < linuxCloseBox.X && linuxCloseBox.Right > 1150f);

        titleBar.Unmount(arena);
        titleBar.Dispose();
        extBtn.Dispose();

        // 4. macOS with native AppKit traffic lights: mounts traffic-light-spacer and hides self-drawn caption buttons.
        var macNativeCtrl = new InMemoryWindowChromeController(
            TargetPlatformKind.MacOS,
            WindowChromeMode.Borderless,
            usesNativeTrafficLights: true,
            nativeTitleBarHeight: 28f);
        AntWindowTitleBar macNativeBar;
        using (scheduler.EnterScope())
        {
            macNativeBar = new AntWindowTitleBar
            {
                Title = "Native macOS Chrome",
                WindowController = macNativeCtrl
            };
            macNativeBar.Mount(arena, root);
            macNativeBar.ApplyTheme(arena, in theme, cache);
            scheduler.FlushFrame();
        }
        StyleResolver.ResolveTree(arena, root);
        _ = layout.ComputeLayout(arena, root, 1200f, 600f);
        Assert.Equal(WindowChromeStyle.MacOS, macNativeBar.EffectiveChromeStyle);
        Assert.Equal(28f, arena.GetBoxModel(macNativeBar.BarNode).BorderBox.Height, precision: 1);
        Assert.True(macNativeBar.CloseButtonNode.IsNone);
        Assert.True(macNativeBar.MinimizeButtonNode.IsNone);
        Assert.True(macNativeBar.MaximizeButtonNode.IsNone);
        macNativeBar.Unmount(arena);
        macNativeBar.Dispose();
    }
}
