#if IOS
using CoreAnimation;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using UIKit;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Platform.Mobile.Ios;

namespace WowUI.Demo.Mobile.Ios;

/// <summary>
/// iOS <c>UIApplicationDelegate</c> entrypoint hosting <see cref="MobileShowcaseHost"/> inside a
/// <see cref="CAMetalLayer"/>-backed <see cref="UIView"/> with ProMotion, safe-area, keyboard, and multi-touch routing.
/// Compiled when building with <c>-p:EnableMobileTargets=true -f net11.0-ios</c>.
/// </summary>
[Register("AppDelegate")]
public sealed class AppDelegate : UIApplicationDelegate
{
    private MobilePlatformHost? _platformHost;
    private MobileShowcaseHost? _showcase;
    private NSObject? _keyboardShowObserver;
    private NSObject? _keyboardHideObserver;

    public override UIWindow? Window { get; set; }

    public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions)
    {
        var screen = UIScreen.MainScreen;
        var scale = (float)screen.Scale;
        var bounds = screen.Bounds;

        var iosHost = new IosSurfaceHost(new IosSurfaceHostOptions
        {
            InitialLogicalWidth = (float)bounds.Width,
            InitialLogicalHeight = (float)bounds.Height,
            InitialScaleFactor = scale,
            EnableProMotion = true
        });

        _platformHost = new MobilePlatformHost(iosHost);
        _showcase = new MobileShowcaseHost(_platformHost, ownsPlatformHost: true);

        var controller = new WowUiMetalViewController(_platformHost, _showcase, iosHost);
        Window = new UIWindow(bounds)
        {
            RootViewController = controller
        };
        Window.MakeKeyAndVisible();

        _keyboardShowObserver = UIKeyboard.Notifications.ObserveWillShow((_, args) =>
        {
            iosHost.SafeAreaObserver.OnKeyboardWillShow((float)args.FrameEnd.Height, args.AnimationDuration * 1000.0);
            _ = _showcase?.RenderFrame();
        });

        _keyboardHideObserver = UIKeyboard.Notifications.ObserveWillHide((_, args) =>
        {
            iosHost.SafeAreaObserver.OnKeyboardWillHide(args.AnimationDuration * 1000.0);
            _ = _showcase?.RenderFrame();
        });

        _platformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        return true;
    }

    public override void DidEnterBackground(UIApplication application)
    {
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Stopped);
    }

    public override void WillEnterForeground(UIApplication application)
    {
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Started);
    }

    public override void OnActivated(UIApplication application)
    {
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        _ = _showcase?.RenderFrame(forceRender: true);
    }

    public override void OnResignActivation(UIApplication application)
    {
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Paused);
    }

    public override void WillTerminate(UIApplication application)
    {
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Destroyed);
        _keyboardShowObserver?.Dispose();
        _keyboardHideObserver?.Dispose();
        _showcase?.Dispose();
        _showcase = null;
        _platformHost = null;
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
        IosSurfaceHost iosHost) : UIViewController
    {
        private WowUiMetalView? _metalView;

        public override void LoadView()
        {
            _metalView = new WowUiMetalView
            {
                MultipleTouchEnabled = true,
                ContentScaleFactor = UIScreen.MainScreen.Scale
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

            var bounds = _metalView.Bounds;
            var scale = (float)_metalView.ContentScaleFactor;
            iosHost.AttachMetalView(_metalView.Handle.Handle, _metalView.MetalLayer.Handle.Handle, (float)bounds.Width, (float)bounds.Height, scale);
            UpdateSafeArea();
            _ = showcase.RenderFrame(forceRender: true);
        }

        public override void ViewDidLayoutSubviews()
        {
            base.ViewDidLayoutSubviews();
            if (_metalView is null)
            {
                return;
            }

            var scale = (float)_metalView.ContentScaleFactor;
            var physW = (int)MathF.Round((float)_metalView.Bounds.Width * scale);
            var physH = (int)MathF.Round((float)_metalView.Bounds.Height * scale);
            platformHost.OnSurfaceChanged(physW, physH, scale);
            UpdateSafeArea();
            _ = showcase.RenderFrame();
        }

        public override void ViewSafeAreaInsetsDidChange()
        {
            base.ViewSafeAreaInsetsDidChange();
            UpdateSafeArea();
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

            _ = showcase.RenderFrame();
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
#endif
