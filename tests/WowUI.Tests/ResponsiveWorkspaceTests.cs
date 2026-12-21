using WowUI.Core;
using WowUI.Demo.Browser;
using WowUI.Layout;
using WowUI.Platform.Browser;
using Xunit;

namespace WowUI.Tests;

public sealed class ResponsiveWorkspaceTests
{
    [Fact]
    public void ResponsiveWorkspace_AdaptsDesktopTabletAndPhoneWithoutHorizontalOverflow()
    {
        var jsHost = new InMemoryBrowserJsHost();
        using var host = new ResponsiveWorkspaceHost(1240f, 640f, 1f, jsHost);

        // 1. Desktop (1240x640): full 216px sidebar, hidden bottom nav, 4-col KPI row, side-by-side split
        var desktopFrame = host.RenderFrameWithLiveTelemetry();
        Assert.False(desktopFrame.Skipped);
        Assert.Equal(WorkspaceBreakpoint.Desktop, host.App.CurrentBreakpoint);

        var sidebar = FindByName(host.Arena, host.Root, "Sidebar");
        var bottomNav = FindByName(host.Arena, host.Root, "BottomNav");
        var chartCard = FindByName(host.Arena, host.Root, "ChartCard");
        var tracksCard = FindByName(host.Arena, host.Root, "TracksCard");
        var kpiHalf1 = FindByName(host.Arena, host.Root, "KpiHalf1");
        var kpiHalf2 = FindByName(host.Arena, host.Root, "KpiHalf2");

        Assert.False(sidebar.IsNone);
        Assert.False(bottomNav.IsNone);
        Assert.InRange(host.Arena.GetBoxModel(sidebar).BorderBox.Width, 210f, 222f);
        Assert.Equal(LayoutDisplayMode.None, LayoutStyleTable.GetStyle(host.Arena, bottomNav).Display);
        Assert.True(host.Arena.GetBoxModel(kpiHalf1).BorderBox.X < host.Arena.GetBoxModel(kpiHalf2).BorderBox.X);
        Assert.True(host.Arena.GetBoxModel(chartCard).BorderBox.X < host.Arena.GetBoxModel(tracksCard).BorderBox.X);
        AssertNoVisibleHorizontalOverflow(host.Arena, host.Root, maxRight: 1241f);

        // 2. Tablet (760x560): 64px icon rail, hidden bottom nav, 2x2 KPI rows, side-by-side split
        host.Resize(760f, 560f, 1f);
        var tabletFrame = host.RenderFrameWithLiveTelemetry();
        Assert.False(tabletFrame.Skipped);
        Assert.Equal(WorkspaceBreakpoint.Tablet, host.App.CurrentBreakpoint);
        Assert.InRange(host.Arena.GetBoxModel(sidebar).BorderBox.Width, 60f, 68f);
        Assert.Equal(LayoutDisplayMode.None, LayoutStyleTable.GetStyle(host.Arena, bottomNav).Display);
        Assert.True(host.Arena.GetBoxModel(kpiHalf1).BorderBox.Y < host.Arena.GetBoxModel(kpiHalf2).BorderBox.Y);
        AssertNoVisibleHorizontalOverflow(host.Arena, host.Root, maxRight: 761f);

        // 3. Phone (390x600): hidden sidebar, visible bottom nav inside viewport, 2x2 KPI grid, stacked cards
        host.Resize(390f, 600f, 1f);
        var phoneFrame = host.RenderFrameWithLiveTelemetry();
        Assert.False(phoneFrame.Skipped);
        Assert.Equal(WorkspaceBreakpoint.Phone, host.App.CurrentBreakpoint);
        Assert.Equal(LayoutDisplayMode.None, LayoutStyleTable.GetStyle(host.Arena, sidebar).Display);
        Assert.Equal(LayoutDisplayMode.Flex, LayoutStyleTable.GetStyle(host.Arena, bottomNav).Display);

        var bottomBox = host.Arena.GetBoxModel(bottomNav).BorderBox;
        Assert.InRange(bottomBox.Height, 54f, 62f);
        Assert.InRange(bottomBox.Y + bottomBox.Height, 595f, 601f);

        var chartPhoneBox = host.Arena.GetBoxModel(chartCard).BorderBox;
        var tracksPhoneBox = host.Arena.GetBoxModel(tracksCard).BorderBox;
        Assert.True(chartPhoneBox.Y + chartPhoneBox.Height <= tracksPhoneBox.Y + 2f,
            $"Expected stacked cards on phone, got chart={chartPhoneBox} tracks={tracksPhoneBox}");
        AssertNoVisibleHorizontalOverflow(host.Arena, host.Root, maxRight: 391f);
    }

    [Fact]
    public void ResponsiveWorkspace_HandlesTabsThemeAccentDirectionAndCounterOnPhone()
    {
        var jsHost = new InMemoryBrowserJsHost();
        using var host = new ResponsiveWorkspaceHost(390f, 600f, 1f, jsHost);

        _ = host.RenderFrameWithLiveTelemetry();
        var lightPixels = host.SkiaBackend.PixelBufferRgba.ToArray();

        // Cycle through all 4 tabs on phone width without overflow
        for (var tab = 0; tab < 4; tab++)
        {
            host.App.SelectTab(tab);
            var frame = host.RenderFrameWithLiveTelemetry();
            Assert.False(frame.Skipped);
            Assert.Equal(tab, host.App.ActiveTab.Peek());
            AssertNoVisibleHorizontalOverflow(host.Arena, host.Root, maxRight: 391f);
        }

        // Test keyboard shortcuts: Space (+1 Build), T (Dark theme), L (RTL), F12 (Overlay)
        var beforeRuns = host.App.BuildRuns.Peek();
        host.PlatformHost.Events.HandleKeyEvent(true, "Space", " ");
        Assert.Equal(beforeRuns + 1, host.App.BuildRuns.Peek());

        host.PlatformHost.Events.HandleKeyEvent(true, "KeyT", "t");
        Assert.True(host.IsDarkTheme);
        _ = host.RenderFrameWithLiveTelemetry();
        var darkPixels = host.SkiaBackend.PixelBufferRgba.ToArray();
        Assert.False(lightPixels.AsSpan().SequenceEqual(darkPixels));

        host.SetAccentColor("#00B96B");
        host.PlatformHost.Events.HandleKeyEvent(true, "KeyL", "l");
        Assert.True(host.IsRtl);

        host.PlatformHost.Events.HandleKeyEvent(true, "F12", "F12");
        Assert.True(host.App.IsInspectorOn.Peek());
        _ = host.RenderFrameWithLiveTelemetry();
    }

    private static NodeId FindByName(NodeArena arena, NodeId root, string name)
    {
        if (root.IsNone || !arena.IsAlive(root)) return NodeId.None;
        if (string.Equals(arena.GetDebugName(root), name, StringComparison.Ordinal)) return root;
        var child = arena.GetTopology(root).FirstChild;
        while (!child.IsNone)
        {
            var found = FindByName(arena, child, name);
            if (!found.IsNone) return found;
            child = arena.GetTopology(child).NextSibling;
        }
        return NodeId.None;
    }

    private static void AssertNoVisibleHorizontalOverflow(NodeArena arena, NodeId node, float maxRight)
    {
        if (node.IsNone || !arena.IsAlive(node)) return;
        if (LayoutStyleTable.GetStyle(arena, node).Display == LayoutDisplayMode.None) return;

        var box = arena.GetBoxModel(node).BorderBox;
        var name = arena.GetDebugName(node);
        // Ignore empty/zero-size nodes or raw unclipped text inside ellipsis-clipped containers where parent fits
        if (box.Width > 0f && arena.GetTag(node) != ElementTag.Text)
        {
            Assert.True(box.X + box.Width <= maxRight,
                $"Node '{name}' overflows viewport width ({maxRight}): BorderBox=({box.X:F1}, {box.Y:F1}, {box.Width:F1}x{box.Height:F1})");
        }

        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            AssertNoVisibleHorizontalOverflow(arena, child, maxRight);
            child = arena.GetTopology(child).NextSibling;
        }
    }
}
