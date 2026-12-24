using WowUI.ArcDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Web;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Regression tests for GitHub Issue #12 covering <see cref="ArcContextMenu"/> pointer anchoring
/// across open/reopen/close/edge/right-click/controlled flows, gap-aware menu height estimation,
/// and low-window height clamping with vertical scrolling and last-item hit-testing.
/// </summary>
public sealed class ArcContextMenuTests
{
    private static ArcMenuItem[] CreateSampleItems(int count, bool includeSeparators = false)
    {
        var items = new List<ArcMenuItem>(count + 2);
        for (var i = 0; i < count; i++)
        {
            if (includeSeparators && (i == 4 || i == 10))
            {
                items.Add(ArcMenuItem.Separator($"sep-{i}"));
            }
            items.Add(new ArcMenuItem(
                Key: $"item-{i}",
                Label: $"Action Item {i + 1}",
                Shortcut: i == count - 1 ? "Ctrl+L" : null));
        }
        return items.ToArray();
    }

    private static List<NodeId> CollectPanelChildren(NodeArena arena, NodeId panel)
    {
        var list = new List<NodeId>();
        var child = arena.GetTopology(panel).FirstChild;
        while (!child.IsNone)
        {
            if (arena.IsAlive(child))
            {
                list.Add(child);
            }
            child = arena.GetTopology(child).NextSibling;
        }
        return list;
    }

    private static bool IsSelfOrDescendant(NodeArena arena, NodeId candidate, NodeId ancestor)
    {
        var cur = candidate;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            if (cur == ancestor) return true;
            cur = arena.GetTopology(cur).Parent;
        }
        return false;
    }

    [Fact]
    public void OpenAt_UsesPointerAnchorOnFirstOpen_ReopenAtNewPoint_ReopenAfterClose_AndFallbackAfterClose()
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.Width = 1157;
        builder.Window.Height = 840;
        builder.UseArcDesign(o => o.Theme = ArcThemeConfig.LightDefault);

        using var app = builder.Build();
        var exitCode = app.Run(session =>
        {
            var arena = session.Arena;
            var root = session.Context.Root;
            var openEvents = new List<bool>();

            var menu = new ArcContextMenu
            {
                Items = CreateSampleItems(5),
                OnOpenChange = open => openEvents.Add(open)
            };
            menu.Mount(arena, root);
            session.Context.InvalidateTheme();
            _ = session.RenderFrame(16.0);
            var baselineNodes = arena.ActiveCount;

            // 1. First open at (343, 45) with default AnchorX/AnchorY = (0, 0).
            menu.OpenAt(343f, 45f);
            _ = session.RenderFrame(16.0);

            Assert.True(menu.IsOpen);
            Assert.NotNull(menu.ActiveOverlay);
            Assert.NotNull(menu.ActiveOverlay!.AnchorPlacement);
            Assert.Equal(new LayoutRect(343f, 45f, 1f, 1f), menu.ActiveOverlay.AnchorPlacement!.Value.AnchorRect);

            var contentBox1 = arena.GetBoxModel(menu.ActiveOverlay.ContentNode).BorderBox;
            var panelBox1 = arena.GetBoxModel(menu.PanelNode).BorderBox;
            Assert.Equal(343f, contentBox1.X, precision: 1);
            Assert.Equal(48f, contentBox1.Y, precision: 1); // 45 + 1 + 2 offset
            Assert.Equal(contentBox1.X, panelBox1.X, precision: 1);
            Assert.Equal(contentBox1.Y, panelBox1.Y, precision: 1);
            Assert.Equal([true], openEvents);

            // 2. Reopen at a different point while already open: moves cleanly without stale overlay or extra open-state churn.
            var firstOverlayId = menu.ActiveOverlay.Id;
            menu.OpenAt(612f, 224f);
            _ = session.RenderFrame(16.0);

            Assert.True(menu.IsOpen);
            Assert.Equal(1, session.Context.Overlays.Count);
            Assert.NotNull(menu.ActiveOverlay);
            Assert.NotEqual(firstOverlayId, menu.ActiveOverlay!.Id);
            Assert.Equal(new LayoutRect(612f, 224f, 1f, 1f), menu.ActiveOverlay.AnchorPlacement!.Value.AnchorRect);

            var contentBox2 = arena.GetBoxModel(menu.ActiveOverlay.ContentNode).BorderBox;
            Assert.Equal(612f, contentBox2.X, precision: 1);
            Assert.Equal(227f, contentBox2.Y, precision: 1);
            Assert.Equal([true], openEvents);

            // 3. Close and reopen at a third point.
            menu.Close();
            _ = session.RenderFrame(16.0);
            Assert.False(menu.IsOpen);
            Assert.Null(menu.ActiveOverlay);
            Assert.Equal(0, session.Context.Overlays.Count);
            Assert.Equal([true, false], openEvents);

            menu.OpenAt(415f, 160f);
            _ = session.RenderFrame(16.0);
            Assert.True(menu.IsOpen);
            Assert.Equal(new LayoutRect(415f, 160f, 1f, 1f), menu.ActiveOverlay!.AnchorPlacement!.Value.AnchorRect);
            var contentBox3 = arena.GetBoxModel(menu.ActiveOverlay.ContentNode).BorderBox;
            Assert.Equal(415f, contentBox3.X, precision: 1);
            Assert.Equal(163f, contentBox3.Y, precision: 1);

            // 4. Closing clears pointer anchor so subsequent SetOpen(true) uses explicit AnchorX/AnchorY.
            menu.Close();
            _ = session.RenderFrame(16.0);
            menu.AnchorX = 120f;
            menu.AnchorY = 90f;
            menu.SetOpen(true);
            _ = session.RenderFrame(16.0);
            Assert.Equal(new LayoutRect(120f, 90f, 1f, 1f), menu.ActiveOverlay!.AnchorPlacement!.Value.AnchorRect);
            var contentBox4 = arena.GetBoxModel(menu.ActiveOverlay.ContentNode).BorderBox;
            Assert.Equal(120f, contentBox4.X, precision: 1);
            Assert.Equal(93f, contentBox4.Y, precision: 1);

            menu.Close();
            _ = session.RenderFrame(16.0);
            Assert.Equal(baselineNodes, arena.ActiveCount);

            menu.Unmount(arena);
            session.Scheduler.FlushFrame();
            _ = session.RenderFrame(16.0);
            Assert.Equal(0, session.Context.Overlays.Count);
            return 0;
        });

        Assert.Equal(0, exitCode);
    }

    [Fact]
    public void OpenAt_NearWindowEdges_ViaPointerDownRightClickAndControlledOpen_ClampsAndFlipsWithinViewport()
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.Width = 800;
        builder.Window.Height = 500;
        builder.UseArcDesign(o => o.Theme = ArcThemeConfig.LightDefault);

        using var app = builder.Build();
        var exitCode = app.Run(session =>
        {
            var arena = session.Arena;
            var root = session.Context.Root;
            var window = Assert.IsType<HeadlessDesktopWindow>(session.Window);

            // 1. Repro Issue #12 exact 800x500 window + (786, 475) via PointerDown handler calling OpenAt.
            var menu = new ArcContextMenu
            {
                Items = CreateSampleItems(5)
            };
            menu.SetSlot("default", (ref ComponentMountContext c, NodeId p, NodeId before, ref DisposableBag _) =>
            {
                var canvas = c.CreateElement(ElementTag.Div, "ContextTarget");
                StyleResolver.SetInlineStyle(c.Arena, canvas, new StyleDeclaration { Width = 800f, Height = 500f });
                c.AttachChild(p, canvas, before);
            });
            menu.Mount(arena, root);
            session.Context.InvalidateTheme();
            _ = session.RenderFrame(16.0);

            // Native right-click near bottom-right corner (786, 475).
            window.SimulateRightClick(786f, 475f);
            _ = session.RenderFrame(16.0);

            Assert.True(menu.IsOpen);
            Assert.NotNull(menu.ActiveOverlay);
            Assert.Equal(new LayoutRect(786f, 475f, 1f, 1f), menu.ActiveOverlay!.AnchorPlacement!.Value.AnchorRect);

            var edgeBox = arena.GetBoxModel(menu.ActiveOverlay.ContentNode).BorderBox;
            Assert.Equal(584f, edgeBox.X, precision: 1); // 800 - 8 - 208
            Assert.True(edgeBox.Right <= 792.01f, $"Expected right edge <= 792, got {edgeBox.Right}.");
            Assert.True(edgeBox.Y >= 8f, $"Expected top >= 8, got {edgeBox.Y}.");
            Assert.True(edgeBox.Bottom <= 475f, $"Expected menu to flip above cursor y=475, got bottom={edgeBox.Bottom}.");

            // Right-clicking another spot while open dismisses the first menu and opens at the new pointer location.
            window.SimulateRightClick(240f, 110f);
            _ = session.RenderFrame(16.0);
            Assert.True(menu.IsOpen);
            Assert.Equal(1, session.Context.Overlays.Count);
            Assert.Equal(new LayoutRect(240f, 110f, 1f, 1f), menu.ActiveOverlay!.AnchorPlacement!.Value.AnchorRect);
            var movedBox = arena.GetBoxModel(menu.ActiveOverlay.ContentNode).BorderBox;
            Assert.Equal(240f, movedBox.X, precision: 1);
            Assert.Equal(113f, movedBox.Y, precision: 1);

            // Near extreme top-left edge (2, 2): clamped inside safe viewport padding [8, W-8] x [8, H-8].
            menu.OpenAt(2f, 2f);
            _ = session.RenderFrame(16.0);
            var topLeftBox = arena.GetBoxModel(menu.ActiveOverlay!.ContentNode).BorderBox;
            Assert.True(topLeftBox.X >= 8f - 0.01f && topLeftBox.Y >= 8f - 0.01f,
                $"Expected menu clamped inside padding >= (8,8), got ({topLeftBox.X},{topLeftBox.Y}).");
            Assert.True(topLeftBox.Right <= 792.01f && topLeftBox.Bottom <= 492.01f);

            menu.Unmount(arena);
            session.Scheduler.FlushFrame();
            _ = session.RenderFrame(16.0);

            // 2. Controlled mode (Open = false -> OnOpenChange sets Open = true) invoked from a custom PointerDown handler.
            ArcContextMenu? controlled = null;
            controlled = new ArcContextMenu
            {
                Open = false,
                Items = CreateSampleItems(4),
                OnOpenChange = next => controlled!.Open = next
            };
            var triggerSurface = arena.CreateNode(ElementTag.Div, "CustomPointerSurface");
            StyleResolver.SetInlineStyle(arena, triggerSurface, new StyleDeclaration { Width = 800f, Height = 500f });
            arena.AppendChild(root, triggerSurface);
            arena.AddEventListener(triggerSurface, EventKind.PointerDown, evt => controlled.OpenAt(evt.PointerX, evt.PointerY));
            controlled.Mount(arena, root);
            session.Context.InvalidateTheme();
            _ = session.RenderFrame(16.0);

            window.SimulatePointerDown(343f, 45f);
            _ = session.RenderFrame(16.0);

            Assert.True(controlled.IsOpen);
            Assert.NotNull(controlled.ActiveOverlay);
            Assert.Equal(new LayoutRect(343f, 45f, 1f, 1f), controlled.ActiveOverlay!.AnchorPlacement!.Value.AnchorRect);
            var ctrlBox = arena.GetBoxModel(controlled.ActiveOverlay.ContentNode).BorderBox;
            Assert.Equal(343f, ctrlBox.X, precision: 1);
            Assert.Equal(48f, ctrlBox.Y, precision: 1);

            controlled.Unmount(arena);
            arena.DestroySubtree(triggerSurface);
            session.Scheduler.FlushFrame();
            _ = session.RenderFrame(16.0);
            Assert.Equal(0, session.Context.Overlays.Count);
            return 0;
        });

        Assert.Equal(0, exitCode);
    }

    [Theory]
    [InlineData(ArcDensity.Default)]
    [InlineData(ArcDensity.Compact)]
    public void LongMenu_InTallWindow_AccountsForPanelGap_KeepsLastRowInsidePanelBackground_AndClickable(ArcDensity density)
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.Width = 1157;
        builder.Window.Height = 840;
        builder.UseArcDesign(o => o.Theme = ArcThemeConfig.LightDefault with { Density = density });

        using var app = builder.Build();
        var exitCode = app.Run(session =>
        {
            var arena = session.Arena;
            var root = session.Context.Root;
            var window = Assert.IsType<HeadlessDesktopWindow>(session.Window);

            var items = CreateSampleItems(16, includeSeparators: true);
            ArcMenuItem? selected = null;
            var menu = new ArcContextMenu
            {
                Items = items,
                OnItemSelect = item => selected = item
            };
            menu.Mount(arena, root);
            session.Context.InvalidateTheme();
            _ = session.RenderFrame(16.0);

            menu.OpenAt(343f, 45f);
            _ = session.RenderFrame(16.0);

            Assert.True(menu.IsOpen);
            Assert.NotNull(menu.ActiveOverlay);
            var panelNode = menu.PanelNode;
            Assert.False(panelNode.IsNone);

            var panelModel = arena.GetBoxModel(panelNode);
            var panelBox = panelModel.BorderBox;
            var contentBox = arena.GetBoxModel(menu.ActiveOverlay!.ContentNode).BorderBox;
            var estimatedHeight = menu.ActiveOverlay.AnchorPlacement!.Value.PopupHeight;

            // EstimateMenuHeight must account for panel gap + padding + border + rows so it never underestimates layout.
            Assert.True(estimatedHeight >= panelBox.Height - 0.5f,
                $"Estimated menu height ({estimatedHeight}) underestimated laid-out panel height ({panelBox.Height}) for {density}.");
            Assert.Equal(panelBox.Height, contentBox.Height, precision: 1);

            // Every single row including the last row must lie strictly inside the panel background & border.
            var children = CollectPanelChildren(arena, panelNode);
            Assert.Equal(items.Length, children.Count);
            var innerTop = panelBox.Y + panelModel.Border.Top;
            var innerBottom = panelBox.Bottom - panelModel.Border.Bottom;
            for (var i = 0; i < children.Count; i++)
            {
                var rowBox = arena.GetBoxModel(children[i]).BorderBox;
                Assert.True(rowBox.Y >= innerTop - 0.01f, $"Row {i} top {rowBox.Y} escaped panel top {innerTop}.");
                Assert.True(rowBox.Bottom <= innerBottom + 0.01f,
                    $"Row {i} bottom {rowBox.Bottom} drew outside panel background bottom {innerBottom}.");
            }

            // Tall window fits all 18 rows without needing vertical scrolling.
            var scrollBounds = LayoutStyleTable.GetScrollBounds(arena, panelNode);
            Assert.Equal(0f, scrollBounds.MaxScrollY, precision: 1);

            // Real desktop click on the very last item hits and selects it.
            var lastRowNode = children[^1];
            var lastRowVp = OverlayPositioner.ComputeNodeViewportRect(arena, lastRowNode);
            var clickX = lastRowVp.X + lastRowVp.Width * 0.5f;
            var clickY = lastRowVp.Y + lastRowVp.Height * 0.5f;
            var hit = session.Context.Layout.HitTest(arena, root, clickX, clickY);
            Assert.True(IsSelfOrDescendant(arena, hit, lastRowNode), $"HitTest at ({clickX},{clickY}) missed last row.");

            window.SimulateClick(clickX, clickY);
            _ = session.RenderFrame(16.0);

            Assert.NotNull(selected);
            Assert.Equal(items[^1].Key, selected!.Key);
            Assert.False(menu.IsOpen);
            Assert.Equal(0, session.Context.Overlays.Count);

            menu.Unmount(arena);
            session.Scheduler.FlushFrame();
            _ = session.RenderFrame(16.0);
            return 0;
        });

        Assert.Equal(0, exitCode);
    }

    [Theory]
    [InlineData(240f, 30f)]
    [InlineData(320f, 120f)]
    [InlineData(786f, 225f)]
    public void LongMenu_InLowWindow_ClampsHeightInsideViewport_ScrollsByWheelAndKeyboard_AndLastItemIsClickable(
        float anchorX,
        float anchorY)
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.Width = 800;
        builder.Window.Height = 240;
        builder.UseArcDesign(o => o.Theme = ArcThemeConfig.LightDefault);

        using var app = builder.Build();
        var exitCode = app.Run(session =>
        {
            var arena = session.Arena;
            var root = session.Context.Root;
            var window = Assert.IsType<HeadlessDesktopWindow>(session.Window);

            var items = CreateSampleItems(18, includeSeparators: true);
            ArcMenuItem? selected = null;
            var menu = new ArcContextMenu
            {
                Items = items,
                OnItemSelect = item => selected = item
            };
            menu.Mount(arena, root);
            session.Context.InvalidateTheme();
            _ = session.RenderFrame(16.0);

            menu.OpenAt(anchorX, anchorY);
            _ = session.RenderFrame(16.0);

            Assert.True(menu.IsOpen);
            Assert.NotNull(menu.ActiveOverlay);
            var panelNode = menu.PanelNode;
            var contentBox = arena.GetBoxModel(menu.ActiveOverlay!.ContentNode).BorderBox;
            var panelBox = arena.GetBoxModel(panelNode).BorderBox;

            // Clamped inside [8, 792] x [8, 232] (max height = 224px in 240px window).
            Assert.True(contentBox.X >= 8f - 0.01f && contentBox.Right <= 792.01f, $"X bounds escaped viewport: {contentBox}");
            Assert.True(contentBox.Y >= 8f - 0.01f && contentBox.Bottom <= 232.01f, $"Y bounds escaped viewport: {contentBox}");
            Assert.True(panelBox.Y >= 8f - 0.01f && panelBox.Bottom <= 232.01f, $"Panel Y bounds escaped viewport: {panelBox}");
            Assert.True(panelBox.Height <= 224.01f, $"Panel height {panelBox.Height} exceeded low-window cap 224.");

            // Must be scrollable so overflow items are clipped and reachable.
            var scrollBounds = LayoutStyleTable.GetScrollBounds(arena, panelNode);
            Assert.True(scrollBounds.MaxScrollY > 200f, $"Expected scrollable menu (MaxScrollY > 200), got {scrollBounds.MaxScrollY}.");

            var children = CollectPanelChildren(arena, panelNode);
            var lastRowNode = children[^1];

            // Before scrolling, the last item lies past panel bottom and cannot be hit below the panel clip rect.
            var initialLastVp = OverlayPositioner.ComputeNodeViewportRect(arena, lastRowNode);
            Assert.True(initialLastVp.Bottom > panelBox.Bottom, "Last item should initially overflow below low-window panel.");
            var clippedProbeHit = session.Context.Layout.HitTest(arena, root, panelBox.X + 40f, panelBox.Bottom + 12f);
            Assert.False(IsSelfOrDescendant(arena, clippedProbeHit, panelNode),
                "Clipped menu rows below panel bottom must not be hit-testable outside panel bounds.");

            // Live theme switch while open must preserve the viewport height clamp.
            if (app.Services.GetService(typeof(ArcConfigProvider)) is ArcConfigProvider cfg)
            {
                cfg.SetAppearance(ArcAppearance.Dark);
                _ = session.RenderFrame(16.0);
                var darkPanelBox = arena.GetBoxModel(panelNode).BorderBox;
                Assert.True(darkPanelBox.Height <= 224.01f, $"Theme switch dropped low-window MaxHeight clamp ({darkPanelBox.Height}).");
            }

            // Scroll all the way down via real desktop mouse wheel events over the panel.
            var wheelX = panelBox.X + panelBox.Width * 0.5f;
            var wheelY = panelBox.Y + panelBox.Height * 0.5f;
            for (var step = 0; step < 20; step++)
            {
                window.SimulateWheel(new MouseWheelEvent(wheelX, wheelY, 0f, -1f, -120, false));
                _ = session.RenderFrame(16.0);
            }

            var afterWheel = LayoutStyleTable.GetScrollBounds(arena, panelNode);
            Assert.Equal(afterWheel.MaxScrollY, afterWheel.ScrollOffsetY, precision: 1);

            // After scrolling down, the last item sits inside the visible panel rect and responds to a real click.
            var scrolledLastVp = OverlayPositioner.ComputeNodeViewportRect(arena, lastRowNode);
            Assert.True(scrolledLastVp.Y >= panelBox.Y - 0.5f && scrolledLastVp.Bottom <= panelBox.Bottom + 0.5f,
                $"Scrolled last item {scrolledLastVp} must be visible inside panel {panelBox}.");

            var clickX = scrolledLastVp.X + scrolledLastVp.Width * 0.5f;
            var clickY = scrolledLastVp.Y + scrolledLastVp.Height * 0.5f;
            var hit = session.Context.Layout.HitTest(arena, root, clickX, clickY);
            Assert.True(IsSelfOrDescendant(arena, hit, lastRowNode),
                $"HitTest at ({clickX},{clickY}) after wheel scroll did not hit last menu item.");

            window.SimulateClick(clickX, clickY);
            _ = session.RenderFrame(16.0);

            Assert.NotNull(selected);
            Assert.Equal(items[^1].Key, selected!.Key);
            Assert.False(menu.IsOpen);

            // Reopen and verify keyboard End scrolls the last item into view and Enter selects it.
            selected = null;
            menu.OpenAt(anchorX, anchorY);
            _ = session.RenderFrame(16.0);
            window.SimulateKeyDown(VirtualKey.End);
            _ = session.RenderFrame(16.0);

            var kbScroll = LayoutStyleTable.GetScrollBounds(arena, menu.PanelNode);
            Assert.True(kbScroll.ScrollOffsetY > 0f, "Keyboard End should scroll the last item into view.");
            Assert.Equal(items.Length - 1, menu.HighlightedIndex);

            window.SimulateKeyDown(VirtualKey.Enter);
            _ = session.RenderFrame(16.0);
            Assert.NotNull(selected);
            Assert.Equal(items[^1].Key, selected!.Key);
            Assert.False(menu.IsOpen);

            menu.Unmount(arena);
            session.Scheduler.FlushFrame();
            _ = session.RenderFrame(16.0);
            Assert.Equal(0, session.Context.Overlays.Count);
            return 0;
        });

        Assert.Equal(0, exitCode);
    }

    private static NodeId FindFirstDescendantByDebugName(NodeArena arena, NodeId root, string debugName)
    {
        if (root.IsNone || !arena.IsAlive(root)) return NodeId.None;
        if (string.Equals(arena.GetDebugName(root), debugName, StringComparison.Ordinal)) return root;
        var child = arena.GetTopology(root).FirstChild;
        while (!child.IsNone)
        {
            var found = FindFirstDescendantByDebugName(arena, child, debugName);
            if (!found.IsNone) return found;
            child = arena.GetTopology(child).NextSibling;
        }
        return NodeId.None;
    }

    [Fact]
    public void CascadingSubmenus_HoverMouseCrossLeadingSwatchesCheckedCustomSlot_AndParentNeverFiresCommand()
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.Width = 1000;
        builder.Window.Height = 640;
        builder.UseArcDesign(o => o.Theme = ArcThemeConfig.DarkCompact);

        using var app = builder.Build();
        var exitCode = app.Run(session =>
        {
            var arena = session.Arena;
            var root = session.Context.Root;
            var window = Assert.IsType<HeadlessDesktopWindow>(session.Window);

            var parentInvoked = 0;
            var leafOnSelectInvoked = 0;
            var customSlotDisposed = 0;
            ArcMenuItem? selectedItem = null;

            var channelColors = new[]
            {
                ColorRgba.FromHex("#EF4444"),
                ColorRgba.FromHex("#F59E0B"),
                ColorRgba.FromHex("#10B981"),
                ColorRgba.FromHex("#3B82F6"),
                ColorRgba.FromHex("#8B5CF6"),
                ColorRgba.FromHex("#EC4899")
            };

            ArcMenuItem[] syncChildren =
            [
                new("ch-a", "频道 A", LeadingColor: channelColors[0], Checked: true),
                new("ch-b", "频道 B", LeadingColor: channelColors[1]),
                new("ch-c", "频道 C", LeadingColor: channelColors[2], OnSelect: () => leafOnSelectInvoked++),
                new("ch-d", "频道 D", LeadingColor: channelColors[3]),
                new("ch-e", "频道 E", LeadingColor: channelColors[4]),
                new("ch-f", "频道 F", LeadingColor: channelColors[5]),
                ArcMenuItem.Separator("sep-sync"),
                new("manage", "频道管理", ArcIconName.Settings),
                new("leave", "离开", ArcIconName.LogOut, Danger: true)
            ];

            ArcMenuItem[] tabPosChildren =
            [
                new("pos-top", "顶部", Checked: true),
                new("pos-bottom", "底部"),
                new("pos-left", "左侧"),
                new("pos-right", "右侧")
            ];

            ArcMenuItem[] rootItems =
            [
                new("copy", "复制", ArcIconName.Copy),
                new("sync", "同步输入", Children: syncChildren, OnSelect: () => parentInvoked++),
                ArcMenuItem.Submenu("tab-pos", "标签位置", tabPosChildren),
                new("custom", "自定义前导", LeadingContent: (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
                {
                    var badge = c.CreateElement(ElementTag.Div, "custom-leading-dot");
                    StyleResolver.SetInlineStyle(c.Arena, badge, new StyleDeclaration
                    {
                        Width = 8f,
                        Height = 8f,
                        BorderRadius = 4f,
                        Background = ColorRgba.FromHex("#22C55E")
                    });
                    c.AttachChild(host, badge, before);
                    d.Add(new ActionDisposable(() => customSlotDisposed++));
                }),
                ArcMenuItem.Submenu("disabled-sub", "禁用子菜单", [new("x", "X")], disabled: true)
            ];

            var menu = new ArcContextMenu
            {
                Items = rootItems,
                OnItemSelect = item => selectedItem = item
            };
            menu.Mount(arena, root);
            session.Context.InvalidateTheme();
            _ = session.RenderFrame(16.0);
            var baselineNodes = arena.ActiveCount;

            menu.OpenAt(80f, 60f);
            _ = session.RenderFrame(16.0);

            Assert.True(menu.IsOpen);
            Assert.Equal(0, menu.OpenSubmenuDepth);

            // Custom LeadingContent slot mounted inside root item.
            var customDot = FindFirstDescendantByDebugName(arena, menu.PanelNode, "custom-leading-dot");
            Assert.False(customDot.IsNone);
            Assert.Equal(ColorRgba.FromHex("#22C55E").Packed, arena.GetVisualStyle(customDot).BackgroundRgba);

            // Hovering disabled submenu parent does not open any submenu.
            var rootRows = CollectPanelChildren(arena, menu.PanelNode);
            var disabledSubVp = OverlayPositioner.ComputeNodeViewportRect(arena, rootRows[4]);
            window.SimulatePointerMove(disabledSubVp.X + 40f, disabledSubVp.Y + disabledSubVp.Height * 0.5f);
            _ = session.RenderFrame(16.0);
            Assert.Equal(0, menu.OpenSubmenuDepth);

            // Clicking parent item opens submenu without firing parent OnSelect or OnItemSelect or closing menu.
            var syncRowVp = OverlayPositioner.ComputeNodeViewportRect(arena, rootRows[1]);
            window.SimulateClick(syncRowVp.X + 40f, syncRowVp.Y + syncRowVp.Height * 0.5f);
            _ = session.RenderFrame(16.0);

            Assert.True(menu.IsOpen);
            Assert.Equal(1, menu.OpenSubmenuDepth);
            Assert.Equal(0, parentInvoked);
            Assert.Null(selectedItem);

            var rootPanelBox = arena.GetBoxModel(menu.PanelNode).BorderBox;
            var subPanel = menu.GetPanelNode(1);
            Assert.False(subPanel.IsNone);
            var subPanelBox = arena.GetBoxModel(subPanel).BorderBox;
            Assert.True(subPanelBox.X >= rootPanelBox.Right - 0.5f,
                $"Expected submenu to open right of root panel ({rootPanelBox.Right}), got {subPanelBox.X}.");

            // Verify all 6 color swatches rendered with exact RGB colors, and channel A shows both swatch + trailing check.
            var subRows = CollectPanelChildren(arena, subPanel);
            Assert.Equal(syncChildren.Length, subRows.Count);
            for (var i = 0; i < 6; i++)
            {
                var swatch = FindFirstDescendantByDebugName(arena, subRows[i], "arc-menu-swatch");
                Assert.False(swatch.IsNone, $"Channel {i} missing leading swatch node.");
                Assert.Equal(channelColors[i].Packed, arena.GetVisualStyle(swatch).BackgroundRgba);
            }
            Assert.False(FindFirstDescendantByDebugName(arena, subRows[0], "arc-menu-check").IsNone,
                "Checked channel with LeadingColor must render trailing check indicator.");

            // Mouse crossing the 2px gap between root panel and submenu panel keeps submenu open.
            var gapX = (rootPanelBox.Right + subPanelBox.X) * 0.5f;
            window.SimulatePointerMove(gapX, syncRowVp.Y + syncRowVp.Height * 0.5f);
            _ = session.RenderFrame(16.0);
            Assert.Equal(1, menu.OpenSubmenuDepth);

            // Switch by hover to sibling submenu "标签位置" -> verifies checked leading checkmark + semantics.
            var tabPosRowVp = OverlayPositioner.ComputeNodeViewportRect(arena, rootRows[2]);
            window.SimulatePointerMove(tabPosRowVp.X + 40f, tabPosRowVp.Y + tabPosRowVp.Height * 0.5f);
            _ = session.RenderFrame(16.0);
            Assert.Equal(1, menu.OpenSubmenuDepth);
            var tabPosPanel = menu.GetPanelNode(1);
            var tabPosRows = CollectPanelChildren(arena, tabPosPanel);
            Assert.Equal(4, tabPosRows.Count);
            Assert.False(FindFirstDescendantByDebugName(arena, tabPosRows[0], "arc-menu-icon").IsNone,
                "Checked item without explicit icon must render leading checkmark.");
            Assert.True(SemanticsTree.TryGetOverride(arena, tabPosRows[0], out var topSem) && topSem.IsChecked == true);

            // Hover back to "同步输入", cross into "频道 C", and click it -> invokes leaf callback & closes entire chain.
            window.SimulatePointerMove(syncRowVp.X + 40f, syncRowVp.Y + syncRowVp.Height * 0.5f);
            _ = session.RenderFrame(16.0);
            subPanel = menu.GetPanelNode(1);
            subRows = CollectPanelChildren(arena, subPanel);
            var chCVp = OverlayPositioner.ComputeNodeViewportRect(arena, subRows[2]);
            window.SimulatePointerMove(chCVp.X + 40f, chCVp.Y + chCVp.Height * 0.5f);
            _ = session.RenderFrame(16.0);
            window.SimulateClick(chCVp.X + 40f, chCVp.Y + chCVp.Height * 0.5f);
            _ = session.RenderFrame(16.0);

            Assert.False(menu.IsOpen);
            Assert.Equal(0, menu.OpenSubmenuDepth);
            Assert.Equal(0, parentInvoked);
            Assert.Equal(1, leafOnSelectInvoked);
            Assert.Equal("ch-c", selectedItem?.Key);
            Assert.Equal(1, customSlotDisposed);
            Assert.Equal(0, session.Context.Overlays.Count);
            Assert.Equal(baselineNodes, arena.ActiveCount);
            Assert.Equal(0, VectorPathTable.TryGetFor(arena)?.Count ?? 0);

            menu.Unmount(arena);
            session.Scheduler.FlushFrame();
            _ = session.RenderFrame(16.0);
            return 0;
        });

        Assert.Equal(0, exitCode);
    }

    [Fact]
    public void CascadingSubmenus_KeyboardNavigation_EdgeFlip_LowWindowScroll_OutsideClick_AndUnclippedSkiaRender()
    {
        // 1. Multi-level keyboard navigation (Down/Right/Left/Enter/Esc), right-edge Left flip, and single outside-click full-chain close.
        {
            var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
            builder.Window.Width = 800;
            builder.Window.Height = 500;
            builder.UseArcDesign(o => o.Theme = ArcThemeConfig.DarkCompact);

            using var app = builder.Build();
            var exitCode = app.Run(session =>
            {
                var arena = session.Arena;
                var root = session.Context.Root;
                var window = Assert.IsType<HeadlessDesktopWindow>(session.Window);

                var parentFired = 0;
                ArcMenuItem? picked = null;

                ArcMenuItem[] level2Items =
                [
                    new("l2-a", "三级项 A"),
                    new("l2-b", "三级项 B")
                ];
                ArcMenuItem[] level1Items =
                [
                    new("l1-a", "二级项 A"),
                    ArcMenuItem.Submenu("l1-sub", "更多选项", level2Items)
                ];
                ArcMenuItem[] rootItems =
                [
                    new("r0", "首项"),
                    new("r1-sub", "展开菜单", Children: level1Items, OnSelect: () => parentFired++)
                ];

                var menu = new ArcContextMenu
                {
                    Items = rootItems,
                    OnItemSelect = item => picked = item
                };
                menu.Mount(arena, root);
                session.Context.InvalidateTheme();
                _ = session.RenderFrame(16.0);
                var baselineNodes = arena.ActiveCount;

                // Open near right edge (780, 120): root shifts to X=584..792, so Level 1 submenu must flip to the LEFT.
                menu.OpenAt(780f, 120f);
                _ = session.RenderFrame(16.0);
                var rootBox = arena.GetBoxModel(menu.PanelNode).BorderBox;
                Assert.Equal(584f, rootBox.X, precision: 1);

                // Down -> highlights "展开菜单"; Right -> opens Level 1 & focuses "二级项 A".
                window.SimulateKeyDown(VirtualKey.Down);
                _ = session.RenderFrame(16.0);
                Assert.Equal(1, menu.GetHighlightedIndex(0));

                window.SimulateKeyDown(VirtualKey.Right);
                _ = session.RenderFrame(16.0);
                Assert.Equal(1, menu.OpenSubmenuDepth);
                Assert.Equal(0, menu.GetHighlightedIndex(1));
                Assert.Equal(0, parentFired);

                var sub1Box = arena.GetBoxModel(menu.GetPanelNode(1)).BorderBox;
                Assert.True(sub1Box.Right <= rootBox.X + 0.5f && sub1Box.X >= 8f - 0.01f,
                    $"Expected right-edge submenu to flip left of root ({rootBox.X}), got {sub1Box}.");

                // Left -> closes Level 1 and restores highlight/focus to parent item in Level 0.
                window.SimulateKeyDown(VirtualKey.Left);
                _ = session.RenderFrame(16.0);
                Assert.Equal(0, menu.OpenSubmenuDepth);
                Assert.Equal(1, menu.GetHighlightedIndex(0));

                // Enter on parent item opens Level 1 (does NOT fire parent command).
                window.SimulateKeyDown(VirtualKey.Enter);
                _ = session.RenderFrame(16.0);
                Assert.True(menu.IsOpen);
                Assert.Equal(1, menu.OpenSubmenuDepth);
                Assert.Equal(0, parentFired);
                Assert.Null(picked);

                // Navigate to Level 2 submenu (depth 2).
                window.SimulateKeyDown(VirtualKey.Down);
                _ = session.RenderFrame(16.0);
                window.SimulateKeyDown(VirtualKey.Right);
                _ = session.RenderFrame(16.0);
                Assert.Equal(2, menu.OpenSubmenuDepth);
                Assert.Equal(0, menu.GetHighlightedIndex(2));

                // Single click outside closes the ENTIRE 3-level menu chain with zero leaks.
                window.SimulateClick(16f, 16f);
                _ = session.RenderFrame(16.0);
                Assert.False(menu.IsOpen);
                Assert.Equal(0, menu.OpenSubmenuDepth);
                Assert.Equal(0, session.Context.Overlays.Count);
                Assert.Equal(baselineNodes, arena.ActiveCount);
                Assert.Equal(0, VectorPathTable.TryGetFor(arena)?.Count ?? 0);

                // Reopen to depth 2, press Escape -> closes entire chain cleanly.
                menu.OpenAt(80f, 80f);
                _ = session.RenderFrame(16.0);
                window.SimulateKeyDown(VirtualKey.Down);
                window.SimulateKeyDown(VirtualKey.Right);
                _ = session.RenderFrame(16.0);
                window.SimulateKeyDown(VirtualKey.Down);
                window.SimulateKeyDown(VirtualKey.Right);
                _ = session.RenderFrame(16.0);
                Assert.Equal(2, menu.OpenSubmenuDepth);

                window.SimulateKeyDown(VirtualKey.Escape);
                _ = session.RenderFrame(16.0);
                Assert.False(menu.IsOpen);
                Assert.Equal(0, menu.OpenSubmenuDepth);
                Assert.Equal(baselineNodes, arena.ActiveCount);

                // Reopen to depth 2 and press Enter on leaf "三级项 B" -> fires leaf command & closes chain.
                menu.OpenAt(80f, 80f);
                _ = session.RenderFrame(16.0);
                window.SimulateKeyDown(VirtualKey.Down);
                window.SimulateKeyDown(VirtualKey.Right);
                _ = session.RenderFrame(16.0);
                window.SimulateKeyDown(VirtualKey.Down);
                window.SimulateKeyDown(VirtualKey.Right);
                _ = session.RenderFrame(16.0);
                window.SimulateKeyDown(VirtualKey.Down);
                window.SimulateKeyDown(VirtualKey.Enter);
                _ = session.RenderFrame(16.0);
                Assert.False(menu.IsOpen);
                Assert.Equal("l2-b", picked?.Key);
                Assert.Equal(0, parentFired);

                menu.Unmount(arena);
                session.Scheduler.FlushFrame();
                _ = session.RenderFrame(16.0);
                return 0;
            });
            Assert.Equal(0, exitCode);
        }

        // 2. Low window long submenu clamps height, scrolls by wheel, and allows clicking the last submenu item.
        {
            var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
            builder.Window.Width = 800;
            builder.Window.Height = 240;
            builder.UseArcDesign(o => o.Theme = ArcThemeConfig.LightDefault);

            using var app = builder.Build();
            var exitCode = app.Run(session =>
            {
                var arena = session.Arena;
                var root = session.Context.Root;
                var window = Assert.IsType<HeadlessDesktopWindow>(session.Window);

                var longSubItems = CreateSampleItems(15, includeSeparators: true);
                ArcMenuItem? picked = null;
                var menu = new ArcContextMenu
                {
                    Items = [ArcMenuItem.Submenu("long-sub", "长子菜单", longSubItems)],
                    OnItemSelect = item => picked = item
                };
                menu.Mount(arena, root);
                session.Context.InvalidateTheme();
                _ = session.RenderFrame(16.0);

                menu.OpenAt(40f, 30f);
                _ = session.RenderFrame(16.0);
                window.SimulateKeyDown(VirtualKey.Right);
                _ = session.RenderFrame(16.0);

                var subPanel = menu.GetPanelNode(1);
                var subBox = arena.GetBoxModel(subPanel).BorderBox;
                Assert.True(subBox.Y >= 8f - 0.01f && subBox.Bottom <= 232.01f, $"Submenu escaped low window: {subBox}");

                var sb = LayoutStyleTable.GetScrollBounds(arena, subPanel);
                Assert.True(sb.MaxScrollY > 150f, $"Expected scrollable submenu, got MaxScrollY={sb.MaxScrollY}.");

                for (var i = 0; i < 20; i++)
                {
                    window.SimulateWheel(new MouseWheelEvent(subBox.X + 40f, subBox.Y + 40f, 0f, -1f, -120, false));
                    _ = session.RenderFrame(16.0);
                }

                var subRows = CollectPanelChildren(arena, subPanel);
                var lastSubVp = OverlayPositioner.ComputeNodeViewportRect(arena, subRows[^1]);
                Assert.True(lastSubVp.Y >= subBox.Y - 0.5f && lastSubVp.Bottom <= subBox.Bottom + 0.5f);

                window.SimulateClick(lastSubVp.X + lastSubVp.Width * 0.5f, lastSubVp.Y + lastSubVp.Height * 0.5f);
                _ = session.RenderFrame(16.0);
                Assert.Equal(longSubItems[^1].Key, picked?.Key);
                Assert.False(menu.IsOpen);

                menu.Unmount(arena);
                session.Scheduler.FlushFrame();
                _ = session.RenderFrame(16.0);
                return 0;
            });
            Assert.Equal(0, exitCode);
        }

        // 3. Visual Skia pixel verification: submenu & color swatches render unclipped outside root ContentNode bounds.
        {
            var scheduler = new WowUI.Reactive.ReactiveScheduler();
            using var scope = scheduler.EnterScope();
            var arena = new NodeArena();
            var root = arena.CreateNode(ElementTag.Root, "SubmenuRenderRoot");
            var layout = new FlexLayoutEngine();
            using var backend = new SkiaWasmRenderBackend();
            var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
            pipeline.StyleRecalcHook = () => StyleResolver.ResolveDirtyTree(arena, root);

            var config = new ArcConfigProvider(ArcThemeConfig.DarkCompact, scheduler);
            using var overlays = PortalOverlayManager.Create(arena, root, new FocusManager(arena));

            var brightRed = ColorRgba.FromHex("#EF4444");
            var menu = new ArcContextMenu
            {
                Config = config,
                OverlayManager = overlays,
                Items =
                [
                    ArcMenuItem.Submenu("sync", "Sync Input",
                    [
                        new ArcMenuItem("ch-a", "Channel A", LeadingColor: brightRed, Checked: true),
                        new ArcMenuItem("ch-b", "Channel B", LeadingColor: ColorRgba.FromHex("#10B981"))
                    ])
                ]
            };
            menu.Mount(arena, root);
            var theme = config.Theme.Value;
            ArcFullThemeRegistry.RegisterAllSheets(arena, in theme, config.StyleCache, config);
            menu.ApplyTheme(arena, config);
            StyleResolver.SetInlineStyle(arena, root, new StyleDeclaration { Width = 640f, Height = 360f, Background = ColorRgba.FromHex("#141414") });
            _ = pipeline.TickFrame(root, 640f, 360f, 1f, 16.0);

            menu.OpenAt(40f, 40f);
            _ = pipeline.TickFrame(root, 640f, 360f, 1f, 16.0);

            var rootRows = CollectPanelChildren(arena, menu.PanelNode);
            arena.DispatchEvent(new RoutedEvent(EventKind.PointerEnter, rootRows[0]));
            _ = pipeline.TickFrame(root, 640f, 360f, 1f, 16.0);

            var subPanel = menu.GetPanelNode(1);
            Assert.False(subPanel.IsNone);
            var subRows = CollectPanelChildren(arena, subPanel);
            var swatchNode = FindFirstDescendantByDebugName(arena, subRows[0], "arc-menu-swatch");
            Assert.False(swatchNode.IsNone);
            var swatchBox = OverlayPositioner.ComputeNodeViewportRect(arena, swatchNode);
            Assert.True(swatchBox.X > 240f, $"Expected submenu swatch outside root bounds (X > 240), got {swatchBox}.");

            var px = backend.SamplePixelRgba((int)(swatchBox.X + swatchBox.Width * 0.5f), (int)(swatchBox.Y + swatchBox.Height * 0.5f));
            Assert.True(px.R > 200 && px.G < 100 && px.B < 100,
                $"Expected rendered bright red swatch pixel inside unclipped submenu, got RGB({px.R},{px.G},{px.B}).");

            menu.Unmount(arena);
            scheduler.FlushFrame();
            Assert.Equal(0, overlays.Count);
        }
    }

    [Fact]
    public void MixedIconAndPlainItems_AlignLabelXAcrossContextDropdownAndUserMenus_WhilePlainOnlyStaysCompact()
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.Width = 960;
        builder.Window.Height = 600;
        builder.UseArcDesign(o => o.Theme = ArcThemeConfig.DarkCompact);

        using var app = builder.Build();
        var exitCode = app.Run(session =>
        {
            var arena = session.Arena;
            var root = session.Context.Root;
            var window = Assert.IsType<HeadlessDesktopWindow>(session.Window);

            var darkCompactGlobal = ArcThemeConfig.DarkCompact.ResolveArcToken();
            var expectedDangerColor = ArcMenuToken.FromGlobal(in darkCompactGlobal).DangerColor.Packed;

            // 1. Exact Issue #14 reproduction in DarkCompact at OpenAt(42, 32).
            ArcMenuItem? picked = null;
            var mixedMenu = new ArcContextMenu
            {
                Items =
                [
                    new("info", "Info", ArcIconName.Info, Shortcut: "Ctrl+I"),
                    new("plain", "No icon", Shortcut: "Ctrl+N"),
                    ArcMenuItem.Separator("sep-1"),
                    new("disabled-plain", "Disabled plain", Disabled: true),
                    new("disabled-icon", "Disabled icon", ArcIconName.Lock, Disabled: true),
                    new("delete", "Delete", ArcIconName.Trash2, Danger: true, Shortcut: "Del")
                ],
                OnItemSelect = item => picked = item
            };
            mixedMenu.Mount(arena, root);
            session.Context.InvalidateTheme();
            _ = session.RenderFrame(16.0);
            var baselineNodes = arena.ActiveCount;

            mixedMenu.OpenAt(42f, 32f);
            _ = session.RenderFrame(16.0);

            var rows = CollectPanelChildren(arena, mixedMenu.PanelNode);
            Assert.Equal(6, rows.Count);

            // Separator has no icon or label; all 5 non-separator rows share the exact same label BorderBox.X (74 in DarkCompact).
            Assert.True(FindFirstDescendantByDebugName(arena, rows[2], "arc-menu-icon").IsNone);
            Assert.True(FindFirstDescendantByDebugName(arena, rows[2], "arc-menu-icon-spacer").IsNone);

            float? expectedLabelX = null;
            int[] itemRowIndices = [0, 1, 3, 4, 5];
            foreach (var rowIdx in itemRowIndices)
            {
                var label = FindFirstDescendantByDebugName(arena, rows[rowIdx], "arc-menu-label");
                Assert.False(label.IsNone);
                var labelX = arena.GetBoxModel(label).BorderBox.X;
                expectedLabelX ??= labelX;
                Assert.Equal(expectedLabelX.Value, labelX, precision: 1);
            }
            Assert.Equal(74f, expectedLabelX!.Value, precision: 1);

            // Plain row uses hidden empty spacer (no fake ArcIcon / extra vector layer); only 3 real icons exist.
            var plainSpacer = FindFirstDescendantByDebugName(arena, rows[1], "arc-menu-icon-spacer");
            Assert.False(plainSpacer.IsNone);
            Assert.Equal(15f, arena.GetBoxModel(plainSpacer).BorderBox.Width, precision: 1);
            Assert.True(SemanticsTree.TryGetOverride(arena, plainSpacer, out var spacerSem) && spacerSem.IsHidden == true);
            Assert.Equal(3, VectorPathTable.TryGetFor(arena)?.Count ?? 0);

            // Danger styling preserved on Delete row.
            Assert.Equal(expectedDangerColor, arena.GetVisualStyle(rows[5]).TextColorRgba);

            // Clicking directly over the plain row's leading spacer area still clicks the plain item cleanly.
            var spacerVp = OverlayPositioner.ComputeNodeViewportRect(arena, plainSpacer);
            window.SimulateClick(spacerVp.X + spacerVp.Width * 0.5f, spacerVp.Y + spacerVp.Height * 0.5f);
            _ = session.RenderFrame(16.0);
            Assert.Equal("plain", picked?.Key);
            Assert.False(mixedMenu.IsOpen);
            Assert.Equal(baselineNodes, arena.ActiveCount);

            // Opt-out via ReserveIconColumn = false restores tight per-row spacing.
            mixedMenu.ReserveIconColumn = false;
            mixedMenu.OpenAt(42f, 32f);
            _ = session.RenderFrame(16.0);
            var optOutRows = CollectPanelChildren(arena, mixedMenu.PanelNode);
            var optOutInfoX = arena.GetBoxModel(FindFirstDescendantByDebugName(arena, optOutRows[0], "arc-menu-label")).BorderBox.X;
            var optOutPlainX = arena.GetBoxModel(FindFirstDescendantByDebugName(arena, optOutRows[1], "arc-menu-label")).BorderBox.X;
            Assert.Equal(74f, optOutInfoX, precision: 1);
            Assert.Equal(55f, optOutPlainX, precision: 1);
            mixedMenu.Close();
            mixedMenu.Unmount(arena);
            _ = session.RenderFrame(16.0);

            // 2. Pure plain-text menu stays compact (no wasted 19px icon gutter), unless ReserveIconColumn = true.
            var plainMenu = new ArcContextMenu
            {
                Items =
                [
                    new("cut", "Cut", Shortcut: "Ctrl+X"),
                    ArcMenuItem.Separator("sep"),
                    new("copy", "Copy", Disabled: true),
                    new("del", "Delete", Danger: true)
                ]
            };
            plainMenu.Mount(arena, root);
            session.Context.InvalidateTheme();
            _ = session.RenderFrame(16.0);

            plainMenu.OpenAt(42f, 32f);
            _ = session.RenderFrame(16.0);
            var plainRows = CollectPanelChildren(arena, plainMenu.PanelNode);
            Assert.True(FindFirstDescendantByDebugName(arena, plainRows[0], "arc-menu-icon-spacer").IsNone);
            var compactLabelX = arena.GetBoxModel(FindFirstDescendantByDebugName(arena, plainRows[0], "arc-menu-label")).BorderBox.X;
            Assert.Equal(55f, compactLabelX, precision: 1);
            Assert.Equal(55f, arena.GetBoxModel(FindFirstDescendantByDebugName(arena, plainRows[2], "arc-menu-label")).BorderBox.X, precision: 1);
            Assert.Equal(55f, arena.GetBoxModel(FindFirstDescendantByDebugName(arena, plainRows[3], "arc-menu-label")).BorderBox.X, precision: 1);
            plainMenu.Close();
            _ = session.RenderFrame(16.0);

            // Explicit ReserveIconColumn = true reserves the 15px column even on pure text menus.
            plainMenu.ReserveIconColumn = true;
            plainMenu.OpenAt(42f, 32f);
            _ = session.RenderFrame(16.0);
            var forcedRows = CollectPanelChildren(arena, plainMenu.PanelNode);
            Assert.Equal(74f, arena.GetBoxModel(FindFirstDescendantByDebugName(arena, forcedRows[0], "arc-menu-label")).BorderBox.X, precision: 1);
            plainMenu.Close();
            plainMenu.Unmount(arena);
            _ = session.RenderFrame(16.0);

            // 3. Cascading submenu with Checked item + plain siblings aligns all 4 labels cleanly.
            var checkedSubMenu = new ArcContextMenu
            {
                Items =
                [
                    ArcMenuItem.Submenu("pos", "标签位置",
                    [
                        new("top", "顶部", Checked: true),
                        new("bottom", "底部"),
                        new("left", "左侧"),
                        new("right", "右侧")
                    ])
                ]
            };
            checkedSubMenu.Mount(arena, root);
            session.Context.InvalidateTheme();
            _ = session.RenderFrame(16.0);
            checkedSubMenu.OpenAt(42f, 32f);
            _ = session.RenderFrame(16.0);
            window.SimulateKeyDown(VirtualKey.Right);
            _ = session.RenderFrame(16.0);

            var subRows = CollectPanelChildren(arena, checkedSubMenu.GetPanelNode(1));
            var topLabelX = arena.GetBoxModel(FindFirstDescendantByDebugName(arena, subRows[0], "arc-menu-label")).BorderBox.X;
            for (var i = 1; i < subRows.Count; i++)
            {
                var rowLabelX = arena.GetBoxModel(FindFirstDescendantByDebugName(arena, subRows[i], "arc-menu-label")).BorderBox.X;
                Assert.Equal(topLabelX, rowLabelX, precision: 1);
            }
            checkedSubMenu.Close();
            checkedSubMenu.Unmount(arena);
            _ = session.RenderFrame(16.0);

            // 4. Shared dropdown menu (ArcDropdownMenu): mixed aligns cleanly, pure-text stays compact.
            var dropdown = new ArcDropdownMenu
            {
                TriggerLabel = "Actions",
                Items =
                [
                    new("info", "Info", ArcIconName.Info),
                    new("plain", "No icon", Shortcut: "Ctrl+P"),
                    ArcMenuItem.Separator("d-sep"),
                    new("dis", "Disabled", Disabled: true),
                    new("del", "Delete", ArcIconName.Trash2, Danger: true)
                ]
            };
            dropdown.Mount(arena, root);
            session.Context.InvalidateTheme();
            _ = session.RenderFrame(16.0);
            dropdown.SetOpen(true);
            _ = session.RenderFrame(16.0);

            var ddRows = CollectPanelChildren(arena, dropdown.PanelNode);
            var ddInfoX = arena.GetBoxModel(FindFirstDescendantByDebugName(arena, ddRows[0], "arc-menu-label")).BorderBox.X;
            var ddPlainX = arena.GetBoxModel(FindFirstDescendantByDebugName(arena, ddRows[1], "arc-menu-label")).BorderBox.X;
            var ddDisX = arena.GetBoxModel(FindFirstDescendantByDebugName(arena, ddRows[3], "arc-menu-label")).BorderBox.X;
            var ddDelX = arena.GetBoxModel(FindFirstDescendantByDebugName(arena, ddRows[4], "arc-menu-label")).BorderBox.X;
            Assert.Equal(ddInfoX, ddPlainX, precision: 1);
            Assert.Equal(ddInfoX, ddDisX, precision: 1);
            Assert.Equal(ddInfoX, ddDelX, precision: 1);
            dropdown.SetOpen(false);
            dropdown.Unmount(arena);
            _ = session.RenderFrame(16.0);

            var plainDropdown = new ArcDropdownMenu
            {
                TriggerLabel = "Plain",
                Items = [new("a", "Alpha"), new("b", "Beta")]
            };
            plainDropdown.Mount(arena, root);
            session.Context.InvalidateTheme();
            _ = session.RenderFrame(16.0);
            plainDropdown.SetOpen(true);
            _ = session.RenderFrame(16.0);

            var pddRows = CollectPanelChildren(arena, plainDropdown.PanelNode);
            var pddLabelX = arena.GetBoxModel(FindFirstDescendantByDebugName(arena, pddRows[0], "arc-menu-label")).BorderBox.X;
            Assert.True(ddInfoX - pddLabelX >= 18.5f,
                $"Pure-text ArcDropdownMenu should stay compact (mixed={ddInfoX}, plain={pddLabelX}).");
            plainDropdown.SetOpen(false);
            plainDropdown.Unmount(arena);
            _ = session.RenderFrame(16.0);

            // 5. Shared user menu (ArcUserMenu): plain items align with LogOut sign-out icon row.
            var userMenu = new ArcUserMenu
            {
                UserName = "Alex",
                Items = [new("profile", "Profile"), new("prefs", "Preferences")],
                OnSignOut = () => { }
            };
            userMenu.Mount(arena, root);
            session.Context.InvalidateTheme();
            _ = session.RenderFrame(16.0);
            userMenu.SetOpen(true);
            _ = session.RenderFrame(16.0);

            var umRows = CollectPanelChildren(arena, userMenu.PanelNode);
            var profileNode = FindFirstDescendantByDebugName(arena, userMenu.PanelNode, "arc-menu-item-profile");
            var signOutNode = FindFirstDescendantByDebugName(arena, userMenu.PanelNode, "arc-user-menu-signout");
            Assert.False(profileNode.IsNone);
            Assert.False(signOutNode.IsNone);
            var profileLabelX = arena.GetBoxModel(FindFirstDescendantByDebugName(arena, profileNode, "arc-menu-label")).BorderBox.X;
            var signOutLabelX = arena.GetBoxModel(FindFirstDescendantByDebugName(arena, signOutNode, "arc-user-menu-signout-label")).BorderBox.X;
            Assert.Equal(signOutLabelX, profileLabelX, precision: 1);

            userMenu.SetOpen(false);
            userMenu.Unmount(arena);
            session.Scheduler.FlushFrame();
            _ = session.RenderFrame(16.0);
            Assert.Equal(0, session.Context.Overlays.Count);
            return 0;
        });

        Assert.Equal(0, exitCode);
    }
}
