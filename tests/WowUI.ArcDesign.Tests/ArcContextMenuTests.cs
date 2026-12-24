using WowUI.ArcDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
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
}
