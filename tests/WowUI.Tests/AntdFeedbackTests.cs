using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Controllable-clock unit and theme-matrix tests for M7-04 Ant Design Feedback components
/// (<see cref="AntModal"/>, <see cref="AntMessageHost"/>/<see cref="AntMessage"/>,
/// <see cref="AntNotificationHost"/>/<see cref="AntNotification"/>, <see cref="AntTooltip"/>,
/// <see cref="AntPopover"/>, and <see cref="AntSpin"/>).
/// </summary>
public sealed class AntdFeedbackTests
{
    private static readonly ResolvedTheme LightTheme = ThemeEngine.Resolve();

    private static readonly ResolvedTheme DarkTheme = ThemeEngine.Resolve(new ThemeConfig
    {
        Algorithms = [ThemeAlgorithm.Dark]
    });

    private static readonly ResolvedTheme DarkCompactTheme = ThemeEngine.Resolve(new ThemeConfig
    {
        Algorithms = [ThemeAlgorithm.Dark, ThemeAlgorithm.Compact]
    });

    private static readonly ResolvedTheme ReducedMotionTheme = ThemeEngine.Resolve(new ThemeConfig
    {
        Token = new SeedTokenPatch { Motion = false }
    });

    private sealed class ControllableClock : TimeProvider
    {
        private sealed class FakeTimer : ITimer
        {
            private readonly ControllableClock _clock;
            private readonly TimerCallback _callback;
            private readonly object? _state;
            private bool _disposed;

            public long DueTimestamp;
            public bool Armed;

            public FakeTimer(ControllableClock clock, TimerCallback callback, object? state, TimeSpan dueTime)
            {
                _clock = clock;
                _callback = callback;
                _state = state;
                Change(dueTime, Timeout.InfiniteTimeSpan);
            }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                if (_disposed)
                {
                    return false;
                }
                if (dueTime == Timeout.InfiniteTimeSpan)
                {
                    Armed = false;
                    return true;
                }
                DueTimestamp = _clock._nowTicks + Math.Max(0L, dueTime.Ticks);
                Armed = true;
                return true;
            }

            public void FireIfDue(long nowTicks)
            {
                if (_disposed || !Armed || nowTicks < DueTimestamp)
                {
                    return;
                }
                Armed = false;
                _callback(_state);
            }

            public void Dispose()
            {
                _disposed = true;
                Armed = false;
                _clock._timers.Remove(this);
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }

        private readonly List<FakeTimer> _timers = new();
        private long _nowTicks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _nowTicks;

        public int ActiveTimerCount => _timers.Count;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new FakeTimer(this, callback, state, dueTime);
            _timers.Add(timer);
            return timer;
        }

        public void Advance(TimeSpan delta)
        {
            _nowTicks += delta.Ticks;
            // Snapshot to tolerate timer callbacks disposing or scheduling timers.
            var snapshot = _timers.ToArray();
            for (var i = 0; i < snapshot.Length; i++)
            {
                snapshot[i].FireIfDue(_nowTicks);
            }
        }
    }

    [Fact]
    public void AntModal_BackdropSlotsConfirmLoadingMaskClosableEscapeFocusAndThemes_WorkWithZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        var triggerBtn = arena.CreateNode(ElementTag.Button, "OpenTrigger");
        arena.SetTabIndex(triggerBtn, 0);
        arena.AppendChild(host, triggerBtn);

        var focus = new FocusManager(arena);
        using var overlays = PortalOverlayManager.Create(arena, host, focus);
        var baseline = arena.ActiveCount;
        var cache = new StyleSheetCache();
        var layout = new FlexLayoutEngine();

        focus.Focus(triggerBtn, FocusOrigin.Keyboard);

        var okCount = 0;
        var cancelCount = 0;
        AntModal modal;
        using (scheduler.EnterScope())
        {
            modal = new AntModal
            {
                OverlayManager = overlays,
                Title = "Confirm Deployment",
                BodyText = "Proceed to deploy v1.0?",
                OkText = "Deploy",
                CancelText = "Abort",
                Closable = true,
                MaskClosable = false,
                Keyboard = false,
                ConfirmLoading = true,
                OnOk = () => okCount++,
                OnCancel = () => cancelCount++
            };
            modal.Mount(arena, host);
        }

        modal.ApplyTheme(arena, in LightTheme, cache);

        // Open modal via reactive property
        using (scheduler.EnterScope())
        {
            modal.Open = true;
            scheduler.FlushFrame();
        }
        layout.ComputeLayout(arena, host, 960f, 540f);

        Assert.NotNull(modal.ActiveOverlay);
        Assert.True(modal.ActiveOverlay!.ShowBackdrop);
        Assert.Equal("Confirm Deployment", arena.GetText(modal.TitleNode));
        Assert.Equal("Deploy...", arena.GetText(modal.OkButtonNode));
        Assert.Equal("Abort", arena.GetText(modal.CancelButtonNode));
        Assert.False(modal.CloseButtonNode.IsNone);
        Assert.Equal(LightTheme.Alias.ColorBgElevated.Packed, StyleResolver.GetComputedStyle(arena, modal.DialogNode).BackgroundRgba);

        // ConfirmLoading blocks OK click
        arena.DispatchEvent(modal.OkButtonNode, EventKind.Click);
        Assert.Equal(0, okCount);

        using (scheduler.EnterScope())
        {
            modal.ConfirmLoading = false;
            scheduler.FlushFrame();
        }
        Assert.Equal("Deploy", arena.GetText(modal.OkButtonNode));
        arena.DispatchEvent(modal.OkButtonNode, EventKind.Click);
        Assert.Equal(1, okCount);

        // MaskClosable = false blocks backdrop click; Keyboard = false ignores Escape
        Assert.Equal(OverlayPointerOutcome.Blocked, overlays.ProcessPointerDown(5f, 5f));
        Assert.True(modal.Open);
        Assert.False(overlays.HandleKeyDown(VirtualKey.Escape));
        Assert.True(modal.Open);

        // Enabling Keyboard = true lets Escape dismiss modal & restore focus!
        using (scheduler.EnterScope())
        {
            modal.Keyboard = true;
            scheduler.FlushFrame();
        }
        Assert.True(overlays.HandleKeyDown(VirtualKey.Escape));
        using (scheduler.EnterScope()) { scheduler.FlushFrame(); }
        Assert.False(modal.Open);
        Assert.Null(modal.ActiveOverlay);
        Assert.Equal(1, cancelCount);
        Assert.Equal(triggerBtn, focus.FocusedNode);

        // Reopen with MaskClosable = true and dismiss via backdrop click
        using (scheduler.EnterScope())
        {
            modal.MaskClosable = true;
            modal.Open = true;
            scheduler.FlushFrame();
        }
        layout.ComputeLayout(arena, host, 960f, 540f);
        Assert.Equal(OverlayPointerOutcome.Dismissed, overlays.ProcessPointerDown(5f, 5f));
        using (scheduler.EnterScope()) { scheduler.FlushFrame(); }
        Assert.False(modal.Open);
        Assert.Equal(2, cancelCount);

        // Dark & Dark+Compact themes + ModalTokenPatch while open
        using (scheduler.EnterScope())
        {
            modal.Open = true;
            scheduler.FlushFrame();
        }
        modal.ApplyTheme(arena, in DarkTheme, cache);
        Assert.Equal(DarkTheme.Alias.ColorBgElevated.Packed, StyleResolver.GetComputedStyle(arena, modal.DialogNode).BackgroundRgba);

        var customModalPatch = new ModalTokenPatch { ContentBg = ColorRgba.FromHex("#1A1A2E") };
        modal.ApplyTheme(arena, in DarkCompactTheme, cache, in customModalPatch);
        Assert.Equal(ColorRgba.FromHex("#1A1A2E").Packed, StyleResolver.GetComputedStyle(arena, modal.DialogNode).BackgroundRgba);

        // Unmounting while open closes portal cleanly with 0 leaks!
        modal.Unmount(arena);
        modal.Dispose();
        Assert.Equal(0, overlays.Count);
        Assert.Equal(baseline, arena.ActiveCount);
    }

    [Fact]
    public void AntMessage_QueueMaxCountControllableClockAutoDismissManualCloseAndThemes_WorkWithZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        using var overlays = PortalOverlayManager.Create(arena, host);
        var baseline = arena.ActiveCount;
        var clock = new ControllableClock();
        var cache = new StyleSheetCache();

        AntMessageHost msgHost;
        using (scheduler.EnterScope())
        {
            msgHost = new AntMessageHost
            {
                OverlayManager = overlays,
                TimeProvider = clock,
                MaxCount = 2,
                DefaultDuration = TimeSpan.FromSeconds(3)
            };
            msgHost.Mount(arena, host);
        }
        msgHost.ApplyTheme(arena, in LightTheme, cache);
        var message = new AntMessage(msgHost);

        var closed = new List<string>();
        AntMessageHandle h1;
        AntMessageHandle h2;
        AntMessageHandle h3;
        using (scheduler.EnterScope())
        {
            h1 = message.Info("First", onClose: () => closed.Add("First"));
            h2 = message.Success("Second", duration: TimeSpan.FromSeconds(2), onClose: () => closed.Add("Second"));
            // MaxCount = 2 evicts h1 immediately
            h3 = message.Error("Third", duration: TimeSpan.FromSeconds(5), onClose: () => closed.Add("Third"));
        }

        Assert.False(h1.IsOpen);
        Assert.True(h2.IsOpen);
        Assert.True(h3.IsOpen);
        Assert.Equal(2, msgHost.ActiveCount);
        Assert.Equal(["First"], closed);
        Assert.NotNull(msgHost.ActiveOverlay);

        var notice2 = msgHost.GetNoticeNode(h2.Id);
        var pill2 = arena.GetTopology(notice2).FirstChild;
        Assert.Equal(LightTheme.Alias.ColorBgElevated.Packed, StyleResolver.GetComputedStyle(arena, pill2).BackgroundRgba);

        // Advance 1.9s -> h2 still open; +0.2s -> h2 auto-dismisses via controllable TimeProvider!
        using (scheduler.EnterScope())
        {
            clock.Advance(TimeSpan.FromMilliseconds(1900));
            scheduler.FlushFrame();
        }
        Assert.True(h2.IsOpen);

        using (scheduler.EnterScope())
        {
            clock.Advance(TimeSpan.FromMilliseconds(200));
            scheduler.FlushFrame();
        }
        Assert.False(h2.IsOpen);
        Assert.True(h3.IsOpen);
        Assert.Equal(1, msgHost.ActiveCount);

        // Dark & Dark+Compact themes
        msgHost.ApplyTheme(arena, in DarkTheme, cache);
        var pill3 = arena.GetTopology(msgHost.GetNoticeNode(h3.Id)).FirstChild;
        Assert.Equal(DarkTheme.Alias.ColorBgElevated.Packed, StyleResolver.GetComputedStyle(arena, pill3).BackgroundRgba);

        var msgPatch = new MessageTokenPatch { ContentBg = ColorRgba.FromHex("#242424") };
        msgHost.ApplyTheme(arena, in DarkCompactTheme, cache, in msgPatch);
        Assert.Equal(ColorRgba.FromHex("#242424").Packed, StyleResolver.GetComputedStyle(arena, pill3).BackgroundRgba);

        // Manual close handle dismisses h3 & closes portal completely
        h3.Close();
        Assert.False(h3.IsOpen);
        Assert.Equal(0, msgHost.ActiveCount);
        Assert.Null(msgHost.ActiveOverlay);
        Assert.Equal(0, clock.ActiveTimerCount);
        Assert.Equal(["First", "Second", "Third"], closed);

        // Loading & Warning convenience APIs + Unmount cleanup
        using (scheduler.EnterScope())
        {
            _ = message.Warning("Watch out");
            _ = message.Loading("Syncing...", duration: TimeSpan.Zero);
        }
        Assert.Equal(2, msgHost.ActiveCount);

        msgHost.Unmount(arena);
        msgHost.Dispose();
        Assert.Equal(0, clock.ActiveTimerCount);
        Assert.Equal(0, overlays.Count);
        Assert.Equal(baseline, arena.ActiveCount);
    }

    [Fact]
    public void AntNotification_FourCornersCloseButtonControllableClockAndThemes_WorkWithZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        using var overlays = PortalOverlayManager.Create(arena, host);
        var baseline = arena.ActiveCount;
        var clock = new ControllableClock();
        var cache = new StyleSheetCache();

        AntNotificationHost notifHost;
        using (scheduler.EnterScope())
        {
            notifHost = new AntNotificationHost
            {
                OverlayManager = overlays,
                TimeProvider = clock,
                ViewportRect = new LayoutRect(0f, 0f, 1280f, 720f),
                DefaultDuration = TimeSpan.FromSeconds(4)
            };
            notifHost.Mount(arena, host);
        }
        notifHost.ApplyTheme(arena, in LightTheme, cache);
        var notification = new AntNotification(notifHost);

        AntNotificationHandle tr, tl, br, bl;
        using (scheduler.EnterScope())
        {
            tr = notification.Success("Saved", "Profile updated", AntNotificationPlacement.TopRight);
            tl = notification.Info("Heads up", "New release", AntNotificationPlacement.TopLeft, duration: TimeSpan.FromSeconds(2));
            br = notification.Warning("Disk Low", "10% remaining", AntNotificationPlacement.BottomRight, duration: TimeSpan.Zero);
            bl = notification.Error("Failed", "Retry later", AntNotificationPlacement.BottomLeft);
        }

        Assert.Equal(4, notifHost.ActiveCount);
        Assert.Equal(1, notifHost.GetCornerCount(AntNotificationPlacement.TopRight));
        Assert.Equal(1, notifHost.GetCornerCount(AntNotificationPlacement.TopLeft));
        Assert.Equal(1, notifHost.GetCornerCount(AntNotificationPlacement.BottomRight));
        Assert.Equal(1, notifHost.GetCornerCount(AntNotificationPlacement.BottomLeft));

        // Verify corner fixed-edge anchoring
        var trOverlay = notifHost.GetCornerOverlay(AntNotificationPlacement.TopRight)!;
        var blOverlay = notifHost.GetCornerOverlay(AntNotificationPlacement.BottomLeft)!;
        var trExt = LayoutStyleTable.GetStyle(arena, trOverlay.ContentNode);
        var blExt = LayoutStyleTable.GetStyle(arena, blOverlay.ContentNode);
        Assert.True(trExt.InsetTop.IsPixels && trExt.InsetRight.IsPixels && trExt.InsetBottom.IsAuto);
        Assert.True(blExt.InsetBottom.IsPixels && blExt.InsetLeft.IsPixels && blExt.InsetTop.IsAuto);

        // Close TopRight via its close button click
        var trCloseBtn = notifHost.GetCloseButtonNode(tr.Id);
        Assert.False(trCloseBtn.IsNone);
        arena.DispatchEvent(trCloseBtn, EventKind.Click);
        Assert.False(tr.IsOpen);
        Assert.Equal(0, notifHost.GetCornerCount(AntNotificationPlacement.TopRight));
        Assert.Null(notifHost.GetCornerOverlay(AntNotificationPlacement.TopRight));

        // Controllable clock auto-dismisses TopLeft at 2s; BottomRight (Duration=Zero) stays sticky!
        using (scheduler.EnterScope())
        {
            clock.Advance(TimeSpan.FromSeconds(2.1));
            scheduler.FlushFrame();
        }
        Assert.False(tl.IsOpen);
        Assert.True(br.IsOpen);
        Assert.True(bl.IsOpen);

        using (scheduler.EnterScope())
        {
            clock.Advance(TimeSpan.FromSeconds(2.5));
            scheduler.FlushFrame();
        }
        Assert.False(bl.IsOpen);
        Assert.True(br.IsOpen);
        Assert.Equal(1, notifHost.ActiveCount);

        // Dark & Compact themes on active card
        notifHost.ApplyTheme(arena, in DarkTheme, cache);
        Assert.Equal(DarkTheme.Alias.ColorBgElevated.Packed, StyleResolver.GetComputedStyle(arena, notifHost.GetCardNode(br.Id)).BackgroundRgba);

        notifHost.ApplyTheme(arena, in DarkCompactTheme, cache);
        Assert.Equal(NotificationToken.FromAlias(DarkCompactTheme.Alias).PaddingHorizontal, StyleResolver.GetComputedStyle(arena, notifHost.GetCardNode(br.Id)).Padding.Left);

        notifHost.Unmount(arena);
        notifHost.Dispose();
        Assert.Equal(0, clock.ActiveTimerCount);
        Assert.Equal(0, overlays.Count);
        Assert.Equal(baseline, arena.ActiveCount);
    }

    [Fact]
    public void AntTooltip_HoverFocusDelays12PlacementsAutoFlipAndThemes_WorkWithZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        using var overlays = PortalOverlayManager.Create(arena, host);
        var baseline = arena.ActiveCount;
        var clock = new ControllableClock();
        var cache = new StyleSheetCache();
        var layout = new FlexLayoutEngine();

        NodeId targetBtn = NodeId.None;
        AntTooltip tooltip;
        using (scheduler.EnterScope())
        {
            tooltip = new AntTooltip
            {
                OverlayManager = overlays,
                TimeProvider = clock,
                Title = "Copy to clipboard",
                Placement = OverlayPlacement.Top,
                MouseEnterDelay = TimeSpan.FromMilliseconds(150),
                MouseLeaveDelay = TimeSpan.FromMilliseconds(100),
                ViewportRect = new LayoutRect(0f, 0f, 800f, 400f),
                DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                {
                    targetBtn = ctx.CreateElement(ElementTag.Button, "TooltipTarget");
                    arena.SetText(targetBtn, "Hover me");
                    arena.SetTabIndex(targetBtn, 0);
                    StyleResolver.SetInlineStyle(arena, targetBtn, new StyleDeclaration { Width = 100f, Height = 32f });
                    ctx.AttachChild(parent, targetBtn, before);
                }
            };
            tooltip.Mount(arena, host);
        }

        // Anchor placed near top edge (y=4) so Placement.Top auto-flips to OverlayPlacement.Bottom!
        StyleResolver.SetInlineStyle(arena, tooltip.RootNode, new StyleDeclaration
        {
            Margin = new EdgeInsets(4f, 0f, 0f, 120f)
        });
        tooltip.ApplyTheme(arena, in LightTheme, cache);
        layout.ComputeLayout(arena, host, 800f, 400f);

        // PointerEnter -> respects MouseEnterDelay (150ms)
        arena.DispatchEvent(tooltip.RootNode, EventKind.PointerEnter);
        using (scheduler.EnterScope())
        {
            clock.Advance(TimeSpan.FromMilliseconds(100));
            scheduler.FlushFrame();
        }
        Assert.False(tooltip.Open);

        using (scheduler.EnterScope())
        {
            clock.Advance(TimeSpan.FromMilliseconds(60));
            scheduler.FlushFrame();
        }
        Assert.True(tooltip.Open);
        Assert.NotNull(tooltip.ActiveOverlay);
        Assert.NotNull(tooltip.LastPlacementResult);
        Assert.True(tooltip.LastPlacementResult!.Value.WasFlipped);
        Assert.Equal(OverlayPlacement.Bottom, tooltip.LastPlacementResult.Value.ResolvedPlacement);

        // Dark spotlight tooltip background in Light theme
        var lightTooltipStyle = StyleResolver.GetComputedStyle(arena, tooltip.TooltipNode);
        Assert.Equal(LightTheme.Alias.ColorBgSpotlight.Packed, lightTooltipStyle.BackgroundRgba);
        Assert.Equal(LightTheme.Alias.ColorTextLightSolid.Packed, lightTooltipStyle.TextColorRgba);

        // Verify all 12 placements reposition cleanly without throwing
        for (var p = 0; p < 12; p++)
        {
            tooltip.Placement = (OverlayPlacement)p;
            Assert.NotNull(tooltip.LastPlacementResult);
        }

        // PointerLeave -> respects MouseLeaveDelay (100ms)
        arena.DispatchEvent(tooltip.RootNode, EventKind.PointerLeave);
        using (scheduler.EnterScope())
        {
            clock.Advance(TimeSpan.FromMilliseconds(50));
            scheduler.FlushFrame();
        }
        Assert.True(tooltip.Open);

        using (scheduler.EnterScope())
        {
            clock.Advance(TimeSpan.FromMilliseconds(60));
            scheduler.FlushFrame();
        }
        Assert.False(tooltip.Open);
        Assert.Null(tooltip.ActiveOverlay);

        // Focus on nested target button opens tooltip via capture listener
        tooltip.MouseEnterDelay = TimeSpan.Zero;
        tooltip.MouseLeaveDelay = TimeSpan.Zero;
        arena.DispatchEvent(new RoutedEvent(EventKind.Focus, targetBtn, bubbles: false));
        using (scheduler.EnterScope()) { scheduler.FlushFrame(); }
        Assert.True(tooltip.Open);

        // Dark & Compact themes
        tooltip.ApplyTheme(arena, in DarkTheme, cache);
        Assert.Equal(DarkTheme.Alias.ColorBgSpotlight.Packed, StyleResolver.GetComputedStyle(arena, tooltip.TooltipNode).BackgroundRgba);
        tooltip.ApplyTheme(arena, in DarkCompactTheme, cache);
        Assert.Equal(TooltipToken.FromAlias(DarkCompactTheme.Alias).BorderRadius, StyleResolver.GetComputedStyle(arena, tooltip.TooltipNode).BorderRadius);

        tooltip.Unmount(arena);
        tooltip.Dispose();
        Assert.Equal(0, clock.ActiveTimerCount);
        Assert.Equal(0, overlays.Count);
        Assert.Equal(baseline, arena.ActiveCount);
    }

    [Fact]
    public void AntPopover_ClickHoverTriggersSlotsClickOutsideEscapeAndThemes_WorkWithZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        using var overlays = PortalOverlayManager.Create(arena, host);
        var baseline = arena.ActiveCount;
        var clock = new ControllableClock();
        var cache = new StyleSheetCache();
        var layout = new FlexLayoutEngine();

        var openEvents = new List<bool>();
        var innerClicks = 0;
        NodeId innerBtn = NodeId.None;

        AntPopover popover;
        using (scheduler.EnterScope())
        {
            popover = new AntPopover
            {
                OverlayManager = overlays,
                TimeProvider = clock,
                Trigger = AntPopoverTrigger.Click,
                Title = "Quick Actions",
                Placement = OverlayPlacement.BottomLeft,
                ViewportRect = new LayoutRect(0f, 0f, 800f, 500f),
                PopupWidth = 220f,
                PopupHeight = 100f,
                OnOpenChange = v => openEvents.Add(v),
                DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                {
                    var btn = ctx.CreateElement(ElementTag.Button, "PopoverTriggerBtn");
                    arena.SetText(btn, "Actions");
                    StyleResolver.SetInlineStyle(arena, btn, new StyleDeclaration { Width = 90f, Height = 32f });
                    ctx.AttachChild(parent, btn, before);
                },
                ContentSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                {
                    innerBtn = ctx.CreateElement(ElementTag.Button, "PopoverInnerAction");
                    arena.SetText(innerBtn, "Run");
                    arena.AddEventListener(innerBtn, EventKind.Click, _ => innerClicks++);
                    ctx.AttachChild(parent, innerBtn, before);
                }
            };
            popover.Mount(arena, host);
        }

        popover.ApplyTheme(arena, in LightTheme, cache);
        layout.ComputeLayout(arena, host, 800f, 500f);

        // Click opens popover
        arena.DispatchEvent(popover.RootNode, EventKind.Click);
        using (scheduler.EnterScope()) { scheduler.FlushFrame(); }
        layout.ComputeLayout(arena, host, 800f, 500f);

        Assert.True(popover.Open);
        Assert.NotNull(popover.ActiveOverlay);
        Assert.Equal("Quick Actions", arena.GetText(popover.TitleNode));
        Assert.True(arena.IsAlive(innerBtn));
        Assert.Equal(LightTheme.Alias.ColorBgElevated.Packed, StyleResolver.GetComputedStyle(arena, popover.PopoverCardNode).BackgroundRgba);

        // Clicking inside popover returns ContentHit (does NOT swallow or close!) and executes inner button
        var rect = popover.LastPlacementResult!.Value.PopupRect;
        Assert.Equal(OverlayPointerOutcome.ContentHit, overlays.ProcessPointerDown(rect.X + 10f, rect.Y + 10f));
        Assert.True(popover.Open);
        arena.DispatchEvent(innerBtn, EventKind.Click);
        Assert.Equal(1, innerClicks);

        // Click outside dismisses popover & fires OnOpenChange(false)
        Assert.Equal(OverlayPointerOutcome.Dismissed, overlays.ProcessPointerDown(750f, 450f));
        using (scheduler.EnterScope()) { scheduler.FlushFrame(); }
        Assert.False(popover.Open);
        Assert.Null(popover.ActiveOverlay);
        Assert.Equal([true, false], openEvents);

        // Reopen and dismiss via Escape
        arena.DispatchEvent(popover.RootNode, EventKind.Click);
        using (scheduler.EnterScope()) { scheduler.FlushFrame(); }
        Assert.True(popover.Open);
        Assert.True(overlays.HandleKeyDown(VirtualKey.Escape));
        using (scheduler.EnterScope()) { scheduler.FlushFrame(); }
        Assert.False(popover.Open);

        // Hover trigger mode with controllable clock
        popover.Trigger = AntPopoverTrigger.Hover;
        popover.MouseEnterDelay = TimeSpan.FromMilliseconds(80);
        popover.MouseLeaveDelay = TimeSpan.FromMilliseconds(80);
        arena.DispatchEvent(popover.RootNode, EventKind.PointerEnter);
        using (scheduler.EnterScope())
        {
            clock.Advance(TimeSpan.FromMilliseconds(100));
            scheduler.FlushFrame();
        }
        Assert.True(popover.Open);

        // Dark & Compact themes
        popover.ApplyTheme(arena, in DarkTheme, cache);
        Assert.Equal(DarkTheme.Alias.ColorBgElevated.Packed, StyleResolver.GetComputedStyle(arena, popover.PopoverCardNode).BackgroundRgba);
        popover.ApplyTheme(arena, in DarkCompactTheme, cache);
        Assert.Equal(PopoverToken.FromAlias(DarkCompactTheme.Alias).InnerPadding, StyleResolver.GetComputedStyle(arena, popover.PopoverCardNode).Padding.Top);

        popover.Unmount(arena);
        popover.Dispose();
        Assert.Equal(0, clock.ActiveTimerCount);
        Assert.Equal(0, overlays.Count);
        Assert.Equal(baseline, arena.ActiveCount);
    }

    [Fact]
    public void AntSpin_KeyframesAnimationRespectsSeedMotionSizesTipContentOverlayAndThemes_WorkWithZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        var baseline = arena.ActiveCount;
        var cache = new StyleSheetCache();
        var layout = new FlexLayoutEngine();
        var animations = new AnimationController();
        animations.AttachToArena(arena);

        AntSpin spin;
        NodeId wrappedContent = NodeId.None;
        using (scheduler.EnterScope())
        {
            spin = new AntSpin
            {
                AnimationController = animations,
                Spinning = true,
                Size = AntSpinSize.Default,
                Tip = "Loading data...",
                DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                {
                    wrappedContent = ctx.CreateElement(ElementTag.Div, "SpinWrappedContent");
                    StyleResolver.SetInlineStyle(arena, wrappedContent, new StyleDeclaration { Width = 240f, Height = 120f });
                    ctx.AttachChild(parent, wrappedContent, before);
                }
            };
            spin.Mount(arena, host);
        }

        spin.ApplyTheme(arena, in LightTheme, cache);
        layout.ComputeLayout(arena, host, 400f, 300f);

        // Active @keyframes rotation driven by AnimationController
        Assert.True(spin.IsAnimating);
        Assert.Equal(1, animations.ActiveKeyframeCount);
        Assert.Equal("Loading data...", arena.GetText(spin.TipNode));
        Assert.Equal(0.5f, StyleResolver.GetComputedStyle(arena, spin.ContentContainerNode).Opacity);
        Assert.False(spin.OverlayNode.IsNone);
        Assert.True(arena.IsAlive(wrappedContent));

        // 300ms / 1200ms = 90 deg; +300ms = 180 deg (linear 0->360)
        animations.Advance(arena, 300.0);
        Assert.InRange(StyleResolver.GetCompositorTransform(arena, spin.IndicatorNode).RotationDeg, 89.5f, 90.5f);
        animations.Advance(arena, 300.0);
        Assert.InRange(StyleResolver.GetCompositorTransform(arena, spin.IndicatorNode).RotationDeg, 179.5f, 180.5f);

        // Size variants: Small (14px) and Large (32px)
        using (scheduler.EnterScope())
        {
            spin.Size = AntSpinSize.Small;
            scheduler.FlushFrame();
        }
        StyleResolver.ResolveDirtyTree(arena, spin.RootNode);
        Assert.Equal(14f, StyleResolver.GetComputedStyle(arena, spin.IndicatorNode).Width);

        using (scheduler.EnterScope())
        {
            spin.Size = AntSpinSize.Large;
            scheduler.FlushFrame();
        }
        StyleResolver.ResolveDirtyTree(arena, spin.RootNode);
        Assert.Equal(32f, StyleResolver.GetComputedStyle(arena, spin.IndicatorNode).Width);

        // Respects SeedToken.Motion = false -> stops rotation cleanly!
        spin.ApplyTheme(arena, in ReducedMotionTheme, cache);
        Assert.False(spin.IsAnimating);
        Assert.Equal(0, animations.ActiveKeyframeCount);
        Assert.Equal(0f, StyleResolver.GetCompositorTransform(arena, spin.IndicatorNode).RotationDeg);

        // Re-enabling motion via Dark & Dark+Compact themes resumes rotation
        spin.ApplyTheme(arena, in DarkTheme, cache);
        Assert.True(spin.IsAnimating);
        Assert.Equal(DarkTheme.Alias.ColorPrimary.Packed, StyleResolver.GetComputedStyle(arena, spin.TipNode).TextColorRgba);

        var spinPatch = new SpinTokenPatch { DotSizeLG = 40f };
        spin.ApplyTheme(arena, in DarkCompactTheme, cache, in spinPatch);
        Assert.Equal(40f, StyleResolver.GetComputedStyle(arena, spin.IndicatorNode).Width);

        // Spinning = false removes dimmed overlay & restores full opacity & stops animation
        using (scheduler.EnterScope())
        {
            spin.Spinning = false;
            scheduler.FlushFrame();
        }
        StyleResolver.ResolveDirtyTree(arena, spin.RootNode);
        Assert.False(spin.IsAnimating);
        Assert.Equal(0, animations.ActiveKeyframeCount);
        Assert.True(spin.OverlayNode.IsNone);
        Assert.Equal(1f, StyleResolver.GetComputedStyle(arena, spin.ContentContainerNode).Opacity);

        // FeedbackThemeRegistry registers all 6 feedback component types
        var coordinator = new ThemeSwitchCoordinator();
        FeedbackThemeRegistry.RegisterFeedbackComponents(coordinator);
        Assert.Equal(6, coordinator.RegisteredComponentTypeCount);

        spin.Unmount(arena);
        spin.Dispose();
        Assert.Equal(0, animations.ActiveKeyframeCount);
        Assert.Equal(baseline, arena.ActiveCount);
    }
}
