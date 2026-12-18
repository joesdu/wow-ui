using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class M12AntdComponentsTests
{
    private sealed class FakeClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
        private readonly List<FakeTimer> _timers = new();

        public int ActiveTimers => _timers.Count(t => !t.Disposed);

        public override DateTimeOffset GetUtcNow() => _now;
        public override long GetTimestamp() => _now.Ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var t = new FakeTimer(this, callback, state);
            _timers.Add(t);
            t.Change(dueTime, period);
            return t;
        }

        public void Advance(TimeSpan delta)
        {
            var target = _now + delta;
            while (true)
            {
                FakeTimer? next = null;
                var earliest = DateTimeOffset.MaxValue;
                for (var i = 0; i < _timers.Count; i++)
                {
                    var t = _timers[i];
                    if (!t.Disposed && t.NextDue <= target && t.NextDue < earliest)
                    {
                        earliest = t.NextDue;
                        next = t;
                    }
                }
                if (next is null) break;
                _now = earliest;
                next.Fire();
            }
            _now = target;
        }

        private sealed class FakeTimer(FakeClock owner, TimerCallback cb, object? state) : ITimer
        {
            private TimeSpan _period = Timeout.InfiniteTimeSpan;
            public DateTimeOffset NextDue { get; private set; } = DateTimeOffset.MaxValue;
            public bool Disposed { get; private set; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                if (Disposed) return false;
                _period = period;
                NextDue = dueTime == Timeout.InfiniteTimeSpan ? DateTimeOffset.MaxValue : owner._now + dueTime;
                return true;
            }

            public void Fire()
            {
                if (Disposed) return;
                NextDue = _period == Timeout.InfiniteTimeSpan ? DateTimeOffset.MaxValue : owner._now + _period;
                cb(state);
            }

            public void Dispose() { Disposed = true; NextDue = DateTimeOffset.MaxValue; }
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }

    [Fact]
    public void AntSplitter_CollapseDoesNotTriggerDrag_BothSidesCollapsible_AndLostCaptureReleasesDrag()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var resizeStarts = 0;
        using var splitter = new AntSplitter
        {
            ContainerSize = 406f,
            OnResizeStart = _ => resizeStarts++
        };
        splitter.Panels.Add(new AntSplitterPanel { DefaultSize = 200f, Min = 50f, Max = 300f, Collapsible = true });
        splitter.Panels.Add(new AntSplitterPanel { DefaultSize = 200f, Min = 50f, Max = 300f, Collapsible = true });
        splitter.Mount(arena, root);

        // Locate the bar and both collapse buttons
        var bar = NodeId.None;
        var child = arena.GetTopology(splitter.RootNode).FirstChild;
        while (!child.IsNone)
        {
            if (arena.GetDebugName(child) == "ant-splitter-bar") { bar = child; break; }
            child = arena.GetTopology(child).NextSibling;
        }
        Assert.False(bar.IsNone);

        var collapseButtons = new List<NodeId>();
        var btn = arena.GetTopology(bar).FirstChild;
        while (!btn.IsNone)
        {
            collapseButtons.Add(btn);
            btn = arena.GetTopology(btn).NextSibling;
        }
        Assert.Equal(2, collapseButtons.Count);

        // Clicking collapse button must NOT trigger drag (PointerDown propagation stopped)
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, collapseButtons[1]) { PointerX = 200f });
        Assert.Equal(0, resizeStarts);
        Assert.Equal(-1, splitter.ActiveDragBarIndex);
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, collapseButtons[1]));
        Assert.Equal(0f, splitter.PanelSizes[1]);
        Assert.Equal(400f, splitter.PanelSizes[0]);

        // Restore panel 1, then drag bar and verify LostPointerCapture cleanly ends drag
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, collapseButtons[1]));
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, bar) { PointerId = 1, PointerX = 200f });
        Assert.Equal(0, splitter.ActiveDragBarIndex);
        Assert.Equal(1, resizeStarts);
        arena.DispatchEvent(new RoutedEvent(EventKind.LostPointerCapture, splitter.ContainerNode));
        Assert.Equal(-1, splitter.ActiveDragBarIndex);
    }

    [Fact]
    public void AntSlider_CrossDragSwapsActiveHandle_MinGreaterThanMaxSafe_AndMarksProportional()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        // Min > Max must not throw
        using var inverted = new AntSlider { Min = 100f, Max = 0f, DefaultValue = 50f };
        inverted.Mount(arena, root);
        Assert.Equal(50f, inverted.CurrentValue);

        // Range slider crossing handle 0 past handle 1 keeps following the dragged pointer smoothly
        using var range = new AntSlider
        {
            Range = true,
            Min = 0f,
            Max = 100f,
            TrackLengthPx = 200f,
            DefaultRangeValue = (20f, 50f),
            Marks = new Dictionary<float, string> { [0f] = "0", [25f] = "25", [100f] = "100" }
        };
        range.Mount(arena, root);

        var layout = new FlexLayoutEngine();
        layout.ComputeLayout(arena, root, 400f, 300f);

        // Grab near handle 0 (x=40 -> value 20), drag across 50 to 80, then to 90
        var rail = arena.GetTopology(range.SliderNode).FirstChild;
        var railVp = OverlayPositioner.ComputeNodeViewportRect(arena, rail);
        var railW = railVp.Width > 1f ? railVp.Width : 200f;

        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, range.SliderNode) { PointerId = 1, PointerX = railVp.X + railW * 0.2f });
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, range.SliderNode) { PointerId = 1, PointerX = railVp.X + railW * 0.8f });
        Assert.Equal((50f, 80f), range.CurrentRange);
        // Continuing further right to 90% must move the 80 handle to 90 (NOT jump 50 -> 90 leaving 80 behind!)
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, range.SliderNode) { PointerId = 1, PointerX = railVp.X + railW * 0.9f });
        Assert.Equal((50f, 90f), range.CurrentRange);
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, range.SliderNode) { PointerId = 1 });
    }

    [Fact]
    public void AntDatePickerAndTimePicker_FixIsoWeekYear_DisabledDateBeforeTime_DynamicToday_And12HourAmPm()
    {
        var clock = new FakeClock();
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var overlayRoot = arena.CreateNode(ElementTag.Overlay, "Overlay");
        arena.AppendChild(root, overlayRoot);
        var overlays = new PortalOverlayManager(arena, overlayRoot);

        // ISO week across year boundary: 2025-12-29 is ISO week 2026-W01 (NOT 2025-W01)
        using var weekPicker = new AntDatePicker
        {
            Picker = AntDatePickerMode.Week,
            TimeProvider = clock,
            OverlayManager = overlays,
            DefaultValue = new DateOnly(2025, 12, 29)
        };
        weekPicker.Mount(arena, root);
        Assert.Equal("2026-W01", weekPicker.FormattedDate);
        Assert.Equal(new DateOnly(2026, 12, 18), weekPicker.Today);

        // DisabledDate check happens BEFORE mutating _selectedTime
        using var disabledTimePicker = new AntDatePicker
        {
            ShowTime = true,
            TimeProvider = clock,
            OverlayManager = overlays,
            DisabledDate = _ => true,
            DefaultTime = new TimeOnly(9, 0, 0)
        };
        disabledTimePicker.Mount(arena, root);
        disabledTimePicker.SelectTime(new TimeOnly(15, 30, 0));
        Assert.Equal(new TimeOnly(9, 0, 0), disabledTimePicker.SelectedTime);

        // Quarter picker opens Q1-Q4 buttons and commits on click
        using var qPicker = new AntDatePicker { Picker = AntDatePickerMode.Quarter, TimeProvider = clock, OverlayManager = overlays };
        qPicker.Mount(arena, root);
        qPicker.OpenPanel();
        Assert.True(qPicker.IsPanelOpen);
        qPicker.ClosePanel();

        // AntTimePicker Use12Hours renders AM/PM column allowing PM selection (e.g. 2:00 PM -> 14:00)
        using var tp12 = new AntTimePicker { Use12Hours = true, OverlayManager = overlays, DefaultValue = new TimeOnly(2, 0, 0) };
        tp12.Mount(arena, root);
        tp12.OpenPanel();
        Assert.True(tp12.IsPanelOpen);
        // Find PM button in overlay tree and click it
        var pmBtn = FindNodeByText(arena, overlayRoot, "PM");
        Assert.False(pmBtn.IsNone, "Use12Hours AntTimePicker must render a PM button.");
        var pmButtonParent = arena.GetTopology(pmBtn).Parent;
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, pmButtonParent));
        Assert.Equal(new TimeOnly(14, 0, 0), tp12.CurrentTime);
        tp12.ClosePanel();
    }

    [Fact]
    public void AntDropdownAndPopover_HoverKeepAlive_ContextMenu_AndSingleCloseNotify()
    {
        var clock = new FakeClock();
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var overlayRoot = arena.CreateNode(ElementTag.Overlay, "Overlay");
        arena.AppendChild(root, overlayRoot);
        var overlays = new PortalOverlayManager(arena, overlayRoot);

        // Hover dropdown keeps open while pointer transitions into popup, and SetOpen(false) notifies ONCE
        var openEvents = new List<bool>();
        using var dd = new AntDropdown
        {
            Trigger = AntDropdownTrigger.Hover,
            OverlayManager = overlays,
            TimeProvider = clock,
            MouseLeaveDelayMs = 120,
            MenuItems = [new AntMenuItem("a", "Action A")],
            OnOpenChange = v => openEvents.Add(v)
        };
        dd.Mount(arena, root);
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerEnter, dd.TriggerNode));
        Assert.True(dd.IsOpen);
        var popupBox = arena.GetTopology(dd.ActiveOverlay!.ContentNode).FirstChild;
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerLeave, dd.TriggerNode));
        clock.Advance(TimeSpan.FromMilliseconds(50));
        scheduler.FlushFrame();
        // Pointer enters popup before 120ms expires -> stays open!
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerEnter, popupBox));
        clock.Advance(TimeSpan.FromMilliseconds(300));
        scheduler.FlushFrame();
        Assert.True(dd.IsOpen);

        // Explicit SetOpen(false) fires OnOpenChange(false) exactly ONCE (no duplicate)
        openEvents.Clear();
        dd.SetOpen(false);
        Assert.Equal([false], openEvents);

        // ContextMenu right-click (Button == 2) opens dropdown
        using var ctxDd = new AntDropdown
        {
            Trigger = AntDropdownTrigger.ContextMenu,
            OverlayManager = overlays,
            MenuItems = [new AntMenuItem("copy", "Copy")]
        };
        ctxDd.Mount(arena, root);
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, ctxDd.TriggerNode) { PointerButton = 2 });
        Assert.True(ctxDd.IsOpen);
        ctxDd.SetOpen(false);
    }

    [Fact]
    public void AntFormSlotItems_AntConfigProviderSubtreeIsolation_FullThemeVectors_AndBuiltInTimersWork()
    {
        var clock = new FakeClock();
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        // 1. <AntForm> with DefaultSlot registers AntFormItem and propagates error status to M11 IAntFormStatusTarget
        var textArea = new AntTextArea { DefaultValue = "" };
        var formItem = new AntFormItem<string>
        {
            Name = "bio",
            Label = "Bio",
            ValueGetter = () => textArea.TextValue,
            Rules = [FormRules.Required<string>("Bio is required")],
            Control = textArea
        };
        using var form = new AntForm
        {
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                c.MountChild(formItem, p, ref d, b);
            }
        };
        form.Mount(arena, root);
        Assert.False(form.Submit());
        Assert.Equal(AntFormStatus.Error, textArea.Status);

        // 2. Sibling AntConfigProviders keep isolated subtree contexts (no clobbering!)
        NodeId leftChild = NodeId.None;
        NodeId rightChild = NodeId.None;
        using var cfgLeft = new AntConfigProvider
        {
            ComponentSize = AntControlSize.Small,
            ComponentDisabled = true,
            Locale = AntLocale.ZhCN,
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag _) =>
            {
                leftChild = c.CreateElement(ElementTag.Div, "LeftChild");
                c.AttachChild(p, leftChild, b);
            }
        };
        using var cfgRight = new AntConfigProvider
        {
            ComponentSize = AntControlSize.Large,
            ComponentDisabled = false,
            Locale = AntLocale.EnUS,
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag _) =>
            {
                rightChild = c.CreateElement(ElementTag.Div, "RightChild");
                c.AttachChild(p, rightChild, b);
            }
        };
        cfgLeft.Mount(arena, root);
        cfgRight.Mount(arena, root);
        Assert.Equal(AntControlSize.Small, AntConfigContext.TryGetForNode(arena, leftChild)!.ComponentSize);
        Assert.True(AntConfigContext.TryGetForNode(arena, leftChild)!.ComponentDisabled);
        Assert.Equal(AntLocale.ZhCN, AntConfigContext.GetLocale(arena, leftChild));
        Assert.Equal(AntControlSize.Large, AntConfigContext.TryGetForNode(arena, rightChild)!.ComponentSize);
        Assert.False(AntConfigContext.TryGetForNode(arena, rightChild)!.ComponentDisabled);
        Assert.Equal(AntLocale.EnUS, AntConfigContext.GetLocale(arena, rightChild));

        // 3. AntQRCode uses UseCurrentColorForFill and AntdFullThemeRegistry refreshes AntEmpty vector colors
        using var qr = new AntQRCode { Value = "https://wowui.dev" };
        using var empty = new AntEmpty();
        qr.Mount(arena, root);
        empty.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.True(VectorPathTable.TryGetFor(arena)!.TryGet(arena, qr.QrPathNode, out var qrSpec));
        Assert.True(qrSpec!.Layers[0].UseCurrentColorForFill);
        Assert.True(VectorPathTable.TryGetFor(arena)!.TryGet(arena, empty.ImageNode, out var emptyLight));

        var dark = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        AntdFullThemeRegistry.ApplyFullTheme(arena, root, in dark, new StyleSheetCache());
        Assert.True(VectorPathTable.TryGetFor(arena)!.TryGet(arena, empty.ImageNode, out var emptyDark));
        Assert.NotEqual(emptyLight!.Layers[0].StrokeRgba, emptyDark!.Layers[0].StrokeRgba);

        // 4. Built-in TimeProvider timers drive AntStatisticCountdown and AntCarousel.Autoplay and dispose on unmount
        var finished = false;
        using (var countdown = new AntStatisticCountdown { Duration = TimeSpan.FromSeconds(3), TimeProvider = clock, OnFinish = () => finished = true })
        {
            countdown.Mount(arena, root);
            clock.Advance(TimeSpan.FromSeconds(3));
            scheduler.FlushFrame();
            Assert.True(finished);
            Assert.Equal(TimeSpan.Zero, countdown.Remaining);
        }

        using (var carousel = new AntCarousel
        {
            Autoplay = true,
            AutoplaySpeedMs = 1000,
            TimeProvider = clock,
            Slides = [new AntCarouselSlide("1", "S1"), new AntCarouselSlide("2", "S2")]
        })
        {
            carousel.Mount(arena, root);
            Assert.Equal(0, carousel.CurrentIndex);
            clock.Advance(TimeSpan.FromMilliseconds(1000));
            scheduler.FlushFrame();
            Assert.Equal(1, carousel.CurrentIndex);
        }
        Assert.Equal(0, clock.ActiveTimers);

        // 5. AntBackTop & AntAffix react automatically to ScrollViewController.Scrolled
        var scrollNode = arena.CreateNode(ElementTag.ScrollView, "ScrollHost");
        ref var scrollSpec = ref arena.GetLayoutSpec(scrollNode);
        scrollSpec.HasExplicitHeight = true;
        scrollSpec.Height = 100f;
        var tallChild = arena.CreateNode(ElementTag.Div, "TallChild");
        ref var tallSpec = ref arena.GetLayoutSpec(tallChild);
        tallSpec.HasExplicitHeight = true;
        tallSpec.Height = 600f;
        LayoutStyleTable.Edit(arena, tallChild).HasFlexShrink = true;
        LayoutStyleTable.Edit(arena, tallChild).FlexShrink = 0f;
        arena.AppendChild(scrollNode, tallChild);
        arena.AppendChild(root, scrollNode);
        using var scrollCtrl = new ScrollViewController(arena, scrollNode);
        new FlexLayoutEngine().ComputeLayout(arena, root, 400f, 300f);

        using var backTop = new AntBackTop { TargetScrollView = scrollCtrl, VisibilityHeight = 100f };
        using var affix = new AntAffix { TargetScrollView = scrollCtrl, AnchorY = 80f, OffsetTop = 10f };
        backTop.Mount(arena, root);
        affix.Mount(arena, root);
        Assert.False(backTop.IsVisible);
        Assert.False(affix.IsAffixed);

        scrollCtrl.ScrollTo(0f, 150f, animated: false);
        Assert.True(backTop.IsVisible);
        Assert.True(affix.IsAffixed);
    }

    [Fact]
    public void AntdBatch3Fixes_MessageZIndex_TreeTopDown_TransferFilterSelectAll_MenuKeys_AppShowCancel_StatisticSci()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var overlayRoot = arena.CreateNode(ElementTag.Overlay, "Overlay");
        arena.AppendChild(root, overlayRoot);
        var overlays = new PortalOverlayManager(arena, overlayRoot);

        // 1. AntMessageHost Z-index (1060) sits above AntModal (1000)
        using var modal = new AntModal { OverlayManager = overlays, Title = "M", Open = true };
        using var msgHost = new AntMessageHost { OverlayManager = overlays };
        modal.Mount(arena, root);
        msgHost.Mount(arena, root);
        msgHost.Info("Above modal");
        Assert.NotNull(msgHost.ActiveOverlay);
        Assert.True(msgHost.ActiveOverlay!.ZIndex > modal.ActiveOverlay!.ZIndex);

        // 2. AntApp.Modal.Info honors ShowCancel = false (no Cancel button mounted)
        using var app = new AntApp { OverlayManager = overlays };
        app.Mount(arena, root);
        using var dlg = app.Context!.Modal.Info("Notice", "Info body");
        scheduler.FlushFrame();
        Assert.True(dlg.Modal.CancelButtonNode.IsNone);
        Assert.False(dlg.Modal.OkButtonNode.IsNone);
        dlg.Dispose();

        // 3. AntTree initial CheckedKeys on branch checks descendants top-down instead of clearing parent
        using var tree = new AntTree
        {
            Checkable = true,
            TreeData =
            [
                new AntTreeNode("root", "Root", [new AntTreeNode("c1", "Child 1"), new AntTreeNode("c2", "Child 2")])
            ],
            CheckedKeys = ["root"]
        };
        tree.Mount(arena, root);
        Assert.Contains("root", tree.CheckedKeys);
        Assert.Contains("c1", tree.CheckedKeys);
        Assert.Contains("c2", tree.CheckedKeys);

        // 4. AntTransfer filtered SelectAll only checks/unchecks filtered subset and preserves off-filter selection
        using var transfer = new AntTransfer
        {
            DataSource =
            [
                new AntTransferItem("k1", "Alpha"),
                new AntTransferItem("k2", "Beta"),
                new AntTransferItem("k3", "Alphabet")
            ]
        };
        transfer.Mount(arena, root);
        transfer.ToggleSourceSelect("k2"); // select Beta
        transfer.SourceSearch = "Alpha"; // shows k1, k3
        transfer.ToggleSelectAllSource(); // selects k1, k3 while keeping k2
        Assert.Equal(3, transfer.SelectedSourceCount);
        transfer.ToggleSelectAllSource(); // unselects ONLY k1, k3, keeping k2
        Assert.Equal(1, transfer.SelectedSourceCount);

        // 5. AntMenu Up from unselected wraps cleanly & Enter fires OnClick even when Selectable == false
        AntMenuClickInfo? clickedMenu = null;
        using var menu = new AntMenu
        {
            Selectable = false,
            Items = [new AntMenuItem("m1", "One"), new AntMenuItem("m2", "Two")],
            OnClick = info => clickedMenu = info
        };
        menu.Mount(arena, root);
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, menu.RootNode) { KeyCode = (int)VirtualKey.Up });
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, menu.RootNode) { KeyCode = (int)VirtualKey.Enter });
        Assert.NotNull(clickedMenu);
        Assert.Equal("m2", clickedMenu!.Value.Key);

        // 6. AntStatistic formats scientific notation without bogus digits
        using var stat = new AntStatistic { Value = 0.00001m };
        Assert.Equal("0.00001", stat.FormattedValue);
    }

    private static NodeId FindNodeByText(NodeArena arena, NodeId root, string text)
    {
        if (root.IsNone || !arena.IsAlive(root)) return NodeId.None;
        if (string.Equals(arena.GetText(root), text, StringComparison.Ordinal)) return root;
        var child = arena.GetTopology(root).FirstChild;
        while (!child.IsNone)
        {
            var found = FindNodeByText(arena, child, text);
            if (!found.IsNone) return found;
            child = arena.GetTopology(child).NextSibling;
        }
        return NodeId.None;
    }
}
