using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;

namespace WowUI.Demo.Gallery;

/// <summary>
/// Real Win32 + Vulkan GPU interactive verification runner (<c>--overlay-smoke</c>) exercising
/// opening, internal interaction/selection, closing, outside-click dismissal (and non-leakage),
/// Escape dismissal, and second-time reopening across every overlay/popup component in the Gallery.
/// </summary>
internal static class GalleryOverlaySmokeRunner
{
    private const uint WmKeyDown = 0x0100;
    private const uint WmChar = 0x0102;

    public static int Run(
        Win32NativeWindow window,
        ImpellerRenderBackend backend,
        NodeArena arena,
        NodeId root,
        RenderFramePipeline pipeline,
        PortalOverlayManager overlays,
        GalleryApp gallery,
        GalleryInputRouter inputRouter,
        string? screenshotDir)
    {
        var failures = new List<string>();
        var passedChecks = 0;
        var renderedFrames = 0;

        if (!string.IsNullOrWhiteSpace(screenshotDir))
        {
            Directory.CreateDirectory(screenshotDir);
        }

        nint PackClientPoint(float logicalX, float logicalY)
        {
            var px = (int)MathF.Round(logicalX * window.ScaleFactor);
            var py = (int)MathF.Round(logicalY * window.ScaleFactor);
            return (nint)((py << 16) | (px & 0xFFFF));
        }

        void RenderFrames(int count, double deltaMs = 16.0)
        {
            for (var i = 0; i < count; i++)
            {
                window.PollEvents();
                gallery.Tick(deltaMs);
                StyleResolver.ResolveDirtyTree(arena, root);
                pipeline.RequestFrame();
                var m = pipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor, deltaMs);
                if (!m.Skipped)
                {
                    renderedFrames++;
                    gallery.SyncAfterLayout();
                    StyleResolver.ResolveDirtyTree(arena, root);
                }
            }
        }

        void Assert(bool condition, string checkName, string detail = "")
        {
            if (condition)
            {
                passedChecks++;
            }
            else
            {
                var msg = string.IsNullOrEmpty(detail) ? checkName : $"{checkName} ({detail})";
                failures.Add(msg);
                Console.Error.WriteLine($"[OverlaySmoke FAIL] {msg}");
            }
        }

        void SaveShot(string fileName)
        {
            if (string.IsNullOrWhiteSpace(screenshotDir)) return;
            backend.Flush();
            Win32NativeWindow.WaitForVsync();
            var path = Path.Combine(screenshotDir, fileName);
            _ = window.CaptureClientAreaBmp(path);
        }

        void MoveTo(float lx, float ly)
        {
            var lp = PackClientPoint(lx, ly);
            _ = window.SendNativeMessage(Win32InputDecoder.WmMouseMove, 0, lp);
            RenderFrames(2);
        }

        void ClickAt(float lx, float ly, int settleFrames = 3)
        {
            var lp = PackClientPoint(lx, ly);
            _ = window.SendNativeMessage(Win32InputDecoder.WmMouseMove, 0, lp);
            _ = window.SendNativeMessage(Win32InputDecoder.WmLeftButtonDown, 1, lp);
            _ = window.SendNativeMessage(Win32InputDecoder.WmLeftButtonUp, 0, lp);
            RenderFrames(settleFrames);
        }

        void ClickNode(NodeId node, string label, int settleFrames = 3)
        {
            if (node.IsNone || !arena.IsAlive(node))
            {
                Assert(false, $"ClickNode '{label}'", "node is None or dead");
                return;
            }
            var r = OverlayPositioner.ComputeNodeViewportRect(arena, node);
            if (r.Width <= 0f || r.Height <= 0f)
            {
                Assert(false, $"ClickNode '{label}'", $"zero bounds {r.X:F1},{r.Y:F1} {r.Width:F1}x{r.Height:F1}");
                return;
            }
            ClickAt(r.X + r.Width * 0.5f, r.Y + r.Height * 0.5f, settleFrames);
        }

        void DragBetween(float x0, float y0, float x1, float y1)
        {
            var lp0 = PackClientPoint(x0, y0);
            var lpMid = PackClientPoint((x0 + x1) * 0.5f, (y0 + y1) * 0.5f);
            var lp1 = PackClientPoint(x1, y1);
            _ = window.SendNativeMessage(Win32InputDecoder.WmMouseMove, 0, lp0);
            _ = window.SendNativeMessage(Win32InputDecoder.WmLeftButtonDown, 1, lp0);
            _ = window.SendNativeMessage(Win32InputDecoder.WmMouseMove, 1, lpMid);
            _ = window.SendNativeMessage(Win32InputDecoder.WmMouseMove, 1, lp1);
            _ = window.SendNativeMessage(Win32InputDecoder.WmLeftButtonUp, 0, lp1);
            RenderFrames(3);
        }

        void WheelAt(float lx, float ly, float wheelNotches)
        {
            inputRouter.OnMouseWheel(new MouseWheelEvent(lx, ly, 0f, wheelNotches, (short)(wheelNotches * 120f), false));
            RenderFrames(3);
        }

        void ClickSafeOutside()
        {
            // Try blank areas around the viewport that do not intersect any open overlay.
            (float x, float y)[] candidates =
            [
                (1320f, 110f),
                (1320f, 760f),
                (260f, 760f),
                (680f, 760f),
                (100f, 760f)
            ];
            foreach (var (cx, cy) in candidates)
            {
                var insideAny = false;
                for (var i = 0; i < overlays.Entries.Count; i++)
                {
                    var e = overlays.Entries[i];
                    if (!e.IsOpen || !arena.IsAlive(e.ContentNode)) continue;
                    var r = arena.GetBoxModel(e.ContentNode).BorderBox;
                    if (r.Contains(cx, cy)) { insideAny = true; break; }
                }
                if (!insideAny)
                {
                    ClickAt(cx, cy);
                    return;
                }
            }
            ClickAt(1320f, 110f);
        }

        void PressKey(VirtualKey vk)
        {
            _ = window.SendNativeMessage(WmKeyDown, (nuint)vk, 0);
            RenderFrames(3);
        }

        void TypeChars(string text)
        {
            for (var i = 0; i < text.Length; i++)
            {
                _ = window.SendNativeMessage(WmChar, text[i], 0);
            }
            RenderFrames(3);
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

        NodeId FindByDebugName(NodeId scope, string name, int skip = 0)
        {
            var remaining = skip;
            NodeId Walk(NodeId node)
            {
                if (node.IsNone || !arena.IsAlive(node)) return NodeId.None;
                if (string.Equals(arena.GetDebugName(node), name, StringComparison.Ordinal))
                {
                    if (remaining == 0) return node;
                    remaining--;
                }
                var ch = arena.GetTopology(node).FirstChild;
                while (!ch.IsNone)
                {
                    var found = Walk(ch);
                    if (!found.IsNone) return found;
                    ch = arena.GetTopology(ch).NextSibling;
                }
                return NodeId.None;
            }
            return Walk(scope);
        }

        NodeId FindByClass(NodeId scope, string className, int skip = 0)
        {
            var atom = CssAtomRegistry.Intern(className);
            var remaining = skip;
            NodeId Walk(NodeId node)
            {
                if (node.IsNone || !arena.IsAlive(node)) return NodeId.None;
                if (arena.GetClassAtoms(node).Contains(atom))
                {
                    if (remaining == 0) return node;
                    remaining--;
                }
                var ch = arena.GetTopology(node).FirstChild;
                while (!ch.IsNone)
                {
                    var found = Walk(ch);
                    if (!found.IsNone) return found;
                    ch = arena.GetTopology(ch).NextSibling;
                }
                return NodeId.None;
            }
            return Walk(scope);
        }

        NodeId FindLastByText(NodeId scope, string text)
        {
            var last = NodeId.None;
            void Walk(NodeId node)
            {
                if (node.IsNone || !arena.IsAlive(node)) return;
                if (string.Equals(arena.GetText(node), text, StringComparison.Ordinal)) last = node;
                var ch = arena.GetTopology(node).FirstChild;
                while (!ch.IsNone)
                {
                    Walk(ch);
                    ch = arena.GetTopology(ch).NextSibling;
                }
            }
            Walk(scope);
            return last;
        }

        void ClearToasts()
        {
            gallery.MessageHost?.Clear();
            gallery.NotificationHost?.Clear();
            RenderFrames(2);
        }

        // Initial settle
        RenderFrames(4);

        // =====================================================================
        // 0. BORDERLESS WINDOW CHROME & TITLEBAR (Windows / macOS Traffic Lights / Linux CSD + Actions Left of Minimize)
        // =====================================================================
        Console.WriteLine("[OverlaySmoke] --- Testing Borderless Window Chrome & TitleBar ---");
        Assert(window.ChromeMode == WindowChromeMode.Borderless, "Gallery runs in Borderless chrome mode");
        Assert(gallery.TitleBar is not null, "AntWindowTitleBar is mounted");
        var titleBar = gallery.TitleBar!;
        var winMinBox = OverlayPositioner.ComputeNodeViewportRect(arena, titleBar.MinimizeButtonNode);
        var winMaxBox = OverlayPositioner.ComputeNodeViewportRect(arena, titleBar.MaximizeButtonNode);
        var winCloseBox = OverlayPositioner.ComputeNodeViewportRect(arena, titleBar.CloseButtonNode);
        var titleActions = FindByClass(titleBar.BarNode, "ant-titlebar-actions");
        var actionsBox = OverlayPositioner.ComputeNodeViewportRect(arena, titleActions);
        Assert(actionsBox.Right <= winMinBox.X + 1f && winMinBox.X < winMaxBox.X && winMaxBox.X < winCloseBox.X,
            "Windows titlebar places extensible ActionsSlot strictly left of Minimize/Maximize/Close",
            $"actionsRight={actionsBox.Right:F1}, minX={winMinBox.X:F1}, maxX={winMaxBox.X:F1}, closeX={winCloseBox.X:F1}");
        Assert(window.MaximizeButtonRectProvider?.Invoke() is { Width: > 20f, Height: > 20f },
            "Win11 HTMAXBUTTON Snap Layout rect provider is active");

        // Switch live to macOS Traffic Lights via ActionsSlot button!
        ClickNode(FindByText(titleBar.BarNode, "macOS"), "TitleBar:Switch macOS Chrome");
        Assert(titleBar.EffectiveChromeStyle == WindowChromeStyle.MacOS, "TitleBar switched to macOS style");
        var macCloseBox = OverlayPositioner.ComputeNodeViewportRect(arena, titleBar.CloseButtonNode);
        var macMinBox = OverlayPositioner.ComputeNodeViewportRect(arena, titleBar.MinimizeButtonNode);
        var macMaxBox = OverlayPositioner.ComputeNodeViewportRect(arena, titleBar.MaximizeButtonNode);
        Assert(macCloseBox.X < macMinBox.X && macMinBox.X < macMaxBox.X && macMaxBox.Right < 90f,
            "macOS red/yellow/green traffic lights render on the left edge",
            $"closeX={macCloseBox.X:F1}, minX={macMinBox.X:F1}, maxRight={macMaxBox.Right:F1}");

        // Switch live to Linux CSD style via ActionsSlot button!
        ClickNode(FindByText(titleBar.BarNode, "Linux"), "TitleBar:Switch Linux Chrome");
        Assert(titleBar.EffectiveChromeStyle == WindowChromeStyle.Linux, "TitleBar switched to Linux CSD style");
        var linuxCloseBox = OverlayPositioner.ComputeNodeViewportRect(arena, titleBar.CloseButtonNode);
        Assert(linuxCloseBox.Right > 1300f, "Linux circular caption controls render on the right edge");

        // Switch back to Windows style and test real Win32 Maximize -> Restore cycle
        ClickNode(FindByText(titleBar.BarNode, "Win"), "TitleBar:Switch Windows Chrome");
        Assert(titleBar.EffectiveChromeStyle == WindowChromeStyle.Windows, "TitleBar restored to Windows style");
        window.Maximize();
        RenderFrames(3);
        Assert(window.IsMaximized && titleBar.IsWindowMaximized, "Borderless Win32 window maximizes and syncs TitleBar icon");
        window.Restore();
        RenderFrames(3);
        Assert(!window.IsMaximized && !titleBar.IsWindowMaximized, "Borderless Win32 window restores cleanly");

        // =====================================================================
        // 1. FEEDBACK PAGE: Modal, Drawer (Right/Left/Bottom), Popconfirm, Popover, Tooltip, Message, Notification
        // =====================================================================
        ClickNode(FindByText(gallery.NavMenu!.RootNode, "Feedback"), "Nav:Feedback");
        Assert(gallery.ActivePage == GalleryPage.Feedback, "Nav to Feedback");
        Console.WriteLine("[OverlaySmoke] --- Testing Feedback Overlays ---");

        // 1A. AntModal: Open -> Click Inside -> Confirm -> Reopen -> Cancel -> Reopen -> Close(×) -> Reopen -> Click Outside Above -> Reopen -> Escape
        var openModalBtn = FindByText(gallery.ShellNode, "Open Modal");
        ClickNode(openModalBtn, "Open Modal #1");
        Assert(gallery.Modal!.Open && gallery.Modal.ActiveOverlay is { IsOpen: true }, "Modal opens on button click");
        var modalRect = OverlayPositioner.ComputeNodeViewportRect(arena, gallery.Modal.DialogNode);
        Assert(modalRect.Y > 200f && modalRect.Bottom < 680f && modalRect.Width >= 500f,
            "Modal vertically centered inside viewport",
            $"rect=({modalRect.X:F0},{modalRect.Y:F0},{modalRect.Width:F0}x{modalRect.Height:F0})");
        ClickNode(gallery.Modal.BodyNode, "Modal:Body (must stay open)");
        Assert(gallery.Modal.Open, "Modal stays open when clicking inside body");
        ClickNode(gallery.Modal.OkButtonNode, "Modal:Confirm");
        Assert(!gallery.Modal.Open, "Modal closes on Confirm");
        ClearToasts();

        ClickNode(openModalBtn, "Open Modal #2");
        Assert(gallery.Modal.Open, "Modal reopens after Confirm");
        ClickNode(gallery.Modal.CancelButtonNode, "Modal:Cancel");
        Assert(!gallery.Modal.Open, "Modal closes on Cancel");
        ClearToasts();

        ClickNode(openModalBtn, "Open Modal #3");
        Assert(gallery.Modal.Open, "Modal reopens after Cancel");
        ClickNode(gallery.Modal.CloseButtonNode, "Modal:Close ×");
        Assert(!gallery.Modal.Open, "Modal closes on × button");
        ClearToasts();

        ClickNode(openModalBtn, "Open Modal #4");
        Assert(gallery.Modal.Open, "Modal reopens after ×");
        var darkBeforeBackdrop = gallery.ThemeMode;
        ClickAt(modalRect.X + modalRect.Width * 0.5f, 80f); // above modal on dimmed backdrop
        Assert(!gallery.Modal.Open, "Modal closes when clicking backdrop above centered card");
        Assert(gallery.ThemeMode == darkBeforeBackdrop, "Modal backdrop click does not leak to page underneath");
        ClearToasts();

        ClickNode(openModalBtn, "Open Modal #5");
        Assert(gallery.Modal.Open, "Modal reopens after backdrop click");
        PressKey(VirtualKey.Escape);
        Assert(!gallery.Modal.Open, "Modal closes on Escape");
        ClearToasts();

        // 1B. AntDrawer: Right (close ×) -> Left (click outside backdrop) -> Bottom (Escape)
        var drawerRightBtn = FindByText(gallery.ShellNode, "Drawer Right");
        ClickNode(drawerRightBtn, "Drawer Right");
        Assert(gallery.Drawer!.Open && gallery.Drawer.ActiveOverlay is { IsOpen: true }, "Drawer Right opens");
        var drawerPanel = FindByDebugName(overlays.OverlayLayerRoot, "ant-drawer-content");
        var drawerRect = OverlayPositioner.ComputeNodeViewportRect(arena, drawerPanel);
        Assert(drawerRect.Height >= 830f && drawerRect.Right >= 1355f,
            "Drawer Right spans full viewport height on right edge",
            $"rect=({drawerRect.X:F0},{drawerRect.Y:F0},{drawerRect.Width:F0}x{drawerRect.Height:F0})");
        ClickNode(FindByDebugName(overlays.OverlayLayerRoot, "ant-drawer-body"), "Drawer:Body (stay open)");
        Assert(gallery.Drawer.Open, "Drawer stays open when clicking inside body");
        ClickNode(FindByDebugName(overlays.OverlayLayerRoot, "ant-drawer-close"), "Drawer:Close ×");
        Assert(!gallery.Drawer.Open, "Drawer Right closes on × button");
        ClearToasts();

        ClickNode(FindByText(gallery.ShellNode, "Drawer Left"), "Drawer Left");
        Assert(gallery.Drawer.Open, "Drawer Left opens");
        var leftDrawerRect = OverlayPositioner.ComputeNodeViewportRect(arena, FindByDebugName(overlays.OverlayLayerRoot, "ant-drawer-content"));
        Assert(leftDrawerRect.X <= 1f && leftDrawerRect.Height >= 830f,
            "Drawer Left anchored at left edge full height",
            $"rect=({leftDrawerRect.X:F0},{leftDrawerRect.Y:F0},{leftDrawerRect.Width:F0}x{leftDrawerRect.Height:F0})");
        ClickAt(1100f, 420f); // outside on right backdrop
        Assert(!gallery.Drawer.Open, "Drawer Left closes on outside backdrop click");
        ClearToasts();

        ClickNode(FindByText(gallery.ShellNode, "Drawer Bottom"), "Drawer Bottom");
        Assert(gallery.Drawer.Open, "Drawer Bottom opens");
        var bottomDrawerRect = OverlayPositioner.ComputeNodeViewportRect(arena, FindByDebugName(overlays.OverlayLayerRoot, "ant-drawer-content"));
        Assert(bottomDrawerRect.Bottom >= 835f && bottomDrawerRect.Width >= 1355f,
            "Drawer Bottom anchored at bottom edge full width",
            $"rect=({bottomDrawerRect.X:F0},{bottomDrawerRect.Y:F0},{bottomDrawerRect.Width:F0}x{bottomDrawerRect.Height:F0})");
        PressKey(VirtualKey.Escape);
        Assert(!gallery.Drawer.Open, "Drawer Bottom closes on Escape");
        ClearToasts();

        // 1C. AntPopconfirm: Open -> Click inside -> OK -> Reopen -> Cancel -> Reopen -> Click Outside -> Reopen -> Click trigger toggle -> Reopen -> Escape
        var popconfirmBtn = FindByText(gallery.ShellNode, "Popconfirm");
        ClickNode(popconfirmBtn, "Popconfirm #1");
        Assert(gallery.Popconfirm!.IsOpen, "Popconfirm opens on click");
        ClickNode(FindByDebugName(overlays.OverlayLayerRoot, "ant-popconfirm-title"), "Popconfirm:Title (stay open)");
        Assert(gallery.Popconfirm.IsOpen, "Popconfirm stays open when clicking inside content");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "OK"), "Popconfirm:OK");
        Assert(!gallery.Popconfirm.IsOpen, "Popconfirm closes on OK");
        Assert((gallery.MessageHost?.ActiveCount ?? 0) >= 1, "Popconfirm OK fires OnConfirm toast");
        ClearToasts();

        ClickNode(popconfirmBtn, "Popconfirm #2");
        Assert(gallery.Popconfirm.IsOpen, "Popconfirm reopens after OK");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "Cancel"), "Popconfirm:Cancel");
        Assert(!gallery.Popconfirm.IsOpen, "Popconfirm closes on Cancel");
        ClearToasts();

        ClickNode(popconfirmBtn, "Popconfirm #3");
        Assert(gallery.Popconfirm.IsOpen, "Popconfirm reopens after Cancel");
        ClickAt(260f, 760f); // blank page area outside
        Assert(!gallery.Popconfirm.IsOpen, "Popconfirm closes on click outside");
        ClearToasts();

        ClickNode(popconfirmBtn, "Popconfirm #4");
        Assert(gallery.Popconfirm.IsOpen, "Popconfirm reopens after click outside");
        ClickNode(popconfirmBtn, "Popconfirm trigger click while open (must toggle off)");
        Assert(!gallery.Popconfirm.IsOpen, "Popconfirm closes cleanly when clicking trigger again");
        ClearToasts();

        ClickNode(popconfirmBtn, "Popconfirm #5");
        Assert(gallery.Popconfirm.IsOpen, "Popconfirm reopens after trigger toggle");
        PressKey(VirtualKey.Escape);
        Assert(!gallery.Popconfirm.IsOpen, "Popconfirm closes on Escape");
        ClearToasts();

        // 1D. AntPopover: Open -> Click inside -> Click outside -> Reopen -> Click trigger again -> Reopen -> Escape
        var popoverBtn = FindByText(gallery.ShellNode, "Popover");
        ClickNode(popoverBtn, "Popover #1");
        Assert(gallery.Popover!.Open, "Popover opens on click");
        ClickNode(gallery.Popover.TitleNode, "Popover:Title (stay open)");
        Assert(gallery.Popover.Open, "Popover stays open when clicking inside");
        ClickAt(260f, 760f);
        Assert(!gallery.Popover.Open, "Popover closes on click outside");
        ClickNode(popoverBtn, "Popover #2");
        Assert(gallery.Popover.Open, "Popover reopens after click outside");
        ClickNode(popoverBtn, "Popover trigger toggle off");
        Assert(!gallery.Popover.Open, "Popover closes when clicking trigger again");
        ClickNode(popoverBtn, "Popover #3");
        Assert(gallery.Popover.Open, "Popover reopens after trigger toggle");
        PressKey(VirtualKey.Escape);
        Assert(!gallery.Popover.Open, "Popover closes on Escape");

        // 1E. AntTooltip: Hover -> wait delay -> Open -> Click elsewhere does not block -> Move away -> Closes
        var tooltipBtn = FindByText(gallery.ShellNode, "Tooltip");
        var tooltipRect = OverlayPositioner.ComputeNodeViewportRect(arena, tooltipBtn);
        MoveTo(tooltipRect.X + tooltipRect.Width * 0.5f, tooltipRect.Y + tooltipRect.Height * 0.5f);
        Thread.Sleep(140);
        RenderFrames(3);
        Assert(gallery.Tooltip!.Open, "Tooltip opens on real Win32 pointer hover after MouseEnterDelay");
        // Clicking elsewhere while tooltip is open must NOT be swallowed by Tooltip!
        MoveTo(260f, 760f);
        Thread.Sleep(140);
        RenderFrames(3);
        Assert(!gallery.Tooltip.Open, "Tooltip closes after moving pointer away + MouseLeaveDelay");

        // 1F. AntMessage + AntNotification: non-blocking click-through + Notification × close button
        ClickNode(FindByText(gallery.ShellNode, "Success Toast"), "Success Toast");
        Assert((gallery.MessageHost?.ActiveCount ?? 0) >= 1, "AntMessage toast appears");
        ClickNode(FindByText(gallery.ShellNode, "Notify Card"), "Notify Card while Message open");
        Assert((gallery.NotificationHost?.ActiveCount ?? 0) >= 1, "AntNotification opens even while AntMessage is visible (non-blocking)");
        ClickNode(openModalBtn, "Open Modal while Notification visible");
        Assert(gallery.Modal.Open, "Clicking page button works while AntNotification is visible (non-blocking)");
        PressKey(VirtualKey.Escape);
        Assert(!gallery.Modal.Open, "Modal closes while Notification stays visible");
        var notifClose = FindByText(overlays.OverlayLayerRoot, "×");
        ClickNode(notifClose, "Notification:Close ×");
        Assert((gallery.NotificationHost?.ActiveCount ?? 0) == 0, "AntNotification closes when clicking its × button");
        ClearToasts();

        // =====================================================================
        // 2. NAVIGATION PAGE: AntDropdown, AntDropdownButton
        // =====================================================================
        ClickNode(FindByText(gallery.NavMenu.RootNode, "Navigation"), "Nav:Navigation");
        Assert(gallery.ActivePage == GalleryPage.Navigation, "Nav to Navigation");
        Console.WriteLine("[OverlaySmoke] --- Testing Navigation Overlays ---");

        // 2A. AntDropdown
        var dropTrigger = FindByText(gallery.ShellNode, "Click Dropdown ▾");
        ClickNode(dropTrigger, "Dropdown #1");
        Assert(gallery.Dropdown!.IsOpen, "AntDropdown opens on click");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "Export Tokens"), "Dropdown:Export Tokens");
        Assert(!gallery.Dropdown.IsOpen, "AntDropdown closes after selecting menu item");
        Assert((gallery.MessageHost?.ActiveCount ?? 0) >= 1, "AntDropdown menu click fires OnMenuClick");
        ClearToasts();

        ClickNode(dropTrigger, "Dropdown #2");
        Assert(gallery.Dropdown.IsOpen, "AntDropdown reopens after menu selection");
        ClickAt(260f, 760f);
        Assert(!gallery.Dropdown.IsOpen, "AntDropdown closes on click outside");

        ClickNode(dropTrigger, "Dropdown #3");
        Assert(gallery.Dropdown.IsOpen, "AntDropdown reopens after click outside");
        PressKey(VirtualKey.Escape);
        Assert(!gallery.Dropdown.IsOpen, "AntDropdown closes on Escape");

        // 2B. AntDropdownButton
        var publishBtn = FindByText(gallery.ShellNode, "Publish");
        ClickNode(publishBtn, "DropdownButton:Main Publish");
        Assert(!gallery.DropdownButton!.DropdownRef!.IsOpen, "Clicking main Publish button does not open split dropdown");
        Assert((gallery.MessageHost?.ActiveCount ?? 0) >= 1, "Clicking main Publish fires OnClick");
        ClearToasts();

        var splitArrow = gallery.DropdownButton.DropdownRef.TriggerNode;
        ClickNode(splitArrow, "DropdownButton:Split Arrow #1");
        Assert(gallery.DropdownButton.DropdownRef.IsOpen, "AntDropdownButton split arrow opens menu");
        SaveShot("nav-dropdownbutton-open.bmp");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "Profile Settings"), "DropdownButton:Profile Settings");
        Assert(!gallery.DropdownButton.DropdownRef.IsOpen, "AntDropdownButton closes after picking menu item");
        Assert((gallery.MessageHost?.ActiveCount ?? 0) >= 1, "AntDropdownButton menu item fires OnMenuClick");
        ClearToasts();

        ClickNode(splitArrow, "DropdownButton:Split Arrow #2");
        Assert(gallery.DropdownButton.DropdownRef.IsOpen, "AntDropdownButton reopens");
        ClickAt(260f, 760f);
        Assert(!gallery.DropdownButton.DropdownRef.IsOpen, "AntDropdownButton closes on click outside");

        // =====================================================================
        // 3. DATA ENTRY PAGE: DatePicker, RangePicker, TimePicker, TimeRangePicker, ColorPicker, Select, Cascader, TreeSelect, AutoComplete, Mentions
        // =====================================================================
        ClickNode(FindByText(gallery.NavMenu.RootNode, "Data Entry"), "Nav:DataEntry");
        Assert(gallery.ActivePage == GalleryPage.DataEntry, "Nav to Data Entry");
        Console.WriteLine("[OverlaySmoke] --- Testing Data Entry Overlays ---");

        // 3A. AntDatePicker: Open -> Check zero right whitespace & all 4 nav arrows -> Preset -> PrevMonth -> Day -> Today -> Click Outside -> Escape
        ClickNode(gallery.DatePicker!.RootNode, "DatePicker #1");
        Assert(gallery.DatePicker.IsPanelOpen, "AntDatePicker opens on trigger click");
        var dpPopup = FindByDebugName(overlays.OverlayLayerRoot, "ant-date-popup");
        var dpMain = FindByDebugName(overlays.OverlayLayerRoot, "ant-date-panel-main");
        var dpPopupRect = OverlayPositioner.ComputeNodeViewportRect(arena, dpPopup);
        var dpMainRect = OverlayPositioner.ComputeNodeViewportRect(arena, dpMain);
        Assert(MathF.Abs(dpPopupRect.Right - dpMainRect.Right) <= 4f,
            "AntDatePicker has zero right-side whitespace",
            $"popupRight={dpPopupRect.Right:F1}, mainRight={dpMainRect.Right:F1}");
        var nextYearBtn = FindByClass(overlays.OverlayLayerRoot, "ant-calendar-nav-btn", skip: 3);
        var nextYearRect = OverlayPositioner.ComputeNodeViewportRect(arena, nextYearBtn);
        Assert(!nextYearBtn.IsNone && nextYearRect.Right <= dpMainRect.Right + 1f,
            "AntDatePicker shows all 4 navigation buttons inside panel bounds",
            $"nextYearRight={nextYearRect.Right:F1}, mainRight={dpMainRect.Right:F1}");
        SaveShot("datepicker-fixed-light.bmp");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "New Year"), "DatePicker:Preset New Year");
        Assert(gallery.DatePicker.CurrentDate == new DateOnly(2027, 1, 1),
            "AntDatePicker preset selects 2027-01-01",
            $"actual={gallery.DatePicker.CurrentDate}");
        Assert(!gallery.DatePicker.IsPanelOpen, "AntDatePicker closes after clicking preset");
        ClearToasts();

        ClickNode(gallery.DatePicker.RootNode, "DatePicker #2");
        Assert(gallery.DatePicker.IsPanelOpen, "AntDatePicker reopens after preset");
        var prevMonthBtn = FindByClass(overlays.OverlayLayerRoot, "ant-calendar-nav-btn", skip: 1);
        ClickNode(prevMonthBtn, "DatePicker:Prev Month");
        Assert(gallery.DatePicker.IsPanelOpen, "AntDatePicker stays open after clicking Prev Month");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "15"), "DatePicker:Day 15");
        Assert(gallery.DatePicker.CurrentDate == new DateOnly(2026, 12, 15),
            "AntDatePicker selects day 15 of navigated month (2026-12-15)",
            $"actual={gallery.DatePicker.CurrentDate}");
        Assert(!gallery.DatePicker.IsPanelOpen, "AntDatePicker closes after picking day");
        ClearToasts();

        ClickNode(gallery.DatePicker.RootNode, "DatePicker #3");
        Assert(gallery.DatePicker.IsPanelOpen, "AntDatePicker reopens after day pick");
        ClickNode(FindLastByText(overlays.OverlayLayerRoot, "Today"), "DatePicker:Footer Today");
        var expectedToday = gallery.DatePicker.Today;
        Assert(gallery.DatePicker.CurrentDate == expectedToday,
            $"AntDatePicker footer Today selects {expectedToday:yyyy-MM-dd}",
            $"actual={gallery.DatePicker.CurrentDate}");
        Assert(!gallery.DatePicker.IsPanelOpen, "AntDatePicker closes after Today");
        ClearToasts();

        ClickNode(gallery.DatePicker.RootNode, "DatePicker #4");
        Assert(gallery.DatePicker.IsPanelOpen, "AntDatePicker reopens #4");
        ClickSafeOutside();
        Assert(!gallery.DatePicker.IsPanelOpen, "AntDatePicker closes on click outside");

        ClickNode(gallery.DatePicker.RootNode, "DatePicker #5");
        Assert(gallery.DatePicker.IsPanelOpen, "AntDatePicker reopens #5");
        PressKey(VirtualKey.Escape);
        Assert(!gallery.DatePicker.IsPanelOpen, "AntDatePicker closes on Escape");

        // 3A-2. AntDatePicker (ShowTime = true): Open -> Verify date+time panel zero whitespace -> Click day (stays open!) -> Click hour & minute -> Wheel scroll -> OK -> Now -> Click Outside -> Escape
        ClickNode(gallery.DateTimePicker!.RootNode, "DateTimePicker #1");
        Assert(gallery.DateTimePicker.IsPanelOpen, "AntDatePicker(ShowTime) opens on trigger click");
        var dtPopup = FindByDebugName(overlays.OverlayLayerRoot, "ant-date-popup");
        var dtTimePanel = FindByDebugName(overlays.OverlayLayerRoot, "ant-date-time-panel");
        var dtPopupRect = OverlayPositioner.ComputeNodeViewportRect(arena, dtPopup);
        var dtTimeRect = OverlayPositioner.ComputeNodeViewportRect(arena, dtTimePanel);
        Assert(!dtTimePanel.IsNone && MathF.Abs(dtPopupRect.Right - dtTimeRect.Right) <= 4f,
            "AntDatePicker(ShowTime) right time panel aligns flush with popup edge",
            $"popupRight={dtPopupRect.Right:F1}, timeRight={dtTimeRect.Right:F1}");
        SaveShot("datetimepicker-showtime-light.bmp");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "18"), "DateTimePicker:Day 18");
        Assert(gallery.DateTimePicker.IsPanelOpen, "AntDatePicker(ShowTime) stays open after picking day");
        Assert(gallery.DateTimePicker.CurrentDate == new DateOnly(2026, 12, 18),
            "AntDatePicker(ShowTime) updates date to 2026-12-18",
            $"actual={gallery.DateTimePicker.CurrentDate}");
        var dtHourCol = FindByDebugName(overlays.OverlayLayerRoot, "ant-date-time-col", skip: 0);
        var dtMinCol = FindByDebugName(overlays.OverlayLayerRoot, "ant-date-time-col", skip: 1);
        var dtHour16 = FindByText(dtHourCol, "16");
        ClickNode(dtHour16, "DateTimePicker:Hour 16");
        Assert(gallery.DateTimePicker.SelectedTime.Hour == 16,
            "AntDatePicker(ShowTime) selects hour 16",
            $"actual={gallery.DateTimePicker.SelectedTime}");
        Assert(arena.GetClassAtoms(arena.GetTopology(dtHour16).Parent).Contains(CssAtomRegistry.Intern("ant-date-time-cell-selected")),
            "AntDatePicker(ShowTime) highlights clicked hour cell");
        var dtMinRect = OverlayPositioner.ComputeNodeViewportRect(arena, dtMinCol);
        var dtMinBefore = LayoutStyleTable.GetScrollState(arena, dtMinCol).ScrollOffsetY;
        WheelAt(dtMinRect.X + dtMinRect.Width * 0.5f, dtMinRect.Y + dtMinRect.Height * 0.5f, -2f);
        Assert(LayoutStyleTable.GetScrollState(arena, dtMinCol).ScrollOffsetY > dtMinBefore,
            "AntDatePicker(ShowTime) minute column scrolls on mouse wheel");
        var dtHeader = FindByDebugName(overlays.OverlayLayerRoot, "ant-date-time-header");
        Assert(arena.GetText(dtHeader)?.StartsWith("16:", StringComparison.Ordinal) == true,
            "AntDatePicker(ShowTime) updates time header live",
            $"actual={arena.GetText(dtHeader)}");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "OK"), "DateTimePicker:OK");
        Assert(!gallery.DateTimePicker.IsPanelOpen, "AntDatePicker(ShowTime) closes on OK");
        Assert(gallery.DateTimePicker.FormattedDate == "2026-12-18 16:30:00",
            "AntDatePicker(ShowTime) formats yyyy-MM-dd HH:mm:ss",
            $"actual={gallery.DateTimePicker.FormattedDate}");
        ClearToasts();

        ClickNode(gallery.DateTimePicker.RootNode, "DateTimePicker #2");
        Assert(gallery.DateTimePicker.IsPanelOpen, "AntDatePicker(ShowTime) reopens #2");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "Now"), "DateTimePicker:Now");
        Assert(!gallery.DateTimePicker.IsPanelOpen, "AntDatePicker(ShowTime) closes on Now");
        ClearToasts();

        ClickNode(gallery.DateTimePicker.RootNode, "DateTimePicker #3");
        Assert(gallery.DateTimePicker.IsPanelOpen, "AntDatePicker(ShowTime) reopens #3");
        ClickSafeOutside();
        Assert(!gallery.DateTimePicker.IsPanelOpen, "AntDatePicker(ShowTime) closes on click outside");

        ClickNode(gallery.DateTimePicker.RootNode, "DateTimePicker #4");
        Assert(gallery.DateTimePicker.IsPanelOpen, "AntDatePicker(ShowTime) reopens #4");
        PressKey(VirtualKey.Escape);
        Assert(!gallery.DateTimePicker.IsPanelOpen, "AntDatePicker(ShowTime) closes on Escape");

        // 3B. AntRangePicker: Start date -> pick 10 -> End date -> pick 20 -> Reopen -> Click Outside
        var rangeStart = FindByText(gallery.RangePicker!.RootNode, "Start date");
        ClickNode(rangeStart, "RangePicker:Start #1");
        Assert(overlays.Count >= 1, "AntRangePicker start date opens popup");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "10"), "RangePicker:Day 10");
        Assert(gallery.RangePicker.CurrentRange.Start == new DateOnly(2026, 12, 10),
            "AntRangePicker sets Start=2026-12-10",
            $"actual={gallery.RangePicker.CurrentRange.Start}");
        Assert(overlays.Count == 0 || gallery.MessageHost?.ActiveCount > 0, "AntRangePicker start popup closes after selection");
        ClearToasts();

        var rangeEnd = FindByText(gallery.RangePicker.RootNode, "End date");
        ClickNode(rangeEnd, "RangePicker:End #1");
        Assert(overlays.Count == 1, "AntRangePicker end date opens popup");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "20"), "RangePicker:Day 20");
        Assert(gallery.RangePicker.CurrentRange.End == new DateOnly(2026, 12, 20),
            "AntRangePicker sets End=2026-12-20",
            $"actual={gallery.RangePicker.CurrentRange.End}");
        ClearToasts();

        ClickNode(FindByText(gallery.RangePicker.RootNode, "2026-12-10"), "RangePicker:Reopen Start");
        Assert(overlays.Count == 1, "AntRangePicker reopens");
        ClickSafeOutside();
        Assert(overlays.Count == 0, "AntRangePicker closes on click outside");

        // 3C. AntTimePicker: Open -> Click visible hour cell -> Check selected class updated -> OK -> Reopen -> Now -> Reopen -> Click Outside -> Reopen -> Escape
        ClickNode(gallery.TimePicker!.RootNode, "TimePicker #1");
        Assert(gallery.TimePicker.IsPanelOpen, "AntTimePicker opens on trigger click");
        SaveShot("timepicker-fixed-light.bmp");
        var timeCol0 = FindByDebugName(overlays.OverlayLayerRoot, "ant-time-col", skip: 0);
        // Find hour cell "15" inside first column (visible around initial hour 14)
        var hour15 = FindByText(timeCol0, "15");
        ClickNode(hour15, "TimePicker:Hour 15");
        Assert(gallery.TimePicker.CurrentTime?.Hour == 15,
            "AntTimePicker selects hour 15",
            $"actual={gallery.TimePicker.CurrentTime}");
        Assert(gallery.TimePicker.IsPanelOpen, "AntTimePicker stays open after clicking hour cell");
        var hour15Btn = arena.GetTopology(hour15).Parent;
        Assert(arena.GetClassAtoms(hour15Btn).Contains(CssAtomRegistry.Intern("ant-time-cell-selected")),
            "AntTimePicker updates selected highlight class on clicked cell");
        // Test mouse wheel scrolling inside minute column
        var timeCol1 = FindByDebugName(overlays.OverlayLayerRoot, "ant-time-col", skip: 1);
        var minColRect = OverlayPositioner.ComputeNodeViewportRect(arena, timeCol1);
        var scrollBefore = LayoutStyleTable.GetScrollState(arena, timeCol1).ScrollOffsetY;
        WheelAt(minColRect.X + minColRect.Width * 0.5f, minColRect.Y + minColRect.Height * 0.5f, -2f);
        var scrollAfter = LayoutStyleTable.GetScrollState(arena, timeCol1).ScrollOffsetY;
        Assert(scrollAfter > scrollBefore,
            "AntTimePicker minute column scrolls on mouse wheel",
            $"before={scrollBefore:F1}, after={scrollAfter:F1}");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "OK"), "TimePicker:OK");
        Assert(!gallery.TimePicker.IsPanelOpen, "AntTimePicker closes on OK");
        ClearToasts();

        ClickNode(gallery.TimePicker.RootNode, "TimePicker #2");
        Assert(gallery.TimePicker.IsPanelOpen, "AntTimePicker reopens after OK");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "Now"), "TimePicker:Now");
        Assert(!gallery.TimePicker.IsPanelOpen, "AntTimePicker closes on Now");
        ClearToasts();

        ClickNode(gallery.TimePicker.RootNode, "TimePicker #3");
        Assert(gallery.TimePicker.IsPanelOpen, "AntTimePicker reopens #3");
        ClickSafeOutside();
        Assert(!gallery.TimePicker.IsPanelOpen, "AntTimePicker closes on click outside");

        ClickNode(gallery.TimePicker.RootNode, "TimePicker #4");
        Assert(gallery.TimePicker.IsPanelOpen, "AntTimePicker reopens #4");
        PressKey(VirtualKey.Escape);
        Assert(!gallery.TimePicker.IsPanelOpen, "AntTimePicker closes on Escape");

        // 3D. AntTimeRangePicker
        var trStart = FindByText(gallery.TimeRangePicker!.RootNode, "Start time");
        ClickNode(trStart, "TimeRangePicker:Start #1");
        Assert(overlays.Count == 1, "AntTimeRangePicker start opens popup");
        var trCol0 = FindByDebugName(overlays.OverlayLayerRoot, "ant-time-col", skip: 0);
        ClickNode(FindByText(trCol0, "02"), "TimeRangePicker:Hour 02");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "OK"), "TimeRangePicker:OK");
        Assert(gallery.TimeRangePicker.CurrentRange.Start?.Hour == 2,
            "AntTimeRangePicker selects Start hour 02",
            $"actual={gallery.TimeRangePicker.CurrentRange.Start}");
        ClearToasts();

        var trEnd = FindByText(gallery.TimeRangePicker.RootNode, "End time");
        ClickNode(trEnd, "TimeRangePicker:End #1");
        Assert(overlays.Count == 1, "AntTimeRangePicker end opens popup");
        ClickSafeOutside();
        Assert(overlays.Count == 0, "AntTimeRangePicker closes on click outside");

        // 3E. AntColorPicker: Open -> Click preset swatch -> Drag hue -> Click Clear -> Click Outside -> Reopen -> Escape
        ClickNode(gallery.ColorPicker!.RootNode, "ColorPicker #1");
        Assert(gallery.ColorPicker.IsPanelOpen, "AntColorPicker opens on trigger click");
        var greenSwatch = FindByDebugName(overlays.OverlayLayerRoot, "ant-color-picker-preset-dot", skip: 1);
        ClickNode(greenSwatch, "ColorPicker:Green Preset (#52C41A)");
        Assert(gallery.ColorPicker.CurrentColor == ColorRgba.FromHex("#52C41A"),
            "AntColorPicker preset click updates CurrentColor to #52C41A",
            $"actual={gallery.ColorPicker.FormattedColor}");
        Assert(gallery.ColorPicker.IsPanelOpen, "AntColorPicker stays open after preset click");
        var readoutNode = FindByDebugName(overlays.OverlayLayerRoot, "ant-color-picker-value-readout");
        Assert(string.Equals(arena.GetText(readoutNode), "#52C41A", StringComparison.OrdinalIgnoreCase),
            "AntColorPicker readout updates to #52C41A",
            $"actual={arena.GetText(readoutNode)}");
        // Test dragging the hue slider inside ColorPicker popup
        var hueSliderNode = FindByClass(overlays.OverlayLayerRoot, "ant-slider", skip: 0);
        Assert(!hueSliderNode.IsNone, "AntColorPicker hue slider node found");
        if (!hueSliderNode.IsNone)
        {
            var hr = OverlayPositioner.ComputeNodeViewportRect(arena, hueSliderNode);
            var colorBeforeDrag = gallery.ColorPicker.CurrentColor;
            DragBetween(hr.X + 20f, hr.Y + hr.Height * 0.5f, hr.X + hr.Width * 0.78f, hr.Y + hr.Height * 0.5f);
            Assert(gallery.ColorPicker.CurrentColor != colorBeforeDrag,
                "AntColorPicker hue slider drag changes CurrentColor",
                $"before={colorBeforeDrag.ToHex()}, after={gallery.ColorPicker.CurrentColor.ToHex()}");
        }
        SaveShot("dataentry-colorpicker-green.bmp");
        ClearToasts();

        ClickNode(FindByText(overlays.OverlayLayerRoot, "Clear"), "ColorPicker:Clear");
        Assert(gallery.ColorPicker.CurrentColor.A == 0, "AntColorPicker Clear sets transparent alpha=0");
        ClearToasts();

        ClickSafeOutside();
        Assert(!gallery.ColorPicker.IsPanelOpen, "AntColorPicker closes on click outside");

        ClickNode(gallery.ColorPicker.RootNode, "ColorPicker #2");
        Assert(gallery.ColorPicker.IsPanelOpen, "AntColorPicker reopens after click outside");
        PressKey(VirtualKey.Escape);
        Assert(!gallery.ColorPicker.IsPanelOpen, "AntColorPicker closes on Escape");

        // 3F. AntSelect: Open -> Pick option -> Reopen -> Search filter + pick -> Reopen -> Click Outside -> Reopen -> Escape
        ClickNode(gallery.BackendSelect!.RootNode, "Select #1");
        Assert(gallery.BackendSelect.IsOpen, "AntSelect opens on click");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "Metal Impeller"), "Select:Metal Impeller");
        Assert(string.Equals(gallery.BackendSelect.Value, "metal", StringComparison.Ordinal),
            "AntSelect selects 'metal'",
            $"actual={gallery.BackendSelect.Value}");
        Assert(!gallery.BackendSelect.IsOpen, "AntSelect closes after selecting option");

        ClickNode(gallery.BackendSelect.RootNode, "Select #2 (Search)");
        Assert(gallery.BackendSelect.IsOpen, "AntSelect reopens for search");
        TypeChars("skw");
        Assert(gallery.BackendSelect.FilteredOptions.Count == 1,
            "AntSelect live search filters to 1 option",
            $"count={gallery.BackendSelect.FilteredOptions.Count}");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "Skwasm WASM"), "Select:Skwasm WASM");
        Assert(string.Equals(gallery.BackendSelect.Value, "skwasm", StringComparison.Ordinal),
            "AntSelect selects filtered 'skwasm'",
            $"actual={gallery.BackendSelect.Value}");
        Assert(!gallery.BackendSelect.IsOpen, "AntSelect closes after filtered pick");

        ClickNode(gallery.BackendSelect.RootNode, "Select #3");
        Assert(gallery.BackendSelect.IsOpen, "AntSelect reopens #3");
        ClickSafeOutside();
        Assert(!gallery.BackendSelect.IsOpen, "AntSelect closes on click outside");

        ClickNode(gallery.BackendSelect.RootNode, "Select #4");
        Assert(gallery.BackendSelect.IsOpen, "AntSelect reopens #4");
        PressKey(VirtualKey.Escape);
        Assert(!gallery.BackendSelect.IsOpen, "AntSelect closes on Escape");

        // 3G. AntCascader: Open -> Click Europe -> Click Germany -> Click Berlin -> Verify & closes -> Reopen -> Click Outside -> Reopen -> Escape
        ClickNode(gallery.Cascader!.RootNode, "Cascader #1");
        Assert(gallery.Cascader.IsDropdownOpen, "AntCascader opens on click");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "Europe"), "Cascader:Europe");
        Assert(gallery.Cascader.IsDropdownOpen, "AntCascader stays open after expanding Europe");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "Germany"), "Cascader:Germany");
        Assert(gallery.Cascader.IsDropdownOpen, "AntCascader stays open after expanding Germany");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "Berlin"), "Cascader:Berlin");
        Assert(string.Join("/", gallery.Cascader.SelectedPath) == "eu/de/berlin",
            "AntCascader commits eu/de/berlin",
            $"actual={string.Join("/", gallery.Cascader.SelectedPath)}");
        Assert(!gallery.Cascader.IsDropdownOpen, "AntCascader closes after selecting leaf");
        ClearToasts();

        ClickNode(gallery.Cascader.RootNode, "Cascader #2");
        Assert(gallery.Cascader.IsDropdownOpen, "AntCascader reopens");
        ClickSafeOutside();
        Assert(!gallery.Cascader.IsDropdownOpen, "AntCascader closes on click outside");

        ClickNode(gallery.Cascader.RootNode, "Cascader #3");
        Assert(gallery.Cascader.IsDropdownOpen, "AntCascader reopens #3");
        PressKey(VirtualKey.Escape);
        Assert(!gallery.Cascader.IsDropdownOpen, "AntCascader closes on Escape");

        // 3H. AntTreeSelect: Open -> Click label AND checkbox -> Stays open (TreeCheckable) -> Click Outside -> Reopen -> Escape
        ClickNode(gallery.TreeSelect!.RootNode, "TreeSelect #1");
        Assert(gallery.TreeSelect.IsDropdownOpen, "AntTreeSelect opens on click");
        // (1) Clicking the node title label itself toggles check state in TreeCheckable mode
        var signalsTitle = FindByText(overlays.OverlayLayerRoot, "Reactive Signals");
        ClickNode(signalsTitle, "TreeSelect:Click Label 'Reactive Signals'");
        Assert(gallery.TreeSelect.IsDropdownOpen, "AntTreeSelect (TreeCheckable) stays open after clicking label");
        Assert(gallery.TreeSelect.SelectedKeys.Contains("signals"),
            "AntTreeSelect adds 'signals' when clicking node label",
            $"keys=[{string.Join(",", gallery.TreeSelect.SelectedKeys)}]");
        // (2) Clicking the 16x16 checkbox directly also toggles check state
        var vectorsTitle = FindByText(overlays.OverlayLayerRoot, "86 Vector Icons");
        var vectorsBtn = !vectorsTitle.IsNone && arena.IsAlive(vectorsTitle) ? arena.GetTopology(vectorsTitle).Parent : NodeId.None;
        var vectorsRow = !vectorsBtn.IsNone && arena.IsAlive(vectorsBtn) ? arena.GetTopology(vectorsBtn).Parent : NodeId.None;
        var vectorsCheckbox = !vectorsRow.IsNone ? FindByClass(vectorsRow, "ant-tree-checkbox") : NodeId.None;
        ClickNode(vectorsCheckbox, "TreeSelect:Click Checkbox '86 Vector Icons'");
        Assert(gallery.TreeSelect.SelectedKeys.Contains("vectors"),
            "AntTreeSelect adds 'vectors' when clicking checkbox directly",
            $"keys=[{string.Join(",", gallery.TreeSelect.SelectedKeys)}]");
        ClickSafeOutside();
        Assert(!gallery.TreeSelect.IsDropdownOpen, "AntTreeSelect closes on click outside");

        ClickNode(gallery.TreeSelect.RootNode, "TreeSelect #2");
        Assert(gallery.TreeSelect.IsDropdownOpen, "AntTreeSelect reopens");
        PressKey(VirtualKey.Escape);
        Assert(!gallery.TreeSelect.IsDropdownOpen, "AntTreeSelect closes on Escape");

        // 3I. AntAutoComplete: Click input -> Opens -> Type "gpu" -> Click "gpu@wowui.dev" -> MUST CLOSE (watch for focus-restore reopen bug!) -> Click input again -> Click Outside -> Click input again -> Escape
        var autoInput = FindByClass(gallery.AutoComplete!.RootNode, "ant-autocomplete-input");
        ClickNode(autoInput, "AutoComplete:Focus Input #1");
        Assert(gallery.AutoComplete.IsDropdownOpen, "AntAutoComplete opens dropdown on input click/focus");
        TypeChars("gpu");
        Assert(gallery.AutoComplete.FilteredOptions.Count == 1, "AntAutoComplete filters to 'gpu@wowui.dev'");
        SaveShot("dataentry-autocomplete-open.bmp");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "gpu@wowui.dev"), "AutoComplete:Pick gpu@wowui.dev");
        Assert(string.Equals(gallery.AutoComplete.TextValue, "gpu@wowui.dev", StringComparison.Ordinal),
            "AntAutoComplete sets TextValue to gpu@wowui.dev",
            $"actual={gallery.AutoComplete.TextValue}");
        Assert(!gallery.AutoComplete.IsDropdownOpen, "AntAutoComplete stays CLOSED after selecting option (no focus-restore reopen!)");
        ClearToasts();

        // Click input again (even if already focused!) should reopen dropdown
        ClickNode(autoInput, "AutoComplete:Click Input #2");
        Assert(gallery.AutoComplete.IsDropdownOpen, "AntAutoComplete reopens when clicking input again");
        ClickSafeOutside();
        Assert(!gallery.AutoComplete.IsDropdownOpen, "AntAutoComplete closes on click outside");

        ClickNode(autoInput, "AutoComplete:Click Input #3");
        Assert(gallery.AutoComplete.IsDropdownOpen, "AntAutoComplete reopens #3");
        PressKey(VirtualKey.Escape);
        Assert(!gallery.AutoComplete.IsDropdownOpen, "AntAutoComplete closes on Escape");

        // 3J. AntMentions: Click input -> Type "Hi @" -> Opens -> Pick "Impeller GPU" -> Closes -> Type "#" -> Click Outside -> Type " @" -> Escape
        var mentionsInput = FindByClass(gallery.Mentions!.RootNode, "ant-mentions-input");
        ClickNode(mentionsInput, "Mentions:Focus Input");
        TypeChars("Hi @");
        Assert(gallery.Mentions.IsPopupOpen, "AntMentions opens popup on typing '@'");
        SaveShot("dataentry-mentions-open.bmp");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "Impeller GPU"), "Mentions:Pick Impeller GPU");
        Assert(string.Equals(gallery.Mentions.TextValue, "Hi @impeller ", StringComparison.Ordinal),
            "AntMentions inserts '@impeller '",
            $"actual='{gallery.Mentions.TextValue}'");
        Assert(!gallery.Mentions.IsPopupOpen, "AntMentions closes popup after picking mention");
        ClearToasts();

        ClickNode(mentionsInput, "Mentions:Focus Input #2");
        TypeChars("#");
        Assert(gallery.Mentions.IsPopupOpen, "AntMentions opens popup on typing '#'");
        ClickSafeOutside();
        Assert(!gallery.Mentions.IsPopupOpen, "AntMentions closes on click outside");

        ClickNode(mentionsInput, "Mentions:Focus Input #3");
        TypeChars(" @");
        Assert(gallery.Mentions.IsPopupOpen, "AntMentions opens popup on typing ' @'");
        PressKey(VirtualKey.Escape);
        Assert(!gallery.Mentions.IsPopupOpen, "AntMentions closes on Escape");

        // =====================================================================
        // 4. DATA DISPLAY PAGE: AntTour, AntImage Preview Lightbox
        // =====================================================================
        ClickNode(FindByText(gallery.NavMenu.RootNode, "Data Display"), "Nav:DataDisplay");
        Assert(gallery.ActivePage == GalleryPage.DataDisplay, "Nav to Data Display");
        Console.WriteLine("[OverlaySmoke] --- Testing Data Display Overlays ---");

        // 4A. AntTour: Open -> Next -> Previous -> Click mask (stays open) -> Next -> Next -> Finish -> Reopen (starts at step 0!) -> Close × -> Reopen -> Escape
        var tourBtn = FindByText(gallery.ShellNode, "Launch Tour");
        ClickNode(tourBtn, "Tour:Launch #1");
        Assert(gallery.Tour!.Open && gallery.Tour.IsActive, "AntTour opens on Launch Tour click");
        Assert(gallery.Tour.ActiveCurrent == 0, "AntTour starts at step 0");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "Next"), "Tour:Next (0->1)");
        Assert(gallery.Tour.ActiveCurrent == 1, "AntTour advances to step 1", $"cur={gallery.Tour.ActiveCurrent}");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "Previous"), "Tour:Previous (1->0)");
        Assert(gallery.Tour.ActiveCurrent == 0, "AntTour returns to step 0", $"cur={gallery.Tour.ActiveCurrent}");
        ClickAt(1250f, 750f); // outside card on mask
        Assert(gallery.Tour.Open && gallery.Tour.IsActive, "AntTour stays open when clicking spotlight mask");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "Next"), "Tour:Next (0->1) again");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "Next"), "Tour:Next (1->2)");
        Assert(gallery.Tour.ActiveCurrent == 2, "AntTour reaches last step 2", $"cur={gallery.Tour.ActiveCurrent}");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "Finish"), "Tour:Finish");
        Assert(!gallery.Tour.Open && !gallery.Tour.IsActive, "AntTour closes on Finish");
        Assert((gallery.MessageHost?.ActiveCount ?? 0) >= 1, "AntTour Finish fires OnFinish toast");
        ClearToasts();

        ClickNode(tourBtn, "Tour:Launch #2");
        Assert(gallery.Tour.Open && gallery.Tour.ActiveCurrent == 0,
            "AntTour reopens at step 0 after finishing",
            $"open={gallery.Tour.Open}, cur={gallery.Tour.ActiveCurrent}");
        ClickNode(FindByText(overlays.OverlayLayerRoot, "×"), "Tour:Close ×");
        Assert(!gallery.Tour.Open && !gallery.Tour.IsActive, "AntTour closes on × button");

        ClickNode(tourBtn, "Tour:Launch #3");
        Assert(gallery.Tour.Open, "AntTour reopens #3");
        PressKey(VirtualKey.Escape);
        Assert(!gallery.Tour.Open && !gallery.Tour.IsActive, "AntTour closes on Escape");

        // 4B. AntImage Preview Lightbox: Scroll down to Row 3 -> Click Image -> ZoomIn -> RotateRight -> Close × -> Reopen -> Click Outside -> Reopen -> Escape
        gallery.ContentScrollView?.ScrollTo(0f, 600f, animated: false);
        RenderFrames(3);
        ClickNode(gallery.PreviewImage!.RootNode, "AntImage:Open Preview #1");
        Assert(gallery.PreviewImage.IsPreviewOpen, "AntImage opens preview lightbox on click");
        SaveShot("datadisplay-image-preview.bmp");
        var previewWrap = FindByDebugName(overlays.OverlayLayerRoot, "ant-image-preview-wrap");
        var previewRect = OverlayPositioner.ComputeNodeViewportRect(arena, previewWrap);
        Assert(previewRect.Height >= 400f && previewRect.Width >= 680f,
            "AntImage preview lightbox fills modal dimensions cleanly",
            $"rect=({previewRect.X:F0},{previewRect.Y:F0},{previewRect.Width:F0}x{previewRect.Height:F0})");
        ClickNode(FindByDebugName(overlays.OverlayLayerRoot, "ant-image-preview-btn", skip: 3), "AntImage:ZoomIn");
        Assert(gallery.PreviewImage.PreviewScale > 1.0f && gallery.PreviewImage.IsPreviewOpen,
            "AntImage ZoomIn increments PreviewScale and stays open",
            $"scale={gallery.PreviewImage.PreviewScale}");
        ClickNode(FindByDebugName(overlays.OverlayLayerRoot, "ant-image-preview-btn", skip: 1), "AntImage:RotateRight");
        Assert(gallery.PreviewImage.PreviewRotateDeg == 90f && gallery.PreviewImage.IsPreviewOpen,
            "AntImage RotateRight sets 90 deg and stays open",
            $"deg={gallery.PreviewImage.PreviewRotateDeg}");
        ClickNode(FindByDebugName(overlays.OverlayLayerRoot, "ant-image-preview-btn", skip: 5), "AntImage:Close ×");
        Assert(!gallery.PreviewImage.IsPreviewOpen, "AntImage preview closes on × toolbar button");

        ClickNode(gallery.PreviewImage.RootNode, "AntImage:Open Preview #2");
        Assert(gallery.PreviewImage.IsPreviewOpen, "AntImage preview reopens");
        ClickAt(60f, 60f); // outside 720x480 centered preview on dimmed backdrop
        Assert(!gallery.PreviewImage.IsPreviewOpen, "AntImage preview closes on outside backdrop click");

        ClickNode(gallery.PreviewImage.RootNode, "AntImage:Open Preview #3");
        Assert(gallery.PreviewImage.IsPreviewOpen, "AntImage preview reopens #3");
        PressKey(VirtualKey.Escape);
        Assert(!gallery.PreviewImage.IsPreviewOpen, "AntImage preview closes on Escape");

        // 4C. AntImagePreviewGroup: Click thumbnail #2 -> Next -> Prev -> Click Outside
        var img2Thumb = FindByText(gallery.PreviewImageGroup!.RootNode, "Image 2");
        ClickNode(img2Thumb, "AntImagePreviewGroup:Open Image 2");
        Assert(gallery.PreviewImageGroup.IsPreviewOpen && gallery.PreviewImageGroup.CurrentIndex == 1,
            "AntImagePreviewGroup opens lightbox at index 1",
            $"open={gallery.PreviewImageGroup.IsPreviewOpen}, idx={gallery.PreviewImageGroup.CurrentIndex}");
        ClickNode(FindByDebugName(overlays.OverlayLayerRoot, "ant-image-group-next"), "AntImagePreviewGroup:Next");
        Assert(gallery.PreviewImageGroup.CurrentIndex == 2,
            "AntImagePreviewGroup Next advances to index 2",
            $"idx={gallery.PreviewImageGroup.CurrentIndex}");
        ClickNode(FindByDebugName(overlays.OverlayLayerRoot, "ant-image-group-prev"), "AntImagePreviewGroup:Prev");
        Assert(gallery.PreviewImageGroup.CurrentIndex == 1,
            "AntImagePreviewGroup Prev returns to index 1",
            $"idx={gallery.PreviewImageGroup.CurrentIndex}");
        ClickAt(60f, 60f);
        Assert(!gallery.PreviewImageGroup.IsPreviewOpen, "AntImagePreviewGroup closes on outside backdrop click");

        // 4D. FloatButtonGroup + Dark Mode ColorPicker readout screenshot
        ClickNode(gallery.DarkThemeButton!.RootNode, "Theme:Switch Dark");
        Assert(gallery.ThemeMode == GalleryThemeMode.Dark, "Dark theme switched cleanly");
        ClickNode(FindByText(gallery.NavMenu.RootNode, "Data Entry"), "Nav:DataEntry (Dark)");
        ClickNode(gallery.ColorPicker!.RootNode, "ColorPicker (Dark)");
        Assert(gallery.ColorPicker.IsPanelOpen, "ColorPicker opens in Dark mode");
        SaveShot("dark-colorpicker-open.bmp");
        ClickSafeOutside();
        Assert(!gallery.ColorPicker.IsPanelOpen, "ColorPicker closes on click outside in Dark mode");

        ClickNode(gallery.DateTimePicker!.RootNode, "DateTimePicker (Dark)");
        Assert(gallery.DateTimePicker.IsPanelOpen, "DateTimePicker opens in Dark mode");
        SaveShot("datetimepicker-showtime-dark.bmp");
        ClickSafeOutside();
        Assert(!gallery.DateTimePicker.IsPanelOpen, "DateTimePicker closes on click outside in Dark mode");

        // Scrolled viewport anchor check on DataEntry
        gallery.ContentScrollView?.ScrollTo(0f, 120f, animated: false);
        RenderFrames(3);
        ClickNode(gallery.DatePicker!.RootNode, "DatePicker (Scrolled)");
        Assert(gallery.DatePicker.IsPanelOpen, "DatePicker opens while page is scrolled");
        ClickSafeOutside();
        Assert(!gallery.DatePicker.IsPanelOpen, "DatePicker closes on click outside while scrolled");

        // FloatButtonGroup expand -> launch Tour
        ClickNode(gallery.FloatGroup!.RootNode, "FloatButtonGroup:Toggle");
        var floatTourBtn = FindByText(gallery.FloatGroup.RootNode, "Tour");
        ClickNode(floatTourBtn, "FloatButtonGroup:Launch Tour");
        Assert(gallery.Tour!.Open && gallery.Tour.IsActive, "FloatButtonGroup Tour button launches AntTour");
        PressKey(VirtualKey.Escape);
        Assert(!gallery.Tour.Open, "Tour launched from FloatButtonGroup closes on Escape");

        // Final check: zero leaked overlays!
        ClearToasts();
        Assert(overlays.Count == 0, "Zero leaked overlays at end of suite", $"remaining={overlays.Count}");

        backend.Flush();
        window.RequestClose();

        Console.WriteLine(
            $"[OverlaySmoke] {(failures.Count == 0 ? "PASS" : "FAIL")} | ChecksPassed={passedChecks} | Failures={failures.Count} | Rendered={renderedFrames} | Presented={backend.GpuPresentedFrames}");
        return failures.Count == 0 ? 0 : 1;
    }
}
