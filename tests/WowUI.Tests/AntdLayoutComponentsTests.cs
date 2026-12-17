using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class AntdLayoutComponentsTests
{
    [Fact]
    public void AntLayout_HeaderSiderContentFooter_CollapsesAndEvaluatesBreakpoints()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layoutEngine = new FlexLayoutEngine();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();

        using var scope = scheduler.EnterScope();

        var collapseEvents = new List<(bool Collapsed, AntSiderCollapseType Type)>();
        var bpEvents = new List<bool>();
        AntLayoutSider? sider = null;

        var layout = new AntLayout
        {
            HasSider = true,
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                sider = new AntLayoutSider
                {
                    Width = 220f,
                    CollapsedWidth = 72f,
                    Collapsible = true,
                    Breakpoint = AntBreakpoint.Md,
                    OnCollapse = (col, t) => collapseEvents.Add((col, t)),
                    OnBreakpoint = broken => bpEvents.Add(broken),
                    DefaultSlot = (ref ComponentMountContext sc, NodeId sp, NodeId sb, ref DisposableBag sd) =>
                    {
                        _ = sc.CreateTextBefore(sp, sb, "Nav");
                    }
                };
                c.MountChild(sider, p, ref d);

                var inner = new AntLayout
                {
                    DefaultSlot = (ref ComponentMountContext ic, NodeId ip, NodeId ib, ref DisposableBag id) =>
                    {
                        ic.MountChild(new AntLayoutHeader(), ip, ref id);
                        ic.MountChild(new AntLayoutContent(), ip, ref id);
                        ic.MountChild(new AntLayoutFooter(), ip, ref id);
                    }
                };
                c.MountChild(inner, p, ref d);
            }
        };

        layout.Mount(arena, root);
        var theme = ThemeEngine.Resolve();
        layout.ApplyTheme(arena, in theme, cache);
        layoutEngine.ComputeLayout(arena, root, 1024f, 768f);

        Assert.NotNull(sider);
        Assert.False(sider!.IsCollapsed);
        Assert.Equal(220f, sider.EffectiveWidth);

        // Collapse via responsive breakpoint < 768
        Assert.True(sider.EvaluateBreakpoint(640f));
        scheduler.FlushFrame();
        Assert.True(sider.IsCollapsed);
        Assert.Equal(72f, sider.EffectiveWidth);
        Assert.Equal([true], bpEvents);
        Assert.Single(collapseEvents);
        Assert.Equal((true, AntSiderCollapseType.Responsive), collapseEvents[0]);

        // Expand back via click trigger
        sider.SetCollapsed(false, AntSiderCollapseType.ClickTrigger);
        scheduler.FlushFrame();
        Assert.False(sider.IsCollapsed);
        Assert.Equal(220f, sider.EffectiveWidth);

        layout.Unmount(arena);
    }

    [Fact]
    public void AntSplitter_DragsWithMinMaxClampingAndTogglesCollapse()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();

        using var scope = scheduler.EnterScope();

        var resizeCount = 0;
        var splitter = new AntSplitter
        {
            Layout = AntSplitterLayout.Horizontal,
            ContainerSize = 606f, // 600px panes + 6px split bar
            OnResize = _ => resizeCount++
        };
        splitter.Panels.Add(new AntSplitterPanel { DefaultSize = 200f, Min = 100f, Max = 450f, Collapsible = true });
        splitter.Panels.Add(new AntSplitterPanel { Min = 100f });

        splitter.Mount(arena, root);
        var theme = ThemeEngine.Resolve();
        splitter.ApplyTheme(arena, in theme, cache);

        Assert.Equal(200f, splitter.PanelSizes[0]);
        Assert.Equal(400f, splitter.PanelSizes[1]);

        // Drag +150px -> pane0=350, pane1=250
        Assert.True(splitter.BeginDrag(0, 200f));
        splitter.UpdateDrag(350f);
        Assert.Equal(350f, splitter.PanelSizes[0]);
        Assert.Equal(250f, splitter.PanelSizes[1]);

        // Drag beyond max -> clamped to 450 / 150
        splitter.UpdateDrag(900f);
        Assert.Equal(450f, splitter.PanelSizes[0]);
        Assert.Equal(150f, splitter.PanelSizes[1]);
        splitter.EndDrag();
        Assert.Equal(-1, splitter.ActiveDragBarIndex);
        Assert.True(resizeCount >= 2);

        // Collapse panel 0 -> transfers 450px to panel 1, then restore
        splitter.ToggleCollapse(0);
        Assert.Equal(0f, splitter.PanelSizes[0]);
        Assert.Equal(600f, splitter.PanelSizes[1]);

        splitter.ToggleCollapse(0);
        Assert.Equal(450f, splitter.PanelSizes[0]);
        Assert.Equal(150f, splitter.PanelSizes[1]);

        splitter.Unmount(arena);
    }

    [Fact]
    public void AntMasonry_BalancesVariableHeightItemsAcrossShortestColumns()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();

        using var scope = scheduler.EnterScope();

        var masonry = new AntMasonry<(string Title, float Height)>
        {
            Columns = 3,
            Gutter = 12f,
            Items =
            [
                ("A", 200f), // col 0 -> 212
                ("B", 80f),  // col 1 -> 92
                ("C", 120f), // col 2 -> 132
                ("D", 90f),  // shortest is col 1 (92) -> 194
                ("E", 60f)   // shortest is col 2 (132) -> 204
            ],
            EstimateHeight = item => item.Height
        };

        masonry.Mount(arena, root);
        var theme = ThemeEngine.Resolve();
        masonry.ApplyTheme(arena, in theme, cache);

        Assert.Equal(3, masonry.MountedColumnCount);
        Assert.Equal([0, 1, 2, 1, 2], masonry.ColumnAssignments);

        masonry.Unmount(arena);
    }
}
