using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class AntdDataDisplayBatch2Tests
{
    [Fact]
    public void QrCodeEncoderAndAntQRCode_EncodesValidIsoMatrixWithFindersAndVectorPath()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();

        using var scope = scheduler.EnterScope();

        var qr = new AntQRCode
        {
            Value = "https://ant.design/",
            ErrorLevel = AntQrErrorLevel.H,
            Size = 180f,
            Icon = AntIconName.Qrcode
        };
        qr.Mount(arena, root);
        qr.ApplyTheme(arena, in theme, cache);

        Assert.NotNull(qr.Matrix);
        var m = qr.Matrix!;
        Assert.InRange(m.Version, 1, 10);
        Assert.Equal(17 + 4 * m.Version, m.Size);

        // Verify top-left 7x7 finder pattern invariants (outer ring dark, inner ring light, 3x3 center dark)
        Assert.True(m.GetModule(0, 0));
        Assert.True(m.GetModule(6, 0));
        Assert.False(m.GetModule(1, 1));
        Assert.True(m.GetModule(3, 3));
        // Dark module invariant at (8, size - 8)
        Assert.True(m.GetModule(8, m.Size - 8));

        Assert.True(VectorPathTable.For(arena).TryGet(arena, qr.QrPathNode, out var spec));
        Assert.True(spec!.Layers[0].Path.VerbCount > 100);

        qr.Unmount(arena);
    }

    [Fact]
    public void AntImageAndPreviewGroup_SupportZoomRotateFlipAndGalleryNavigation()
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

        var img = new AntImage { Src = "demo.png", Alt = "Demo", OverlayManager = overlays };
        img.Mount(arena, root);
        img.ApplyTheme(arena, in theme, cache);

        img.OpenPreview();
        Assert.True(img.IsPreviewOpen);
        img.ZoomIn();
        img.RotateRight();
        img.ToggleFlipX();
        Assert.Equal(1.25f, img.PreviewScale);
        Assert.Equal(90f, img.PreviewRotateDeg);
        Assert.True(img.PreviewFlipX);
        img.ClosePreview();
        Assert.False(img.IsPreviewOpen);

        var group = new AntImagePreviewGroup { Items = ["a.png", "b.png", "c.png"] };
        group.Mount(arena, root);
        group.ApplyTheme(arena, in theme, cache);
        Assert.Equal(0, group.CurrentIndex);
        group.Next();
        Assert.Equal(1, group.CurrentIndex);
        group.Prev();
        Assert.Equal(0, group.CurrentIndex);

        img.Unmount(arena);
        group.Unmount(arena);
    }

    [Fact]
    public void AntCalendar_SwitchesMonthYearAndRespectsDisabledDate()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();

        using var scope = scheduler.EnterScope();

        var selected = default(DateOnly);
        var cal = new AntCalendar
        {
            DefaultValue = new DateOnly(2026, 12, 17),
            DisabledDate = d => d.Day == 25,
            OnSelect = d => selected = d
        };
        cal.Mount(arena, root);
        cal.ApplyTheme(arena, in theme, cache);

        cal.SelectDate(new DateOnly(2026, 12, 25)); // disabled
        Assert.Equal(new DateOnly(2026, 12, 17), cal.SelectedDate);

        cal.SelectDate(new DateOnly(2026, 12, 20));
        Assert.Equal(new DateOnly(2026, 12, 20), selected);

        cal.NextMonth();
        Assert.Equal(new DateOnly(2027, 1, 1), cal.PanelDate);

        cal.SetMode(AntCalendarMode.Year);
        Assert.Equal(AntCalendarMode.Year, cal.ActiveMode);
        cal.SelectMonth(6);
        Assert.Equal(AntCalendarMode.Month, cal.ActiveMode);
        Assert.Equal(new DateOnly(2027, 6, 1), cal.PanelDate);

        cal.Unmount(arena);
    }

    [Fact]
    public void AntTreeAndAntTour_ComputeHalfCheckedCascadeAndSpotlightCutout()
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

        var tree = new AntTree
        {
            Checkable = true,
            DefaultExpandAll = true,
            TreeData =
            [
                new AntTreeNode("root", "Root",
                [
                    new AntTreeNode("a", "Child A"),
                    new AntTreeNode("b", "Child B")
                ])
            ]
        };
        var treeNode = tree.Mount(arena, root);
        tree.ApplyTheme(arena, in theme, cache);

        // Checking one child marks parent as HalfChecked
        tree.ToggleCheck("a");
        Assert.Contains("a", tree.CheckedKeys);
        Assert.DoesNotContain("root", tree.CheckedKeys);
        Assert.Contains("root", tree.HalfCheckedKeys);

        // Checking second child promotes parent to Checked and clears HalfChecked
        tree.ToggleCheck("b");
        Assert.Contains("root", tree.CheckedKeys);
        Assert.Empty(tree.HalfCheckedKeys);

        // DirectoryTree
        var dirTree = new AntDirectoryTree { TreeData = tree.TreeData };
        dirTree.Mount(arena, root);
        dirTree.ApplyTheme(arena, in theme, cache);

        // Tour with spotlight EvenOdd cutout mask
        var finished = false;
        var tour = new AntTour
        {
            OverlayManager = overlays,
            Steps =
            [
                new AntTourStep("Step 1", "Explore the tree", TargetNode: treeNode),
                new AntTourStep("Step 2", "Finish onboarding")
            ],
            OnFinish = () => finished = true
        };
        tour.Mount(arena, root);
        tour.ApplyTheme(arena, in theme, cache);

        tour.Open = true;
        scheduler.FlushFrame();
        Assert.True(tour.IsActive);
        Assert.True(VectorPathTable.For(arena).TryGet(arena, tour.SpotlightPathNode, out var maskSpec));
        Assert.Equal(VectorFillRule.EvenOdd, maskSpec!.Layers[0].FillRule);

        tour.Next();
        Assert.Equal(1, tour.ActiveCurrent);
        tour.Next();
        Assert.True(finished);
        Assert.False(tour.IsActive);

        tour.Unmount(arena);
        dirTree.Unmount(arena);
        tree.Unmount(arena);
    }
}
