using System.Runtime.InteropServices;
using WowUI.Rendering.Abstractions;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>Blittable CoreGraphics <c>CGPoint</c> structure (16 bytes on 64-bit iOS ARM64/x64).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct IosCgPoint(double x, double y)
{
    public double X = x;
    public double Y = y;
}

/// <summary>Blittable CoreGraphics <c>CGSize</c> structure (16 bytes on 64-bit iOS ARM64/x64).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct IosCgSize(double width, double height)
{
    public double Width = width;
    public double Height = height;
}

/// <summary>Blittable CoreGraphics <c>CGRect</c> structure (32 bytes on 64-bit iOS ARM64/x64).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct IosCgRect(IosCgPoint origin, IosCgSize size)
{
    public IosCgPoint Origin = origin;
    public IosCgSize Size = size;

    public IosCgRect(double x, double y, double width, double height)
        : this(new IosCgPoint(x, y), new IosCgSize(width, height))
    {
    }
}

/// <summary>Blittable UIKit <c>UIEdgeInsets</c> structure (32 bytes on 64-bit iOS ARM64/x64).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct IosUiEdgeInsets(double top, double left, double bottom, double right)
{
    public double Top = top;
    public double Left = left;
    public double Bottom = bottom;
    public double Right = right;
}

/// <summary>Blittable QuartzCore <c>CAFrameRateRange</c> structure (12 bytes, iOS 15+ ProMotion).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct IosCaFrameRateRange(float minimum, float maximum, float preferred)
{
    public float Minimum = minimum;
    public float Maximum = maximum;
    public float Preferred = preferred;

    /// <summary>Standard 60Hz frame rate range.</summary>
    public static IosCaFrameRateRange Standard60Hz => new(30f, 60f, 60f);

    /// <summary>ProMotion 120Hz adaptive frame rate range (iPhone Pro / iPad Pro).</summary>
    public static IosCaFrameRateRange ProMotion120Hz => new(60f, 120f, 120f);
}

/// <summary>Metal and QuartzCore constants used by <see cref="IosMetalDrawableSource"/>.</summary>
public static class IosMetalConstants
{
    /// <summary>Metal <c>MTLPixelFormatBGRA8Unorm</c> (80), required by Impeller Metal drawables.</summary>
    public const nuint MtlPixelFormatBgra8Unorm = 80;
}

/// <summary>
/// Pure-native Objective-C runtime <c>[LibraryImport("/usr/lib/libobjc.A.dylib")]</c> bindings for iOS.
/// Zero external libraries, zero <c>[DllImport]</c>, zero reflection — 100% Native AOT compatible.
/// All calls are guarded by <see cref="OperatingSystem.IsIOS"/> at call sites.
/// </summary>
internal static unsafe partial class IosObjcRuntime
{
    private const string ObjCLib = "/usr/lib/libobjc.A.dylib";
    private const string MetalFramework = "/System/Library/Frameworks/Metal.framework/Metal";

    [LibraryImport(MetalFramework, EntryPoint = "MTLCreateSystemDefaultDevice")]
    internal static partial nint MtlCreateSystemDefaultDevice();

    [LibraryImport(ObjCLib, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint GetClass(string name);

    [LibraryImport(ObjCLib, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint RegisterSelector(string name);

    [LibraryImport(ObjCLib, EntryPoint = "objc_retain")]
    internal static partial nint Retain(nint obj);

    [LibraryImport(ObjCLib, EntryPoint = "objc_release")]
    internal static partial void Release(nint obj);

    [LibraryImport(ObjCLib, EntryPoint = "objc_autoreleasePoolPush")]
    internal static partial nint AutoreleasePoolPush();

    [LibraryImport(ObjCLib, EntryPoint = "objc_autoreleasePoolPop")]
    internal static partial void AutoreleasePoolPop(nint pool);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSendNint(nint receiver, nint selector);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSendNint(nint receiver, nint selector, nint arg1);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSendNint(nint receiver, nint selector, nint arg1, nint arg2, nint arg3);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSendNintUtf8(
        nint receiver,
        nint selector,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string arg1);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSendVoid(nint receiver, nint selector);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSendVoidNint(nint receiver, nint selector, nint arg1);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSendVoidNintNint(nint receiver, nint selector, nint arg1, nint arg2);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSendVoidNuintNint(nint receiver, nint selector, nuint arg1, nint arg2);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSendVoidNuint(nint receiver, nint selector, nuint arg1);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSendVoidDouble(nint receiver, nint selector, double arg1);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSendVoidBool(nint receiver, nint selector, byte arg1);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSendVoidCgSize(nint receiver, nint selector, IosCgSize size);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSendVoidFrameRateRange(nint receiver, nint selector, IosCaFrameRateRange range);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial double MsgSendDouble(nint receiver, nint selector);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSendUtf8Pointer(nint receiver, nint selector);
}

/// <summary>
/// Abstraction over iOS <c>CAMetalLayer</c> Objective-C operations for live iOS execution and deterministic tests.
/// </summary>
public interface IIosMetalLayerDriver
{
    void ConfigureMetalLayer(nint metalLayerHandle, int physicalWidth, int physicalHeight, float scaleFactor);
    void ResizeMetalLayer(nint metalLayerHandle, int physicalWidth, int physicalHeight, float scaleFactor);
    nint AcquireNextDrawable(nint metalLayerHandle);
    void ReleaseDrawable(nint metalDrawable);
}

/// <summary>
/// Live iOS <c>CAMetalLayer</c> driver invoking Objective-C selectors via <see cref="IosObjcRuntime"/>
/// strictly when <see cref="OperatingSystem.IsIOS"/> is true.
/// </summary>
public sealed class LiveIosMetalLayerDriver : IIosMetalLayerDriver
{
    public static LiveIosMetalLayerDriver Shared { get; } = new();

    private LiveIosMetalLayerDriver()
    {
    }

    public void ConfigureMetalLayer(nint metalLayerHandle, int physicalWidth, int physicalHeight, float scaleFactor)
    {
        if (!OperatingSystem.IsIOS() || metalLayerHandle == 0)
        {
            return;
        }

        // A UIView-backed CAMetalLayer starts with device == nil; without an MTLDevice, [layer nextDrawable] returns nil.
        var selDevice = IosObjcRuntime.RegisterSelector("device");
        if (IosObjcRuntime.MsgSendNint(metalLayerHandle, selDevice) == 0)
        {
            var defaultDevice = IosObjcRuntime.MtlCreateSystemDefaultDevice();
            if (defaultDevice != 0)
            {
                try
                {
                    var selSetDevice = IosObjcRuntime.RegisterSelector("setDevice:");
                    IosObjcRuntime.MsgSendVoidNint(metalLayerHandle, selSetDevice, defaultDevice);
                }
                finally
                {
                    // Balance the +1 retain count returned by MTLCreateSystemDefaultDevice (CAMetalLayer retains it).
                    IosObjcRuntime.Release(defaultDevice);
                }
            }
        }

        var selSetPixelFormat = IosObjcRuntime.RegisterSelector("setPixelFormat:");
        var selSetFramebufferOnly = IosObjcRuntime.RegisterSelector("setFramebufferOnly:");
        IosObjcRuntime.MsgSendVoidNuint(metalLayerHandle, selSetPixelFormat, IosMetalConstants.MtlPixelFormatBgra8Unorm);
        IosObjcRuntime.MsgSendVoidBool(metalLayerHandle, selSetFramebufferOnly, 1);
        ResizeMetalLayer(metalLayerHandle, physicalWidth, physicalHeight, scaleFactor);
    }

    public void ResizeMetalLayer(nint metalLayerHandle, int physicalWidth, int physicalHeight, float scaleFactor)
    {
        if (!OperatingSystem.IsIOS() || metalLayerHandle == 0)
        {
            return;
        }

        var clampedScale = Math.Max(1.0, (double)scaleFactor);
        var selSetContentsScale = IosObjcRuntime.RegisterSelector("setContentsScale:");
        var selSetDrawableSize = IosObjcRuntime.RegisterSelector("setDrawableSize:");

        IosObjcRuntime.MsgSendVoidDouble(metalLayerHandle, selSetContentsScale, clampedScale);
        IosObjcRuntime.MsgSendVoidCgSize(
            metalLayerHandle,
            selSetDrawableSize,
            new IosCgSize(Math.Max(1, physicalWidth), Math.Max(1, physicalHeight)));
    }

    public nint AcquireNextDrawable(nint metalLayerHandle)
    {
        if (!OperatingSystem.IsIOS() || metalLayerHandle == 0)
        {
            return 0;
        }

        var pool = IosObjcRuntime.AutoreleasePoolPush();
        try
        {
            var selNextDrawable = IosObjcRuntime.RegisterSelector("nextDrawable");
            var drawable = IosObjcRuntime.MsgSendNint(metalLayerHandle, selNextDrawable);
            if (drawable != 0)
            {
                _ = IosObjcRuntime.Retain(drawable);
            }
            return drawable;
        }
        finally
        {
            IosObjcRuntime.AutoreleasePoolPop(pool);
        }
    }

    public void ReleaseDrawable(nint metalDrawable)
    {
        if (!OperatingSystem.IsIOS() || metalDrawable == 0)
        {
            return;
        }

        IosObjcRuntime.Release(metalDrawable);
    }
}

/// <summary>
/// Manages per-frame <c>CAMetalDrawable</c> acquisition, Retina <c>contentsScale</c>/<c>drawableSize</c> resizing,
/// and background Metal suspension for an iOS <c>CAMetalLayer</c>, implementing <see cref="INativeMetalDrawableSource"/>.
/// Thread-safe across concurrent UI-thread lifecycle/resize calls and Raster-thread drawable acquisition in
/// <c>DualThreadPipelined</c> mode.
/// </summary>
public sealed class IosMetalDrawableSource : INativeMetalDrawableSource
{
    private readonly IIosMetalLayerDriver _driver;
    private readonly Lock _geometryLock = new();
    private nint _metalLayerHandle;
    private int _physicalWidth;
    private int _physicalHeight;
    private float _scaleFactor;
    private int _isBackgroundSuspended;
    private int _disposed;
    private int _acquiredDrawableCount;
    private int _releasedDrawableCount;
    private int _resizeCount;

    public IosMetalDrawableSource(
        nint metalLayerHandle,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor = 3f,
        IIosMetalLayerDriver? driver = null)
    {
        if (metalLayerHandle == 0)
        {
            throw new ArgumentException("CAMetalLayer handle must be non-zero.", nameof(metalLayerHandle));
        }

        _driver = driver ?? LiveIosMetalLayerDriver.Shared;
        Volatile.Write(ref _metalLayerHandle, metalLayerHandle);
        _physicalWidth = Math.Max(0, physicalWidth);
        _physicalHeight = Math.Max(0, physicalHeight);
        _scaleFactor = MathF.Max(1f, scaleFactor);

        _driver.ConfigureMetalLayer(metalLayerHandle, _physicalWidth, _physicalHeight, _scaleFactor);
    }

    /// <summary>Bound <c>CAMetalLayer</c> native pointer (0 after disposal).</summary>
    public nint MetalLayerHandle => Volatile.Read(ref _metalLayerHandle);

    /// <summary>Current physical drawable width in pixels.</summary>
    public int PhysicalWidth => Volatile.Read(ref _physicalWidth);

    /// <summary>Current physical drawable height in pixels.</summary>
    public int PhysicalHeight => Volatile.Read(ref _physicalHeight);

    /// <summary>Current Retina <c>contentsScale</c> (typically 2.0 or 3.0).</summary>
    public float ScaleFactor => Volatile.Read(ref _scaleFactor);

    /// <summary>
    /// True when the iOS app is backgrounded; blocks <see cref="TryAcquireNextDrawable"/> so no Metal work
    /// executes in the background (preventing iOS GPU kill <c>kIOGPUCommandBufferCallbackErrorBackgroundExecutionNotPermitted</c>).
    /// </summary>
    public bool IsBackgroundSuspended => Volatile.Read(ref _isBackgroundSuspended) != 0;

    /// <summary>Total drawables acquired across the lifetime of this source.</summary>
    public int AcquiredDrawableCount => Volatile.Read(ref _acquiredDrawableCount);

    /// <summary>Total drawables released across the lifetime of this source.</summary>
    public int ReleasedDrawableCount => Volatile.Read(ref _releasedDrawableCount);

    /// <summary>Currently retained drawables not yet released (must return to 0 after each frame).</summary>
    public int OutstandingDrawableCount => AcquiredDrawableCount - ReleasedDrawableCount;

    /// <summary>Number of resize / scale updates applied to the underlying <c>CAMetalLayer</c>.</summary>
    public int ResizeCount => Volatile.Read(ref _resizeCount);

    /// <summary>Suspends or resumes Metal drawable acquisition for iOS background transitions.</summary>
    public void SetBackgroundSuspended(bool suspended)
        => Volatile.Write(ref _isBackgroundSuspended, suspended ? 1 : 0);

    /// <summary>Acquires the next <c>id&lt;CAMetalDrawable&gt;</c> if the layer is active and foregrounded.</summary>
    public bool TryAcquireNextDrawable(out nint metalDrawable, out int physicalWidth, out int physicalHeight)
    {
        if (Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _isBackgroundSuspended) != 0)
        {
            metalDrawable = 0;
            physicalWidth = 0;
            physicalHeight = 0;
            return false;
        }

        nint layer;
        int w;
        int h;
        lock (_geometryLock)
        {
            layer = Volatile.Read(ref _metalLayerHandle);
            w = _physicalWidth;
            h = _physicalHeight;
        }

        if (layer == 0 || w <= 0 || h <= 0)
        {
            metalDrawable = 0;
            physicalWidth = 0;
            physicalHeight = 0;
            return false;
        }

        var drawable = _driver.AcquireNextDrawable(layer);
        if (drawable == 0)
        {
            metalDrawable = 0;
            physicalWidth = 0;
            physicalHeight = 0;
            return false;
        }

        Interlocked.Increment(ref _acquiredDrawableCount);
        metalDrawable = drawable;
        physicalWidth = w;
        physicalHeight = h;
        return true;
    }

    /// <summary>Releases a previously acquired <c>id&lt;CAMetalDrawable&gt;</c>.</summary>
    public void ReleaseDrawable(nint metalDrawable)
    {
        if (metalDrawable == 0)
        {
            return;
        }

        _driver.ReleaseDrawable(metalDrawable);
        Interlocked.Increment(ref _releasedDrawableCount);
    }

    /// <summary>
    /// Updates <c>CAMetalLayer.contentsScale</c> and <c>CAMetalLayer.drawableSize</c> via Objective-C on the UI thread,
    /// keeping cached drawable geometry synchronized for the Raster thread.
    /// </summary>
    public void ApplyLayerGeometryOnMainThread(int physicalWidth, int physicalHeight, float scaleFactor)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        nint layer;
        var clampedW = Math.Max(0, physicalWidth);
        var clampedH = Math.Max(0, physicalHeight);
        var clampedScale = MathF.Max(1f, scaleFactor);

        lock (_geometryLock)
        {
            layer = Volatile.Read(ref _metalLayerHandle);
            if (layer == 0 || Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            Volatile.Write(ref _physicalWidth, clampedW);
            Volatile.Write(ref _physicalHeight, clampedH);
            Volatile.Write(ref _scaleFactor, clampedScale);
            Interlocked.Increment(ref _resizeCount);
        }

        if (clampedW > 0 && clampedH > 0)
        {
            _driver.ResizeMetalLayer(layer, clampedW, clampedH, clampedScale);
        }
    }

    /// <summary>
    /// Updates cached drawable dimensions/scale when invoked by an <see cref="IRenderBackend"/> (which may execute
    /// on the dedicated Raster thread). Never mutates Objective-C <c>CAMetalLayer</c> properties off the UI thread;
    /// UI-thread layer mutations happen exclusively in <see cref="ApplyLayerGeometryOnMainThread"/> and construction.
    /// </summary>
    public void OnDrawableResize(int physicalWidth, int physicalHeight, float scaleFactor)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        var clampedW = Math.Max(0, physicalWidth);
        var clampedH = Math.Max(0, physicalHeight);
        var clampedScale = MathF.Max(1f, scaleFactor);

        lock (_geometryLock)
        {
            if (Volatile.Read(ref _metalLayerHandle) == 0 || Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            Volatile.Write(ref _physicalWidth, clampedW);
            Volatile.Write(ref _physicalHeight, clampedH);
            Volatile.Write(ref _scaleFactor, clampedScale);
            Interlocked.Increment(ref _resizeCount);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Volatile.Write(ref _isBackgroundSuspended, 1);
        lock (_geometryLock)
        {
            Volatile.Write(ref _metalLayerHandle, 0);
        }
    }
}
