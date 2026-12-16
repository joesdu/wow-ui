#if ANDROID
using Android.App;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Runtime;
using Android.Views;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Platform.Mobile.Android;

namespace WowUI.Demo.Mobile.Android;

/// <summary>
/// Android <c>Activity</c> entrypoint hosting <see cref="MobileShowcaseHost"/> inside a full-screen
/// <see cref="SurfaceView"/> and forwarding Android surface, lifecycle, insets, and multi-touch callbacks.
/// Compiled when building with <c>-p:EnableMobileTargets=true -f net11.0-android</c>.
/// </summary>
[Activity(
    Label = "WowUI Mobile Showcase",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public sealed class MainActivity : Activity, ISurfaceHolderCallback
{
    private SurfaceView? _surfaceView;
    private MobilePlatformHost? _platformHost;
    private MobileShowcaseHost? _showcase;
    private float _density = 1f;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        _density = MathF.Max(1f, Resources?.DisplayMetrics?.Density ?? 1f);
        var androidHost = new AndroidSurfaceHost(new AndroidSurfaceHostOptions
        {
            InitialDensity = _density
        });

        _platformHost = new MobilePlatformHost(androidHost);
        _showcase = new MobileShowcaseHost(_platformHost, ownsPlatformHost: true);

        _surfaceView = new SurfaceView(this);
        _surfaceView.Holder?.AddCallback(this);
        SetContentView(_surfaceView);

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
        _ = _showcase?.RenderFrame(forceRender: true);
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
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Destroyed);
        _showcase?.Dispose();
        _showcase = null;
        _platformHost = null;
        base.OnDestroy();
    }

    public void SurfaceCreated(ISurfaceHolder holder)
    {
        var surface = holder.Surface;
        if (surface is null || _platformHost is null)
        {
            return;
        }

        // Convert Java android.view.Surface jobject handle into native ANativeWindow* via ANativeWindow_fromSurface.
        var nativeWindow = AndroidNativeWindowInterop.FromJavaSurface(JNIEnv.Handle, surface.Handle);
        if (nativeWindow == 0)
        {
            return;
        }

        try
        {
            var frame = holder.SurfaceFrame;
            var width = frame?.Width() ?? (_surfaceView?.Width ?? 0);
            var height = frame?.Height() ?? (_surfaceView?.Height ?? 0);
            _platformHost.OnSurfaceCreated(nativeWindow, width, height, _density);
            _ = _showcase?.RenderFrame(forceRender: true);
        }
        finally
        {
            // AndroidSurfaceHost.OnSurfaceCreated acquires its own lease via ANativeWindow_acquire;
            // balance the reference returned by ANativeWindow_fromSurface here.
            AndroidNativeWindowInterop.Release(nativeWindow);
        }
    }

    public void SurfaceChanged(ISurfaceHolder holder, [GeneratedEnum] Format format, int width, int height)
    {
        _platformHost?.OnSurfaceChanged(width, height, _density);
        _ = _showcase?.RenderFrame(forceRender: true);
    }

    public void SurfaceDestroyed(ISurfaceHolder holder)
    {
        _platformHost?.OnSurfaceDestroyed();
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null || _showcase is null)
        {
            return base.OnTouchEvent(e);
        }

        var action = e.ActionMasked;
        var count = e.PointerCount;
        Span<TouchPoint> batch = count <= 16 ? stackalloc TouchPoint[count] : new TouchPoint[count];
        for (var i = 0; i < count; i++)
        {
            var phase = MapTouchPhase(action, i == e.ActionIndex);
            batch[i] = new TouchPoint(
                PointerId: e.GetPointerId(i),
                LogicalX: e.GetX(i) / _density,
                LogicalY: e.GetY(i) / _density,
                Pressure: e.GetPressure(i),
                Phase: phase,
                RadiusX: e.GetTouchMajor(i) * 0.5f / _density,
                RadiusY: e.GetTouchMinor(i) * 0.5f / _density);
        }

        _showcase.DispatchTouches(batch, e.EventTime);
        _ = _showcase.RenderFrame();
        return true;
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
#endif
