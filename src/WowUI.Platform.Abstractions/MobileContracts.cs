namespace WowUI.Platform.Abstractions;

/// <summary>
/// Normalized mobile application lifecycle states aligned across Android (<c>Activity</c>)
/// and iOS (<c>UIApplication</c> / <c>UIScene</c>) foreground and background transitions.
/// </summary>
public enum MobileAppLifecycleState : byte
{
    Created = 0,
    Started = 1,
    Resumed = 2,
    Paused = 3,
    Stopped = 4,
    Destroyed = 5
}

/// <summary>Device display orientation reported by mobile platform hosts.</summary>
public enum MobileOrientation : byte
{
    Portrait = 0,
    LandscapeLeft = 1,
    PortraitUpsideDown = 2,
    LandscapeRight = 3
}

/// <summary>Lifecycle phase of an individual touch contact point.</summary>
public enum TouchPhase : byte
{
    Began = 0,
    Moved = 1,
    Stationary = 2,
    Ended = 3,
    Cancelled = 4
}

/// <summary>Native GPU rendering surface attachment state on mobile platforms.</summary>
public enum SurfaceState : byte
{
    /// <summary>No native rendering surface has been created yet.</summary>
    None = 0,
    /// <summary>A valid native surface/swapchain is attached and ready for frame presentation.</summary>
    Active = 1,
    /// <summary>The native surface was destroyed (e.g. app backgrounded or lock screen) while UI/GPU context state is preserved.</summary>
    Lost = 2
}

/// <summary>Normalized single touch contact sample in logical window coordinates.</summary>
public readonly record struct TouchPoint(
    int PointerId,
    float LogicalX,
    float LogicalY,
    float Pressure,
    TouchPhase Phase,
    float RadiusX = 0f,
    float RadiusY = 0f);

/// <summary>Incremental two-finger pinch-zoom gesture payload in logical window coordinates.</summary>
public readonly record struct PinchGestureDelta(
    float CenterX,
    float CenterY,
    float ScaleDelta,
    float CumulativeScale,
    float Distance);

/// <summary>Pan / fling scroll impulse derived from touch movement in logical window coordinates.</summary>
public readonly record struct TouchScrollImpulse(
    float LogicalX,
    float LogicalY,
    float DeltaX,
    float DeltaY,
    float VelocityX,
    float VelocityY,
    bool IsFling = false);

/// <summary>
/// Mobile rendering surface and application lifecycle contract decoupling native Android (<c>SurfaceView</c>/<c>ANativeWindow</c>)
/// and iOS (<c>UIView</c>/<c>CAMetalLayer</c>) lifecycle callbacks from WowUI's retained <c>NodeArena</c> and reactive Signals.
/// </summary>
public interface ISurfaceLifecycleHost
{
    /// <summary>Current state of the native presentation surface.</summary>
    SurfaceState SurfaceState { get; }

    /// <summary>Current mobile application foreground/background lifecycle state.</summary>
    MobileAppLifecycleState AppLifecycleState { get; }

    /// <summary>Current display orientation.</summary>
    MobileOrientation Orientation { get; }

    /// <summary>Latest logical window dimensions, DPI scale factor, and safe-area / keyboard insets.</summary>
    WindowMetrics CurrentMetrics { get; }

    /// <summary>Raised whenever <see cref="SurfaceState"/> transitions.</summary>
    event Action<SurfaceState>? SurfaceStateChanged;

    /// <summary>Raised whenever <see cref="AppLifecycleState"/> transitions.</summary>
    event Action<MobileAppLifecycleState>? AppLifecycleChanged;

    /// <summary>Raised whenever display safe-area or virtual keyboard insets change.</summary>
    event Action<SafeAreaInsets>? SafeAreaChanged;

    /// <summary>Notifies the host that a native surface handle has been created or recreated.</summary>
    void OnSurfaceCreated(nint nativeSurfaceHandle, int physicalWidth, int physicalHeight, float scaleFactor);

    /// <summary>Notifies the host that the active native surface changed physical size or display density.</summary>
    void OnSurfaceChanged(int physicalWidth, int physicalHeight, float scaleFactor);

    /// <summary>Notifies the host that the native surface was destroyed (e.g. Android backgrounding or lock screen).</summary>
    void OnSurfaceDestroyed();

    /// <summary>Notifies the host of an Android <c>Activity</c> or iOS <c>UIApplication</c> lifecycle state change.</summary>
    void OnAppLifecycleChanged(MobileAppLifecycleState state);

    /// <summary>Notifies the host that hardware safe-area insets (notch, Dynamic Island, navigation bar, keyboard) changed.</summary>
    void OnSafeAreaChanged(SafeAreaInsets safeArea);
}

/// <summary>
/// Platform-neutral soft/virtual keyboard visibility and height inset controller for mobile hosts.
/// </summary>
public interface IVirtualKeyboardController
{
    /// <summary>True while the platform virtual keyboard is visible or animating open.</summary>
    bool IsKeyboardVisible { get; }

    /// <summary>Current bottom occlusion height of the virtual keyboard in logical pixels/points.</summary>
    float KeyboardHeight { get; }

    /// <summary>Raised whenever <see cref="KeyboardHeight"/> changes.</summary>
    event Action<float>? KeyboardInsetChanged;

    /// <summary>Requests that the OS display the soft keyboard for the active text input.</summary>
    void ShowKeyboard();

    /// <summary>Requests that the OS dismiss the soft keyboard.</summary>
    void HideKeyboard();
}
