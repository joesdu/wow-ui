#pragma warning disable CA1422 // Compatibility across iOS 15..27 SDKs
#pragma warning disable CA1711 // Standard UIKit delegate naming convention
using CoreAnimation;
using Foundation;
using ObjCRuntime;
using UIKit;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Platform.Mobile.Ios;

namespace WowUIMobileApp.Ios;

internal static class IosEntryPoint
{
    private static void Main(string[] args)
        => UIApplication.Main(args, null, typeof(AppDelegate));
}

/// <summary>iOS <c>UIApplicationDelegate</c> delegating scene setup to <see cref="SceneDelegate"/>.</summary>
[Register("AppDelegate")]
public sealed class AppDelegate : UIApplicationDelegate
{
    public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions) => true;
}

/// <summary>iOS <c>UIWindowSceneDelegate</c> hosting <see cref="MobileAppHost"/> on <see cref="CAMetalLayer"/>.</summary>
[Register("SceneDelegate")]
public sealed class SceneDelegate : UIWindowSceneDelegate
{
    private MobilePlatformHost? _platformHost;
    private MobileAppHost? _appHost;
    private NSObject? _keyboardShowObserver;
    private NSObject? _keyboardHideObserver;

    public override UIWindow? Window { get; set; }

    public override void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        if (scene is not UIWindowScene windowScene)
        {
            return;
        }

        var bounds = windowScene.CoordinateSpace.Bounds;
        var scale = (float)windowScene.TraitCollection.DisplayScale;
        if (scale <= 0f) scale = (float)windowScene.Screen.Scale;
        if (scale <= 0f) scale = 3f;

        var iosHost = new IosSurfaceHost(new IosSurfaceHostOptions
        {
            InitialLogicalWidth = (float)bounds.Width,
            InitialLogicalHeight = (float)bounds.Height,
            InitialScaleFactor = scale,
            EnableProMotion = true
        });

        _platformHost = new MobilePlatformHost(iosHost);
        _appHost = new MobileAppHost(_platformHost, ownsPlatformHost: true);

        Window = new UIWindow(windowScene)
        {
            RootViewController = new MetalViewController(_platformHost, _appHost, iosHost, scale)
        };
        Window.MakeKeyAndVisible();

        _keyboardShowObserver = UIKeyboard.Notifications.ObserveWillShow((_, args) =>
        {
            iosHost.SafeAreaObserver.OnKeyboardWillShow((float)args.FrameEnd.Height, args.AnimationDuration * 1000.0);
            _ = _appHost.RenderFrame(forceRender: true);
            _appHost.Backend.Flush();
        });

        _keyboardHideObserver = UIKeyboard.Notifications.ObserveWillHide((_, args) =>
        {
            iosHost.SafeAreaObserver.OnKeyboardWillHide(args.AnimationDuration * 1000.0);
            _ = _appHost.RenderFrame(forceRender: true);
            _appHost.Backend.Flush();
        });

        _platformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
    }

    public override void DidEnterBackground(UIScene scene)
        => _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Stopped);

    public override void WillEnterForeground(UIScene scene)
        => _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Started);

    public override void DidBecomeActive(UIScene scene)
    {
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        if (_appHost is not null)
        {
            _ = _appHost.RenderFrame(forceRender: true);
            _appHost.Backend.Flush();
        }
    }

    public override void WillResignActive(UIScene scene)
        => _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Paused);

    public override void DidDisconnect(UIScene scene)
    {
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Destroyed);
        _keyboardShowObserver?.Dispose();
        _keyboardHideObserver?.Dispose();
        _appHost?.Dispose();
        _appHost = null;
        _platformHost = null;
    }

    private sealed class MetalView : UIView
    {
        [Export("layerClass")]
        public static Class LayerClass() => new(typeof(CAMetalLayer));

        public CAMetalLayer MetalLayer => (CAMetalLayer)Layer;
    }

    private sealed class MetalViewController(
        MobilePlatformHost platformHost,
        MobileAppHost appHost,
        IosSurfaceHost iosHost,
        float initialScale) : UIViewController
    {
        private MetalView? _metalView;
        private bool _attached;

        public override void LoadView()
        {
            _metalView = new MetalView
            {
                MultipleTouchEnabled = true,
                ContentScaleFactor = initialScale
            };
            View = _metalView;
        }

        public override void ViewDidAppear(bool animated)
        {
            base.ViewDidAppear(animated);
            if (_metalView is null) return;

            if (!_attached)
            {
                _attached = true;
                var bounds = _metalView.Bounds;
                var scale = (float)_metalView.ContentScaleFactor;
                iosHost.AttachMetalView(_metalView.Handle.Handle, _metalView.MetalLayer.Handle.Handle, (float)bounds.Width, (float)bounds.Height, scale);
            }

            UpdateSafeArea();
            _ = appHost.RenderFrame(forceRender: true);
            appHost.Backend.Flush();
        }

        public override void ViewDidLayoutSubviews()
        {
            base.ViewDidLayoutSubviews();
            if (_metalView is null || !_attached) return;

            var scale = (float)_metalView.ContentScaleFactor;
            platformHost.OnSurfaceChanged(
                (int)MathF.Round((float)_metalView.Bounds.Width * scale),
                (int)MathF.Round((float)_metalView.Bounds.Height * scale),
                scale);
            UpdateSafeArea();
            _ = appHost.RenderFrame(forceRender: true);
            appHost.Backend.Flush();
        }

        public override void ViewSafeAreaInsetsDidChange()
        {
            base.ViewSafeAreaInsetsDidChange();
            UpdateSafeArea();
            if (_attached)
            {
                _ = appHost.RenderFrame(forceRender: true);
                appHost.Backend.Flush();
            }
        }

        public override void TouchesBegan(NSSet touches, UIEvent? evt) => ForwardTouches(touches, TouchPhase.Began);
        public override void TouchesMoved(NSSet touches, UIEvent? evt) => ForwardTouches(touches, TouchPhase.Moved);
        public override void TouchesEnded(NSSet touches, UIEvent? evt) => ForwardTouches(touches, TouchPhase.Ended);
        public override void TouchesCancelled(NSSet touches, UIEvent? evt) => ForwardTouches(touches, TouchPhase.Cancelled);

        private void ForwardTouches(NSSet touches, TouchPhase phase)
        {
            if (_metalView is null) return;
            foreach (UITouch touch in touches)
            {
                var pt = touch.LocationInView(_metalView);
                appHost.DispatchTouch(
                    new TouchPoint(
                        PointerId: unchecked((int)touch.Handle.Handle),
                        LogicalX: (float)pt.X,
                        LogicalY: (float)pt.Y,
                        Pressure: (float)touch.Force,
                        Phase: phase,
                        RadiusX: (float)touch.MajorRadius,
                        RadiusY: (float)touch.MajorRadius),
                    touch.Timestamp * 1000.0);
            }

            _ = appHost.RenderFrame(forceRender: phase != TouchPhase.Moved);
            appHost.Backend.Flush();
        }

        private void UpdateSafeArea()
        {
            if (_metalView is null) return;
            var insets = _metalView.SafeAreaInsets;
            iosHost.SafeAreaObserver.UpdateHardwareSafeArea(new IosUiEdgeInsets(insets.Top, insets.Left, insets.Bottom, insets.Right));
        }
    }
}
#pragma warning restore CA1711
#pragma warning restore CA1422
