using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class AntdDataEntryBatch2Tests
{
    [Fact]
    public void AntTimePicker_AntDatePicker_AndRangePickers_SelectFormatAndOrderRanges()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var portalRoot = arena.CreateNode(ElementTag.Portal, "portal");
        arena.AppendChild(root, portalRoot);
        var overlays = new PortalOverlayManager(arena, portalRoot);
        var cache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();

        using var scope = scheduler.EnterScope();

        var tp = new AntTimePicker { OverlayManager = overlays, Format = "HH:mm:ss" };
        tp.Mount(arena, root);
        tp.ApplyTheme(arena, in theme, cache);
        tp.OpenPanel();
        Assert.True(tp.IsPanelOpen);
        tp.SelectTime(new TimeOnly(14, 30, 5));
        Assert.Equal("14:30:05", tp.FormattedTime);
        tp.Clear();
        Assert.Null(tp.CurrentTime);
        Assert.False(tp.IsPanelOpen);

        var trp = new AntTimeRangePicker { OverlayManager = overlays };
        trp.Mount(arena, root);
        trp.ApplyTheme(arena, in theme, cache);
        trp.SetRange(new TimeOnly(18, 0, 0), new TimeOnly(9, 0, 0)); // swapped into order
        Assert.Equal(new TimeOnly(9, 0, 0), trp.CurrentRange.Start);
        Assert.Equal(new TimeOnly(18, 0, 0), trp.CurrentRange.End);

        var dp = new AntDatePicker
        {
            OverlayManager = overlays,
            Picker = AntDatePickerMode.Quarter,
            Today = new DateOnly(2026, 12, 17),
            Presets = [new AntDatePreset("Q1", new DateOnly(2026, 2, 1))]
        };
        dp.Mount(arena, root);
        dp.ApplyTheme(arena, in theme, cache);
        dp.OpenPanel();
        Assert.True(dp.IsPanelOpen);
        dp.SelectDate(new DateOnly(2026, 11, 15));
        Assert.Equal("2026-Q4", dp.FormattedDate);
        dp.ClosePanel();

        var drp = new AntRangePicker { OverlayManager = overlays };
        drp.Mount(arena, root);
        drp.ApplyTheme(arena, in theme, cache);
        drp.SetRange(new DateOnly(2026, 12, 20), new DateOnly(2026, 12, 10));
        Assert.Equal(new DateOnly(2026, 12, 10), drp.CurrentRange.Start);
        Assert.Equal(new DateOnly(2026, 12, 20), drp.CurrentRange.End);

        tp.Unmount(arena);
        trp.Unmount(arena);
        dp.Unmount(arena);
        drp.Unmount(arena);
    }

    [Fact]
    public void AntCascader_AntTreeSelect_AndAntTransfer_NavigateSelectAndShuttleItems()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var portalRoot = arena.CreateNode(ElementTag.Portal, "portal");
        arena.AppendChild(root, portalRoot);
        var overlays = new PortalOverlayManager(arena, portalRoot);
        var cache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();

        using var scope = scheduler.EnterScope();

        // Cascader
        var cascader = new AntCascader
        {
            OverlayManager = overlays,
            Options =
            [
                new AntCascaderOption("zj", "Zhejiang",
                [
                    new AntCascaderOption("hz", "Hangzhou",
                    [
                        new AntCascaderOption("xh", "West Lake")
                    ])
                ])
            ]
        };
        cascader.Mount(arena, root);
        cascader.ApplyTheme(arena, in theme, cache);
        cascader.SelectPath(["zj", "hz", "xh"]);
        Assert.Equal("Zhejiang / Hangzhou / West Lake", cascader.DisplayText);
        var matches = cascader.SearchPaths("West");
        Assert.Single(matches);
        cascader.OpenDropdown();
        Assert.True(cascader.IsDropdownOpen);
        cascader.CloseDropdown();

        // TreeSelect
        var ts = new AntTreeSelect
        {
            OverlayManager = overlays,
            TreeCheckable = true,
            TreeDefaultExpandAll = true,
            TreeData =
            [
                new AntTreeNode("parent", "Parent",
                [
                    new AntTreeNode("leaf1", "Leaf One"),
                    new AntTreeNode("leaf2", "Leaf Two")
                ])
            ]
        };
        ts.Mount(arena, root);
        ts.ApplyTheme(arena, in theme, cache);
        ts.OpenDropdown();
        Assert.True(ts.IsDropdownOpen);
        ts.PopupTree!.ToggleCheck("leaf1");
        Assert.Equal(["leaf1"], ts.SelectedKeys);
        Assert.Equal("Leaf One", ts.DisplayText);
        ts.CloseDropdown();

        // Transfer
        var transfer = new AntTransfer
        {
            ShowSearch = true,
            DataSource =
            [
                new AntTransferItem("1", "Alpha"),
                new AntTransferItem("2", "Beta"),
                new AntTransferItem("3", "Gamma", Disabled: true)
            ]
        };
        transfer.Mount(arena, root);
        transfer.ApplyTheme(arena, in theme, cache);

        transfer.ToggleSelectAllSource(); // selects 1 & 2, skips disabled 3
        Assert.Equal(2, transfer.SelectedSourceCount);
        transfer.MoveToTarget();
        Assert.Equal(["1", "2"], transfer.TargetKeys);
        Assert.Equal(0, transfer.SelectedSourceCount);

        transfer.ToggleTargetSelect("2");
        transfer.MoveToSource();
        Assert.Equal(["1"], transfer.TargetKeys);

        cascader.Unmount(arena);
        ts.Unmount(arena);
        transfer.Unmount(arena);
    }

    [Fact]
    public void AntDatePicker_ShowTime_SelectsDateAndTime_EliminatesRightWhitespace_AndSupportsRangePassThrough()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var overlays = PortalOverlayManager.Create(arena, root);
        var cache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 18, 9, 45, 30, TimeSpan.Zero));

        using var scope = scheduler.EnterScope();
        AntdFullThemeRegistry.RegisterAllSheets(arena, in theme, cache);

        DateTime? lastDateTime = null;
        string? lastFormatted = null;
        var dtPicker = new AntDatePicker
        {
            OverlayManager = overlays,
            ViewportRect = new LayoutRect(0f, 0f, 1280f, 800f),
            TimeProvider = clock,
            ShowTime = true,
            Today = new DateOnly(2026, 12, 17),
            DefaultValue = new DateOnly(2026, 12, 17),
            DefaultTime = new TimeOnly(14, 30, 0),
            OnDateTimeChange = (dt, text) => { lastDateTime = dt; lastFormatted = text; }
        };
        dtPicker.Mount(arena, root);
        dtPicker.ApplyTheme(arena, in theme, cache);

        Assert.Equal("2026-12-17 14:30:00", dtPicker.FormattedDate);
        Assert.Equal(new DateTime(2026, 12, 17, 14, 30, 0), dtPicker.CurrentDateTime);

        dtPicker.OpenPanel();
        Assert.True(dtPicker.IsPanelOpen);
        StyleResolver.ResolveTree(arena, root);
        _ = layout.ComputeLayout(arena, root, 1280f, 800f);

        // Verify zero right-side whitespace: popup right edge aligns flush with time panel right edge.
        var popup = FindByDebugName(arena, overlays.OverlayLayerRoot, "ant-date-popup");
        var mainPanel = FindByDebugName(arena, overlays.OverlayLayerRoot, "ant-date-panel-main");
        var timePanel = FindByDebugName(arena, overlays.OverlayLayerRoot, "ant-date-time-panel");
        Assert.False(popup.IsNone);
        Assert.False(mainPanel.IsNone);
        Assert.False(timePanel.IsNone);
        var popupBox = arena.GetBoxModel(popup).BorderBox;
        var timeBox = arena.GetBoxModel(timePanel).BorderBox;
        Assert.InRange(MathF.Abs(popupBox.Right - timeBox.Right), 0f, 3f);

        // Verify all 4 calendar navigation buttons (« ‹ › ») fit cleanly inside mainPanel bounds.
        var navButtons = new List<NodeId>();
        CollectByClass(arena, mainPanel, CssAtomRegistry.Intern("ant-calendar-nav-btn"), navButtons);
        Assert.Equal(4, navButtons.Count);
        var mainBox = arena.GetBoxModel(mainPanel).BorderBox;
        for (var i = 0; i < navButtons.Count; i++)
        {
            var nb = arena.GetBoxModel(navButtons[i]).BorderBox;
            Assert.True(nb.X >= mainBox.X && nb.Right <= mainBox.Right + 1f);
        }

        // Selecting date & time keeps ShowTime panel open until ConfirmSelection or SelectNow.
        dtPicker.SelectDate(new DateOnly(2026, 12, 20));
        Assert.True(dtPicker.IsPanelOpen);
        dtPicker.SelectTime(new TimeOnly(16, 15, 45));
        Assert.True(dtPicker.IsPanelOpen);
        Assert.Equal(new DateTime(2026, 12, 20, 16, 15, 45), dtPicker.CurrentDateTime);
        Assert.Equal("2026-12-20 16:15:45", dtPicker.FormattedDate);
        Assert.Equal(new DateTime(2026, 12, 20, 16, 15, 45), lastDateTime);
        Assert.Equal("2026-12-20 16:15:45", lastFormatted);

        var timeHdr = FindByDebugName(arena, overlays.OverlayLayerRoot, "ant-date-time-header");
        Assert.Equal("16:15:45", arena.GetText(timeHdr));

        dtPicker.ConfirmSelection();
        Assert.False(dtPicker.IsPanelOpen);

        // SelectNow uses controllable TimeProvider clock deterministically.
        dtPicker.OpenPanel();
        dtPicker.SelectNow();
        Assert.False(dtPicker.IsPanelOpen);
        Assert.Equal(new DateTime(2026, 12, 18, 9, 45, 30), dtPicker.CurrentDateTime);
        Assert.Equal("2026-12-18 09:45:30", dtPicker.FormattedDate);

        // Standard DatePicker (ShowTime = false) with Presets also has zero right-side whitespace.
        var dateOnlyPicker = new AntDatePicker
        {
            OverlayManager = overlays,
            ViewportRect = new LayoutRect(0f, 0f, 1280f, 800f),
            DefaultValue = new DateOnly(2026, 12, 17),
            Presets = [new AntDatePreset("Today", new DateOnly(2026, 12, 17))]
        };
        dateOnlyPicker.Mount(arena, root);
        dateOnlyPicker.ApplyTheme(arena, in theme, cache);
        dateOnlyPicker.OpenPanel();
        StyleResolver.ResolveTree(arena, root);
        _ = layout.ComputeLayout(arena, root, 1280f, 800f);

        var dpPopupBox = arena.GetBoxModel(FindByDebugName(arena, overlays.OverlayLayerRoot, "ant-date-popup")).BorderBox;
        var dpMainBox = arena.GetBoxModel(FindByDebugName(arena, overlays.OverlayLayerRoot, "ant-date-panel-main")).BorderBox;
        Assert.InRange(MathF.Abs(dpPopupBox.Right - dpMainBox.Right), 0f, 3f);
        dateOnlyPicker.ClosePanel();

        // AntRangePicker forwards ShowTime cleanly to its inner pickers.
        var rangeDt = new AntRangePicker { OverlayManager = overlays, ShowTime = true };
        rangeDt.Mount(arena, root);
        rangeDt.ApplyTheme(arena, in theme, cache);
        Assert.True(rangeDt.ShowTime);

        dtPicker.Unmount(arena);
        dateOnlyPicker.Unmount(arena);
        rangeDt.Unmount(arena);
        overlays.Dispose();
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private static NodeId FindByDebugName(NodeArena arena, NodeId scope, string name)
    {
        if (scope.IsNone || !arena.IsAlive(scope)) return NodeId.None;
        if (string.Equals(arena.GetDebugName(scope), name, StringComparison.Ordinal)) return scope;
        var ch = arena.GetTopology(scope).FirstChild;
        while (!ch.IsNone)
        {
            var found = FindByDebugName(arena, ch, name);
            if (!found.IsNone) return found;
            ch = arena.GetTopology(ch).NextSibling;
        }
        return NodeId.None;
    }

    private static void CollectByClass(NodeArena arena, NodeId scope, ushort atom, List<NodeId> dest)
    {
        if (scope.IsNone || !arena.IsAlive(scope)) return;
        if (arena.GetClassAtoms(scope).Contains(atom)) dest.Add(scope);
        var ch = arena.GetTopology(scope).FirstChild;
        while (!ch.IsNone)
        {
            CollectByClass(arena, ch, atom, dest);
            ch = arena.GetTopology(ch).NextSibling;
        }
    }
}
