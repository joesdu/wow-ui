#if IOS
#pragma warning disable CA1422 // Compatibility across iOS 15..27 SDKs
#pragma warning disable CA1711 // Standard UIKit UIApplicationDelegate / UISceneDelegate entry point naming convention
using CoreAnimation;
using Foundation;
using ObjCRuntime;
using UIKit;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Platform.Mobile.Ios;
using WowUI.Rendering.Abstractions;

namespace WowUI.Demo.Mobile.Ios;

/// <summary>
/// iOS <c>UIApplicationDelegate</c> delegating window creation and foreground/background lifecycle
/// to <see cref="SceneDelegate"/> via <c>UIApplicationSceneManifest</c> (required on iOS 27+ SDKs).
/// Compiled when building with <c>-p:EnableIosTarget=true -f net11.0-ios</c>.
/// </summary>
[Register("AppDelegate")]
public sealed class AppDelegate : UIApplicationDelegate
{
    public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions)
    {
        Console.WriteLine("[WowUI.iOS] AppDelegate.FinishedLaunching (UIScene lifecycle)");
        return true;
    }
}

/// <summary>
/// iOS <c>UIWindowSceneDelegate</c> hosting <see cref="MobileShowcaseHost"/> inside a
/// <see cref="CAMetalLayer"/>-backed <see cref="UIView"/> with ProMotion, safe-area, keyboard, and multi-touch routing.
/// </summary>
[Register("SceneDelegate")]
public sealed class SceneDelegate : UIWindowSceneDelegate
{
    private MobilePlatformHost? _platformHost;
    private MobileShowcaseHost? _showcase;
    private NSObject? _keyboardShowObserver;
    private NSObject? _keyboardHideObserver;

    public override UIWindow? Window { get; set; }

    public override void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        if (scene is not UIWindowScene windowScene)
        {
            return;
        }

        try
        {
            var bounds = windowScene.CoordinateSpace.Bounds;
            var scale = (float)windowScene.TraitCollection.DisplayScale;
            if (scale <= 0f)
            {
                scale = (float)windowScene.Screen.Scale;
            }
            if (scale <= 0f)
            {
                scale = 3f;
            }

            var iosHost = new IosSurfaceHost(new IosSurfaceHostOptions
            {
                InitialLogicalWidth = (float)bounds.Width,
                InitialLogicalHeight = (float)bounds.Height,
                InitialScaleFactor = scale,
                EnableProMotion = true
            });

            _platformHost = new MobilePlatformHost(iosHost);
            _showcase = new MobileShowcaseHost(_platformHost, ownsPlatformHost: true);

            var runSmoke = NSProcessInfo.ProcessInfo.Arguments.Any(a => string.Equals(a, "--ios-smoke", StringComparison.OrdinalIgnoreCase));
            var controller = new WowUiMetalViewController(_platformHost, _showcase, iosHost, scale, runSmoke);

            Window = new UIWindow(windowScene)
            {
                RootViewController = controller
            };
            Window.MakeKeyAndVisible();

            _keyboardShowObserver = UIKeyboard.Notifications.ObserveWillShow((_, args) =>
            {
                iosHost.SafeAreaObserver.OnKeyboardWillShow((float)args.FrameEnd.Height, args.AnimationDuration * 1000.0);
                RenderAndFlush(_showcase);
            });

            _keyboardHideObserver = UIKeyboard.Notifications.ObserveWillHide((_, args) =>
            {
                iosHost.SafeAreaObserver.OnKeyboardWillHide(args.AnimationDuration * 1000.0);
                RenderAndFlush(_showcase);
            });

            _platformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
            Console.WriteLine($"[WowUI.iOS] SceneDelegate.WillConnect | Bounds={bounds.Width:F0}x{bounds.Height:F0} @{scale:F1}x | Smoke={runSmoke}");
        }
        catch (Exception ex)
        {
            WriteSmokeReport($"[WowUI.iOS] SMOKE FAIL | WillConnect Exception={ex}");
            throw;
        }
    }

    internal static void WriteSmokeReport(string text)
    {
        try
        {
            var docsDir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (!string.IsNullOrEmpty(docsDir))
            {
                Directory.CreateDirectory(docsDir);
                File.WriteAllText(Path.Combine(docsDir, "ios-smoke-result.txt"), text + Environment.NewLine);
            }
        }
        catch
        {
            // Best-effort diagnostics write
        }
    }

    public override void DidEnterBackground(UIScene scene)
    {
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Stopped);
        Console.WriteLine($"[WowUI.iOS] DidEnterBackground | Clicks={_showcase?.App.ClickCount.Peek() ?? 0} | Dark={_showcase?.IsDarkTheme ?? false}");
    }

    public override void WillEnterForeground(UIScene scene)
    {
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Started);
    }

    public override void DidBecomeActive(UIScene scene)
    {
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        RenderAndFlush(_showcase, forceRender: true);
    }

    public override void WillResignActive(UIScene scene)
    {
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Paused);
    }

    public override void DidDisconnect(UIScene scene)
    {
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Destroyed);
        _keyboardShowObserver?.Dispose();
        _keyboardHideObserver?.Dispose();
        _keyboardShowObserver = null;
        _keyboardHideObserver = null;
        _showcase?.Dispose();
        _showcase = null;
        _platformHost = null;
    }

    private static FrameMetrics RenderAndFlush(MobileShowcaseHost? showcase, bool forceRender = false)
    {
        if (showcase is null)
        {
            return default;
        }

        var frame = showcase.RenderFrame(forceRender);
        showcase.Backend.Flush();
        return frame;
    }

    private sealed class WowUiMetalView : UIView
    {
        [Export("layerClass")]
        public static Class LayerClass() => new(typeof(CAMetalLayer));

        public CAMetalLayer MetalLayer => (CAMetalLayer)Layer;
    }

    private sealed class WowUiMetalViewController(
        MobilePlatformHost platformHost,
        MobileShowcaseHost showcase,
        IosSurfaceHost iosHost,
        float initialScale,
        bool runSmoke) : UIViewController
    {
        private WowUiMetalView? _metalView;
        private bool _attached;
        private bool _smokeStarted;

        public override void LoadView()
        {
            _metalView = new WowUiMetalView
            {
                MultipleTouchEnabled = true,
                ContentScaleFactor = initialScale
            };
            View = _metalView;
        }

        public override void ViewDidAppear(bool animated)
        {
            base.ViewDidAppear(animated);
            if (_metalView is null)
            {
                return;
            }

            try
            {
                if (!_attached)
                {
                    _attached = true;
                    var bounds = _metalView.Bounds;
                    var scale = (float)_metalView.ContentScaleFactor;
                    iosHost.AttachMetalView(_metalView.Handle.Handle, _metalView.MetalLayer.Handle.Handle, (float)bounds.Width, (float)bounds.Height, scale);
                }

                UpdateSafeArea();
                var frame = RenderAndFlush(showcase, forceRender: true);
                var summary = showcase.GetSummary();
                Console.WriteLine(
                    $"[WowUI.iOS] ViewDidAppear | NativeGpu={showcase.Backend.IsNativeGpuActive} | Backend={summary.BackendName} | Presented={showcase.Backend.GpuPresentedFrames} | Fonts={showcase.Backend.RegisteredFontCount} | DrawCmds={frame.DrawCommands} | SafeAreaTop={summary.ActiveSafeArea.Top:F0}");

                if (runSmoke && !_smokeStarted)
                {
                    _smokeStarted = true;
                    _ = RunAutomatedIosSmokeAsync();
                }
            }
            catch (Exception ex)
            {
                WriteSmokeReport($"[WowUI.iOS] SMOKE FAIL | ViewDidAppear Exception={ex}");
                throw;
            }
        }

        public override void ViewDidLayoutSubviews()
        {
            base.ViewDidLayoutSubviews();
            if (_metalView is null || !_attached)
            {
                return;
            }

            var scale = (float)_metalView.ContentScaleFactor;
            var physW = (int)MathF.Round((float)_metalView.Bounds.Width * scale);
            var physH = (int)MathF.Round((float)_metalView.Bounds.Height * scale);
            platformHost.OnSurfaceChanged(physW, physH, scale);
            UpdateSafeArea();
            _ = RenderAndFlush(showcase, forceRender: true);
        }

        public override void ViewSafeAreaInsetsDidChange()
        {
            base.ViewSafeAreaInsetsDidChange();
            UpdateSafeArea();
            if (_attached)
            {
                _ = RenderAndFlush(showcase, forceRender: true);
            }
        }

        public override void TouchesBegan(NSSet touches, UIEvent? evt)
            => ForwardTouches(touches, TouchPhase.Began);

        public override void TouchesMoved(NSSet touches, UIEvent? evt)
            => ForwardTouches(touches, TouchPhase.Moved);

        public override void TouchesEnded(NSSet touches, UIEvent? evt)
            => ForwardTouches(touches, TouchPhase.Ended);

        public override void TouchesCancelled(NSSet touches, UIEvent? evt)
            => ForwardTouches(touches, TouchPhase.Cancelled);

        private void ForwardTouches(NSSet touches, TouchPhase phase)
        {
            if (_metalView is null)
            {
                return;
            }

            foreach (UITouch touch in touches)
            {
                var pt = touch.LocationInView(_metalView);
                var sample = new TouchPoint(
                    PointerId: unchecked((int)touch.Handle.Handle),
                    LogicalX: (float)pt.X,
                    LogicalY: (float)pt.Y,
                    Pressure: (float)touch.Force,
                    Phase: phase,
                    RadiusX: (float)touch.MajorRadius,
                    RadiusY: (float)touch.MajorRadius);
                showcase.DispatchTouch(in sample, touch.Timestamp * 1000.0);
            }

            _ = RenderAndFlush(showcase, forceRender: true);
        }

        private async Task RunAutomatedIosSmokeAsync()
        {
            try
            {
                // Allow initial Light Metal frame to stabilize on Simulator.
                await Task.Delay(800);
                var lightPresented = showcase.Backend.GpuPresentedFrames;

                // 1. Tap "+1 Reactive Click" 3 times via real TouchInputRouter coordinates.
                var plusBtn = FindNodeByText(showcase.Arena, showcase.RootNode, "+1 Reactive Click");
                if (!plusBtn.IsNone)
                {
                    var box = showcase.Arena.GetBoxModel(plusBtn).BorderBox;
                    var cx = box.X + (box.Width * 0.5f);
                    var cy = box.Y + (box.Height * 0.5f);
                    for (var i = 0; i < 3; i++)
                    {
                        showcase.DispatchTouch(new TouchPoint(1, cx, cy, 1f, TouchPhase.Began), timestampMs: 100 + i * 200);
                        showcase.DispatchTouch(new TouchPoint(1, cx, cy, 1f, TouchPhase.Ended), timestampMs: 130 + i * 200);
                        _ = RenderAndFlush(showcase, forceRender: true);
                        await Task.Delay(120);
                    }
                }

                // 2. Tap "Switch Theme (T)" to verify Dark theme live Metal re-render.
                var themeBtn = FindNodeByText(showcase.Arena, showcase.RootNode, "Switch Theme (T)");
                if (!themeBtn.IsNone)
                {
                    var box = showcase.Arena.GetBoxModel(themeBtn).BorderBox;
                    var cx = box.X + (box.Width * 0.5f);
                    var cy = box.Y + (box.Height * 0.5f);
                    showcase.DispatchTouch(new TouchPoint(2, cx, cy, 1f, TouchPhase.Began), timestampMs: 900);
                    showcase.DispatchTouch(new TouchPoint(2, cx, cy, 1f, TouchPhase.Ended), timestampMs: 930);
                    _ = RenderAndFlush(showcase, forceRender: true);
                    await Task.Delay(200);
                }

                // 3. Exercise iOS background Metal suspension (drains Raster) -> foreground resume.
                platformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Paused);
                platformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Stopped);
                await Task.Delay(150);
                platformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Started);
                platformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
                var finalFrame = RenderAndFlush(showcase, forceRender: true);
                var summary = showcase.GetSummary();

                var outstanding = iosHost.DrawableSource?.OutstandingDrawableCount ?? -1;
                var passed = showcase.Backend.IsNativeGpuActive
                    && showcase.Backend.GpuPresentedFrames > lightPresented
                    && showcase.Backend.RegisteredFontCount > 0
                    && summary.ClickCount == 3
                    && summary.IsDarkTheme
                    && outstanding == 0
                    && finalFrame.DrawCommands > 10;

                var report =
                    $"[WowUI.iOS] SMOKE {(passed ? "PASS" : "FAIL")} | NativeGpu={showcase.Backend.IsNativeGpuActive} | Backend={summary.BackendName} | Presented={showcase.Backend.GpuPresentedFrames} | Fonts={showcase.Backend.RegisteredFontCount} | DrawCmds={finalFrame.DrawCommands} | Clicks={summary.ClickCount} | Theme={(summary.IsDarkTheme ? "Dark" : "Light")} | SafeAreaTop={summary.ActiveSafeArea.Top:F0} | OutstandingDrawables={outstanding}";
                Console.WriteLine(report);

                var docsDir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (!string.IsNullOrEmpty(docsDir))
                {
                    Directory.CreateDirectory(docsDir);
                    File.WriteAllText(Path.Combine(docsDir, "ios-smoke-result.txt"), report + Environment.NewLine);
                }
            }
            catch (Exception ex)
            {
                var err = $"[WowUI.iOS] SMOKE FAIL | Exception={ex}";
                Console.Error.WriteLine(err);
                var docsDir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (!string.IsNullOrEmpty(docsDir))
                {
                    Directory.CreateDirectory(docsDir);
                    File.WriteAllText(Path.Combine(docsDir, "ios-smoke-result.txt"), err + Environment.NewLine);
                }
            }
        }

        private static NodeId FindNodeByText(NodeArena arena, NodeId root, string expectedText)
        {
            if (root.IsNone || !arena.IsAlive(root))
            {
                return NodeId.None;
            }
            if (string.Equals(arena.GetText(root), expectedText, StringComparison.Ordinal))
            {
                return root;
            }
            var child = arena.GetTopology(root).FirstChild;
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

        private void UpdateSafeArea()
        {
            if (_metalView is null)
            {
                return;
            }

            var insets = _metalView.SafeAreaInsets;
            iosHost.SafeAreaObserver.UpdateHardwareSafeArea(new IosUiEdgeInsets(insets.Top, insets.Left, insets.Bottom, insets.Right));
        }
    }
}
#pragma warning restore CA1711
#pragma warning restore CA1422
#endif
