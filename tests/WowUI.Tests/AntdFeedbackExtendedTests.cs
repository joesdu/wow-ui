using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class AntdFeedbackExtendedTests
{
    [Fact]
    public void AntAlert_SupportsTypesBannerAndClosableLifecycle()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();

        using var scope = scheduler.EnterScope();

        var closed = false;
        var afterClosed = false;
        var alert = new AntAlert
        {
            Type = AntAlertType.Warning,
            Message = "Disk space low",
            Description = "Only 2 GB remaining.",
            ShowIcon = true,
            Closable = true,
            OnClose = () => closed = true,
            AfterClose = () => afterClosed = true
        };
        alert.Mount(arena, root);
        var theme = ThemeEngine.Resolve();
        alert.ApplyTheme(arena, in theme, cache);

        Assert.False(alert.IsClosed);
        alert.Close();
        scheduler.FlushFrame();
        Assert.True(alert.IsClosed);
        Assert.True(closed);
        Assert.True(afterClosed);

        alert.Unmount(arena);
    }

    [Fact]
    public void AntDrawerAndAntPopconfirm_IntegrateWithPortalOverlayManager()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var portalRoot = arena.CreateNode(ElementTag.Portal, "portal");
        arena.AppendChild(root, portalRoot);
        var overlays = new PortalOverlayManager(arena, portalRoot);
        var cache = new StyleSheetCache();

        using var scope = scheduler.EnterScope();

        var drawerClosed = false;
        var drawer = new AntDrawer
        {
            Title = "Settings",
            Placement = AntDrawerPlacement.Right,
            Size = AntDrawerSize.Large,
            OverlayManager = overlays,
            OnClose = () => drawerClosed = true
        };
        drawer.Mount(arena, root);
        var theme = ThemeEngine.Resolve();
        drawer.ApplyTheme(arena, in theme, cache);

        Assert.Equal(736f, drawer.EffectiveExtent);
        drawer.Open = true;
        scheduler.FlushFrame();
        Assert.NotNull(drawer.ActiveOverlay);
        Assert.Equal(1, overlays.Count);

        overlays.HandleKeyDown(VirtualKey.Escape);
        Assert.False(drawer.Open);
        Assert.True(drawerClosed);
        Assert.Equal(0, overlays.Count);

        // Popconfirm confirm & cancel flow
        var confirmed = false;
        var pop = new AntPopconfirm
        {
            Title = "Delete this item?",
            Description = "This cannot be undone.",
            OverlayManager = overlays,
            OnConfirm = () => confirmed = true,
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                _ = c.CreateTextBefore(p, b, "Delete");
            }
        };
        pop.Mount(arena, root);
        pop.ApplyTheme(arena, in theme, cache);

        pop.SetOpen(true);
        Assert.True(pop.IsOpen);
        Assert.Equal(1, overlays.Count);

        pop.Confirm();
        Assert.True(confirmed);
        Assert.False(pop.IsOpen);
        Assert.Equal(0, overlays.Count);

        drawer.Unmount(arena);
        pop.Unmount(arena);
    }

    [Fact]
    public void AntProgress_RendersLineStepsAndNativeVectorCircleDashboardArcs()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();

        using var scope = scheduler.EnterScope();

        var circle = new AntProgress
        {
            Type = AntProgressType.Dashboard,
            Percent = 75f,
            Size = 120f,
            GapDegree = 80f
        };
        circle.Mount(arena, root);
        var theme = ThemeEngine.Resolve();
        circle.ApplyTheme(arena, in theme, cache);

        Assert.True(VectorPathTable.For(arena).TryGet(arena, circle.ArcPathNode, out var spec));
        Assert.NotNull(spec);
        Assert.Equal(2, spec!.Layers.Length); // track + active arc

        circle.Percent = 100f;
        scheduler.FlushFrame();
        Assert.Equal(AntProgressStatus.Success, circle.EffectiveStatus);

        var lineSteps = new AntProgress { Type = AntProgressType.Line, Percent = 60f, Steps = 5 };
        lineSteps.Mount(arena, root);
        lineSteps.ApplyTheme(arena, in theme, cache);
        Assert.Equal(60f, lineSteps.ClampedPercent);

        circle.Unmount(arena);
        lineSteps.Unmount(arena);
    }

    [Fact]
    public void AntResult_AntSkeleton_AndAntWatermark_RenderIllustrationsPulseAndMultiLineTiles()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var animations = new AnimationController();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();

        using var scope = scheduler.EnterScope();
        var theme = ThemeEngine.Resolve();

        // Result 404 vector illustration
        var result = new AntResult
        {
            Status = AntResultStatus.Status404,
            Title = "404",
            SubTitle = "Sorry, the page you visited does not exist."
        };
        result.Mount(arena, root);
        result.ApplyTheme(arena, in theme, cache);
        Assert.True(VectorPathTable.For(arena).TryGet(arena, result.IllustrationNode, out var illSpec));
        Assert.Equal(2, illSpec!.Layers.Length);

        // Skeleton active pulse animation + swap to content when Loading=false
        var skeleton = new AntSkeleton
        {
            Loading = true,
            Active = true,
            Avatar = true,
            ParagraphRows = 4,
            Animations = animations,
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                _ = c.CreateTextBefore(p, b, "Loaded Content");
            }
        };
        skeleton.Mount(arena, root);
        skeleton.ApplyTheme(arena, in theme, cache);
        Assert.True(animations.HasActiveKeyframeAnimation(skeleton.RootNode));

        skeleton.Loading = false;
        scheduler.FlushFrame();
        Assert.False(animations.HasActiveKeyframeAnimation(skeleton.RootNode));

        // Watermark multi-line tiles
        var watermark = new AntWatermark
        {
            Lines = ["WowUI", "Confidential"],
            Rotate = -22f,
            Rows = 2,
            Columns = 2,
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                _ = c.CreateTextBefore(p, b, "Protected Document");
            }
        };
        watermark.Mount(arena, root);
        watermark.ApplyTheme(arena, in theme, cache);

        result.Unmount(arena);
        skeleton.Unmount(arena);
        watermark.Unmount(arena);
    }
}
