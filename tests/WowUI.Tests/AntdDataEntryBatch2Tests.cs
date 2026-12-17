using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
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
}
