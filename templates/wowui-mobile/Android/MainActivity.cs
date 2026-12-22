#pragma warning disable CA1422 // Compatibility across Android API 24..37 SDKs
using Android.App;
using Android.Content.PM;
using Android.Content.Res;
using Android.Graphics;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Android.Window;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Platform.Mobile.Android;
using AndroidOrientation = Android.Content.Res.Orientation;

namespace WowUIMobileApp.Android;

/// <summary>
/// Android <c>Activity</c> hosting <see cref="MobileAppHost"/> inside an edge-to-edge <see cref="SurfaceView"/>
/// with live adaptive <see cref="WindowInsets"/> (automatically collapsing bottom padding to 0dp when the system
/// navigation/gesture bar is hidden and lifting content when shown) and multi-touch routing.
/// </summary>
[Activity(
    Name = "com.example.wowuimobileapp.MainActivity",
    Label = "WowUIMobileApp",
    Theme = "@android:style/Theme.DeviceDefault.NoActionBar",
    MainLauncher = true,
    Exported = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.Density | ConfigChanges.UiMode)]
public sealed class MainActivity : Activity, ISurfaceHolderCallback, View.IOnApplyWindowInsetsListener
{
    private WowUiAndroidSurfaceView? _surfaceView;
    private AndroidSurfaceHost? _androidHost;
    private MobilePlatformHost? _platformHost;
    private MobileAppHost? _appHost;
    private IOnBackInvokedCallback? _backInvokedCallback;
    private bool _backCallbackRegistered;
    private float _density = 1f;
    private bool _surfaceAttached;
    private SafeAreaInsets _lastInsets;
    private bool _hasInsets;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        ConfigureEdgeToEdgeWindow();

        _density = MathF.Max(1f, Resources?.DisplayMetrics?.Density ?? 1f);
        var initialSafeArea = new SafeAreaInsets(Top: ReadStatusBarHeightDp(), Right: 0f, Bottom: 0f, Left: 0f);
        _lastInsets = initialSafeArea;

        _androidHost = new AndroidSurfaceHost(new AndroidSurfaceHostOptions
        {
            InitialDensity = _density,
            PreferOpenGles = IsAndroidEmulator(),
            InitialSafeArea = initialSafeArea
        });

        _platformHost = new MobilePlatformHost(_androidHost);
        _appHost = new MobileAppHost(_platformHost, ownsPlatformHost: true);
        _appHost.OnThemeChanged = SyncSystemBarsAppearance;

        _surfaceView = new WowUiAndroidSurfaceView(
            this,
            _androidHost.ImeBridge,
            onInputDelivered: () => RunOnUiThread(() =>
            {
                if (_surfaceAttached)
                {
                    RenderAndFlush(forceRender: true);
                }
            }),
            density: _density);
        _surfaceView.Holder?.AddCallback(this);
        _surfaceView.SetOnApplyWindowInsetsListener(this);
        SetContentView(_surfaceView);
        SyncSystemBarsAppearance(_appHost.IsDarkTheme);
        SyncOrientationFromConfig(Resources?.Configuration);
        SyncBackCallbackRegistration(_appHost.CanHandleBack);
        Window?.DecorView?.RequestApplyInsets();

        _platformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Created);
    }

    protected override void OnStart()
    {
        base.OnStart();
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Started);
    }

    protected override void OnResume()
    {
        base.OnResume();
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        if (Window?.DecorView?.RootWindowInsets is { } rootInsets)
        {
            ApplyWindowInsets(rootInsets);
        }
        else
        {
            Window?.DecorView?.RequestApplyInsets();
        }
        RenderAndFlush(forceRender: true);
    }

    protected override void OnPause()
    {
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Paused);
        base.OnPause();
    }

    protected override void OnStop()
    {
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Stopped);
        base.OnStop();
    }

    protected override void OnDestroy()
    {
        SyncBackCallbackRegistration(canHandleBack: false);
        _backInvokedCallback = null;
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Destroyed);
        _appHost?.Dispose();
        _appHost = null;
        _surfaceView?.Dispose();
        _surfaceView = null;
        _platformHost = null;
        _androidHost = null;
        base.OnDestroy();
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        _density = MathF.Max(1f, Resources?.DisplayMetrics?.Density ?? _density);
        _surfaceView?.UpdateDensity(_density);
        SyncOrientationFromConfig(newConfig);
        if (_appHost is not null)
        {
            SyncSystemBarsAppearance(_appHost.IsDarkTheme);
        }
        _hasInsets = false;
        Window?.DecorView?.RequestApplyInsets();
        if (_surfaceAttached)
        {
            RenderAndFlush(forceRender: true);
        }
    }

    public override void OnBackPressed()
    {
        if (_appHost is not null && _appHost.HandleBackNavigation())
        {
            if (_surfaceAttached)
            {
                RenderAndFlush(forceRender: true);
            }
            return;
        }

        base.OnBackPressed();
    }

    public WindowInsets OnApplyWindowInsets(View v, WindowInsets insets)
    {
        ApplyWindowInsets(insets);
        return v.OnApplyWindowInsets(insets) ?? insets;
    }

    public void SurfaceCreated(ISurfaceHolder holder)
    {
        // Wait for SurfaceChanged to deliver finalized pixel dimensions before attaching ANativeWindow.
    }

    public void SurfaceChanged(ISurfaceHolder holder, [GeneratedEnum] Format format, int width, int height)
    {
        if (_platformHost is null || width <= 0 || height <= 0)
        {
            return;
        }

        if (!_surfaceAttached)
        {
            var surface = holder.Surface;
            if (surface is null)
            {
                return;
            }

            var nativeWindow = AndroidNativeWindowInterop.FromJavaSurface(JNIEnv.Handle, surface.Handle);
            if (nativeWindow == 0)
            {
                return;
            }

            try
            {
                _surfaceAttached = true;
                _platformHost.OnSurfaceCreated(nativeWindow, width, height, _density);
                if (Window?.DecorView?.RootWindowInsets is { } rootInsets)
                {
                    ApplyWindowInsets(rootInsets);
                }
                RenderAndFlush(forceRender: true);
            }
            finally
            {
                AndroidNativeWindowInterop.Release(nativeWindow);
            }
            return;
        }

        _platformHost.OnSurfaceChanged(width, height, _density);
        if (Window?.DecorView?.RootWindowInsets is { } updatedInsets)
        {
            ApplyWindowInsets(updatedInsets);
        }
        RenderAndFlush(forceRender: true);
    }

    public void SurfaceDestroyed(ISurfaceHolder holder)
    {
        _surfaceAttached = false;
        _platformHost?.OnSurfaceDestroyed();
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null || _appHost is null)
        {
            return base.OnTouchEvent(e);
        }

        var action = e.ActionMasked;
        var count = e.PointerCount;
        Span<TouchPoint> batch = count <= 16 ? stackalloc TouchPoint[count] : new TouchPoint[count];
        for (var i = 0; i < count; i++)
        {
            batch[i] = new TouchPoint(
                PointerId: e.GetPointerId(i),
                LogicalX: e.GetX(i) / _density,
                LogicalY: e.GetY(i) / _density,
                Pressure: e.GetPressure(i),
                Phase: MapTouchPhase(action, i == e.ActionIndex),
                RadiusX: e.GetTouchMajor(i) * 0.5f / _density,
                RadiusY: e.GetTouchMinor(i) * 0.5f / _density);
        }

        _appHost.DispatchTouches(batch, e.EventTime);
        SyncBackCallbackRegistration(_appHost.CanHandleBack);
        RenderAndFlush(forceRender: action != MotionEventActions.Move);
        return true;
    }

    private void RenderAndFlush(bool forceRender)
    {
        if (_appHost is null)
        {
            return;
        }

        _ = _appHost.RenderFrame(forceRender);
        _appHost.Backend.Flush();
    }

    private void ConfigureEdgeToEdgeWindow()
    {
        var window = Window;
        if (window is null)
        {
            return;
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            window.SetDecorFitsSystemWindows(false);
        }
        else if (window.DecorView is { } decor)
        {
            decor.SystemUiFlags = SystemUiFlags.LayoutStable
                | SystemUiFlags.LayoutFullscreen
                | SystemUiFlags.LayoutHideNavigation;
        }

        if (!OperatingSystem.IsAndroidVersionAtLeast(35))
        {
            window.AddFlags(WindowManagerFlags.DrawsSystemBarBackgrounds);
            window.SetStatusBarColor(Color.Transparent);
            window.SetNavigationBarColor(Color.Transparent);
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(28) && window.Attributes is { } attrs)
        {
            attrs.LayoutInDisplayCutoutMode = OperatingSystem.IsAndroidVersionAtLeast(30)
                ? LayoutInDisplayCutoutMode.Always
                : LayoutInDisplayCutoutMode.ShortEdges;
            window.Attributes = attrs;
        }
    }

    private void SyncSystemBarsAppearance(bool isDark)
    {
        var window = Window;
        if (window is null || window.DecorView is null)
        {
            return;
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            if (window.InsetsController is { } controller)
            {
                const int mask = (int)WindowInsetsControllerAppearance.LightStatusBars
                    | (int)WindowInsetsControllerAppearance.LightNavigationBars;
                controller.SetSystemBarsAppearance(isDark ? 0 : mask, mask);
            }
        }
        else if (window.DecorView is { } decor)
        {
            var flags = decor.SystemUiFlags;
            var lightMask = SystemUiFlags.LightStatusBar;
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                lightMask |= SystemUiFlags.LightNavigationBar;
            }
            decor.SystemUiFlags = isDark ? (flags & ~lightMask) : (flags | lightMask);
        }
    }

    private void ApplyWindowInsets(WindowInsets insets)
    {
        if (_platformHost is null)
        {
            return;
        }

        float topDp;
        float rightDp;
        float bottomDp;
        float leftDp;
        float keyboardDp = 0f;

        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            var bars = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout());
            var ime = insets.GetInsets(WindowInsets.Type.Ime());
            topDp = bars.Top / _density;
            rightDp = bars.Right / _density;
            bottomDp = bars.Bottom / _density;
            leftDp = bars.Left / _density;
            keyboardDp = Math.Max(0, ime.Bottom - bars.Bottom) / _density;
        }
        else
        {
            var topPx = insets.SystemWindowInsetTop;
            var rightPx = insets.SystemWindowInsetRight;
            var bottomPx = insets.SystemWindowInsetBottom;
            var leftPx = insets.SystemWindowInsetLeft;
            if (OperatingSystem.IsAndroidVersionAtLeast(28) && insets.DisplayCutout is { } cutout)
            {
                topPx = Math.Max(topPx, cutout.SafeInsetTop);
                rightPx = Math.Max(rightPx, cutout.SafeInsetRight);
                bottomPx = Math.Max(bottomPx, cutout.SafeInsetBottom);
                leftPx = Math.Max(leftPx, cutout.SafeInsetLeft);
            }
            topDp = topPx / _density;
            rightDp = rightPx / _density;
            bottomDp = bottomPx / _density;
            leftDp = leftPx / _density;
        }

        var next = new SafeAreaInsets(
            Top: MathF.Round(MathF.Max(0f, topDp), 1),
            Right: MathF.Round(MathF.Max(0f, rightDp), 1),
            Bottom: MathF.Round(MathF.Max(0f, bottomDp), 1),
            Left: MathF.Round(MathF.Max(0f, leftDp), 1),
            KeyboardHeight: MathF.Round(MathF.Max(0f, keyboardDp), 1));

        if (_hasInsets && next == _lastInsets)
        {
            return;
        }

        _hasInsets = true;
        _lastInsets = next;
        _androidHost?.ImeBridge.OnWindowInsetsKeyboardHeightChanged(next.KeyboardHeight);
        _platformHost.OnSafeAreaChanged(next);
        if (_surfaceAttached)
        {
            RenderAndFlush(forceRender: true);
        }
    }

    private float ReadStatusBarHeightDp()
    {
        try
        {
            var resId = Resources?.GetIdentifier("status_bar_height", "dimen", "android") ?? 0;
            if (resId > 0)
            {
                var px = Resources!.GetDimensionPixelSize(resId);
                if (px > 0)
                {
                    return px / _density;
                }
            }
        }
        catch
        {
            // Fall back to standard Android status bar inset.
        }

        return 36f;
    }

    private static bool IsAndroidEmulator()
    {
        var fingerprint = Build.Fingerprint ?? string.Empty;
        var hardware = Build.Hardware ?? string.Empty;
        var model = Build.Model ?? string.Empty;
        return fingerprint.StartsWith("generic", StringComparison.OrdinalIgnoreCase)
            || fingerprint.Contains("emulator", StringComparison.OrdinalIgnoreCase)
            || hardware.Contains("ranchu", StringComparison.OrdinalIgnoreCase)
            || hardware.Contains("goldfish", StringComparison.OrdinalIgnoreCase)
            || model.Contains("Emulator", StringComparison.OrdinalIgnoreCase)
            || model.Contains("Android SDK built for", StringComparison.OrdinalIgnoreCase);
    }

    private void SyncOrientationFromConfig(Configuration? config)
    {
        if (config is null || _androidHost is null)
        {
            return;
        }

        var rotation = OperatingSystem.IsAndroidVersionAtLeast(30)
            ? Display?.Rotation
            : WindowManager?.DefaultDisplay?.Rotation;
        var orientation = rotation switch
        {
            SurfaceOrientation.Rotation90 => MobileOrientation.LandscapeLeft,
            SurfaceOrientation.Rotation180 => MobileOrientation.PortraitUpsideDown,
            SurfaceOrientation.Rotation270 => MobileOrientation.LandscapeRight,
            _ => config.Orientation == AndroidOrientation.Landscape
                ? MobileOrientation.LandscapeLeft
                : MobileOrientation.Portrait
        };
        _androidHost.SetOrientation(orientation);
    }

    private void SyncBackCallbackRegistration(bool canHandleBack)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            return;
        }

        var dispatcher = OnBackInvokedDispatcher;
        if (dispatcher is null)
        {
            return;
        }

        if (canHandleBack)
        {
            if (!_backCallbackRegistered)
            {
                _backInvokedCallback ??= new PredictiveBackCallback(this);
                dispatcher.RegisterOnBackInvokedCallback(IOnBackInvokedDispatcher.PriorityDefault, _backInvokedCallback);
                _backCallbackRegistered = true;
            }
        }
        else if (_backCallbackRegistered && _backInvokedCallback is not null)
        {
            dispatcher.UnregisterOnBackInvokedCallback(_backInvokedCallback);
            _backCallbackRegistered = false;
        }
    }

    private sealed class PredictiveBackCallback(MainActivity activity) : Java.Lang.Object, IOnBackInvokedCallback
    {
        public void OnBackInvoked()
        {
            if (activity._appHost is not null && activity._appHost.HandleBackNavigation())
            {
                activity.SyncBackCallbackRegistration(activity._appHost.CanHandleBack);
                if (activity._surfaceAttached)
                {
                    activity.RenderAndFlush(forceRender: true);
                }
            }
        }
    }

    private static TouchPhase MapTouchPhase(MotionEventActions action, bool isActionPointer) => action switch
    {
        MotionEventActions.Down => TouchPhase.Began,
        MotionEventActions.PointerDown => isActionPointer ? TouchPhase.Began : TouchPhase.Stationary,
        MotionEventActions.Move => TouchPhase.Moved,
        MotionEventActions.Up => TouchPhase.Ended,
        MotionEventActions.PointerUp => isActionPointer ? TouchPhase.Ended : TouchPhase.Stationary,
        MotionEventActions.Cancel => TouchPhase.Cancelled,
        _ => TouchPhase.Stationary
    };
}
#pragma warning restore CA1422
