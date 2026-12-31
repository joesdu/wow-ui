using System.Xml.Linq;
using WowUI.AntDesign.Mobile;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Demo.Mobile;
using WowUI.Demo.Mobile.Pages;
using WowUI.Layout;
using WowUI.Mobile;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile.Android;
using WowUI.Platform.Mobile.Ios;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Comprehensive unit and integration tests for Milestone M14-02:
/// verifies <c>WowUI.Demo.Mobile</c> decoupling from desktop <c>WowUI.AntDesign</c>,
/// <see cref="AdmThemeToken"/> / <see cref="AdmConfigProvider"/> subtree isolation,
/// and all 8 categories / 69 official Ant Design Mobile v5 components with zero node leaks.
/// </summary>
public sealed class AntdMobileTests
{
    private static readonly ResolvedTheme LightTheme = AdmThemeRegistry.ResolveLightTheme();
    private static readonly ResolvedTheme DarkTheme = AdmThemeRegistry.ResolveDarkTheme();

    private static readonly float[] PanelAnchors = [100f, 300f, 520f];

    private sealed class FakeTimeProvider : TimeProvider
    {
        private sealed class FakeTimer : ITimer
        {
            private readonly FakeTimeProvider _owner;
            private readonly TimerCallback _callback;
            private readonly object? _state;
            private bool _disposed;

            public long DueTicks;
            public bool Armed;

            public FakeTimer(FakeTimeProvider owner, TimerCallback callback, object? state, TimeSpan dueTime)
            {
                _owner = owner;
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

                DueTicks = _owner._nowTicks + Math.Max(0L, dueTime.Ticks);
                Armed = true;
                return true;
            }

            public void FireIfDue(long nowTicks)
            {
                if (_disposed || !Armed || nowTicks < DueTicks)
                {
                    return;
                }

                Armed = false;
                _callback(_state);
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                Armed = false;
                _owner._timers.Remove(this);
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }

        private readonly List<FakeTimer> _timers = [];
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
            var snapshot = _timers.ToArray();
            for (var i = 0; i < snapshot.Length; i++)
            {
                snapshot[i].FireIfDue(_nowTicks);
            }
        }
    }

    // =========================================================================
    // 1. Demo.Mobile Decoupling & Native MobileShowcaseApp Integration
    // =========================================================================

    [Fact]
    public void DemoMobile_HasZeroReferenceToDesktopAntDesign_AndRendersNativeMobileShowcaseApp()
    {
        var repoRoot = LocateRepositoryRoot();
        var mobileCsprojPath = Path.Combine(repoRoot, "samples", "WowUI.Demo.Mobile", "WowUI.Demo.Mobile.csproj");
        Assert.True(File.Exists(mobileCsprojPath), $"Expected mobile project file at '{mobileCsprojPath}'.");

        var doc = XDocument.Load(mobileCsprojPath);
        var projectRefs = doc
            .Descendants("ProjectReference")
            .Select(static e => e.Attribute("Include")?.Value ?? string.Empty)
            .ToArray();

        Assert.DoesNotContain(projectRefs, static r => r.EndsWith("WowUI.AntDesign.csproj", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(projectRefs, static r => r.EndsWith("WowUI.Demo.Shared.csproj", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(projectRefs, static r => r.EndsWith("WowUI.AntDesign.Mobile.csproj", StringComparison.OrdinalIgnoreCase));

        // Android host: render, tap "+1 Reactive Click", tap "Switch Theme (T)", verify Dark styles & Dispose
        using (var androidHost = new MobileShowcaseHost(
            TargetPlatformKind.Android,
            new SafeAreaInsets(Top: 32f, Right: 0f, Bottom: 24f, Left: 0f)))
        {
            Assert.IsType<MobileShowcaseApp>(androidHost.App);
            Assert.IsAssignableFrom<IThemeableComponent>(androidHost.App);
            Assert.True(typeof(IThemeableComponent).IsAssignableFrom(typeof(MobileHomePage)));
            Assert.True(typeof(IThemeableComponent).IsAssignableFrom(typeof(MobileChartsPage)));
            Assert.True(typeof(IThemeableComponent).IsAssignableFrom(typeof(MobileControlsPage)));
            Assert.True(typeof(IThemeableComponent).IsAssignableFrom(typeof(MobileDevicePage)));
            Assert.True(typeof(IThemeableComponent).IsAssignableFrom(typeof(MobilePermissionsPage)));
            androidHost.PlatformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
            androidHost.PlatformHost.OnSurfaceCreated(0xA101, physicalWidth: 1236, physicalHeight: 2745, scaleFactor: 3f);

            var lightFrame = androidHost.RenderFrame(forceRender: true);
            Assert.True(lightFrame.DrawCommands > 10, $"Expected >10 draw commands, got {lightFrame.DrawCommands}.");
            Assert.Equal(32f, androidHost.RootPadding.Top);
            Assert.Equal(24f, androidHost.RootPadding.Bottom);
            Assert.Equal(AdmThemeToken.DefaultLight.ColorBox.Packed, androidHost.Pipeline.ClearColorRgba);

            // Verify MobileShowcaseApp's own <style scoped> stylesheet was applied via IThemeableComponent
            // (regression guard: .counter-value 36px, .mobile-shell flex-grow:1 pinning TabBar to bottom).
            var counterNode = FindNodeByText(androidHost.Arena, androidHost.RootNode, "0");
            Assert.False(counterNode.IsNone, "Expected reactive counter '0' text node.");
            Assert.Equal(36f, androidHost.Arena.GetVisualStyle(counterNode).FontSize);
            Assert.Equal(1f, androidHost.Arena.GetLayoutSpec(androidHost.App.RootNode).FlexGrow);
            var homeTabNode = FindNodeByText(androidHost.Arena, androidHost.RootNode, "Home");
            Assert.False(homeTabNode.IsNone, "Expected bottom AdmTabBar 'Home' item.");
            Assert.True(
                androidHost.Arena.GetBoxModel(homeTabNode).BorderBox.Y > 700f,
                $"Expected bottom AdmTabBar pinned near viewport bottom (Y > 700), got Y={androidHost.Arena.GetBoxModel(homeTabNode).BorderBox.Y:F1}.");
            var navBarNode = FindNodeByClass(androidHost.Arena, androidHost.RootNode, CssAtomRegistry.Intern("adm-nav-bar"));
            var tabBarWrapNode = FindNodeByClass(androidHost.Arena, androidHost.RootNode, CssAtomRegistry.Intern("adm-tab-bar-wrap"));
            var tabBarInnerNode = FindNodeByClass(androidHost.Arena, androidHost.RootNode, CssAtomRegistry.Intern("adm-tab-bar"));
            Assert.False(navBarNode.IsNone);
            Assert.False(tabBarWrapNode.IsNone);
            Assert.False(tabBarInnerNode.IsNone);
            var baselineNavBarHeight = androidHost.Arena.GetBoxModel(navBarNode).BorderBox.Height;
            var baselineTabBarWrapHeight = androidHost.Arena.GetBoxModel(tabBarWrapNode).BorderBox.Height;
            var baselineTabBarInnerHeight = androidHost.Arena.GetBoxModel(tabBarInnerNode).BorderBox.Height;
            Assert.Equal(AdmThemeToken.DefaultLight.NavBarHeight, baselineNavBarHeight, precision: 2);
            Assert.Equal(AdmThemeToken.DefaultLight.TabBarHeight, baselineTabBarInnerHeight, precision: 2);

            var plusNode = FindNodeByText(androidHost.Arena, androidHost.RootNode, "+1 Reactive Click");
            Assert.False(plusNode.IsNone, "Expected '+1 Reactive Click' text inside AdmButton.");
            var plusParent = androidHost.Arena.GetTopology(plusNode).Parent;
            Assert.Equal(ElementTag.Button, androidHost.Arena.GetTag(plusParent));

            var plusBox = androidHost.Arena.GetBoxModel(plusNode).BorderBox;
            Assert.True(plusBox.Width > 0f && plusBox.Height > 0f);
            TapPoint(androidHost, pointerId: 1, plusBox.X + (plusBox.Width * 0.5f), plusBox.Y + (plusBox.Height * 0.5f), startMs: 100);
            Assert.Equal(1, androidHost.App.ClickCount.Value);

            var themeNode = FindNodeByText(androidHost.Arena, androidHost.RootNode, "Switch Theme (T)");
            Assert.False(themeNode.IsNone, "Expected 'Switch Theme (T)' button.");
            var themeBox = androidHost.Arena.GetBoxModel(themeNode).BorderBox;
            TapPoint(androidHost, pointerId: 2, themeBox.X + (themeBox.Width * 0.5f), themeBox.Y + (themeBox.Height * 0.5f), startMs: 300);

            Assert.True(androidHost.IsDarkTheme);
            Assert.Contains("Dark", androidHost.App.LiveThemeText.Value, StringComparison.Ordinal);
            Assert.Equal(AdmThemeToken.DefaultDark.ColorBox.Packed, androidHost.Pipeline.ClearColorRgba);

            var darkFrame = androidHost.RenderFrame(forceRender: true);
            Assert.True(darkFrame.DrawCommands > 10);
            var summary = androidHost.GetSummary();
            Assert.Equal(1, summary.ClickCount);
            Assert.True(summary.IsDarkTheme);
            Assert.True(summary.ActiveNodeCount > 10);

            // Adaptive bottom navigation bar: collapses to 0dp when hidden and expands live when system nav bar appears.
            androidHost.PlatformHost.OnSafeAreaChanged(new SafeAreaInsets(Top: 56f, Right: 0f, Bottom: 0f, Left: 0f));
            _ = androidHost.RenderFrame(forceRender: true);
            Assert.Equal(0f, androidHost.RootPadding.Bottom);
            Assert.False(androidHost.App.IsNavBarVisible.Value);
            Assert.Equal("Hidden (0dp)", androidHost.App.NavBarStatusText.Value);
            var tabBottomWhenHidden = androidHost.Arena.GetBoxModel(homeTabNode).BorderBox.Bottom;

            androidHost.PlatformHost.OnSafeAreaChanged(new SafeAreaInsets(Top: 56f, Right: 0f, Bottom: 48f, Left: 0f));
            _ = androidHost.RenderFrame(forceRender: true);
            Assert.Equal(48f, androidHost.RootPadding.Bottom);
            Assert.True(androidHost.App.IsNavBarVisible.Value);
            Assert.Equal("Visible (48dp)", androidHost.App.NavBarStatusText.Value);
            var tabBottomWhenShown = androidHost.Arena.GetBoxModel(homeTabNode).BorderBox.Bottom;
            Assert.True(
                tabBottomWhenHidden - tabBottomWhenShown > 40f,
                $"Expected bottom TabBar to lift by ~48dp when system nav bar appears (hidden={tabBottomWhenHidden:F1}, shown={tabBottomWhenShown:F1}).");

            // Switch to Controls tab, verify interactive controls mount and touch-pan scrolling updates scroll offset on compact viewport.
            var controlsTabNode = FindNodeByText(androidHost.Arena, androidHost.RootNode, "Controls");
            Assert.False(controlsTabNode.IsNone, "Expected 'Controls' tab in bottom AdmTabBar.");
            var controlsTabBox = androidHost.Arena.GetBoxModel(controlsTabNode).BorderBox;
            TapPoint(androidHost, pointerId: 3, controlsTabBox.X + (controlsTabBox.Width * 0.5f), controlsTabBox.Y + (controlsTabBox.Height * 0.5f), startMs: 450);
            _ = androidHost.RenderFrame(forceRender: true);
            Assert.Equal("components", androidHost.App.ActiveTab.Value);
            Assert.False(FindNodeByText(androidHost.Arena, androidHost.RootNode, "GPU Vector Progress").IsNone);
            var controlsBody = FindNodeByClass(androidHost.Arena, androidHost.RootNode, CssAtomRegistry.Intern("page-body"));
            Assert.False(controlsBody.IsNone, "Expected MobileControlsPage .page-body root.");
            Assert.Equal(12f, androidHost.Arena.GetLayoutSpec(controlsBody).Padding.Left);

            // Live Android IME wiring: tapping AdmInput focuses inner <input>, starts IME, shows CJK composing preview, commits, deletes, and submits Enter.
            var imePlaceholder = FindNodeByText(androidHost.Arena, androidHost.RootNode, "Tap to type (English / 中文拼音)...");
            Assert.False(imePlaceholder.IsNone, "Expected AdmInput placeholder on Controls tab.");
            var imeBox = androidHost.Arena.GetBoxModel(imePlaceholder).BorderBox;
            TapPoint(androidHost, pointerId: 30, imeBox.X + 12f, imeBox.Y + (imeBox.Height * 0.5f), startMs: 480);
            _ = androidHost.RenderFrame(forceRender: true);
            var androidIme = Assert.IsType<AndroidImeBridge>(androidHost.PlatformHost.ImeBridge);
            Assert.True(androidIme.IsTextInputActive, "Tapping AdmInput must activate AndroidImeBridge.");
            Assert.True(androidIme.ShowKeyboardRequestCount >= 1);
            var focusedInput = androidHost.Session.Context.Focus.FocusedNode;
            Assert.False(focusedInput.IsNone);
            Assert.Equal(ElementTag.Input, androidHost.Arena.GetTag(focusedInput));
            var focusedInputExt = LayoutStyleTable.GetStyle(androidHost.Arena, focusedInput);
            Assert.Equal(FlexDirection.Row, focusedInputExt.FlexDirection);
            Assert.Equal(AlignItems.Center, focusedInputExt.AlignItems);

            androidIme.SetComposingText("nihao", newCursorPosition: 1);
            _ = androidHost.RenderFrame(forceRender: true);
            Assert.Equal("nihao", androidHost.Arena.GetText(focusedInput));
            Assert.True(FindNodeByText(androidHost.Arena, androidHost.RootNode, "Tap to type (English / 中文拼音)...").IsNone);

            androidIme.CommitText("你好", newCursorPosition: 1);
            TextBaselineAlignment? committedBaseline = null;
            LayoutRect? renderedCaretRect = null;
            var focusedBox = androidHost.Arena.GetBoxModel(focusedInput).ContentBox;
            void CaptureDisplayList(DisplayList dl)
            {
                var cmds = dl.Commands;
                for (var i = 0; i < cmds.Count; i++)
                {
                    var cmd = cmds[i];
                    if (cmd.Kind == DisplayListCommandKind.DrawText && string.Equals(cmd.Text, "你好", StringComparison.Ordinal))
                    {
                        committedBaseline = cmd.TextStyle?.BaselineAlignment;
                    }
                    else if (cmd.Kind == DisplayListCommandKind.DrawRect
                        && cmd.Rect.Width is >= 1f and <= 2.5f
                        && cmd.Rect.Height >= 14f
                        && cmd.Rect.X >= focusedBox.X - 2f
                        && cmd.Rect.X <= focusedBox.Right + 2f
                        && cmd.Rect.Y >= focusedBox.Y - 2f
                        && cmd.Rect.Bottom <= focusedBox.Bottom + 2f)
                    {
                        renderedCaretRect = cmd.Rect;
                    }
                }
            }

            androidHost.Backend.RasterFrameExecuting += CaptureDisplayList;
            try
            {
                _ = androidHost.RenderFrame(forceRender: true);
                androidHost.Backend.Flush();
            }
            finally
            {
                androidHost.Backend.RasterFrameExecuting -= CaptureDisplayList;
            }
            Assert.Equal("你好", androidHost.App.ImeInputText.Value);
            Assert.Equal("你好", androidHost.Arena.GetText(focusedInput));
            Assert.Equal(TextBaselineAlignment.Middle, committedBaseline);
            Assert.True(renderedCaretRect.HasValue, "Expected rendered caret DrawRect inside focused AdmInput.");
            var inputCenterY = focusedBox.Y + (focusedBox.Height * 0.5f);
            var caretCenterY = renderedCaretRect!.Value.Y + (renderedCaretRect.Value.Height * 0.5f);
            Assert.True(
                MathF.Abs(caretCenterY - inputCenterY) <= 0.5f,
                $"Expected caret vertical center ({caretCenterY:F2}) to match input box center ({inputCenterY:F2}).");

            androidIme.DeleteSurroundingText(beforeLength: 1, afterLength: 0);
            _ = androidHost.RenderFrame(forceRender: true);
            Assert.Equal("你", androidHost.App.ImeInputText.Value);

            androidIme.DispatchSpecialKey(VirtualKey.Enter);
            _ = androidHost.RenderFrame(forceRender: true);
            Assert.True(androidHost.App.ToastVisible.Value);
            // Regression: AdmToast (MaskClickable=true by default) must NOT block hits to controls underneath (e.g. AdmTabBar or page content).
            var visibleTabNode = FindNodeByText(androidHost.Arena, androidHost.RootNode, "Home");
            Assert.False(visibleTabNode.IsNone);
            var visibleTabBox = androidHost.Arena.GetBoxModel(visibleTabNode).BorderBox;
            var hitThroughToast = androidHost.Layout.HitTest(
                androidHost.Arena,
                androidHost.RootNode,
                visibleTabBox.X + (visibleTabBox.Width * 0.5f),
                visibleTabBox.Y + (visibleTabBox.Height * 0.5f));
            Assert.False(hitThroughToast.IsNone);
            Assert.True(
                hitThroughToast == visibleTabNode || androidHost.Arena.GetTopology(visibleTabNode).Parent == hitThroughToast,
                $"Expected taps to pass through AdmToast overlay onto 'Home' tab, hit={hitThroughToast} ('{androidHost.Arena.GetText(hitThroughToast)}').");
            Assert.True(androidHost.CanHandleBack);
            Assert.True(androidHost.HandleBackNavigation()); // dismisses Toast without leaving Controls tab
            _ = androidHost.RenderFrame(forceRender: true);
            Assert.False(androidHost.App.ToastVisible.Value);
            Assert.Equal("components", androidHost.App.ActiveTab.Value);
            // When the OS soft keyboard appears (IME inset > 0), bottom AdmTabBar hides instead of floating above the keyboard,
            // and restores cleanly at its fixed 50dp height when the keyboard closes.
            androidIme.OnWindowInsetsKeyboardHeightChanged(347f);
            _ = androidHost.RenderFrame(forceRender: true);
            Assert.True(androidHost.App.IsKeyboardVisible.Value);
            Assert.True(FindNodeByClass(androidHost.Arena, androidHost.RootNode, CssAtomRegistry.Intern("adm-tab-bar")).IsNone);

            androidIme.OnWindowInsetsKeyboardHeightChanged(0f);
            _ = androidHost.RenderFrame(forceRender: true);
            Assert.False(androidHost.App.IsKeyboardVisible.Value);
            tabBarWrapNode = FindNodeByClass(androidHost.Arena, androidHost.RootNode, CssAtomRegistry.Intern("adm-tab-bar-wrap"));
            tabBarInnerNode = FindNodeByClass(androidHost.Arena, androidHost.RootNode, CssAtomRegistry.Intern("adm-tab-bar"));
            Assert.False(tabBarWrapNode.IsNone);
            Assert.False(tabBarInnerNode.IsNone);
            Assert.Equal(baselineTabBarWrapHeight, androidHost.Arena.GetBoxModel(tabBarWrapNode).BorderBox.Height, precision: 2);
            Assert.Equal(baselineTabBarInnerHeight, androidHost.Arena.GetBoxModel(tabBarInnerNode).BorderBox.Height, precision: 2);
            androidIme.EndTextInput();

            // Shrink height so Controls tab overflows and verify upward finger pan scrolls the scroll container.
            androidHost.PlatformHost.OnSurfaceChanged(physicalWidth: 1080, physicalHeight: 1500, scaleFactor: 3f);
            _ = androidHost.RenderFrame(forceRender: true);
            androidHost.DispatchTouch(new TouchPoint(4, 180f, 340f, 1f, TouchPhase.Began), timestampMs: 600);
            androidHost.DispatchTouch(new TouchPoint(4, 180f, 310f, 1f, TouchPhase.Moved), timestampMs: 616);
            androidHost.DispatchTouch(new TouchPoint(4, 180f, 220f, 1f, TouchPhase.Moved), timestampMs: 632);
            androidHost.DispatchTouch(new TouchPoint(4, 180f, 220f, 1f, TouchPhase.Ended), timestampMs: 650);
            _ = androidHost.RenderFrame(forceRender: true);
            var scrollNode = FindFirstScrollContainer(androidHost.Arena, androidHost.RootNode);
            Assert.False(scrollNode.IsNone, "Expected scrollable content container in MobileShowcaseApp.");
            Assert.True(LayoutStyleTable.GetScrollState(androidHost.Arena, scrollNode).ScrollOffsetY > 0f, "Expected upward touch pan to scroll container downward.");

            // Switch to Permissions tab and verify runtime permission request updates status signal cleanly.
            androidHost.PlatformHost.OnSurfaceChanged(physicalWidth: 1236, physicalHeight: 2745, scaleFactor: 3f);
            _ = androidHost.RenderFrame(forceRender: true);
            var permsTabNode = FindNodeByText(androidHost.Arena, androidHost.RootNode, "Permissions");
            Assert.False(permsTabNode.IsNone, "Expected 'Permissions' tab in bottom AdmTabBar.");
            var permsTabBox = androidHost.Arena.GetBoxModel(permsTabNode).BorderBox;
            TapPoint(androidHost, pointerId: 5, permsTabBox.X + (permsTabBox.Width * 0.5f), permsTabBox.Y + (permsTabBox.Height * 0.5f), startMs: 750);
            _ = androidHost.RenderFrame(forceRender: true);
            Assert.Equal("permissions", androidHost.App.ActiveTab.Value);
            var permsBody = FindNodeByClass(androidHost.Arena, androidHost.RootNode, CssAtomRegistry.Intern("page-body"));
            Assert.False(permsBody.IsNone, "Expected MobilePermissionsPage .page-body root.");
            Assert.Equal(12f, androidHost.Arena.GetLayoutSpec(permsBody).Padding.Left);
            Assert.Equal(MobilePermissionStatus.Granted, androidHost.App.NetworkPerm.Value);
            Assert.Equal(MobilePermissionStatus.NotRequested, androidHost.App.LocationPerm.Value);
            var reqBtn = FindNodeByText(androidHost.Arena, androidHost.RootNode, "Request");
            Assert.False(reqBtn.IsNone, "Expected 'Request' button on Permissions tab.");
            var reqBox = androidHost.Arena.GetBoxModel(reqBtn).BorderBox;
            TapPoint(androidHost, pointerId: 6, reqBox.X + (reqBox.Width * 0.5f), reqBox.Y + (reqBox.Height * 0.5f), startMs: 850);
            _ = androidHost.RenderFrame(forceRender: true);
            Assert.Equal(MobilePermissionStatus.Granted, androidHost.App.NotificationPerm.Value);

            // Switch to Charts tab: verify GPU vector charts (Area/Column/Pie/Gauge) mount and Refresh updates dataset.
            var chartsTabNode = FindNodeByText(androidHost.Arena, androidHost.RootNode, "Charts");
            Assert.False(chartsTabNode.IsNone, "Expected 'Charts' tab in bottom AdmTabBar.");
            var chartsTabBox = androidHost.Arena.GetBoxModel(chartsTabNode).BorderBox;
            TapPoint(androidHost, pointerId: 7, chartsTabBox.X + (chartsTabBox.Width * 0.5f), chartsTabBox.Y + (chartsTabBox.Height * 0.5f), startMs: 950);
            var chartsFrame = androidHost.RenderFrame(forceRender: true);
            Assert.Equal("charts", androidHost.App.ActiveTab.Value);
            var chartsBody = FindNodeByClass(androidHost.Arena, androidHost.RootNode, CssAtomRegistry.Intern("page-body"));
            Assert.False(chartsBody.IsNone, "Expected MobileChartsPage .page-body root.");
            Assert.Equal(12f, androidHost.Arena.GetLayoutSpec(chartsBody).Padding.Left);
            Assert.Equal(baselineNavBarHeight, androidHost.Arena.GetBoxModel(navBarNode).BorderBox.Height, precision: 2);
            Assert.Equal(baselineTabBarWrapHeight, androidHost.Arena.GetBoxModel(tabBarWrapNode).BorderBox.Height, precision: 2);
            Assert.Equal(baselineTabBarInnerHeight, androidHost.Arena.GetBoxModel(tabBarInnerNode).BorderBox.Height, precision: 2);
            Assert.True(chartsFrame.DrawCommands > 40, $"Expected rich chart draw commands (>40), got {chartsFrame.DrawCommands}.");
            Assert.False(FindNodeByText(androidHost.Arena, androidHost.RootNode, "FPS & Throughput Trend (Area)").IsNone);
            var refreshChartBtn = FindNodeByText(androidHost.Arena, androidHost.RootNode, "Refresh Live Dataset");
            Assert.False(refreshChartBtn.IsNone, "Expected 'Refresh Live Dataset' button on Charts tab.");
            var refreshChartBox = androidHost.Arena.GetBoxModel(refreshChartBtn).BorderBox;
            TapPoint(androidHost, pointerId: 8, refreshChartBox.X + (refreshChartBox.Width * 0.5f), refreshChartBox.Y + (refreshChartBox.Height * 0.5f), startMs: 1050);
            _ = androidHost.RenderFrame(forceRender: true);
            Assert.Equal(2, androidHost.App.ChartEpoch.Value);

            // Switch to Device tab: verify Notifications, Foreground Service, Audio, Camera, and Dynamic Launcher Icon.
            var deviceTabNode = FindNodeByText(androidHost.Arena, androidHost.RootNode, "Device");
            Assert.False(deviceTabNode.IsNone, "Expected 'Device' tab in bottom AdmTabBar.");
            var deviceTabBox = androidHost.Arena.GetBoxModel(deviceTabNode).BorderBox;
            TapPoint(androidHost, pointerId: 9, deviceTabBox.X + (deviceTabBox.Width * 0.5f), deviceTabBox.Y + (deviceTabBox.Height * 0.5f), startMs: 1150);
            _ = androidHost.RenderFrame(forceRender: true);
            Assert.Equal("device", androidHost.App.ActiveTab.Value);
            var deviceBody = FindNodeByClass(androidHost.Arena, androidHost.RootNode, CssAtomRegistry.Intern("page-body"));
            Assert.False(deviceBody.IsNone, "Expected MobileDevicePage .page-body root.");
            Assert.Equal(12f, androidHost.Arena.GetLayoutSpec(deviceBody).Padding.Left);
            Assert.Equal(baselineNavBarHeight, androidHost.Arena.GetBoxModel(navBarNode).BorderBox.Height, precision: 2);
            Assert.Equal(baselineTabBarWrapHeight, androidHost.Arena.GetBoxModel(tabBarWrapNode).BorderBox.Height, precision: 2);
            Assert.Equal(baselineTabBarInnerHeight, androidHost.Arena.GetBoxModel(tabBarInnerNode).BorderBox.Height, precision: 2);

            var sendNoticeBtn = FindNodeByText(androidHost.Arena, androidHost.RootNode, "Send Notice");
            Assert.False(sendNoticeBtn.IsNone, "Expected 'Send Notice' button on Device tab.");
            var sendNoticeBox = androidHost.Arena.GetBoxModel(sendNoticeBtn).BorderBox;
            TapPoint(androidHost, pointerId: 10, sendNoticeBox.X + (sendNoticeBox.Width * 0.5f), sendNoticeBox.Y + (sendNoticeBox.Height * 0.5f), startMs: 1250);
            _ = androidHost.RenderFrame(forceRender: true);
            Assert.Equal(1, androidHost.App.SentNotifications.Value);

            var startSvcBtn = FindNodeByText(androidHost.Arena, androidHost.RootNode, "Start Service");
            Assert.False(startSvcBtn.IsNone, "Expected 'Start Service' button on Device tab.");
            var startSvcBox = androidHost.Arena.GetBoxModel(startSvcBtn).BorderBox;
            TapPoint(androidHost, pointerId: 11, startSvcBox.X + (startSvcBox.Width * 0.5f), startSvcBox.Y + (startSvcBox.Height * 0.5f), startMs: 1350);
            _ = androidHost.RenderFrame(forceRender: true);
            Assert.True(androidHost.App.BgServiceRunning.Value);

            var stopSvcBtn = FindNodeByText(androidHost.Arena, androidHost.RootNode, "Stop Service");
            Assert.False(stopSvcBtn.IsNone, "Expected 'Stop Service' button on Device tab.");
            var stopSvcBox = androidHost.Arena.GetBoxModel(stopSvcBtn).BorderBox;
            TapPoint(androidHost, pointerId: 12, stopSvcBox.X + (stopSvcBox.Width * 0.5f), stopSvcBox.Y + (stopSvcBox.Height * 0.5f), startMs: 1450);
            _ = androidHost.RenderFrame(forceRender: true);
            Assert.False(androidHost.App.BgServiceRunning.Value);

            var playAudioBtn = FindNodeByText(androidHost.Arena, androidHost.RootNode, "Play Audio");
            Assert.False(playAudioBtn.IsNone, "Expected 'Play Audio' button on Device tab.");
            var playAudioBox = androidHost.Arena.GetBoxModel(playAudioBtn).BorderBox;
            TapPoint(androidHost, pointerId: 13, playAudioBox.X + (playAudioBox.Width * 0.5f), playAudioBox.Y + (playAudioBox.Height * 0.5f), startMs: 1550);
            _ = androidHost.RenderFrame(forceRender: true);
            Assert.True(androidHost.App.AudioPlaying.Value);

            var stopAudioBtn = FindNodeByText(androidHost.Arena, androidHost.RootNode, "Stop Audio");
            Assert.False(stopAudioBtn.IsNone, "Expected 'Stop Audio' button on Device tab.");
            var stopAudioBox = androidHost.Arena.GetBoxModel(stopAudioBtn).BorderBox;
            TapPoint(androidHost, pointerId: 14, stopAudioBox.X + (stopAudioBox.Width * 0.5f), stopAudioBox.Y + (stopAudioBox.Height * 0.5f), startMs: 1650);
            _ = androidHost.RenderFrame(forceRender: true);
            Assert.False(androidHost.App.AudioPlaying.Value);

            Assert.Contains("Camera", androidHost.App.CameraHardwareText.Value, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(MobileLauncherIconPreset.Blue, androidHost.App.ActiveLauncherIcon.Value);

            // Regression: scrolled hit-testing on Device tab must account for ScrollOffset so tapping 'Emerald'
            // at its scrolled screen position switches the launcher icon instead of mis-clicking 'Open Camera' above it!
            var deviceScrollNode = FindFirstScrollContainer(androidHost.Arena, androidHost.RootNode);
            Assert.False(deviceScrollNode.IsNone);
            var deviceScrollBounds = androidHost.Layout.GetScrollBounds(androidHost.Arena, deviceScrollNode);
            Assert.True(deviceScrollBounds.MaxScrollY > 40f, $"Expected Device tab to overflow vertically (MaxScrollY={deviceScrollBounds.MaxScrollY:F1}).");
            Assert.True(androidHost.Layout.SetScrollOffset(androidHost.Arena, deviceScrollNode, 0f, deviceScrollBounds.MaxScrollY));
            _ = androidHost.RenderFrame(forceRender: true);
            var scrolledOffsetY = LayoutStyleTable.GetScrollState(androidHost.Arena, deviceScrollNode).ScrollOffsetY;
            Assert.True(scrolledOffsetY > 40f);
            var emeraldNode = FindNodeByText(androidHost.Arena, androidHost.RootNode, "Emerald");
            Assert.False(emeraldNode.IsNone, "Expected 'Emerald' launcher icon option on Device tab.");
            var emeraldBox = androidHost.Arena.GetBoxModel(emeraldNode).BorderBox;
            var emeraldScreenX = emeraldBox.X + (emeraldBox.Width * 0.5f);
            var emeraldScreenY = emeraldBox.Y + (emeraldBox.Height * 0.5f) - scrolledOffsetY;
            var cameraStatusBeforeTap = androidHost.App.CameraStatusText.Value;
            TapPoint(androidHost, pointerId: 15, emeraldScreenX, emeraldScreenY, startMs: 1750);
            _ = androidHost.RenderFrame(forceRender: true);
            Assert.Equal(MobileLauncherIconPreset.Emerald, androidHost.App.ActiveLauncherIcon.Value);
            Assert.Equal(cameraStatusBeforeTap, androidHost.App.CameraStatusText.Value);

            var switchResult = androidHost.DeviceService.SwitchLauncherIcon(MobileLauncherIconPreset.Dark);
            Assert.Contains("Dark", switchResult, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(MobileLauncherIconPreset.Dark, androidHost.DeviceService.GetActiveLauncherIcon());
            var camMsg = androidHost.DeviceService.LaunchCameraCapture();
            Assert.Contains("capture", camMsg, StringComparison.OrdinalIgnoreCase);

            // In-place landscape rotation: swaps surface dimensions + landscape cutout while preserving ClickCount, Dark theme, and fixed bar heights.
            androidHost.PlatformHost.AndroidHost!.SetOrientation(MobileOrientation.LandscapeLeft);
            androidHost.PlatformHost.OnSurfaceChanged(physicalWidth: 2745, physicalHeight: 1236, scaleFactor: 3f);
            androidHost.PlatformHost.OnSafeAreaChanged(new SafeAreaInsets(Top: 0f, Right: 0f, Bottom: 0f, Left: 32f));
            _ = androidHost.RenderFrame(forceRender: true);
            Assert.Equal(MobileOrientation.LandscapeLeft, androidHost.PlatformHost.Orientation);
            Assert.Equal(1, androidHost.App.ClickCount.Value);
            Assert.True(androidHost.IsDarkTheme);
            Assert.True(androidHost.App.ChartCanvasWidth.Value > 520f, $"Expected widened landscape chart canvas (>520dp), got {androidHost.App.ChartCanvasWidth.Value}.");
            Assert.Equal(baselineNavBarHeight, androidHost.Arena.GetBoxModel(navBarNode).BorderBox.Height, precision: 2);
            Assert.Equal(baselineTabBarInnerHeight, androidHost.Arena.GetBoxModel(tabBarInnerNode).BorderBox.Height, precision: 2);

            // Predictive Back stack unwinds cleanly: device -> charts -> permissions -> components -> home, then yields to OS (false).
            Assert.True(androidHost.CanHandleBack);
            Assert.True(androidHost.HandleBackNavigation());
            Assert.Equal("charts", androidHost.App.ActiveTab.Value);
            Assert.True(androidHost.HandleBackNavigation());
            Assert.Equal("permissions", androidHost.App.ActiveTab.Value);
            Assert.True(androidHost.HandleBackNavigation());
            Assert.Equal("components", androidHost.App.ActiveTab.Value);
            Assert.True(androidHost.HandleBackNavigation());
            Assert.Equal("home", androidHost.App.ActiveTab.Value);
            Assert.False(androidHost.CanHandleBack);
            Assert.False(androidHost.HandleBackNavigation());
        }

        // iOS host: Dynamic Island safe area + Light/Dark toggle + clean disposal
        using (var iosHost = new MobileShowcaseHost(TargetPlatformKind.IOS))
        {
            iosHost.PlatformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
            iosHost.PlatformHost.OnSurfaceCreated(0xB202, physicalWidth: 1179, physicalHeight: 2556, scaleFactor: 3f);

            var frameLight = iosHost.RenderFrame(forceRender: true);
            Assert.True(frameLight.DrawCommands > 10);
            Assert.Equal(59f, iosHost.RootPadding.Top);
            Assert.False(iosHost.IsDarkTheme);

            iosHost.ToggleTheme();
            var frameDark = iosHost.RenderFrame(forceRender: true);
            Assert.True(frameDark.DrawCommands > 10);
            Assert.True(iosHost.IsDarkTheme);
            Assert.Equal(AdmThemeToken.DefaultDark.ColorBox.Packed, iosHost.Pipeline.ClearColorRgba);
        }
    }

    // =========================================================================
    // 2. AdmThemeToken, AdmThemeTokenPatch, Locales & AdmConfigProvider Isolation
    // =========================================================================

    [Fact]
    public void AdmTokensAndConfigProvider_IsolatesSubtreeContextsSwitchesThemesLocalesAndSafeArea()
    {
        // Verify Light / Dark [DesignToken] palettes and touch-first geometry
        var lightToken = AdmThemeToken.DefaultLight;
        var darkToken = AdmThemeToken.DefaultDark;
        Assert.False(lightToken.IsDark);
        Assert.True(darkToken.IsDark);
        Assert.NotEqual(lightToken.ColorBackground, darkToken.ColorBackground);
        Assert.NotEqual(lightToken.ColorBox, darkToken.ColorBox);
        Assert.NotEqual(lightToken.ColorText, darkToken.ColorText);
        Assert.Equal(44f, lightToken.TouchTargetMin);
        Assert.Equal(44f, lightToken.ButtonHeightMiddle);
        Assert.Equal(52f, lightToken.ButtonHeightLarge);
        Assert.Equal(45f, lightToken.NavBarHeight);
        Assert.Equal(50f, lightToken.TabBarHeight);

        // Verify compile-time generated zero-reflection AdmThemeTokenPatch overrides & deterministic hashing
        var brandPurple = ColorRgba.FromHex("#722ED1");
        var patch = new AdmThemeTokenPatch
        {
            ColorPrimary = brandPurple,
            RadiusM = 14f,
            ButtonHeightLarge = 56f
        };
        Assert.True(patch.HasAnyOverride);
        Assert.NotEqual(default(AdmThemeTokenPatch).GetHash(), patch.GetHash());

        var alias = LightTheme.Alias;
        var patched = AdmThemeToken.FromAlias(in alias, in patch);
        Assert.Equal(brandPurple, patched.ColorPrimary);
        Assert.Equal(14f, patched.RadiusM);
        Assert.Equal(56f, patched.ButtonHeightLarge);

        // Verify coordinator registration for all 15 Roslyn-compiled .wowui mobile components
        var coordinator = new ThemeSwitchCoordinator();
        AdmThemeRegistry.RegisterWowUiComponents(coordinator);
        Assert.Equal(15, coordinator.RegisteredComponentTypeCount);

        // Verify built-in locales
        var zh = AdmLocaleStrings.For(AdmLocale.ZhCN);
        var en = AdmLocaleStrings.For(AdmLocale.EnUS);
        Assert.Equal("确定", zh.Confirm);
        Assert.Equal("Confirm", en.Confirm);
        Assert.Equal("暂无数据", zh.EmptyDescription);
        Assert.Equal("No data", en.EmptyDescription);

        // Verify sibling AdmConfigProvider isolation (theme, locale, and safe-area insets)
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        using var scope = scheduler.EnterScope();
        var baseline = arena.ActiveCount;

        var safeTopA = new AdmSafeArea { Position = AdmSafeAreaPosition.Top };
        var safeBottomA = new AdmSafeArea { Position = AdmSafeAreaPosition.Bottom };
        var emptyA = new AdmEmpty();
        var providerA = new AdmConfigProvider
        {
            Theme = DarkTheme,
            TokenOverride = patch,
            Locale = AdmLocale.EnUS,
            SafeAreaTop = 59f,
            SafeAreaBottom = 34f,
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag d) =>
            {
                ctx.MountChild(safeTopA, parent, ref d);
                ctx.MountChild(safeBottomA, parent, ref d);
                ctx.MountChild(emptyA, parent, ref d);
            }
        };

        var safeTopB = new AdmSafeArea { Position = AdmSafeAreaPosition.Top };
        var emptyB = new AdmEmpty();
        var providerB = new AdmConfigProvider
        {
            Theme = LightTheme,
            Locale = AdmLocale.ZhCN,
            SafeAreaTop = 28f,
            SafeAreaBottom = 16f,
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag d) =>
            {
                ctx.MountChild(safeTopB, parent, ref d);
                ctx.MountChild(emptyB, parent, ref d);
            }
        };

        providerA.Mount(arena, root);
        providerB.Mount(arena, root);
        scheduler.FlushFrame();

        Assert.True(providerA.ProvidedContext.Theme.Alias.Map.IsDark);
        Assert.False(providerB.ProvidedContext.Theme.Alias.Map.IsDark);
        Assert.Equal(brandPurple, providerA.ProvidedContext.ResolvedToken.ColorPrimary);
        Assert.Equal(AdmThemeToken.DefaultPrimary, providerB.ProvidedContext.ResolvedToken.ColorPrimary);

        Assert.Equal(59f, safeTopA.ResolveHeightPx());
        Assert.Equal(34f, safeBottomA.ResolveHeightPx());
        Assert.Equal(28f, safeTopB.ResolveHeightPx());

        Assert.False(FindNodeByText(arena, providerA.RootNode, "No data").IsNone);
        Assert.False(FindNodeByText(arena, providerB.RootNode, "暂无数据").IsNone);

        // Mutating providerA does not bleed into sibling providerB
        providerA.SafeAreaTop = 44f;
        providerA.Locale = AdmLocale.ZhCN;
        providerA.Theme = LightTheme;
        scheduler.FlushFrame();

        Assert.Equal(44f, safeTopA.ResolveHeightPx());
        Assert.Equal(28f, safeTopB.ResolveHeightPx());
        Assert.False(providerA.ProvidedContext.Theme.Alias.Map.IsDark);
        Assert.False(FindNodeByText(arena, providerA.RootNode, "暂无数据").IsNone);

        UnmountAndDispose(providerA, arena);
        UnmountAndDispose(providerB, arena);
        scheduler.FlushFrame();
        Assert.Equal(baseline, arena.ActiveCount);
    }

    // =========================================================================
    // 3. General (2), Layout (6), Navigation (11) Components
    // =========================================================================

    [Fact]
    public void GeneralLayoutAndNavigationComponents_RenderInteractAndUnmountZeroLeak()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var cache = new StyleSheetCache();
        var root = arena.CreateNode(ElementTag.Root, "root");
        using var scope = scheduler.EnterScope();

        var ctx = new AdmConfigContext(theme: LightTheme, locale: AdmLocale.EnUS, safeAreaTop: 47f, safeAreaBottom: 34f, styleCache: cache);
        AdmConfigContext.SetForArena(arena, ctx);
        using var ctxScope = ctx.EnterScope();
        var baseline = arena.ActiveCount;

        // --- General: AdmButton (all fills, sizes, colors, shapes, disabled, loading, click) ---
        var btnClicks = 0;
        var button = new AdmButton
        {
            Text = "Submit",
            Fill = AdmButtonFill.Solid,
            Color = AdmButtonColor.Primary,
            Size = AdmButtonSize.Large,
            Shape = AdmButtonShape.Rounded,
            Block = true,
            OnClick = () => btnClicks++
        };
        var btnNode = button.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.Equal(ElementTag.Button, arena.GetTag(btnNode));

        arena.DispatchEvent(new RoutedEvent(EventKind.Click, btnNode));
        Assert.Equal(1, btnClicks);

        button.Disabled = true;
        scheduler.FlushFrame();
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, btnNode));
        Assert.Equal(1, btnClicks);

        button.Disabled = false;
        button.Loading = true;
        scheduler.FlushFrame();
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, btnNode));
        Assert.Equal(1, btnClicks);

        // Exercise remaining fills/colors/sizes/shapes
        button.Loading = false;
        button.Fill = AdmButtonFill.Outline;
        button.Color = AdmButtonColor.Success;
        button.Size = AdmButtonSize.Mini;
        button.Shape = AdmButtonShape.Rectangular;
        scheduler.FlushFrame();
        button.Fill = AdmButtonFill.None;
        button.Color = AdmButtonColor.Warning;
        button.Size = AdmButtonSize.Small;
        scheduler.FlushFrame();
        button.Color = AdmButtonColor.Danger;
        button.Size = AdmButtonSize.Middle;
        scheduler.FlushFrame();
        button.ApplyTheme(arena, in DarkTheme, cache);
        UnmountAndDispose(button, arena);
        Assert.Equal(baseline, arena.ActiveCount);

        // --- General: AdmIcon (all 30 built-in GPU vector icons + custom SvgXml) ---
        Assert.Equal(30, AdmIconCatalog.AllNames.Count);
        for (var i = 0; i < AdmIconCatalog.AllNames.Count; i++)
        {
            var iconName = AdmIconCatalog.AllNames[i];
            Assert.True(AdmIconCatalog.TryGetSpec(iconName, out var spec), $"Missing vector spec for {iconName}.");
            Assert.NotEmpty(spec.Layers);
            Assert.True(spec.Layers[0].Path.VerbCount > 0, $"Empty VectorPath for {iconName}.");
        }

        var icon = new AdmIcon { Name = AdmIconName.HeartFill, Size = 24f, Color = ColorRgba.FromHex("#FF3141"), Rotate = 15f };
        var iconRoot = icon.Mount(arena, root);
        scheduler.FlushFrame();
        var iconPathNode = FindFirstNodeByTag(arena, iconRoot, ElementTag.Path);
        Assert.False(iconPathNode.IsNone);
        Assert.True(VectorPathTable.For(arena).TryGet(arena, iconPathNode, out var iconSpec));
        Assert.NotNull(iconSpec);
        icon.SvgXml = "<svg viewBox=\"0 0 24 24\"><path d=\"M2 2 L22 22\" /></svg>";
        scheduler.FlushFrame();
        UnmountAndDispose(icon, arena);
        Assert.Equal(baseline, arena.ActiveCount);

        // --- Layout: AdmAutoCenter, AdmDivider, AdmGrid/AdmGridItem, AdmSafeArea, AdmSpace ---
        var autoCenter = new AdmAutoCenter();
        autoCenter.Mount(arena, root);
        scheduler.FlushFrame();
        UnmountAndDispose(autoCenter, arena);

        var divider = new AdmDivider { Text = "Section", ContentPosition = AdmDividerContentPosition.Left, Direction = AdmDividerDirection.Horizontal };
        divider.Mount(arena, root);
        scheduler.FlushFrame();
        divider.ContentPosition = AdmDividerContentPosition.Right;
        divider.Direction = AdmDividerDirection.Vertical;
        scheduler.FlushFrame();
        UnmountAndDispose(divider, arena);

        var gridClicks = 0;
        var gridItem = new AdmGridItem { Span = 2, OnClick = () => gridClicks++ };
        var grid = new AdmGrid
        {
            Columns = 3,
            Gap = 8f,
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                c.MountChild(gridItem, p, ref d);
            }
        };
        var gridNode = grid.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.Equal(LayoutDisplayMode.Grid, LayoutStyleTable.For(arena).Get(arena, gridNode).Display);
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, gridItem.RootNode));
        Assert.Equal(1, gridClicks);
        UnmountAndDispose(grid, arena);

        var safeArea = new AdmSafeArea { Position = AdmSafeAreaPosition.Top };
        safeArea.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.Equal(47f, safeArea.ResolveHeightPx());
        safeArea.InsetPx = 20f;
        Assert.Equal(20f, safeArea.ResolveHeightPx());
        UnmountAndDispose(safeArea, arena);

        var space = new AdmSpace
        {
            Direction = AdmSpaceDirection.Vertical,
            Wrap = true,
            Align = AdmSpaceAlign.Center,
            Justify = AdmSpaceJustify.Between,
            Block = true,
            Gap = 12f
        };
        space.Mount(arena, root);
        scheduler.FlushFrame();
        UnmountAndDispose(space, arena);
        Assert.Equal(baseline, arena.ActiveCount);

        // --- Navigation: AdmNavBar, AdmTabBar/Item, AdmTabs/Pane, AdmCapsuleTabs, AdmJumboTabs, AdmSideBar/Item, AdmIndexBar/Panel ---
        var backClicks = 0;
        var navBar = new AdmNavBar { Title = "Details", Back = "Back", BackIcon = true, OnBack = () => backClicks++ };
        var navNode = navBar.Mount(arena, root);
        scheduler.FlushFrame();
        var backBtn = FindFirstNodeByTag(arena, navNode, ElementTag.Button);
        Assert.False(backBtn.IsNone);
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, backBtn));
        Assert.Equal(1, backClicks);
        UnmountAndDispose(navBar, arena);

        string? selectedTabBarKey = null;
        var tabBarItems = new[]
        {
            new AdmTabBarItem("home", "Home", AdmIconName.AppOutline),
            new AdmTabBarItem("msg", "Messages", AdmIconName.MessageOutline, badge: "5"),
            new AdmTabBarItem("me", "Me", AdmIconName.UserOutline, badgeDot: true)
        };
        var tabBar = new AdmTabBar
        {
            ActiveKey = "home",
            Items = tabBarItems,
            SafeArea = true,
            OnChange = k => selectedTabBarKey = k
        };
        tabBar.Mount(arena, root);
        scheduler.FlushFrame();
        tabBar.SelectItem("msg");
        scheduler.FlushFrame();
        Assert.Equal("msg", tabBar.ActiveKey);
        Assert.Equal("msg", selectedTabBarKey);
        UnmountAndDispose(tabBar, arena);
        for (var i = 0; i < tabBarItems.Length; i++)
        {
            tabBarItems[i].Dispose();
        }

        var standaloneTabBarItem = new AdmTabBarItem("solo", "Solo", AdmIconName.SetOutline) { Active = true };
        standaloneTabBarItem.Mount(arena, root);
        scheduler.FlushFrame();
        UnmountAndDispose(standaloneTabBarItem, arena);

        string? tabSelected = null;
        var tabPanes = new[]
        {
            new AdmTabPane("t1", "Tab 1", "Desc 1", contentFactory: () => Ui.Text("Pane 1")),
            new AdmTabPane("t2", "Tab 2", "Desc 2", contentFactory: () => Ui.Text("Pane 2")),
            new AdmTabPane("t3", "Tab 3", "Disabled", disabled: true)
        };
        var tabs = new AdmTabs { Items = tabPanes, OnChange = k => tabSelected = k };
        tabs.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.Equal("t1", tabs.ActiveKey);
        tabs.SelectTab("t3"); // disabled ignored
        Assert.Equal("t1", tabs.ActiveKey);
        tabs.SelectTab("t2");
        scheduler.FlushFrame();
        Assert.Equal("t2", tabs.ActiveKey);
        Assert.Equal("t2", tabSelected);
        UnmountAndDispose(tabs, arena);

        string? capsuleSelected = null;
        var capsuleTabs = new AdmCapsuleTabs { Items = tabPanes, OnChange = k => capsuleSelected = k };
        capsuleTabs.Mount(arena, root);
        scheduler.FlushFrame();
        capsuleTabs.SelectTab("t2");
        Assert.Equal("t2", capsuleSelected);
        UnmountAndDispose(capsuleTabs, arena);

        string? jumboSelected = null;
        var jumboTabs = new AdmJumboTabs { Items = tabPanes, OnChange = k => jumboSelected = k };
        jumboTabs.Mount(arena, root);
        scheduler.FlushFrame();
        jumboTabs.SelectTab("t2");
        Assert.Equal("t2", jumboSelected);
        UnmountAndDispose(jumboTabs, arena);

        for (var i = 0; i < tabPanes.Length; i++)
        {
            tabPanes[i].Dispose();
        }

        var standalonePane = new AdmTabPane("sp", "Standalone", contentFactory: () => Ui.Text("Body"));
        standalonePane.Mount(arena, root);
        scheduler.FlushFrame();
        UnmountAndDispose(standalonePane, arena);

        string? sideSelected = null;
        var sideItems = new[]
        {
            new AdmSideBarItem("s1", "Fruits", badge: "3"),
            new AdmSideBarItem("s2", "Drinks"),
            new AdmSideBarItem("s3", "Locked", disabled: true)
        };
        var sideBar = new AdmSideBar { Items = sideItems, OnChange = k => sideSelected = k };
        sideBar.Mount(arena, root);
        scheduler.FlushFrame();
        sideBar.SelectItem("s3");
        Assert.Equal("s1", sideBar.ActiveKey);
        sideBar.SelectItem("s2");
        Assert.Equal("s2", sideSelected);
        UnmountAndDispose(sideBar, arena);
        for (var i = 0; i < sideItems.Length; i++)
        {
            sideItems[i].Dispose();
        }

        var standaloneSideItem = new AdmSideBarItem("solo", "Solo") { Active = true };
        standaloneSideItem.Mount(arena, root);
        scheduler.FlushFrame();
        UnmountAndDispose(standaloneSideItem, arena);

        string? indexChanged = null;
        var indexPanels = new[]
        {
            new AdmIndexBarPanel("A", "Section A", "A", () => Ui.Text("Apple")),
            new AdmIndexBarPanel("B", "Section B", "B", () => Ui.Text("Banana"))
        };
        var indexBar = new AdmIndexBar { Panels = indexPanels, OnIndexChange = idx => indexChanged = idx };
        indexBar.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.False(indexBar.ScrollTo("Z"));
        Assert.True(indexBar.ScrollTo("B"));
        Assert.Equal("B", indexBar.ActiveIndex);
        Assert.Equal("B", indexChanged);
        UnmountAndDispose(indexBar, arena);
        for (var i = 0; i < indexPanels.Length; i++)
        {
            indexPanels[i].Dispose();
        }

        var standalonePanel = new AdmIndexBarPanel("C", "Section C");
        standalonePanel.Mount(arena, root);
        scheduler.FlushFrame();
        UnmountAndDispose(standalonePanel, arena);

        scheduler.FlushFrame();
        Assert.Equal(baseline, arena.ActiveCount);
    }

    // =========================================================================
    // 4. Data Display Components (All 16 Component Families)
    // =========================================================================

    [Fact]
    public async Task DataDisplayComponents_AllSixteenTypesRenderInteractAndUnmountZeroLeak()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var baseline = arena.ActiveCount;

        AdmConfigContext ctx;
        var loadCalls = 0;
        AdmInfiniteScroll infiniteScroll;
        Task loadMoreTask;
        using (scheduler.EnterScope())
        {
            ctx = new AdmConfigContext(theme: LightTheme, locale: AdmLocale.EnUS);
            AdmConfigContext.SetForArena(arena, ctx);
            using var ctxScope = ctx.EnterScope();
            // 1. AdmAvatar
            var avatarClicks = 0;
            var avatar = new AdmAvatar { Fallback = "WU", Size = 48f, BorderRadius = 24f, OnClick = () => avatarClicks++ };
            var avatarNode = avatar.Mount(arena, root);
            scheduler.FlushFrame();
            arena.DispatchEvent(new RoutedEvent(EventKind.Click, avatarNode));
            Assert.Equal(1, avatarClicks);
            avatar.Src = "https://example.invalid/avatar.png";
            scheduler.FlushFrame();
            UnmountAndDispose(avatar, arena);

            // 2. AdmCard
            var cardHeaderClicks = 0;
            var cardBodyClicks = 0;
            var card = new AdmCard
            {
                Title = "Order Summary",
                OnHeaderClick = () => cardHeaderClicks++,
                OnBodyClick = () => cardBodyClicks++,
                DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
                {
                    var bodyText = c.Arena.CreateNode(ElementTag.Text, "CardBodyText");
                    c.Arena.SetText(bodyText, "Order Body");
                    c.Arena.AppendChild(p, bodyText);
                }
            };
            var cardNode = card.Mount(arena, root);
            scheduler.FlushFrame();
            var headerTitle = FindNodeByText(arena, cardNode, "Order Summary");
            Assert.False(headerTitle.IsNone);
            arena.DispatchEvent(new RoutedEvent(EventKind.Click, headerTitle));
            Assert.Equal(1, cardHeaderClicks);
            var bodyTextNode = FindNodeByText(arena, cardNode, "Order Body");
            Assert.False(bodyTextNode.IsNone);
            arena.DispatchEvent(new RoutedEvent(EventKind.Click, bodyTextNode));
            Assert.Equal(1, cardBodyClicks);
            UnmountAndDispose(card, arena);

            // 3. AdmCollapse & AdmCollapsePanel
            var collapsePanels = new[]
            {
                new AdmCollapsePanel("p1", "FAQ 1", () => Ui.Text("Answer 1")),
                new AdmCollapsePanel("p2", "FAQ 2", () => Ui.Text("Answer 2")),
                new AdmCollapsePanel("p3", "Locked", () => Ui.Text("Locked"), disabled: true)
            };
            var collapse = new AdmCollapse { Panels = collapsePanels, Accordion = false };
            collapse.Mount(arena, root);
            scheduler.FlushFrame();
            collapse.Toggle("p1");
            collapse.Toggle("p2");
            collapse.Toggle("p3"); // disabled ignored
            Assert.True(collapse.IsExpanded("p1"));
            Assert.True(collapse.IsExpanded("p2"));
            Assert.False(collapse.IsExpanded("p3"));
            collapse.Accordion = true;
            collapse.Toggle("p1");
            Assert.Empty(collapse.ActiveKeys);
            collapse.Toggle("p2");
            Assert.Equal(["p2"], collapse.ActiveKeys);
            collapse.Toggle("p1");
            Assert.Equal(["p1"], collapse.ActiveKeys);
            UnmountAndDispose(collapse, arena);
            for (var i = 0; i < collapsePanels.Length; i++)
            {
                collapsePanels[i].Dispose();
            }

            var standaloneCollapsePanel = new AdmCollapsePanel("solo", "Solo Panel");
            standaloneCollapsePanel.Mount(arena, root);
            scheduler.FlushFrame();
            UnmountAndDispose(standaloneCollapsePanel, arena);

            // 4. AdmEllipsis
            var ellipsisStates = new List<bool>();
            var ellipsis = new AdmEllipsis
            {
                Content = "WowUI Ant Design Mobile v5 brings zero-reflection GPU rendering to Android and iOS devices.",
                Rows = 1,
                ExpandText = "More",
                CollapseText = "Less",
                Direction = AdmEllipsisDirection.Middle,
                OnExpandedChange = v => ellipsisStates.Add(v)
            };
            ellipsis.Mount(arena, root);
            scheduler.FlushFrame();
            Assert.True(ellipsis.IsOverflowing);
            Assert.Contains("...", ellipsis.DisplayedText, StringComparison.Ordinal);
            ellipsis.Toggle();
            Assert.True(ellipsis.Expanded);
            Assert.Equal(ellipsis.Content, ellipsis.DisplayedText);
            Assert.Single(ellipsisStates);
            Assert.True(ellipsisStates[0]);
            UnmountAndDispose(ellipsis, arena);

            // 5. AdmFloatingPanel
            var lastPanelHeight = 0f;
            var floatingPanel = new AdmFloatingPanel
            {
                Anchors = PanelAnchors,
                OnHeightChange = (h, _) => lastPanelHeight = h
            };
            floatingPanel.Mount(arena, root);
            scheduler.FlushFrame();
            Assert.Equal(100f, floatingPanel.CurrentHeight);
            floatingPanel.CycleAnchor();
            Assert.Equal(300f, floatingPanel.CurrentHeight);
            Assert.Equal(1, floatingPanel.ActiveAnchorIndex);
            floatingPanel.SetHeight(999f, immediate: true);
            Assert.Equal(520f, floatingPanel.CurrentHeight);
            Assert.Equal(520f, lastPanelHeight);
            UnmountAndDispose(floatingPanel, arena);

            // 6. AdmFooter
            var footer = new AdmFooter
            {
                Label = "End of List",
                Content = "WowUI Mobile © 2026",
                Links = [new AdmFooterLink("Docs", "https://wowui.dev")],
                Chips = [new AdmFooterChip("Native AOT", Clickable: true)]
            };
            footer.Mount(arena, root);
            scheduler.FlushFrame();
            Assert.False(FindNodeByText(arena, footer.RootNode, "WowUI Mobile © 2026").IsNone);
            UnmountAndDispose(footer, arena);

            // 7. AdmImage
            var imgErrors = 0;
            var imgLoads = 0;
            var image = new AdmImage
            {
                Src = "https://example.invalid/photo.jpg",
                Fit = AdmImageFit.Cover,
                Width = 120f,
                Height = 90f,
                Fallback = "Unavailable",
                Placeholder = "Loading...",
                OnError = () => imgErrors++,
                OnLoad = () => imgLoads++
            };
            image.Mount(arena, root);
            scheduler.FlushFrame();
            image.NotifyError();
            Assert.True(image.HasError);
            Assert.Equal(1, imgErrors);
            image.NotifyLoaded();
            Assert.False(image.HasError);
            Assert.Equal(1, imgLoads);
            UnmountAndDispose(image, arena);

            // 8. AdmImageViewer
            var viewerClosed = 0;
            var viewerIndices = new List<int>();
            var viewer = new AdmImageViewer
            {
                Images = ["img1.png", "img2.png", "img3.png"],
                Visible = true,
                OnIndexChange = idx => viewerIndices.Add(idx),
                OnClose = () => viewerClosed++
            };
            viewer.Mount(arena, root);
            scheduler.FlushFrame();
            viewer.Next();
            viewer.Next();
            viewer.Prev();
            Assert.Equal(1, viewer.CurrentIndex);
            Assert.Equal([1, 2, 1], viewerIndices);
            viewer.Close();
            Assert.False(viewer.Visible);
            Assert.Equal(1, viewerClosed);
            UnmountAndDispose(viewer, arena);

            // 9. AdmInfiniteScroll (zero-sleep async load verification)
            infiniteScroll = new AdmInfiniteScroll
            {
                HasMore = true,
                LoadMoreAsync = _ =>
                {
                    loadCalls++;
                    return Task.CompletedTask;
                }
            };
            infiniteScroll.Mount(arena, root);
            scheduler.FlushFrame();
            loadMoreTask = infiniteScroll.TriggerLoadMoreAsync();
        }

        await loadMoreTask;

        using (scheduler.EnterScope())
        {
            using var ctxScope = ctx.EnterScope();
            Assert.Equal(1, loadCalls);
            Assert.False(infiniteScroll.IsLoading);
            infiniteScroll.HasMore = false;
            scheduler.FlushFrame();
            Assert.False(FindNodeByText(arena, infiniteScroll.RootNode, "No more").IsNone);
            UnmountAndDispose(infiniteScroll, arena);

            // 10. AdmList & AdmListItem
            var rowClicks = 0;
            var listItem = new AdmListItem
            {
                Title = "Notifications",
                Description = "Push alerts",
                PrefixIcon = AdmIconName.MessageOutline,
                Extra = "Enabled",
                OnClick = () => rowClicks++
            };
            var list = new AdmList
            {
                Header = "Settings",
                Mode = AdmListMode.Card,
                DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
                {
                    c.MountChild(listItem, p, ref d);
                }
            };
            list.Mount(arena, root);
            scheduler.FlushFrame();
            arena.DispatchEvent(new RoutedEvent(EventKind.Click, listItem.RootNode));
            Assert.Equal(1, rowClicks);
            UnmountAndDispose(list, arena);

            // 11. AdmPageIndicator
            var indicator = new AdmPageIndicator
            {
                Total = 4,
                Current = 1,
                Color = AdmPageIndicatorColor.White,
                Direction = AdmPageIndicatorDirection.Vertical
            };
            indicator.Mount(arena, root);
            scheduler.FlushFrame();
            indicator.Current = 3;
            scheduler.FlushFrame();
            UnmountAndDispose(indicator, arena);

            // 12. AdmSegmented
            string? segValue = null;
            var segmented = new AdmSegmented
            {
                Options =
                [
                    new AdmSegmentedOption("day", "Daily"),
                    new AdmSegmentedOption("week", "Weekly"),
                    new AdmSegmentedOption("year", "Yearly", Disabled: true)
                ],
                Block = true,
                OnChange = v => segValue = v
            };
            segmented.Mount(arena, root);
            scheduler.FlushFrame();
            segmented.Select("year"); // disabled ignored
            Assert.Equal("day", segmented.Value);
            segmented.Select("week");
            Assert.Equal("week", segValue);
            UnmountAndDispose(segmented, arena);

            // 13. AdmSteps & AdmStep
            var stepItems = new[]
            {
                new AdmStep("Step 1", "Placed"),
                new AdmStep("Step 2", "Processing"),
                new AdmStep("Step 3", "Shipped"),
                new AdmStep("Step 4", "Alert", AdmStepStatus.Error)
            };
            var steps = new AdmSteps { Current = 1, Direction = AdmStepsDirection.Vertical, Items = stepItems };
            steps.Mount(arena, root);
            scheduler.FlushFrame();
            Assert.Equal(AdmStepStatus.Finish, steps.ResolveStepStatus(0, stepItems[0]));
            Assert.Equal(AdmStepStatus.Process, steps.ResolveStepStatus(1, stepItems[1]));
            Assert.Equal(AdmStepStatus.Wait, steps.ResolveStepStatus(2, stepItems[2]));
            Assert.Equal(AdmStepStatus.Error, steps.ResolveStepStatus(3, stepItems[3]));
            UnmountAndDispose(steps, arena);
            for (var i = 0; i < stepItems.Length; i++)
            {
                stepItems[i].Dispose();
            }

            var standaloneStep = new AdmStep("Standalone", "Detail");
            standaloneStep.Mount(arena, root);
            scheduler.FlushFrame();
            UnmountAndDispose(standaloneStep, arena);

            // 14. AdmSwiper & AdmSwiperItem
            var swipedTo = -1;
            var slides = new[]
            {
                new AdmSwiperItem("s1", () => Ui.Text("Slide 1")),
                new AdmSwiperItem("s2", () => Ui.Text("Slide 2")),
                new AdmSwiperItem("s3", () => Ui.Text("Slide 3"))
            };
            var swiper = new AdmSwiper { Items = slides, Loop = true, ShowIndicator = true, OnIndexChange = idx => swipedTo = idx };
            swiper.Mount(arena, root);
            scheduler.FlushFrame();
            Assert.True(swiper.SwipePrev()); // loop wrap 0 -> 2
            Assert.Equal(2, swiper.ActiveIndex);
            Assert.Equal(2, swipedTo);
            Assert.True(swiper.SwipeNext()); // loop wrap 2 -> 0
            Assert.Equal(0, swiper.ActiveIndex);
            UnmountAndDispose(swiper, arena);
            for (var i = 0; i < slides.Length; i++)
            {
                slides[i].Dispose();
            }

            var standaloneSlide = new AdmSwiperItem("solo", () => Ui.Text("Solo Slide"));
            standaloneSlide.Mount(arena, root);
            scheduler.FlushFrame();
            UnmountAndDispose(standaloneSlide, arena);

            // 15. AdmTag
            var tag = new AdmTag { Text = "VIP", Color = AdmTagColor.Primary, Fill = AdmTagFill.Outline, Round = true };
            tag.Mount(arena, root);
            scheduler.FlushFrame();
            Assert.False(FindNodeByText(arena, tag.RootNode, "VIP").IsNone);
            UnmountAndDispose(tag, arena);

            // 16. AdmWaterMark (must be hidden from SemanticsTree & IgnoreHitTest)
            var watermark = new AdmWaterMark { Content = "CONFIDENTIAL", Rows = 2, Columns = 2, Opacity = 0.2f };
            var wmNode = watermark.Mount(arena, root);
            scheduler.FlushFrame();
            Assert.True(watermark.AriaHidden);
            Assert.True((arena.GetBoundaries(wmNode) & NodeBoundaryFlags.IgnoreHitTest) != 0);
            var semantics = SemanticsTree.BuildSnapshot(arena, root);
            Assert.False(semantics.TryFindIndex(wmNode, out _));
            UnmountAndDispose(watermark, arena);

            scheduler.FlushFrame();
            Assert.Equal(baseline, arena.ActiveCount);
        }
    }

    // =========================================================================
    // 5. Data Entry Components (All 16 Component Families)
    // =========================================================================

    [Fact]
    public void DataEntryComponents_AllSixteenTypesUpdateValuesValidateAndUnmountZeroLeak()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        using var scope = scheduler.EnterScope();

        var ctx = new AdmConfigContext(theme: LightTheme, locale: AdmLocale.EnUS);
        AdmConfigContext.SetForArena(arena, ctx);
        using var ctxScope = ctx.EnterScope();
        var baseline = arena.ActiveCount;

        // 1 & 2. AdmCascaderView & AdmCascader
        var cascaderOptions = new[]
        {
            new AdmCascaderOption("zj", "Zhejiang",
            [
                new AdmCascaderOption("hz", "Hangzhou"),
                new AdmCascaderOption("nb", "Ningbo", Disabled: true)
            ])
        };
        var cascaderView = new AdmCascaderView { Options = cascaderOptions };
        cascaderView.Mount(arena, root);
        scheduler.FlushFrame();
        cascaderView.SelectOption(0, "zj");
        Assert.Equal(1, cascaderView.ActiveLevel);
        cascaderView.SelectOption(1, "nb"); // disabled ignored
        Assert.Single(cascaderView.Value);
        cascaderView.SelectOption(1, "hz");
        Assert.Equal(["zj", "hz"], cascaderView.Value);
        Assert.Equal(2, cascaderView.ResolveSelectedOptions().Count);
        UnmountAndDispose(cascaderView, arena);

        var cascaderConfirmed = 0;
        var cascader = new AdmCascader
        {
            Title = "Region",
            Options = cascaderOptions,
            Visible = true,
            OnConfirm = (_, _) => cascaderConfirmed++
        };
        cascader.Mount(arena, root);
        scheduler.FlushFrame();
        cascader.Confirm();
        Assert.False(cascader.Visible);
        Assert.Equal(1, cascaderConfirmed);
        UnmountAndDispose(cascader, arena);

        // 3. AdmCheckList & AdmCheckListItem
        var checkItems = new[]
        {
            new AdmCheckListItem("a", "Option A"),
            new AdmCheckListItem("b", "Option B"),
            new AdmCheckListItem("c", "Locked", disabled: true)
        };
        var checkList = new AdmCheckList { Items = checkItems, Multiple = true };
        checkList.Mount(arena, root);
        scheduler.FlushFrame();
        checkList.Toggle("a");
        checkList.Toggle("b");
        checkList.Toggle("c"); // disabled ignored
        Assert.True(checkList.IsSelected("a"));
        Assert.True(checkList.IsSelected("b"));
        Assert.False(checkList.IsSelected("c"));
        checkList.Multiple = false;
        checkList.Toggle("b"); // deselect
        Assert.Empty(checkList.Value);
        UnmountAndDispose(checkList, arena);
        for (var i = 0; i < checkItems.Length; i++)
        {
            checkItems[i].Dispose();
        }

        var standaloneCheckItem = new AdmCheckListItem("solo", "Solo Row") { Checked = true };
        standaloneCheckItem.Mount(arena, root);
        scheduler.FlushFrame();
        UnmountAndDispose(standaloneCheckItem, arena);

        // 4. AdmCheckbox & AdmCheckboxGroup
        var cbChanged = false;
        var checkbox = new AdmCheckbox { Label = "Accept terms", Indeterminate = true, OnChange = v => cbChanged = v };
        checkbox.Mount(arena, root);
        scheduler.FlushFrame();
        checkbox.Toggle();
        Assert.True(checkbox.Checked);
        Assert.False(checkbox.Indeterminate);
        Assert.True(cbChanged);
        checkbox.Disabled = true;
        checkbox.Toggle();
        Assert.True(checkbox.Checked);
        UnmountAndDispose(checkbox, arena);

        var cbGroup = new AdmCheckboxGroup
        {
            Options =
            [
                new AdmCheckboxOption("email", "Email"),
                new AdmCheckboxOption("sms", "SMS")
            ]
        };
        cbGroup.Mount(arena, root);
        scheduler.FlushFrame();
        cbGroup.Toggle("email");
        cbGroup.Toggle("sms");
        Assert.True(cbGroup.IsChecked("email"));
        Assert.True(cbGroup.IsChecked("sms"));
        UnmountAndDispose(cbGroup, arena);

        // 5. AdmForm & AdmFormItem validation + reset
        var username = string.Empty;
        var finishCount = 0;
        var failedCount = 0;
        var formItem = new AdmFormItem
        {
            Name = "username",
            Label = "Username",
            Required = true,
            Help = "Enter at least 3 chars",
            Validator = () => username.Length < 3 ? "Too short" : null,
            ResetAction = () => username = string.Empty
        };
        var form = new AdmForm
        {
            Layout = AdmFormLayout.Horizontal,
            OnFinish = () => finishCount++,
            OnFinishFailed = _ => failedCount++,
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                c.MountChild(formItem, p, ref d);
            }
        };
        form.RegisterItem(formItem);
        form.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.False(form.Validate());
        Assert.Equal(1, failedCount);
        Assert.Equal("Too short", formItem.Error);
        username = "Alice";
        Assert.True(form.Validate());
        Assert.Equal(1, finishCount);
        Assert.Null(formItem.Error);
        form.Reset();
        Assert.Equal(string.Empty, username);
        UnmountAndDispose(form, arena);

        // 6. AdmInput
        var cleared = 0;
        var entered = 0;
        var input = new AdmInput
        {
            Placeholder = "Code",
            Clearable = true,
            MaxLength = 5,
            Type = AdmInputType.Password,
            OnClear = () => cleared++,
            OnEnterPress = () => entered++
        };
        input.Mount(arena, root);
        scheduler.FlushFrame();
        input.SetInputValue("12345678");
        Assert.Equal("12345", input.Value);
        input.SubmitEnter();
        Assert.Equal(1, entered);
        input.Clear();
        Assert.Equal(string.Empty, input.Value);
        Assert.Equal(1, cleared);
        input.ReadOnly = true;
        input.SetInputValue("abc");
        Assert.Equal(string.Empty, input.Value);
        UnmountAndDispose(input, arena);

        // 7 & 8. AdmPickerView & AdmPicker
        IReadOnlyList<IReadOnlyList<AdmPickerOption>> pickerCols =
        [
            [new AdmPickerOption("am", "AM"), new AdmPickerOption("pm", "PM")],
            [new AdmPickerOption("9", "09:00"), new AdmPickerOption("10", "10:00", Disabled: true)]
        ];
        var pickerView = new AdmPickerView { Columns = pickerCols };
        pickerView.Mount(arena, root);
        scheduler.FlushFrame();
        pickerView.SelectColumnOption(0, "pm");
        pickerView.SelectColumnOption(1, "10"); // disabled ignored
        Assert.Equal(["pm", "9"], pickerView.Value);
        UnmountAndDispose(pickerView, arena);

        IReadOnlyList<string>? confirmedPickerVal = null;
        var picker = new AdmPicker
        {
            Title = "Schedule",
            Columns = pickerCols,
            Visible = true,
            OnConfirm = v => confirmedPickerVal = v
        };
        picker.Mount(arena, root);
        scheduler.FlushFrame();
        picker.Confirm();
        Assert.False(picker.Visible);
        Assert.NotNull(confirmedPickerVal);
        Assert.Equal(["am", "9"], confirmedPickerVal!);
        UnmountAndDispose(picker, arena);

        // 9. AdmRadio & AdmRadioGroup
        var radio = new AdmRadio { Label = "Express", Value = "express" };
        radio.Mount(arena, root);
        scheduler.FlushFrame();
        radio.Select();
        Assert.True(radio.Checked);
        UnmountAndDispose(radio, arena);

        string? radioGroupVal = null;
        var radioGroup = new AdmRadioGroup
        {
            Options =
            [
                new AdmRadioOption("std", "Standard"),
                new AdmRadioOption("exp", "Express"),
                new AdmRadioOption("vip", "VIP", Disabled: true)
            ],
            OnChange = v => radioGroupVal = v
        };
        radioGroup.Mount(arena, root);
        scheduler.FlushFrame();
        radioGroup.Select("vip"); // disabled ignored
        Assert.Equal(string.Empty, radioGroup.Value);
        radioGroup.Select("exp");
        Assert.Equal("exp", radioGroupVal);
        UnmountAndDispose(radioGroup, arena);

        // 10. AdmRate
        var rate = new AdmRate { Count = 5, AllowHalf = true, AllowClear = true };
        rate.Mount(arena, root);
        scheduler.FlushFrame();
        rate.SelectValue(3.5f);
        Assert.Equal(3.5f, rate.Value);
        rate.SelectValue(3.5f); // AllowClear resets to 0
        Assert.Equal(0f, rate.Value);
        rate.ReadOnly = true;
        rate.SelectValue(4f);
        Assert.Equal(0f, rate.Value);
        UnmountAndDispose(rate, arena);

        // 11. AdmSearchBar
        string? searched = null;
        var searchCancelled = 0;
        var searchBar = new AdmSearchBar
        {
            ShowCancelButton = true,
            MaxLength = 12,
            OnSearch = q => searched = q,
            OnCancel = () => searchCancelled++
        };
        searchBar.Mount(arena, root);
        scheduler.FlushFrame();
        searchBar.SetQuery("wowui-mobile-extra");
        Assert.Equal("wowui-mobile", searchBar.Value);
        searchBar.Search();
        Assert.Equal("wowui-mobile", searched);
        searchBar.Cancel();
        Assert.Equal(string.Empty, searchBar.Value);
        Assert.Equal(1, searchCancelled);
        UnmountAndDispose(searchBar, arena);

        // 12. AdmSelector
        var selector = new AdmSelector
        {
            Columns = 3,
            Multiple = true,
            Options =
            [
                new AdmSelectorOption("s", "Small"),
                new AdmSelectorOption("m", "Medium"),
                new AdmSelectorOption("l", "Large", Disabled: true)
            ]
        };
        var selNode = selector.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.Equal(LayoutDisplayMode.Grid, LayoutStyleTable.For(arena).Get(arena, selNode).Display);
        selector.Select("s");
        selector.Select("m");
        selector.Select("l"); // disabled ignored
        Assert.True(selector.IsSelected("s"));
        Assert.True(selector.IsSelected("m"));
        Assert.False(selector.IsSelected("l"));
        UnmountAndDispose(selector, arena);

        // 13. AdmSlider (single + dual-thumb range + ticks)
        var slider = new AdmSlider { Min = 0f, Max = 100f, Step = 5f, Ticks = true };
        slider.Mount(arena, root);
        scheduler.FlushFrame();
        slider.SetValue(23f);
        Assert.Equal(25f, slider.Value);
        slider.StepBy(2);
        Assert.Equal(35f, slider.Value);
        Assert.Equal(35f, slider.FillWidthPercent, precision: 3);
        slider.Range = true;
        slider.SetRangeValue(60f, 20f);
        Assert.Equal((20f, 60f), slider.RangeValue);
        Assert.Equal(20f, slider.FillStartPercent, precision: 3);
        Assert.Equal(40f, slider.FillWidthPercent, precision: 3);
        UnmountAndDispose(slider, arena);

        // 14. AdmStepper
        var stepper = new AdmStepper { Min = 0.0, Max = 2.0, Step = 0.5, Digits = 1, Value = 1.0 };
        stepper.Mount(arena, root);
        scheduler.FlushFrame();
        stepper.Increment();
        Assert.Equal(1.5, stepper.Value);
        Assert.Equal("1.5", stepper.FormattedValue);
        stepper.Increment();
        stepper.Increment(); // clamped at Max = 2.0
        Assert.Equal(2.0, stepper.Value);
        Assert.False(stepper.CanIncrement);
        stepper.Decrement();
        Assert.Equal(1.5, stepper.Value);
        UnmountAndDispose(stepper, arena);

        // 15. AdmSwitch
        var switchStates = new List<bool>();
        var admSwitch = new AdmSwitch { CheckedText = "ON", UncheckedText = "OFF", OnChange = v => switchStates.Add(v) };
        admSwitch.Mount(arena, root);
        scheduler.FlushFrame();
        admSwitch.Toggle();
        Assert.True(admSwitch.Checked);
        Assert.Single(switchStates);
        admSwitch.Loading = true;
        admSwitch.Toggle();
        Assert.True(admSwitch.Checked);
        UnmountAndDispose(admSwitch, arena);

        // 16. AdmTextArea
        var textArea = new AdmTextArea { Rows = 3, MaxLength = 10, ShowCount = true, Placeholder = "Notes" };
        textArea.Mount(arena, root);
        scheduler.FlushFrame();
        textArea.SetText("0123456789ABCDEF");
        Assert.Equal("0123456789", textArea.Value);
        Assert.Equal("10/10", textArea.CountText);
        UnmountAndDispose(textArea, arena);

        scheduler.FlushFrame();
        Assert.Equal(baseline, arena.ActiveCount);
    }

    // =========================================================================
    // 6. Feedback (16), Guidance (2), and Other (5) Components
    // =========================================================================

    [Fact]
    public async Task FeedbackGuidanceAndOtherComponents_RenderOverlaysVectorProgressControllableToastAndZeroLeak()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var baseline = arena.ActiveCount;

        AdmConfigContext ctx;
        var refreshed = 0;
        AdmPullToRefresh ptr;
        Task releaseTask;
        using (scheduler.EnterScope())
        {
            ctx = new AdmConfigContext(theme: LightTheme, locale: AdmLocale.EnUS);
            AdmConfigContext.SetForArena(arena, ctx);
            using var ctxScope = ctx.EnterScope();
            // --- Feedback: AdmActionSheet ---
            string? sheetActionKey = null;
            var deleteAction = new AdmActionSheetAction("del", "Delete", Danger: true, Bold: true);
            var lockedAction = new AdmActionSheetAction("lock", "Locked", Disabled: true);
            var actionSheet = new AdmActionSheet
            {
                Visible = true,
                Extra = "Choose an action",
                CancelText = "Cancel",
                Actions = [deleteAction, lockedAction],
                OnAction = (a, _) => sheetActionKey = a.Key
            };
            actionSheet.Mount(arena, root);
            scheduler.FlushFrame();
            actionSheet.SelectAction(lockedAction); // disabled ignored
            Assert.True(actionSheet.Visible);
            actionSheet.SelectAction(deleteAction);
            Assert.Equal("del", sheetActionKey);
            Assert.False(actionSheet.Visible);
            UnmountAndDispose(actionSheet, arena);

            // --- Feedback: AdmDialog ---
            var dialogConfirmed = 0;
            var dialog = new AdmDialog
            {
                Visible = true,
                Title = "Confirm Delete",
                Content = "This cannot be undone.",
                CancelText = "Back",
                OnConfirm = () => dialogConfirmed++
            };
            dialog.Mount(arena, root);
            scheduler.FlushFrame();
            dialog.Confirm();
            Assert.Equal(1, dialogConfirmed);
            Assert.False(dialog.Visible);
            UnmountAndDispose(dialog, arena);

            // --- Feedback: AdmEmpty & AdmErrorBlock ---
            var empty = new AdmEmpty();
            empty.Mount(arena, root);
            scheduler.FlushFrame();
            Assert.False(FindNodeByText(arena, empty.RootNode, "No data").IsNone);
            UnmountAndDispose(empty, arena);

            var errorBlock = new AdmErrorBlock { Status = AdmErrorBlockStatus.Disconnected, FullPage = true };
            errorBlock.Mount(arena, root);
            scheduler.FlushFrame();
            Assert.Equal(AdmLocaleStrings.EnUS.ErrorDisconnectedTitle, errorBlock.ResolvedTitle);
            errorBlock.Status = AdmErrorBlockStatus.Busy;
            Assert.Equal(AdmLocaleStrings.EnUS.ErrorBusyTitle, errorBlock.ResolvedTitle);
            UnmountAndDispose(errorBlock, arena);

            // --- Feedback: AdmMask, AdmModal, AdmPopover, AdmPopup ---
            var mask = new AdmMask { Visible = true, Opacity = AdmMaskOpacity.Thick };
            mask.Mount(arena, root);
            scheduler.FlushFrame();
            Assert.Equal(0.75f, mask.EffectiveAlpha);
            mask.CustomOpacity = 0.4f;
            Assert.Equal(0.4f, mask.EffectiveAlpha);
            UnmountAndDispose(mask, arena);

            var modalActionCount = 0;
            var okAction = new AdmDialogAction("ok", "OK", Primary: true, OnClick: () => modalActionCount++);
            var modal = new AdmModal { Visible = true, Title = "Alert", Content = "Ready", ShowCloseButton = true, Actions = [okAction] };
            modal.Mount(arena, root);
            scheduler.FlushFrame();
            modal.InvokeAction(okAction, 0);
            Assert.Equal(1, modalActionCount);
            Assert.False(modal.Visible);
            UnmountAndDispose(modal, arena);

            var popover = new AdmPopover { Content = "Tip", Placement = OverlayPlacement.Top, Mode = AdmPopoverMode.Dark };
            popover.Mount(arena, root);
            scheduler.FlushFrame();
            popover.Toggle();
            Assert.True(popover.Visible);
            var placement = popover.ComputePlacement(
                anchorRect: new LayoutRect(20f, 10f, 80f, 36f),
                viewportRect: new LayoutRect(0f, 0f, 390f, 844f));
            Assert.True(placement.PopupRect.Y >= 0f);
            popover.Hide();
            Assert.False(popover.Visible);
            UnmountAndDispose(popover, arena);

            var popup = new AdmPopup { Visible = true, Position = AdmPopupPosition.Bottom, ShowCloseButton = true };
            popup.Mount(arena, root);
            scheduler.FlushFrame();
            popup.Close();
            Assert.False(popup.Visible);
            UnmountAndDispose(popup, arena);

            // --- Feedback: AdmProgressBar & AdmProgressCircle (GPU VectorPath arc in VectorPathTable!) ---
            var progressBar = new AdmProgressBar { Percent = 75f, ShowText = true, Rounded = true };
            progressBar.Mount(arena, root);
            scheduler.FlushFrame();
            Assert.Equal("75%", progressBar.ResolvedText);
            progressBar.Percent = 150f;
            Assert.Equal(100f, progressBar.Percent);
            UnmountAndDispose(progressBar, arena);

            var progressCircle = new AdmProgressCircle { Percent = 60f, Size = 80f, TrackWidth = 6f };
            var circleRoot = progressCircle.Mount(arena, root);
            scheduler.FlushFrame();
            var arcNode = FindFirstNodeByTag(arena, circleRoot, ElementTag.Path);
            Assert.False(arcNode.IsNone);
            Assert.True(VectorPathTable.For(arena).TryGet(arena, arcNode, out var arcSpec));
            Assert.NotNull(arcSpec);
            Assert.Equal(2, arcSpec!.Layers.Length); // background track ring + progress arc
            progressCircle.Percent = 0f;
            scheduler.FlushFrame();
            Assert.True(VectorPathTable.For(arena).TryGet(arena, arcNode, out var emptyArcSpec));
            Assert.NotNull(emptyArcSpec);
            Assert.Single(emptyArcSpec!.Layers);
            UnmountAndDispose(progressCircle, arena);
            Assert.False(VectorPathTable.For(arena).TryGet(arena, arcNode, out _));

            // --- Feedback: AdmPullToRefresh ---
            ptr = new AdmPullToRefresh
            {
                Threshold = 60f,
                OnRefreshAsync = _ =>
                {
                    refreshed++;
                    return Task.CompletedTask;
                }
            };
            ptr.Mount(arena, root);
            scheduler.FlushFrame();
            ptr.PullBy(30f);
            Assert.Equal(AdmPullStatus.Pulling, ptr.Status);
            ptr.PullBy(75f);
            Assert.Equal(AdmPullStatus.CanRelease, ptr.Status);
            releaseTask = ptr.ReleaseAsync();
        }

        await releaseTask;

        using (scheduler.EnterScope())
        {
            using var ctxScope = ctx.EnterScope();
            Assert.Equal(1, refreshed);
            Assert.Equal(AdmPullStatus.Complete, ptr.Status);
            Assert.Equal(0f, ptr.PullDistance);
            UnmountAndDispose(ptr, arena);

            // --- Feedback: AdmResult, AdmSkeleton, AdmSwipeAction ---
            var result = new AdmResult { Status = AdmResultStatus.Success, Title = "Payment Complete", Description = "$19.99" };
            result.Mount(arena, root);
            scheduler.FlushFrame();
            Assert.False(FindNodeByText(arena, result.RootNode, "Payment Complete").IsNone);
            UnmountAndDispose(result, arena);

            var skeleton = new AdmSkeleton { Animated = true, Title = true, LineCount = 4 };
            skeleton.Mount(arena, root);
            scheduler.FlushFrame();
            UnmountAndDispose(skeleton, arena);

            var swipeAction = new AdmSwipeAction
            {
                LeftActions = [new AdmSwipeActionItem("pin", "Pin", AdmSwipeActionColor.Primary)],
                RightActions = [new AdmSwipeActionItem("del", "Delete", AdmSwipeActionColor.Danger)]
            };
            swipeAction.Mount(arena, root);
            scheduler.FlushFrame();
            swipeAction.Reveal(AdmSwipeSide.Right);
            Assert.Equal(AdmSwipeSide.Right, swipeAction.RevealedSide);
            swipeAction.Close();
            Assert.Equal(AdmSwipeSide.None, swipeAction.RevealedSide);
            UnmountAndDispose(swipeAction, arena);

            // --- Feedback: AdmToast & AdmToastHost with controllable FakeTimeProvider ---
            var clock = new FakeTimeProvider();
            var toastClosed = 0;
            var toast = new AdmToast { TimeProvider = clock, OnClose = () => toastClosed++ };
            toast.Mount(arena, root);
            scheduler.FlushFrame();
            toast.Show("Saved", AdmToastIcon.Success, AdmToastPosition.Center, duration: 2000);
            Assert.True(toast.Visible);
            Assert.Equal(1, clock.ActiveTimerCount);
            clock.Advance(TimeSpan.FromMilliseconds(1500));
            Assert.True(toast.Visible);
            clock.Advance(TimeSpan.FromMilliseconds(500));
            Assert.False(toast.Visible);
            Assert.Equal(1, toastClosed);
            Assert.Equal(0, clock.ActiveTimerCount);
            UnmountAndDispose(toast, arena);

            // Declarative AdmToast (Visible={true} with default Duration > 0) automatically arms auto-dismiss timer,
            // invokes OnClose when elapsed, and cancels cleanly if manually dismissed early.
            var declClosed = 0;
            var declToast = new AdmToast { TimeProvider = clock, Duration = 1500, OnClose = () => declClosed++ };
            declToast.Mount(arena, root);
            scheduler.FlushFrame();
            Assert.Equal(0, clock.ActiveTimerCount);

            declToast.Visible = true;
            scheduler.FlushFrame();
            Assert.Equal(1, clock.ActiveTimerCount);
            clock.Advance(TimeSpan.FromMilliseconds(1500));
            Assert.False(declToast.Visible);
            Assert.Equal(1, declClosed);
            Assert.Equal(0, clock.ActiveTimerCount);

            // Re-opening declaratively arms a fresh timer; setting Visible = false early cancels it cleanly.
            declToast.Visible = true;
            scheduler.FlushFrame();
            Assert.Equal(1, clock.ActiveTimerCount);
            declToast.Visible = false;
            scheduler.FlushFrame();
            Assert.Equal(0, clock.ActiveTimerCount);

            // Off-UI-thread timer callback marshals Clear() onto Scheduler.PostToFrame and wakes FrameWorkEnqueued.
            var wakeCount = 0;
            Action onWake = () => wakeCount++;
            scheduler.FrameWorkEnqueued += onWake;
            try
            {
                declToast.Visible = true;
                scheduler.FlushFrame();
                Assert.Equal(1, clock.ActiveTimerCount);
                var bgThread = new Thread(() => clock.Advance(TimeSpan.FromMilliseconds(1500)))
                {
                    IsBackground = true
                };
                bgThread.Start();
                bgThread.Join();
                Assert.True(wakeCount >= 1);
                Assert.True(scheduler.HasPendingFrameActions);
                Assert.True(declToast.Visible); // not mutated off UI thread
                scheduler.FlushFrame();
                Assert.False(declToast.Visible);
                Assert.Equal(2, declClosed);
            }
            finally
            {
                scheduler.FrameWorkEnqueued -= onWake;
            }
            UnmountAndDispose(declToast, arena);

            var hostClosed = 0;
            var toastHost = new AdmToastHost(clock);
            toastHost.Mount(arena, root);
            scheduler.FlushFrame();
            toastHost.Show("Syncing...", AdmToastIcon.Loading, AdmToastPosition.Bottom, duration: 1000, onClose: () => hostClosed++);
            Assert.True(toastHost.IsShowing);
            clock.Advance(TimeSpan.FromMilliseconds(1000));
            Assert.False(toastHost.IsShowing);
            Assert.Equal(1, hostClosed);
            toastHost.Show("Pending cancel", duration: 5000);
            Assert.Equal(1, clock.ActiveTimerCount);
            UnmountAndDispose(toastHost, arena);
            Assert.Equal(0, clock.ActiveTimerCount);

            // --- Guidance: AdmBadge & AdmNoticeBar ---
            var badge = new AdmBadge { Count = 150, MaxCount = 99, Bordered = true };
            badge.Mount(arena, root);
            scheduler.FlushFrame();
            Assert.Equal("99+", badge.ResolveDisplayText());
            badge.Dot = true;
            Assert.Equal(string.Empty, badge.ResolveDisplayText());
            UnmountAndDispose(badge, arena);

            var noticeClosed = 0;
            var noticeBar = new AdmNoticeBar { Content = "Maintenance at 02:00", Color = AdmNoticeBarColor.Alert, Closeable = true, OnClose = () => noticeClosed++ };
            noticeBar.Mount(arena, root);
            scheduler.FlushFrame();
            noticeBar.Close();
            Assert.True(noticeBar.Dismissed.Value);
            Assert.Equal(1, noticeClosed);
            noticeBar.Reset();
            Assert.False(noticeBar.Dismissed.Value);
            UnmountAndDispose(noticeBar, arena);

            // --- Other: AdmCalendar, AdmCalendarPickerView, AdmCalendarPicker, AdmDropdown, AdmFloatingBubble ---
            var cal = new AdmCalendar
            {
                DisplayMonth = new DateOnly(2026, 6, 1),
                Min = new DateOnly(2026, 6, 5),
                Max = new DateOnly(2026, 6, 25)
            };
            cal.Mount(arena, root);
            scheduler.FlushFrame();
            Assert.True(cal.IsDisabled(new DateOnly(2026, 6, 4)));
            cal.SelectDate(new DateOnly(2026, 6, 4)); // out-of-range ignored
            Assert.Null(cal.Value);
            cal.SelectDate(new DateOnly(2026, 6, 10));
            Assert.Equal(new DateOnly(2026, 6, 10), cal.Value);
            cal.SelectionMode = AdmCalendarSelectionMode.Range;
            cal.SelectDate(new DateOnly(2026, 6, 15));
            cal.SelectDate(new DateOnly(2026, 6, 10));
            Assert.Equal((new DateOnly(2026, 6, 10), new DateOnly(2026, 6, 15)), cal.RangeValue);
            Assert.True(cal.IsInSelectedRange(new DateOnly(2026, 6, 12)));
            cal.NextMonth();
            Assert.Equal(new DateOnly(2026, 7, 1), cal.DisplayMonth);
            cal.PrevMonth();
            Assert.Equal(new DateOnly(2026, 6, 1), cal.DisplayMonth);
            UnmountAndDispose(cal, arena);

            var calPickerView = new AdmCalendarPickerView { DisplayMonth = new DateOnly(2026, 6, 1) };
            calPickerView.Mount(arena, root);
            scheduler.FlushFrame();
            UnmountAndDispose(calPickerView, arena);

            DateOnly? confirmedDate = null;
            var calPicker = new AdmCalendarPicker
            {
                Title = "Select Date",
                Visible = true,
                Value = new DateOnly(2026, 6, 12),
                OnConfirm = d => confirmedDate = d
            };
            calPicker.Mount(arena, root);
            scheduler.FlushFrame();
            calPicker.Confirm();
            Assert.False(calPicker.Visible);
            Assert.Equal(new DateOnly(2026, 6, 12), confirmedDate);
            UnmountAndDispose(calPicker, arena);

            var dropdownItems = new[]
            {
                new AdmDropdownItem("sort", "Sort", () => Ui.Text("Price Low-High")),
                new AdmDropdownItem("filter", "Filter", disabled: true)
            };
            var dropdown = new AdmDropdown { Items = dropdownItems };
            dropdown.Mount(arena, root);
            scheduler.FlushFrame();
            dropdown.Toggle("filter"); // disabled ignored
            Assert.Null(dropdown.ActiveKey);
            dropdown.Toggle("sort");
            Assert.Equal("sort", dropdown.ActiveKey);
            dropdown.Close();
            Assert.Null(dropdown.ActiveKey);
            UnmountAndDispose(dropdown, arena);
            for (var i = 0; i < dropdownItems.Length; i++)
            {
                dropdownItems[i].Dispose();
            }

            var standaloneDropdownItem = new AdmDropdownItem("solo", "Solo");
            standaloneDropdownItem.Mount(arena, root);
            scheduler.FlushFrame();
            UnmountAndDispose(standaloneDropdownItem, arena);

            var bubble = new AdmFloatingBubble { Axis = AdmFloatingBubbleAxis.Y };
            bubble.Mount(arena, root);
            scheduler.FlushFrame();
            bubble.MoveTo(40f, -80f);
            Assert.Equal(0f, bubble.OffsetX);
            Assert.Equal(-80f, bubble.OffsetY);
            bubble.Axis = AdmFloatingBubbleAxis.XY;
            bubble.MoveTo(30f, -20f);
            Assert.Equal(30f, bubble.OffsetX);
            Assert.Equal(-20f, bubble.OffsetY);
            bubble.Axis = AdmFloatingBubbleAxis.Lock;
            bubble.MoveTo(100f, 100f);
            Assert.Equal(30f, bubble.OffsetX);
            UnmountAndDispose(bubble, arena);

            scheduler.FlushFrame();
            Assert.Equal(baseline, arena.ActiveCount);
        }
    }

    // =========================================================================
    // 7. Mobile GPU Audit Regression Tests (P0-1..3, P1-1..7, P2-1..3)
    // =========================================================================

    [Fact]
    public void MobileAuditRegressions_FixedOverlays_InputTypingPassword_IconInheritance_RangeSlider_HalfRate_CalendarMonth()
    {
        var arena = new NodeArena();
        var scheduler = ReactiveScheduler.Current;
        var layout = new FlexLayoutEngine();
        var cache = new StyleSheetCache();
        var root = arena.CreateNode(ElementTag.Root, "root");
        StyleResolver.SetInlineStyle(arena, root, new StyleDeclaration { Width = 390f, Height = 780f });
        var ctx = new AdmConfigContext(theme: LightTheme, locale: AdmLocale.EnUS, styleCache: cache);
        AdmConfigContext.SetForArena(arena, ctx);
        using var ctxScope = ctx.EnterScope();
        var baseline = arena.ActiveCount;

        // 1. P0-1: Initial Visible=true .wowui overlays (AdmActionSheet, AdmDialog) & AdmSwitch apply extended layout on Mount
        var actionSheet = new AdmActionSheet
        {
            Visible = true,
            Actions = [new AdmActionSheetAction("a", "Share")]
        };
        actionSheet.Mount(arena, root);
        scheduler.FlushFrame();
        var sheetOverlay = FindNodeByClass(arena, actionSheet.RootNode, CssAtomRegistry.Intern("adm-action-sheet-overlay"));
        Assert.False(sheetOverlay.IsNone);
        Assert.Equal(PositionType.Fixed, LayoutStyleTable.For(arena).Get(arena, sheetOverlay).Position);
        UnmountAndDispose(actionSheet, arena);

        var dialog = new AdmDialog { Visible = true, Title = "Hi", Content = "Body" };
        dialog.Mount(arena, root);
        scheduler.FlushFrame();
        var dlgOverlay = FindNodeByClass(arena, dialog.RootNode, CssAtomRegistry.Intern("adm-dialog-overlay"));
        Assert.False(dlgOverlay.IsNone);
        Assert.Equal(PositionType.Fixed, LayoutStyleTable.For(arena).Get(arena, dlgOverlay).Position);
        UnmountAndDispose(dialog, arena);

        var loadingSwitch = new AdmSwitch { Checked = true, Loading = true };
        loadingSwitch.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.Equal(51f, LayoutStyleTable.For(arena).Get(arena, loadingSwitch.RootNode).MinWidth.Value, precision: 1);
        UnmountAndDispose(loadingSwitch, arena);

        // 2. P0-2: AdmInput & AdmSearchBar real incremental typing + Backspace + Password visual masking
        var input = new AdmInput { Type = AdmInputType.Password };
        input.Mount(arena, root);
        scheduler.FlushFrame();
        foreach (var ch in "ABC")
        {
            arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, input.InputNode) { Text = ch.ToString(), IsIncrementalTextInput = true });
            scheduler.FlushFrame();
        }
        Assert.Equal("ABC", input.Value);
        Assert.Equal("\u2022\u2022\u2022", arena.GetText(input.InputNode));
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, input.InputNode) { KeyCode = (int)VirtualKey.Backspace });
        scheduler.FlushFrame();
        Assert.Equal("AB", input.Value);
        Assert.Equal("\u2022\u2022", arena.GetText(input.InputNode));
        UnmountAndDispose(input, arena);

        var searchBar = new AdmSearchBar { Placeholder = "Search" };
        searchBar.Mount(arena, root);
        scheduler.FlushFrame();
        var sbInput = FindFirstNodeByTag(arena, searchBar.RootNode, ElementTag.Input);
        Assert.False(sbInput.IsNone);
        foreach (var ch in "GPU")
        {
            arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, sbInput) { Text = ch.ToString(), IsIncrementalTextInput = true });
            scheduler.FlushFrame();
        }
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, sbInput) { KeyCode = (int)VirtualKey.Backspace });
        scheduler.FlushFrame();
        Assert.Equal("GP", searchBar.Value);
        UnmountAndDispose(searchBar, arena);

        // 3. P0-3: AdmIcon inherits parent CSS semantic color (e.g. gold in AdmRate, white in AdmToast)
        var toast = new AdmToast();
        toast.Mount(arena, root);
        toast.Show("Saved", AdmToastIcon.Success, duration: 0);
        scheduler.FlushFrame();
        StyleResolver.ResolveTree(arena, root);
        var toastIconNode = FindFirstNodeByTag(arena, toast.RootNode, ElementTag.Path);
        Assert.False(toastIconNode.IsNone);
        Assert.Equal(ColorRgba.FromHex("#FFFFFF").Packed, arena.GetVisualStyle(toastIconNode).TextColorRgba);
        UnmountAndDispose(toast, arena);

        // 4. P1-1 & P1-2: Pure C# overlays use PositionType.Fixed & AdmCalendarPicker syncs DisplayMonth from Value
        var calPicker = new AdmCalendarPicker { Visible = true, Value = new DateOnly(2026, 12, 19) };
        calPicker.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.Equal(new DateOnly(2026, 12, 1), calPicker.DisplayMonth);
        var calOverlay = FindNodeByClass(arena, calPicker.RootNode, CssAtomRegistry.Intern("adm-calendar-picker-overlay"));
        Assert.False(calOverlay.IsNone);
        Assert.Equal(PositionType.Fixed, LayoutStyleTable.For(arena).Get(arena, calOverlay).Position);
        UnmountAndDispose(calPicker, arena);

        var fp = new AdmFloatingPanel { Anchors = [120f, 300f] };
        fp.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.Equal(PositionType.Fixed, LayoutStyleTable.For(arena).Get(arena, fp.RootNode).Position);
        Assert.Equal(0f, LayoutStyleTable.For(arena).Get(arena, fp.RootNode).InsetBottom.Value, precision: 1);
        UnmountAndDispose(fp, arena);

        // 5. P1-3: AdmSlider Range mode renders 2 thumbs with exact InsetLeft percentages
        var rangeSlider = new AdmSlider { Range = true, Min = 0f, Max = 100f };
        rangeSlider.SetRangeValue(25f, 80f);
        rangeSlider.Mount(arena, root);
        scheduler.FlushFrame();
        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 390f, 780f);
        var thumbAtom = CssAtomRegistry.Intern("adm-slider-thumb");
        var thumbCount = CountNodesByClass(arena, rangeSlider.RootNode, thumbAtom);
        Assert.Equal(2, thumbCount);
        var fillNode = FindNodeByClass(arena, rangeSlider.RootNode, CssAtomRegistry.Intern("adm-slider-fill"));
        Assert.Equal(25f, LayoutStyleTable.For(arena).Get(arena, fillNode).InsetLeft.Value, precision: 1);
        UnmountAndDispose(rangeSlider, arena);

        // 6. P1-4: AdmRate renders clipped half-star wrapper for 3.5 with AllowHalf=true
        var rate = new AdmRate { Count = 5, AllowHalf = true, Value = 3.5f };
        rate.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.False(FindNodeByClass(arena, rate.RootNode, CssAtomRegistry.Intern("adm-rate-half-clip")).IsNone);
        UnmountAndDispose(rate, arena);

        scheduler.FlushFrame();
        Assert.Equal(baseline, arena.ActiveCount);
    }

    // =========================================================================
    // 8. Framework AdmTabBar.HideOnKeyboard & MobileShowcaseApp Auto-Sync
    // =========================================================================

    [Fact]
    public void AdmTabBar_HideOnKeyboard_ReactsToAdmConfigContextKeyboardHeight_AndRespectsOptOut()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        var cache = new StyleSheetCache();
        var root = arena.CreateNode(ElementTag.Root, "root");
        StyleResolver.SetInlineStyle(arena, root, new StyleDeclaration { Width = 390f, Height = 780f });
        using var scope = scheduler.EnterScope();

        var ctx = new AdmConfigContext(theme: LightTheme, locale: AdmLocale.EnUS, safeAreaTop: 59f, safeAreaBottom: 34f, styleCache: cache);
        AdmConfigContext.SetForArena(arena, ctx);
        using var ctxScope = ctx.EnterScope();
        var baseline = arena.ActiveCount;

        var items = new[]
        {
            new AdmTabBarItem("home", "Home", AdmIconName.AppOutline),
            new AdmTabBarItem("me", "Me", AdmIconName.UserOutline)
        };
        var tabBar = new AdmTabBar
        {
            ActiveKey = "home",
            Items = items,
            SafeArea = false
        };
        Assert.True(tabBar.HideOnKeyboard);

        tabBar.Mount(arena, root);
        AdmThemeRegistry.RegisterAllWowUiSheets(arena, in LightTheme, cache);
        tabBar.ApplyTheme(arena, in LightTheme, cache);
        scheduler.FlushFrame();
        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 390f, 780f);

        var wrapAtom = CssAtomRegistry.Intern("adm-tab-bar-wrap");
        var hiddenAtom = CssAtomRegistry.Intern("adm-tab-bar-hidden");
        var barAtom = CssAtomRegistry.Intern("adm-tab-bar");

        var wrapNode = FindNodeByClass(arena, tabBar.RootNode, wrapAtom);
        var barNode = FindNodeByClass(arena, tabBar.RootNode, barAtom);
        Assert.False(wrapNode.IsNone);
        Assert.False(barNode.IsNone);
        Assert.False(arena.HasClassAtom(wrapNode, hiddenAtom));
        Assert.Equal(AdmThemeToken.DefaultLight.TabBarHeight, arena.GetBoxModel(barNode).BorderBox.Height, precision: 2);

        // Keyboard opens -> AdmTabBar automatically applies adm-tab-bar-hidden, collapses wrap to 0dp, and unmounts .adm-tab-bar.
        ctx.KeyboardHeight = 300f;
        scheduler.FlushFrame();
        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 390f, 780f);

        Assert.True(ctx.IsKeyboardVisible);
        Assert.True(arena.HasClassAtom(wrapNode, hiddenAtom));
        Assert.True(FindNodeByClass(arena, tabBar.RootNode, barAtom).IsNone);
        Assert.Equal(0f, arena.GetBoxModel(wrapNode).BorderBox.Height, precision: 2);

        // Keyboard closes -> adm-tab-bar-hidden removed and .adm-tab-bar restored at 50dp.
        ctx.KeyboardHeight = 0f;
        scheduler.FlushFrame();
        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 390f, 780f);

        Assert.False(ctx.IsKeyboardVisible);
        Assert.False(arena.HasClassAtom(wrapNode, hiddenAtom));
        barNode = FindNodeByClass(arena, tabBar.RootNode, barAtom);
        Assert.False(barNode.IsNone);
        Assert.Equal(AdmThemeToken.DefaultLight.TabBarHeight, arena.GetBoxModel(barNode).BorderBox.Height, precision: 2);

        // Opting out (HideOnKeyboard = false) keeps .adm-tab-bar visible even while keyboard is open.
        tabBar.HideOnKeyboard = false;
        ctx.KeyboardHeight = 300f;
        scheduler.FlushFrame();
        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 390f, 780f);

        Assert.True(ctx.IsKeyboardVisible);
        Assert.False(arena.HasClassAtom(wrapNode, hiddenAtom));
        barNode = FindNodeByClass(arena, tabBar.RootNode, barAtom);
        Assert.False(barNode.IsNone);
        Assert.Equal(AdmThemeToken.DefaultLight.TabBarHeight, arena.GetBoxModel(barNode).BorderBox.Height, precision: 2);

        UnmountAndDispose(tabBar, arena);
        for (var i = 0; i < items.Length; i++)
        {
            items[i].Dispose();
        }
        scheduler.FlushFrame();
        Assert.Equal(baseline, arena.ActiveCount);
    }

    [Fact]
    public void DemoMobile_MobileShowcaseApp_HidesAndRestoresAdmTabBarViaFrameworkHideOnKeyboard_AndUsesPlatformPermissions()
    {
        // Permission contracts must resolve cleanly from WowUI.Platform.Abstractions (no Demo.Mobile duplicate).
        Assert.Equal("WowUI.Platform.Abstractions", typeof(MobilePermissionKind).Namespace);
        Assert.Equal("WowUI.Platform.Abstractions", typeof(MobilePermissionStatus).Namespace);
        Assert.Equal("WowUI.Platform.Abstractions", typeof(IMobilePermissionService).Namespace);
        Assert.Equal("WowUI.Platform.Abstractions", typeof(HeadlessMobilePermissionService).Namespace);

        // Contract check: MobileShowcaseApp.wowui delegates TabBar keyboard hiding to framework AdmTabBar.HideOnKeyboard (no manual @if).
        var repoRoot = LocateRepositoryRoot();
        var showcaseWowuiPath = Path.Combine(repoRoot, "samples", "WowUI.Demo.Mobile", "MobileShowcaseApp.wowui");
        var showcaseWowui = File.ReadAllText(showcaseWowuiPath);
        Assert.Contains("<AdmTabBar", showcaseWowui, StringComparison.Ordinal);
        Assert.DoesNotContain("@if (!IsKeyboardVisible", showcaseWowui, StringComparison.Ordinal);

        // End-to-end iOS MobileShowcaseHost verification: UseAntDesignMobile() auto-syncs AdmConfigContext.KeyboardHeight
        // and framework AdmTabBar.HideOnKeyboard collapses/restores the bottom bar without double-padding Bottom SafeArea.
        using var iosHost = new MobileShowcaseHost(TargetPlatformKind.IOS);
        iosHost.PlatformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        iosHost.PlatformHost.OnSurfaceCreated(0xB303, physicalWidth: 1179, physicalHeight: 2556, scaleFactor: 3f);
        _ = iosHost.RenderFrame(forceRender: true);

        var admCtx = AdmConfigContext.Resolve(arena: iosHost.Arena, node: iosHost.RootNode);
        Assert.Equal(59f, admCtx.SafeAreaTop, precision: 2);
        Assert.Equal(34f, admCtx.SafeAreaBottom, precision: 2);
        Assert.Equal(0f, admCtx.KeyboardHeight, precision: 2);
        Assert.False(admCtx.IsKeyboardVisible);

        var wrapAtom = CssAtomRegistry.Intern("adm-tab-bar-wrap");
        var hiddenAtom = CssAtomRegistry.Intern("adm-tab-bar-hidden");
        var barAtom = CssAtomRegistry.Intern("adm-tab-bar");

        var wrapNode = FindNodeByClass(iosHost.Arena, iosHost.RootNode, wrapAtom);
        var barNode = FindNodeByClass(iosHost.Arena, iosHost.RootNode, barAtom);
        Assert.False(wrapNode.IsNone);
        Assert.False(barNode.IsNone);
        Assert.Equal(AdmThemeToken.DefaultLight.TabBarHeight, iosHost.Arena.GetBoxModel(barNode).BorderBox.Height, precision: 2);

        // Show 336pt iOS keyboard with Home Indicator subtraction -> net KeyboardHeight = 302pt, Bottom stays 34pt.
        iosHost.PlatformHost.IosHost!.SafeAreaObserver.OnKeyboardWillChangeFrame(
            new IosCgRect(0.0, 852.0 - 336.0, 393.0, 336.0),
            windowLogicalHeight: 852.0,
            animationDurationMs: 250.0,
            subtractBottomSafeArea: true);
        _ = iosHost.RenderFrame(forceRender: true);

        Assert.Equal(34f, admCtx.SafeAreaBottom, precision: 2);
        Assert.Equal(302f, admCtx.KeyboardHeight, precision: 2);
        Assert.True(admCtx.IsKeyboardVisible);
        Assert.Equal(336f, iosHost.RootPadding.Bottom, precision: 2);
        Assert.True(iosHost.Arena.HasClassAtom(wrapNode, hiddenAtom));
        Assert.Equal(0f, iosHost.Arena.GetBoxModel(wrapNode).BorderBox.Height, precision: 2);
        Assert.True(FindNodeByClass(iosHost.Arena, iosHost.RootNode, barAtom).IsNone);

        // Hide keyboard -> AdmTabBar restores cleanly at 50dp.
        iosHost.PlatformHost.IosHost.SafeAreaObserver.OnKeyboardWillHide(animationDurationMs: 200.0);
        _ = iosHost.RenderFrame(forceRender: true);

        Assert.Equal(34f, admCtx.SafeAreaBottom, precision: 2);
        Assert.Equal(0f, admCtx.KeyboardHeight, precision: 2);
        Assert.False(admCtx.IsKeyboardVisible);
        Assert.Equal(34f, iosHost.RootPadding.Bottom, precision: 2);
        Assert.False(iosHost.Arena.HasClassAtom(wrapNode, hiddenAtom));
        barNode = FindNodeByClass(iosHost.Arena, iosHost.RootNode, barAtom);
        Assert.False(barNode.IsNone);
        Assert.Equal(AdmThemeToken.DefaultLight.TabBarHeight, iosHost.Arena.GetBoxModel(barNode).BorderBox.Height, precision: 2);
    }

    // =========================================================================
    // 9. MOB-07a Live Touch AdmPullToRefresh (Zero Node Leaks)
    // =========================================================================

    private sealed class PullToRefreshSessionRoot : WowComponent
    {
        public AdmPullToRefresh PullToRefresh { get; }
        public NodeId ScrollNode { get; private set; } = NodeId.None;

        public PullToRefreshSessionRoot(Func<CancellationToken, Task> onRefreshAsync)
        {
            PullToRefresh = new AdmPullToRefresh
            {
                Threshold = 60f,
                OnRefreshAsync = onRefreshAsync,
                DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag d) =>
                {
                    var content = ctx.CreateElement(ElementTag.Div, "ptr-body");
                    StyleResolver.SetInlineStyle(ctx.Arena, content, new StyleDeclaration
                    {
                        Width = 390f,
                        Height = 800f,
                        Background = ColorRgba.FromHex("#FFFFFF")
                    });
                    ref var contentExt = ref LayoutStyleTable.Edit(ctx.Arena, content);
                    contentExt.HasFlexShrink = true;
                    contentExt.FlexShrink = 0f;
                    ctx.AttachChild(parent, content);
                }
            };
        }

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var scroll = ctx.CreateElement(ElementTag.ScrollView, "ptr-scroll");
            StyleResolver.SetInlineStyle(ctx.Arena, scroll, new StyleDeclaration
            {
                Width = 390f,
                Height = 600f
            });
            LayoutStyleTable.Edit(ctx.Arena, scroll).SetOverflow(OverflowMode.Hidden, OverflowMode.Scroll);
            ctx.MountChild(PullToRefresh, scroll, ref disposables);
            ScrollNode = scroll;
            return scroll;
        }
    }

    [Fact]
    public void AdmPullToRefresh_LiveTouchDragAtScrollTop_ReachesCanReleaseTriggersOnRefreshAsyncAndZeroNodeLeaks()
    {
        var builder = WowUIMobileApplication.CreateBuilder();
        builder.ConfigureMobile(m =>
        {
            m.Platform = TargetPlatformKind.Android;
            m.InitialSafeArea = new SafeAreaInsets(0f, 0f, 0f, 0f);
        });
        builder.UseAntDesignMobile(opts => opts.Locale = AdmLocale.EnUS);

        using var app = builder.Build();
        using var session = app.CreateSession();
        var baselineNodes = session.Arena.ActiveCount;

        var refreshed = 0;
        var refreshGate = new TaskCompletionSource();
        var root = new PullToRefreshSessionRoot(_ =>
        {
            refreshed++;
            return refreshGate.Task;
        });
        session.Mount(root, ownsComponent: false);

        session.Platform.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        session.Platform.OnSurfaceCreated(0xF601, physicalWidth: 780, physicalHeight: 1200, scaleFactor: 2f); // 390x600 logical
        var initialFrame = session.RenderFrame(forceRender: true);
        Assert.False(initialFrame.Skipped);

        Assert.Equal(0f, LayoutStyleTable.GetScrollState(session.Arena, root.ScrollNode).ScrollOffsetY, precision: 2);
        Assert.Equal(0f, root.PullToRefresh.PullDistance, precision: 2);
        Assert.Equal(AdmPullStatus.Pulling, root.PullToRefresh.Status);

        // Downward touch drag at scroll top: Began -> Moved(+60dp, Pulling) -> Moved(+140dp, CanRelease) -> Ended
        session.DispatchTouch(new TouchPoint(1, 180f, 100f, 1f, TouchPhase.Began), timestampMs: 100);
        session.DispatchTouch(new TouchPoint(1, 180f, 160f, 1f, TouchPhase.Moved), timestampMs: 120);
        Assert.True(root.PullToRefresh.PullDistance > 0f);
        Assert.Equal(AdmPullStatus.Pulling, root.PullToRefresh.Status);

        session.DispatchTouch(new TouchPoint(1, 180f, 240f, 1f, TouchPhase.Moved), timestampMs: 140);
        _ = session.RenderFrame(forceRender: true);
        Assert.True(root.PullToRefresh.PullDistance >= root.PullToRefresh.Threshold);
        Assert.Equal(AdmPullStatus.CanRelease, root.PullToRefresh.Status);
        Assert.Equal(0f, LayoutStyleTable.GetScrollState(session.Arena, root.ScrollNode).ScrollOffsetY, precision: 2);
        Assert.Equal(0, refreshed);

        // Release triggers OnRefreshAsync cleanly
        session.DispatchTouch(new TouchPoint(1, 180f, 240f, 1f, TouchPhase.Ended), timestampMs: 160);
        Assert.Equal(1, refreshed);
        Assert.Equal(AdmPullStatus.Refreshing, root.PullToRefresh.Status);

        // Completing async refresh transitions cleanly to Complete and collapses PullDistance to 0
        refreshGate.SetResult();
        session.Scheduler.FlushFrame();
        _ = session.RenderFrame(forceRender: true);
        Assert.Equal(AdmPullStatus.Complete, root.PullToRefresh.Status);
        Assert.Equal(0f, root.PullToRefresh.PullDistance, precision: 2);
        Assert.Equal(1, refreshed);

        // Unmount & dispose verifies zero node leaks
        root.Unmount(session.Arena);
        root.Dispose();
        session.Scheduler.FlushFrame();
        Assert.Equal(baselineNodes, session.Arena.ActiveCount);
    }

    [Fact]
    public void AdmPullToRefresh_ScrollAwayFromTopThenReverseInSameGesture_DoesNotReEngagePullMidScroll()
    {
        var builder = WowUIMobileApplication.CreateBuilder();
        builder.ConfigureMobile(m =>
        {
            m.Platform = TargetPlatformKind.Android;
            m.InitialSafeArea = new SafeAreaInsets(0f, 0f, 0f, 0f);
        });
        builder.UseAntDesignMobile(opts => opts.Locale = AdmLocale.EnUS);

        using var app = builder.Build();
        using var session = app.CreateSession();
        var root = new PullToRefreshSessionRoot(_ => Task.CompletedTask);
        session.Mount(root, ownsComponent: false);

        session.Platform.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        session.Platform.OnSurfaceCreated(0xF602, physicalWidth: 780, physicalHeight: 1200, scaleFactor: 2f);
        _ = session.RenderFrame(forceRender: true);

        // Start touch at scroll top, drag upward to scroll down into content, then reverse downward in same gesture.
        session.DispatchTouch(new TouchPoint(1, 180f, 200f, 1f, TouchPhase.Began), timestampMs: 100);
        session.DispatchTouch(new TouchPoint(1, 180f, 140f, 1f, TouchPhase.Moved), timestampMs: 116);
        Assert.True(LayoutStyleTable.GetScrollState(session.Arena, root.ScrollNode).ScrollOffsetY > 10f);
        Assert.Equal(0f, root.PullToRefresh.PullDistance, precision: 2);

        // Reverse downward back past start Y in the same continuous touch gesture: must NOT hijack pull-to-refresh.
        session.DispatchTouch(new TouchPoint(1, 180f, 220f, 1f, TouchPhase.Moved), timestampMs: 132);
        session.DispatchTouch(new TouchPoint(1, 180f, 290f, 1f, TouchPhase.Moved), timestampMs: 148);
        Assert.Equal(0f, root.PullToRefresh.PullDistance, precision: 2);
        Assert.Equal(AdmPullStatus.Pulling, root.PullToRefresh.Status);

        session.DispatchTouch(new TouchPoint(1, 180f, 290f, 1f, TouchPhase.Ended), timestampMs: 164);
        root.Unmount(session.Arena);
        root.Dispose();
    }

    [Fact]
    public void Mob08b_AdmControls_TriggerAmbientHaptics_AndAdmImageViewerSupportsPinchZoom()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Mob08bControlsRoot");
        var haptics = new HeadlessMobileHapticsService();
        using var hapticsReg = MobileHapticsAmbient.Register(arena, haptics);

        using var sw = new AdmSwitch();
        sw.Mount(arena, root);
        scheduler.FlushFrame();
        sw.Toggle();
        Assert.Equal(MobileHapticFeedbackKind.Selection, haptics.LastKind);

        using var stepper = new AdmStepper { Min = 0, Max = 10, Value = 2 };
        stepper.Mount(arena, root);
        scheduler.FlushFrame();
        stepper.Increment();
        Assert.Equal(2, haptics.TriggerCount);

        using var slider = new AdmSlider { Min = 0f, Max = 100f, Step = 10f, Value = 20f };
        slider.Mount(arena, root);
        scheduler.FlushFrame();
        slider.SetValue(50f);
        Assert.Equal(3, haptics.TriggerCount);

        using var ptr = new AdmPullToRefresh { Threshold = 50f };
        ptr.Mount(arena, root);
        scheduler.FlushFrame();
        ptr.PullBy(60f);
        Assert.Equal(MobileHapticFeedbackKind.MediumImpact, haptics.LastKind);
        Assert.Equal(4, haptics.TriggerCount);

        using var viewer = new AdmImageViewer { Images = ["https://example.test/1.png", "https://example.test/2.png"], Visible = true };
        viewer.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.Equal(1f, viewer.ZoomScale, precision: 3);
        viewer.ApplyPinchZoom(2.2f);
        Assert.Equal(2.2f, viewer.ZoomScale, precision: 2);
        viewer.Next();
        Assert.Equal(1f, viewer.ZoomScale, precision: 3);

        viewer.Unmount(arena);
        ptr.Unmount(arena);
        slider.Unmount(arena);
        stepper.Unmount(arena);
        sw.Unmount(arena);
        scheduler.FlushFrame();
    }

    // =========================================================================
    // 10. MOB-07b / MOB-07c Demo.Mobile Router Push/Pop Detail Page & Clipboard
    // =========================================================================

    [Fact]
    public void DemoMobile_RouterPushPopDetailPage_AndNativeClipboard_WorkEndToEnd()
    {
        // Device feature contracts resolve cleanly from WowUI.Platform.Abstractions (no Demo.Mobile duplicate).
        Assert.Equal("WowUI.Platform.Abstractions", typeof(MobileLauncherIconPreset).Namespace);
        Assert.Equal("WowUI.Platform.Abstractions", typeof(MobileAudioPreset).Namespace);
        Assert.Equal("WowUI.Platform.Abstractions", typeof(IMobileDeviceFeatureService).Namespace);
        Assert.Equal("WowUI.Platform.Abstractions", typeof(HeadlessMobileDeviceFeatureService).Namespace);
        Assert.True(typeof(IThemeableComponent).IsAssignableFrom(typeof(MobileDetailPage)));

        using var androidHost = new MobileShowcaseHost(
            TargetPlatformKind.Android,
            new SafeAreaInsets(Top: 32f, Right: 0f, Bottom: 24f, Left: 0f));

        androidHost.PlatformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        androidHost.PlatformHost.OnSurfaceCreated(0xA201, physicalWidth: 1236, physicalHeight: 2745, scaleFactor: 3f);
        _ = androidHost.RenderFrame(forceRender: true);

        // Initial route is /home via wired WowRouter
        Assert.NotNull(androidHost.Router);
        Assert.Equal("/home", androidHost.Router.CurrentLocation.Value.Path);
        Assert.False(androidHost.App.IsDetailRoute.Value);
        Assert.False(androidHost.CanHandleBack);

        // Tap "Open Detail ›" on MobileHomePage -> pushes /detail/impeller onto WowRouter
        var openDetailNode = FindNodeByText(androidHost.Arena, androidHost.RootNode, "Open Detail ›");
        Assert.False(openDetailNode.IsNone, "Expected 'Open Detail ›' button on MobileHomePage.");
        var openDetailBox = androidHost.Arena.GetBoxModel(openDetailNode).BorderBox;
        TapPoint(
            androidHost,
            pointerId: 1,
            openDetailBox.X + (openDetailBox.Width * 0.5f),
            openDetailBox.Y + (openDetailBox.Height * 0.5f),
            startMs: 100);
        _ = androidHost.RenderFrame(forceRender: true);

        Assert.Equal("/detail/impeller", androidHost.Router.CurrentLocation.Value.Path);
        Assert.Equal("/detail/impeller", androidHost.App.CurrentRoutePath.Value);
        Assert.True(androidHost.App.IsDetailRoute.Value);
        Assert.Equal("impeller", androidHost.App.DetailTopic.Value);
        Assert.True(androidHost.CanHandleBack);

        // Detail route hides bottom AdmTabBar and renders MobileDetailPage actions
        var tabBarAtom = CssAtomRegistry.Intern("adm-tab-bar");
        Assert.True(FindNodeByClass(androidHost.Arena, androidHost.RootNode, tabBarAtom).IsNone);
        Assert.False(FindNodeByText(androidHost.Arena, androidHost.RootNode, "Copy Detail").IsNone);
        Assert.False(FindNodeByText(androidHost.Arena, androidHost.RootNode, "Back to Tab").IsNone);

        // Native Clipboard copy/paste round-trip updates ClipboardStatusText via PlatformHost.Clipboard
        androidHost.App.CopyTelemetryToClipboard();
        Assert.True(androidHost.PlatformHost.Clipboard.TryGetText(out var copiedTelemetry));
        Assert.Contains("/detail/impeller", copiedTelemetry, StringComparison.Ordinal);
        Assert.StartsWith("Copied:", androidHost.App.ClipboardStatusText.Value, StringComparison.Ordinal);

        Assert.True(androidHost.PlatformHost.Clipboard.SetText("WowUI Mobile Clipboard Paste"));
        androidHost.App.PasteFromClipboard();
        Assert.Equal("Pasted: WowUI Mobile Clipboard Paste", androidHost.App.ClipboardStatusText.Value);

        // System Back pops cleanly from /detail/impeller -> /home via WowRouter and restores AdmTabBar
        Assert.True(androidHost.HandleBackNavigation());
        _ = androidHost.RenderFrame(forceRender: true);

        Assert.Equal("/home", androidHost.Router.CurrentLocation.Value.Path);
        Assert.False(androidHost.App.IsDetailRoute.Value);
        Assert.Equal("home", androidHost.App.ActiveTab.Value);
        Assert.False(androidHost.CanHandleBack);
        Assert.False(androidHost.HandleBackNavigation());
        Assert.False(FindNodeByClass(androidHost.Arena, androidHost.RootNode, tabBarAtom).IsNone);
    }

    private static NodeId FindNodeByClass(NodeArena arena, NodeId current, ushort classAtom)
    {
        if (current.IsNone || !arena.IsAlive(current)) return NodeId.None;
        if (arena.GetClassAtoms(current).Contains(classAtom)) return current;
        var child = arena.GetTopology(current).FirstChild;
        while (!child.IsNone)
        {
            var found = FindNodeByClass(arena, child, classAtom);
            if (!found.IsNone) return found;
            child = arena.GetTopology(child).NextSibling;
        }
        return NodeId.None;
    }

    private static int CountNodesByClass(NodeArena arena, NodeId current, ushort classAtom)
    {
        if (current.IsNone || !arena.IsAlive(current)) return 0;
        var count = arena.GetClassAtoms(current).Contains(classAtom) ? 1 : 0;
        var child = arena.GetTopology(current).FirstChild;
        while (!child.IsNone)
        {
            count += CountNodesByClass(arena, child, classAtom);
            child = arena.GetTopology(child).NextSibling;
        }
        return count;
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    private static void UnmountAndDispose(WowComponent component, NodeArena arena)
    {
        component.Unmount(arena);
        component.Dispose();
    }

    private static void TapPoint(MobileShowcaseHost host, int pointerId, float x, float y, double startMs)
    {
        host.DispatchTouch(new TouchPoint(pointerId, x, y, 1f, TouchPhase.Began), timestampMs: startMs);
        host.DispatchTouch(new TouchPoint(pointerId, x, y, 1f, TouchPhase.Ended), timestampMs: startMs + 30.0);
    }

    private static NodeId FindNodeByText(NodeArena arena, NodeId current, string expectedText)
    {
        if (current.IsNone || !arena.IsAlive(current))
        {
            return NodeId.None;
        }

        if (string.Equals(arena.GetText(current), expectedText, StringComparison.Ordinal))
        {
            return current;
        }

        var child = arena.GetTopology(current).FirstChild;
        while (!child.IsNone)
        {
            var found = FindNodeByText(arena, child, expectedText);
            if (!found.IsNone)
            {
                return found;
            }
            child = arena.GetTopology(child).NextSibling;
        }

        return NodeId.None;
    }

    private static NodeId FindFirstScrollContainer(NodeArena arena, NodeId current)
    {
        if (current.IsNone || !arena.IsAlive(current))
        {
            return NodeId.None;
        }

        if (LayoutStyleTable.GetStyle(arena, current).IsScrollContainer)
        {
            return current;
        }

        var child = arena.GetTopology(current).FirstChild;
        while (!child.IsNone)
        {
            var found = FindFirstScrollContainer(arena, child);
            if (!found.IsNone)
            {
                return found;
            }
            child = arena.GetTopology(child).NextSibling;
        }

        return NodeId.None;
    }

    private static NodeId FindFirstNodeByTag(NodeArena arena, NodeId current, ElementTag tag)
    {
        if (current.IsNone || !arena.IsAlive(current))
        {
            return NodeId.None;
        }

        if (arena.GetTag(current) == tag)
        {
            return current;
        }

        var child = arena.GetTopology(current).FirstChild;
        while (!child.IsNone)
        {
            var found = FindFirstNodeByTag(arena, child, tag);
            if (!found.IsNone)
            {
                return found;
            }
            child = arena.GetTopology(child).NextSibling;
        }

        return NodeId.None;
    }

    private static string LocateRepositoryRoot()
    {
        string[] probeRoots = [AppContext.BaseDirectory, Directory.GetCurrentDirectory()];
        for (var i = 0; i < probeRoots.Length; i++)
        {
            var dir = new DirectoryInfo(probeRoots[i]);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "WowUI.slnx")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
        }

        throw new DirectoryNotFoundException("Could not locate WowUI.slnx above test output or working directory.");
    }

    [Fact]
    public void AdmInput_OverlongPastedTextOnMobileViewport_ClipsSingleLineScrollsToCaret_AndPreservesClearButtonWidth()
    {
        using var androidHost = new MobileShowcaseHost(
            TargetPlatformKind.Android,
            new SafeAreaInsets(Top: 32f, Right: 0f, Bottom: 0f, Left: 0f));

        androidHost.PlatformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        androidHost.PlatformHost.OnSurfaceCreated(0xA881, physicalWidth: 1440, physicalHeight: 3200, scaleFactor: 3f);
        _ = androidHost.RenderFrame(forceRender: true);

        // Navigate to Controls tab where AdmInput lives
        var controlsTab = FindNodeByText(androidHost.Arena, androidHost.RootNode, "Controls");
        Assert.False(controlsTab.IsNone);
        var controlsBox = androidHost.Arena.GetBoxModel(controlsTab).BorderBox;
        TapPoint(androidHost, pointerId: 10, controlsBox.X + (controlsBox.Width * 0.5f), controlsBox.Y + (controlsBox.Height * 0.5f), startMs: 100);
        _ = androidHost.RenderFrame(forceRender: true);

        var placeholder = FindNodeByText(androidHost.Arena, androidHost.RootNode, "Tap to type (English / 中文拼音)...");
        Assert.False(placeholder.IsNone);
        var placeholderBox = androidHost.Arena.GetBoxModel(placeholder).BorderBox;
        TapPoint(androidHost, pointerId: 11, placeholderBox.X + 12f, placeholderBox.Y + (placeholderBox.Height * 0.5f), startMs: 200);
        _ = androidHost.RenderFrame(forceRender: true);

        var focusedInput = androidHost.Session.Context.Focus.FocusedNode;
        Assert.Equal(ElementTag.Input, androidHost.Arena.GetTag(focusedInput));

        const string pasted = "Mobile (Android) | NImpeller (Vulkan Live GPU, DualThread) | 480x1067 @3.0x | Clicks=0 | Route=/device";
        var androidIme = Assert.IsType<AndroidImeBridge>(androidHost.PlatformHost.ImeBridge);
        androidIme.CommitText(pasted, newCursorPosition: 1);

        DisplayListCommand? capturedText = null;
        LayoutRect? capturedCaret = null;
        var sawInputClip = false;
        var inputBox = default(LayoutRect);

        // First render to compute layout after Clear button mounts
        _ = androidHost.RenderFrame(forceRender: true);
        inputBox = androidHost.Arena.GetBoxModel(focusedInput).ContentBox;
        var clearBtn = FindNodeByClass(androidHost.Arena, androidHost.RootNode, CssAtomRegistry.Intern("adm-input-clear"));
        Assert.False(clearBtn.IsNone, "Expected AdmInput clear button to appear for non-empty text.");
        var clearBox = androidHost.Arena.GetBoxModel(clearBtn).BorderBox;

        // Verify AdmInput element stays strictly single-line 28dp tall, overflow-hidden, and clear button never shrinks below 24dp.
        Assert.Equal(28f, inputBox.Height, precision: 1);
        Assert.Equal(24f, clearBox.Width, precision: 1);
        Assert.Equal(24f, clearBox.Height, precision: 1);
        Assert.True(inputBox.Right <= clearBox.X, $"Input contentBox (Right={inputBox.Right:F1}) must stay left of clear button (X={clearBox.X:F1}).");
        var inputExt = LayoutStyleTable.GetStyle(androidHost.Arena, focusedInput);
        Assert.Equal(OverflowMode.Hidden, inputExt.OverflowX);
        Assert.Equal(OverflowMode.Hidden, inputExt.OverflowY);

        void CaptureFrame(DisplayList dl)
        {
            var cmds = dl.Commands;
            for (var i = 0; i < cmds.Count; i++)
            {
                var cmd = cmds[i];
                if ((cmd.Kind == DisplayListCommandKind.PushClipRect || cmd.Kind == DisplayListCommandKind.PushClipRRect)
                    && MathF.Abs(cmd.Rect.X - inputBox.X) <= 1f
                    && MathF.Abs(cmd.Rect.Y - inputBox.Y) <= 1f
                    && MathF.Abs(cmd.Rect.Width - inputBox.Width) <= 1f
                    && MathF.Abs(cmd.Rect.Height - inputBox.Height) <= 1f)
                {
                    sawInputClip = true;
                }
                else if (cmd.Kind == DisplayListCommandKind.DrawText && string.Equals(cmd.Text, pasted, StringComparison.Ordinal))
                {
                    capturedText = cmd;
                }
                else if (cmd.Kind == DisplayListCommandKind.DrawRect
                    && cmd.Rect.Width is >= 1f and <= 2.5f
                    && cmd.Rect.Height >= 14f
                    && cmd.Rect.X >= inputBox.X - 1f
                    && cmd.Rect.X <= inputBox.Right + 1f
                    && cmd.Rect.Y >= inputBox.Y - 1f
                    && cmd.Rect.Bottom <= inputBox.Bottom + 1f)
                {
                    capturedCaret = cmd.Rect;
                }
            }
        }

        androidHost.Backend.RasterFrameExecuting += CaptureFrame;
        try
        {
            _ = androidHost.RenderFrame(forceRender: true);
            androidHost.Backend.Flush();
        }
        finally
        {
            androidHost.Backend.RasterFrameExecuting -= CaptureFrame;
        }

        var scrollX = androidHost.Pipeline.GetSingleLineInputScrollX(focusedInput);
        Assert.True(sawInputClip, "Expected AdmInput <input> to push a clip rect matching its contentBox.");
        Assert.True(scrollX > 100f, $"Expected horizontal caret-following scrollX > 100dp for 102-char string, got {scrollX:F1}.");
        Assert.True(capturedText.HasValue, "Expected DrawText command for pasted 102-char text.");
        Assert.True(capturedText!.Value.Rect.X < inputBox.X - 50f, "Expected DrawText shifted left by scrollX.");
        Assert.True(capturedText.Value.Rect.Width > inputBox.Width + 100f, "Expected unwrapped single-line DrawText width.");
        Assert.Equal(TextBaselineAlignment.Middle, capturedText.Value.TextStyle?.BaselineAlignment);
        Assert.True(capturedCaret.HasValue, "Expected caret DrawRect strictly inside AdmInput contentBox.");
        Assert.True(capturedCaret!.Value.X > inputBox.Right - 10f && capturedCaret.Value.Right <= inputBox.Right + 0.1f,
            $"Expected caret pinned near right edge of inputBox [{inputBox.X:F1}, {inputBox.Right:F1}], got [{capturedCaret.Value.X:F1}, {capturedCaret.Value.Right:F1}].");
        Assert.True(
            MathF.Abs((capturedCaret.Value.Y + (capturedCaret.Value.Height * 0.5f)) - (inputBox.Y + (inputBox.Height * 0.5f))) <= 0.5f,
            "Expected caret vertically centered inside 28dp AdmInput.");

        // Tapping clear resets value, scroll offset, and restores placeholder cleanly
        TapPoint(androidHost, pointerId: 12, clearBox.X + (clearBox.Width * 0.5f), clearBox.Y + (clearBox.Height * 0.5f), startMs: 350);
        _ = androidHost.RenderFrame(forceRender: true);
        Assert.Equal(string.Empty, androidHost.App.ImeInputText.Value);
        Assert.Equal(0f, androidHost.Pipeline.GetSingleLineInputScrollX(focusedInput), precision: 2);
        Assert.False(FindNodeByText(androidHost.Arena, androidHost.RootNode, "Tap to type (English / 中文拼音)...").IsNone);
    }

    private sealed class MobileManualTimeProvider : TimeProvider
    {
        private long _ticks = 2_000_000;
        public override long TimestampFrequency => 10_000_000L;
        public override long GetTimestamp() => _ticks;
        public void AdvanceMs(double ms) => _ticks += (long)(ms * 10_000.0);
    }

    [Fact]
    public void MobileSession_OnDemandCaretBlink_TogglesVisibilityAt530MsWithoutContinuousVsync_AndResetsOnTypingOrBlur()
    {
        using var androidHost = new MobileShowcaseHost(
            TargetPlatformKind.Android,
            new SafeAreaInsets(Top: 32f, Right: 0f, Bottom: 0f, Left: 0f));
        var clock = new MobileManualTimeProvider();
        androidHost.Pipeline.AnimationClock = clock;

        androidHost.PlatformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        androidHost.PlatformHost.OnSurfaceCreated(0xA882, physicalWidth: 1440, physicalHeight: 3200, scaleFactor: 3f);
        _ = androidHost.RenderFrame(forceRender: true);

        // Unfocused: no caret blink timer requested and no continuous VSync needed
        Assert.Null(androidHost.Session.NextCaretBlinkDelayMs);
        Assert.False(androidHost.Session.NeedsContinuousFrames);

        // Switch to Controls tab and focus AdmInput
        var controlsTab = FindNodeByText(androidHost.Arena, androidHost.RootNode, "Controls");
        var controlsBox = androidHost.Arena.GetBoxModel(controlsTab).BorderBox;
        TapPoint(androidHost, pointerId: 20, controlsBox.X + (controlsBox.Width * 0.5f), controlsBox.Y + (controlsBox.Height * 0.5f), startMs: 100);
        _ = androidHost.RenderFrame(forceRender: true);

        var placeholder = FindNodeByText(androidHost.Arena, androidHost.RootNode, "Tap to type (English / 中文拼音)...");
        var placeholderBox = androidHost.Arena.GetBoxModel(placeholder).BorderBox;
        TapPoint(androidHost, pointerId: 21, placeholderBox.X + 12f, placeholderBox.Y + (placeholderBox.Height * 0.5f), startMs: 200);
        _ = androidHost.RenderFrame(forceRender: true);

        // Focused: caret is visible, low-power blink delay ~530ms is reported, while NeedsContinuousFrames remains false (no 120Hz drain!)
        Assert.True(androidHost.Pipeline.IsCaretVisible);
        Assert.False(androidHost.Session.NeedsContinuousFrames);
        Assert.InRange(androidHost.Session.NextCaretBlinkDelayMs ?? -1.0, 529.0, 530.1);

        // Early wakeup at 250ms skips cleanly without toggling
        clock.AdvanceMs(250.0);
        Assert.True(androidHost.Session.RenderCaretBlinkFrame().Skipped);
        Assert.True(androidHost.Pipeline.IsCaretVisible);
        Assert.InRange(androidHost.Session.NextCaretBlinkDelayMs ?? -1.0, 279.0, 281.0);

        // Reaching 530ms toggles caret hidden via RenderCaretBlinkFrame()
        clock.AdvanceMs(285.0);
        var blinkOff = androidHost.Session.RenderCaretBlinkFrame();
        Assert.False(blinkOff.Skipped);
        Assert.False(androidHost.Pipeline.IsCaretVisible);

        // Another 530ms toggles caret visible again
        clock.AdvanceMs(530.0);
        var blinkOn = androidHost.Session.RenderCaretBlinkFrame();
        Assert.False(blinkOn.Skipped);
        Assert.True(androidHost.Pipeline.IsCaretVisible);

        // Blink off, then typing immediately restores solid-visible caret and resets 530ms delay
        clock.AdvanceMs(530.0);
        Assert.False(androidHost.Session.RenderCaretBlinkFrame().Skipped);
        Assert.False(androidHost.Pipeline.IsCaretVisible);
        var androidIme = Assert.IsType<AndroidImeBridge>(androidHost.PlatformHost.ImeBridge);
        androidIme.CommitText("Hi", newCursorPosition: 1);
        _ = androidHost.RenderFrame(forceRender: false);
        Assert.True(androidHost.Pipeline.IsCaretVisible);
        Assert.InRange(androidHost.Session.NextCaretBlinkDelayMs ?? -1.0, 529.0, 530.1);

        // Tapping outside blurs input and clears NextCaretBlinkDelayMs -> null
        TapPoint(androidHost, pointerId: 22, 20f, 90f, startMs: 400);
        _ = androidHost.RenderFrame(forceRender: false);
        Assert.Null(androidHost.Session.NextCaretBlinkDelayMs);
    }

    [Fact]
    public async Task MobileSystemBars_AutoSamplesEdgeChrome_FlipsIconContrastByLuminance_SupportsGradientCustomAndImmersiveBottom_AcrossAndroidAndIos()
    {
        foreach (var platform in new[] { TargetPlatformKind.Android, TargetPlatformKind.IOS })
        {
            var initialSafe = platform == TargetPlatformKind.IOS
                ? new SafeAreaInsets(Top: 59f, Right: 0f, Bottom: 34f, Left: 0f)
                : new SafeAreaInsets(Top: 56f, Right: 0f, Bottom: 24f, Left: 0f);

            using var showcase = new MobileShowcaseHost(platform, initialSafe, useGpuRenderer: true);
            showcase.PlatformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
            showcase.PlatformHost.OnSurfaceCreated(
                platform == TargetPlatformKind.IOS ? 0xA991 : 0xA992,
                physicalWidth: 1440,
                physicalHeight: 3200,
                scaleFactor: 3f);

            var appearanceEvents = new List<ResolvedMobileSystemBars>();
            showcase.Session.SystemBarsAppearanceChanged += appearanceEvents.Add;

            DisplayList? capturedDl = null;
            showcase.Pipeline.OverlayPaintHook = dl =>
            {
                var snap = new DisplayList();
                snap.CopyFrom(dl);
                capturedDl = snap;
            };

            // 1. Default /home in Light Theme: Auto samples white AdmNavBar (#FFFFFF) & AdmTabBar (#FFFFFF)
            //    into Top & Bottom SafeArea backdrops (eliminating the #F5F5F5 gray seam) and uses dark OS icons.
            _ = showcase.RenderFrame(forceRender: true);
            var homeBars = showcase.Session.ResolvedSystemBars;
            Assert.Equal(new ColorRgba(255, 255, 255, 255), homeBars.EffectiveTopColor);
            Assert.Equal(new ColorRgba(255, 255, 255, 255), homeBars.EffectiveBottomColor);
            Assert.True(homeBars.DrawTopBackdrop);
            Assert.True(homeBars.DrawBottomBackdrop);
            Assert.False(homeBars.UseLightStatusBarIcons);
            Assert.False(homeBars.UseLightNavigationBarIcons);

            // 2. Navigate to /immersive: zero explicit TopColor (Auto) automatically samples Brand Blue #2B7FF7,
            //    flips status bar icons to White (Light) even in Light Theme, and BottomImmersive removes bottom root padding!
            var nav = await showcase.Router.NavigateAsync("/immersive");
            Assert.True(nav.IsSuccess);
            _ = showcase.RenderFrame(forceRender: true);

            var immBars = showcase.Session.ResolvedSystemBars;
            Assert.Equal(new ColorRgba(0x2B, 0x7F, 0xF7, 255), immBars.EffectiveTopColor);
            Assert.True(immBars.DrawTopBackdrop);
            Assert.True(immBars.UseLightStatusBarIcons);
            Assert.False(immBars.DrawBottomBackdrop);
            Assert.Equal(initialSafe.Top, showcase.RootPadding.Top, precision: 2);
            Assert.Equal(0f, showcase.RootPadding.Bottom, precision: 2);

            // Soft keyboard opening while BottomImmersive=true still lifts root content above the keyboard.
            showcase.PlatformHost.OnSafeAreaChanged(initialSafe with { KeyboardHeight = 280f });
            _ = showcase.RenderFrame(forceRender: true);
            Assert.Equal(280f, showcase.RootPadding.Bottom, precision: 2);
            if (showcase.PlatformHost.IosHost is { } iosHost)
            {
                iosHost.SafeAreaObserver.OnKeyboardWillHide();
            }
            else
            {
                showcase.PlatformHost.OnSafeAreaChanged(initialSafe);
            }
            _ = showcase.RenderFrame(forceRender: true);
            Assert.Equal(0f, showcase.RootPadding.Bottom, precision: 2);

            // 3. Switch header preset to horizontal gradient ("Auto 渐变") -> emits DrawLinearGradient across Top SafeArea!
            var gradChip = FindNodeByText(showcase.Arena, showcase.RootNode, "Auto 渐变");
            Assert.False(gradChip.IsNone);
            var gradBox = showcase.Arena.GetBoxModel(gradChip).BorderBox;
            TapPoint(showcase, pointerId: 31, gradBox.X + (gradBox.Width * 0.5f), gradBox.Y + (gradBox.Height * 0.5f), startMs: 500);
            _ = showcase.RenderFrame(forceRender: true);
            Assert.True(showcase.Session.ResolvedSystemBars.UseLightStatusBarIcons);
            Assert.NotNull(capturedDl);
            var hasTopSafeGradient = false;
            for (var i = 0; i < capturedDl!.Commands.Count; i++)
            {
                var cmd = capturedDl.Commands[i];
                if (cmd.Kind == DisplayListCommandKind.DrawLinearGradientRRect
                    && MathF.Abs(cmd.Rect.Y) < 0.5f
                    && MathF.Abs(cmd.Rect.Height - initialSafe.Top) < 0.5f)
                {
                    hasTopSafeGradient = true;
                    break;
                }
            }
            Assert.True(hasTopSafeGradient, "Expected horizontal gradient header to extend seamlessly into Top SafeArea.");

            // 4. Switch header preset to explicit Custom Purple ("自定义紫" -> #5B21B6)
            var customChip = FindNodeByText(showcase.Arena, showcase.RootNode, "自定义紫");
            var customBox = showcase.Arena.GetBoxModel(customChip).BorderBox;
            TapPoint(showcase, pointerId: 32, customBox.X + (customBox.Width * 0.5f), customBox.Y + (customBox.Height * 0.5f), startMs: 600);
            _ = showcase.RenderFrame(forceRender: true);
            Assert.Equal(MobileSystemBarColorMode.Custom, showcase.Session.EffectiveSystemBars.TopMode);
            Assert.Equal(new ColorRgba(0x5B, 0x21, 0xB6, 255), showcase.Session.ResolvedSystemBars.EffectiveTopColor);
            Assert.True(showcase.Session.ResolvedSystemBars.UseLightStatusBarIcons);

            // 5. Switch header preset to Auto Light ("Auto 浅白" -> #FFFFFF) -> icons automatically flip back to Dark!
            var lightChip = FindNodeByText(showcase.Arena, showcase.RootNode, "Auto 浅白");
            var lightBox = showcase.Arena.GetBoxModel(lightChip).BorderBox;
            TapPoint(showcase, pointerId: 33, lightBox.X + (lightBox.Width * 0.5f), lightBox.Y + (lightBox.Height * 0.5f), startMs: 700);
            _ = showcase.RenderFrame(forceRender: true);
            Assert.Equal(new ColorRgba(255, 255, 255, 255), showcase.Session.ResolvedSystemBars.EffectiveTopColor);
            Assert.False(showcase.Session.ResolvedSystemBars.UseLightStatusBarIcons);

            // 6. Pop back to /home -> <AdmSystemBars /> unmounts and restores base Auto style & bottom SafeArea padding!
            Assert.True(showcase.App.NavigateBack());
            _ = showcase.RenderFrame(forceRender: true);
            Assert.Equal(MobileSystemBarsStyle.Auto, showcase.Session.EffectiveSystemBars);
            Assert.Equal(initialSafe.Bottom, showcase.RootPadding.Bottom, precision: 2);
            Assert.NotEmpty(appearanceEvents);
        }
    }

    [Fact]
    public void MobileSystemBars_ControllerStack_SupportsOutOfOrderRouterTransitionUnmountAndGlobalOptions()
    {
        var builder = WowUIMobileApplication.CreateBuilder();
        var customBase = MobileSystemBarsStyle.Custom(
            topColor: new ColorRgba(0x0F, 0x17, 0x2A, 255),
            bottomColor: new ColorRgba(0xF8, 0xFA, 0xFC, 255));
        builder.ConfigureMobile(m =>
        {
            m.Platform = TargetPlatformKind.IOS;
            m.InitialSafeArea = new SafeAreaInsets(Top: 59f, Right: 0f, Bottom: 34f, Left: 0f);
            m.SystemBars = customBase;
        });

        using var app = builder.Build();
        using var session = app.CreateSession();
        Assert.Equal(customBase, session.EffectiveSystemBars);

        // Simulate outgoing route override #1 overlapping with incoming route override #2 during 200ms transition
        var outgoing = MobileSystemBarsStyle.Auto.WithTopColor(new ColorRgba(0x2B, 0x7F, 0xF7, 255));
        var incoming = MobileSystemBarsStyle.Auto.WithImmersiveBottom();
        var h1 = session.PushOverride(in outgoing);
        var h2 = session.PushOverride(in incoming);
        Assert.Equal(incoming, session.EffectiveSystemBars);
        Assert.Equal(0f, session.RootPadding.Bottom, precision: 2);

        // Outgoing page #1 unmounts while incoming page #2 remains active
        session.RemoveOverride(h1);
        Assert.Equal(incoming, session.EffectiveSystemBars);
        Assert.Equal(0f, session.RootPadding.Bottom, precision: 2);

        // Incoming page #2 unmounts -> cleanly restores global base style
        session.RemoveOverride(h2);
        Assert.Equal(customBase, session.EffectiveSystemBars);
        Assert.Equal(34f, session.RootPadding.Bottom, precision: 2);
    }

    [Fact]
    public void AdmStepper_RoundingNeverOvershootsMaxOrUndershootsMin_AndAlignsCanIncrement()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var changes = new List<double>();
        using var stepper = new AdmStepper
        {
            Min = 0.004,
            Max = 2.006,
            Digits = 2,
            Step = 0.01,
            Value = 2.0,
            OnChange = changes.Add
        };
        stepper.Mount(arena, root);
        scheduler.FlushFrame();

        Assert.Equal(2.0, stepper.Value);
        Assert.Equal("2.00", stepper.FormattedValue);
        Assert.False(stepper.CanIncrement);

        stepper.Increment();
        Assert.Equal(2.0, stepper.Value);
        Assert.True(stepper.Value <= stepper.Max);
        Assert.Empty(changes);

        stepper.SetValue(2.005);
        Assert.Equal(2.0, stepper.Value);
        Assert.True(stepper.Value <= stepper.Max);
        Assert.Empty(changes);

        stepper.SetValue(0.004);
        Assert.Equal(0.01, stepper.Value);
        Assert.True(stepper.Value >= stepper.Min);
        Assert.Equal("0.01", stepper.FormattedValue);
        Assert.False(stepper.CanDecrement);

        // Exact IEEE-754 decimal boundary (Max = 2.01, Digits = 2) remains reachable without off-by-one floor
        using var exactStepper = new AdmStepper
        {
            Min = 0,
            Max = 2.01,
            Digits = 2,
            Step = 0.01,
            Value = 2.0
        };
        Assert.True(exactStepper.CanIncrement);
        exactStepper.Increment();
        Assert.Equal(2.01, exactStepper.Value, precision: 6);
        Assert.Equal("2.01", exactStepper.FormattedValue);
        Assert.False(exactStepper.CanIncrement);

        stepper.Unmount(arena);
    }
}
