using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class AntdDataDisplayBatch1Tests
{
    [Fact]
    public void AntAvatar_AvatarGroup_AndAntEmpty_RenderVectorAndOverflow()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();

        using var scope = scheduler.EnterScope();

        var group = new AntAvatarGroup
        {
            MaxCount = 2,
            Items =
            [
                new AntAvatarItem("a", Text: "A"),
                new AntAvatarItem("b", Text: "B"),
                new AntAvatarItem("c", Text: "C"),
                new AntAvatarItem("d", Text: "D")
            ]
        };
        group.Mount(arena, root);
        group.ApplyTheme(arena, in theme, cache);
        Assert.Equal(2, group.OverflowCount);

        var empty = new AntEmpty { ImagePreset = AntEmptyImagePreset.Default };
        empty.Mount(arena, root);
        empty.ApplyTheme(arena, in theme, cache);
        Assert.True(VectorPathTable.For(arena).TryGet(arena, empty.ImageNode, out var spec));
        Assert.Equal(2, spec!.Layers.Length);

        group.Unmount(arena);
        empty.Unmount(arena);
    }

    [Fact]
    public void AntDescriptions_AntStatistic_AndCountdown_FormatAndPackRows()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();
        var clock = new FakeClock();

        using var scope = scheduler.EnterScope();

        var desc = new AntDescriptions
        {
            Title = "Order Info",
            Column = 3,
            Bordered = true,
            Items =
            [
                new AntDescriptionItem("k1", "User", "Joe", Span: 1),
                new AntDescriptionItem("k2", "Plan", "Pro", Span: 2),
                new AntDescriptionItem("k3", "Address", "Shanghai", Span: 3)
            ]
        };
        desc.Mount(arena, root);
        desc.ApplyTheme(arena, in theme, cache);
        Assert.Equal(2, desc.RowCount);

        var stat = new AntStatistic
        {
            Title = "Active Users",
            Value = 112893.456m,
            Precision = 2
        };
        stat.Mount(arena, root);
        stat.ApplyTheme(arena, in theme, cache);
        Assert.Equal("112,893.46", stat.FormattedValue);

        var finished = false;
        var countdown = new AntStatisticCountdown
        {
            Title = "Countdown",
            Duration = TimeSpan.FromSeconds(10),
            TimeProvider = clock,
            OnFinish = () => finished = true
        };
        countdown.Mount(arena, root);
        countdown.ApplyTheme(arena, in theme, cache);
        Assert.Equal("00:00:10", countdown.FormattedRemaining);

        clock.AdvanceSeconds(4);
        countdown.Refresh();
        Assert.Equal("00:00:06", countdown.FormattedRemaining);
        Assert.False(finished);

        clock.AdvanceSeconds(10);
        countdown.Refresh();
        Assert.Equal("00:00:00", countdown.FormattedRemaining);
        Assert.True(finished);

        desc.Unmount(arena);
        stat.Unmount(arena);
        countdown.Unmount(arena);
    }

    [Fact]
    public void AntSegmented_AntTimeline_AntCollapse_AndAntCarousel_HandleStateAndNavigation()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();

        using var scope = scheduler.EnterScope();

        // Segmented with keyboard skipping disabled item
        var seg = new AntSegmented
        {
            Options =
            [
                new AntSegmentedOption("day", "Daily"),
                new AntSegmentedOption("week", "Weekly", Disabled: true),
                new AntSegmentedOption("month", "Monthly")
            ]
        };
        var segNode = seg.Mount(arena, root);
        seg.ApplyTheme(arena, in theme, cache);
        Assert.Equal("day", seg.SelectedValue);
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, segNode) { KeyCode = (int)VirtualKey.Right });
        scheduler.FlushFrame();
        Assert.Equal("month", seg.SelectedValue);

        // Timeline reverse + pending
        var timeline = new AntTimeline
        {
            Mode = AntTimelineMode.Alternate,
            Reverse = true,
            Pending = "Deploying...",
            Items =
            [
                new AntTimelineItem("1", "Created", Color: "green"),
                new AntTimelineItem("2", "Testing", Color: "blue")
            ]
        };
        timeline.Mount(arena, root);
        timeline.ApplyTheme(arena, in theme, cache);
        Assert.Equal(3, timeline.DisplayItemCount);

        // Collapse accordion mode
        var collapse = new AntCollapse
        {
            Accordion = true,
            Items =
            [
                new AntCollapseItem("p1", "Panel 1", "Body 1"),
                new AntCollapseItem("p2", "Panel 2", "Body 2")
            ]
        };
        collapse.Mount(arena, root);
        collapse.ApplyTheme(arena, in theme, cache);
        collapse.ToggleKey("p1");
        Assert.Equal(["p1"], collapse.ActiveKeys);
        collapse.ToggleKey("p2");
        Assert.Equal(["p2"], collapse.ActiveKeys);

        // Carousel deterministic autoplay
        var carousel = new AntCarousel
        {
            Autoplay = true,
            AutoplaySpeedMs = 1000,
            Arrows = true,
            Slides =
            [
                new AntCarouselSlide("s1", "Slide 1"),
                new AntCarouselSlide("s2", "Slide 2"),
                new AntCarouselSlide("s3", "Slide 3")
            ]
        };
        carousel.Mount(arena, root);
        carousel.ApplyTheme(arena, in theme, cache);
        Assert.Equal(0, carousel.CurrentIndex);
        carousel.AdvanceAutoplay(2500);
        Assert.Equal(2, carousel.CurrentIndex);
        carousel.Next();
        Assert.Equal(0, carousel.CurrentIndex); // infinite wrap

        seg.Unmount(arena);
        timeline.Unmount(arena);
        collapse.Unmount(arena);
        carousel.Unmount(arena);
    }

    private sealed class FakeClock : TimeProvider
    {
        private long _ticks = 100_000_000L;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void AdvanceSeconds(double seconds) => _ticks += (long)(seconds * TimeSpan.TicksPerSecond);
    }
}
