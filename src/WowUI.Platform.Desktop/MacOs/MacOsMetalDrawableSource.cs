using System.Runtime.InteropServices;
using WowUI.Rendering.Impeller;

namespace WowUI.Platform.Desktop.MacOs;

/// <summary>
/// Native <c>CAMetalLayer</c> drawable source implementing <see cref="IMetalDrawableSource"/> for macOS (and reusable on iOS).
/// Calls <c>[CAMetalLayer nextDrawable]</c>, <c>setContentsScale:</c>, and <c>setDrawableSize:</c> via <see cref="ObjCRuntime"/>
/// with zero external native libraries, and supports Metal <c>MTLBlitCommandEncoder</c> framebuffer readback for screenshots.
/// </summary>
public sealed class MacOsMetalDrawableSource : IMetalDrawableSource
{
    private readonly nint _metalLayer;
    private readonly bool _ownsLayerReference;
    private readonly Func<nint>? _acquireDrawableOverride;
    private readonly Action<nint>? _releaseDrawableOverride;
    private readonly Action<int, int, float>? _resizeOverride;
    private readonly Lock _captureLock = new();
    private int _physicalWidth;
    private int _physicalHeight;
    private float _scaleFactor = 1f;
    private int _acquiredCount;
    private int _releasedCount;
    private int _nullDrawableCount;
    private int _resizeCount;
    private int _captureNextFrame;
    private byte[]? _capturedBgra;
    private int _capturedWidth;
    private int _capturedHeight;
    private bool _disposed;

    /// <summary>Creates a drawable source bound to a live native <c>CAMetalLayer</c> pointer.</summary>
    public MacOsMetalDrawableSource(
        nint metalLayer,
        int initialPhysicalWidth,
        int initialPhysicalHeight,
        float initialScaleFactor = 1f,
        bool retainLayer = false)
    {
        if (metalLayer == 0) throw new ArgumentException("CAMetalLayer handle cannot be zero.", nameof(metalLayer));

        _metalLayer = retainLayer && OperatingSystem.IsMacOS() ? ObjCRuntime.Retain(metalLayer) : metalLayer;
        _ownsLayerReference = retainLayer;
        _physicalWidth = Math.Max(0, initialPhysicalWidth);
        _physicalHeight = Math.Max(0, initialPhysicalHeight);
        _scaleFactor = MathF.Max(0.5f, initialScaleFactor);
    }

    /// <summary>Creates a testable drawable source with custom acquire/release/resize hooks (for deterministic cross-platform tests).</summary>
    public MacOsMetalDrawableSource(
        Func<nint> acquireDrawable,
        Action<nint>? releaseDrawable = null,
        Action<int, int, float>? onResize = null,
        int initialPhysicalWidth = 960,
        int initialPhysicalHeight = 640,
        float initialScaleFactor = 2f)
    {
        ArgumentNullException.ThrowIfNull(acquireDrawable);
        _acquireDrawableOverride = acquireDrawable;
        _releaseDrawableOverride = releaseDrawable;
        _resizeOverride = onResize;
        _physicalWidth = Math.Max(0, initialPhysicalWidth);
        _physicalHeight = Math.Max(0, initialPhysicalHeight);
        _scaleFactor = MathF.Max(0.5f, initialScaleFactor);
    }

    /// <summary>Underlying native <c>CAMetalLayer</c> handle (<c>0</c> in simulated test mode).</summary>
    public nint MetalLayerHandle => _metalLayer;

    public int PhysicalWidth => Volatile.Read(ref _physicalWidth);
    public int PhysicalHeight => Volatile.Read(ref _physicalHeight);
    public float ScaleFactor => Volatile.Read(ref _scaleFactor);
    public int AcquiredDrawableCount => Volatile.Read(ref _acquiredCount);
    public int ReleasedDrawableCount => Volatile.Read(ref _releasedCount);
    public int NullDrawableCount => Volatile.Read(ref _nullDrawableCount);
    public int ResizeCount => Volatile.Read(ref _resizeCount);
    public bool IsDisposed => _disposed;
    public bool SupportsFrameCapture => !_disposed && OperatingSystem.IsMacOS() && _metalLayer != 0;
    public bool IsFrameCapturePending => Volatile.Read(ref _captureNextFrame) != 0;

    /// <summary>
    /// Arms a one-shot Metal GPU texture readback on the next presented frame's <see cref="ReleaseDrawable"/> call.
    /// Requires <see cref="MacOsNativeWindow.SetFramebufferReadbackEnabled"/> to be enabled before the drawable is acquired.
    /// </summary>
    public void RequestNextFrameCapture()
    {
        if (_disposed) return;
        Volatile.Write(ref _captureNextFrame, 1);
    }

    /// <summary>Returns and clears the most recently captured BGRA8Unorm Metal framebuffer, if available.</summary>
    public bool TryConsumeCapturedFrame(out byte[] bgraPixels, out int width, out int height)
    {
        lock (_captureLock)
        {
            if (_capturedBgra is not null && _capturedWidth > 0 && _capturedHeight > 0)
            {
                bgraPixels = _capturedBgra;
                width = _capturedWidth;
                height = _capturedHeight;
                _capturedBgra = null;
                _capturedWidth = 0;
                _capturedHeight = 0;
                return true;
            }
        }

        bgraPixels = [];
        width = 0;
        height = 0;
        return false;
    }

    /// <inheritdoc />
    public bool TryAcquireNextDrawable(out nint metalDrawable, out int physicalWidth, out int physicalHeight)
    {
        metalDrawable = 0;
        physicalWidth = Volatile.Read(ref _physicalWidth);
        physicalHeight = Volatile.Read(ref _physicalHeight);

        if (_disposed || physicalWidth <= 0 || physicalHeight <= 0)
        {
            Interlocked.Increment(ref _nullDrawableCount);
            return false;
        }

        if (_acquireDrawableOverride is not null)
        {
            var next = _acquireDrawableOverride();
            if (next == 0)
            {
                Interlocked.Increment(ref _nullDrawableCount);
                return false;
            }

            metalDrawable = next;
            Interlocked.Increment(ref _acquiredCount);
            return true;
        }

        if (!OperatingSystem.IsMacOS() || _metalLayer == 0)
        {
            Interlocked.Increment(ref _nullDrawableCount);
            return false;
        }

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            nint drawable;
            int actualWidth;
            int actualHeight;
            lock (_captureLock)
            {
                drawable = ObjCRuntime.SendIntPtr(_metalLayer, ObjCRuntime.Sel("nextDrawable"));
                if (drawable == 0)
                {
                    Interlocked.Increment(ref _nullDrawableCount);
                    return false;
                }

                // Read the true backing texture dimensions from the acquired drawable to prevent resize races.
                var tex = ObjCRuntime.SendIntPtr(drawable, ObjCRuntime.Sel("texture"));
                actualWidth = tex != 0 ? (int)ObjCRuntime.SendNUInt(tex, ObjCRuntime.Sel("width")) : Volatile.Read(ref _physicalWidth);
                actualHeight = tex != 0 ? (int)ObjCRuntime.SendNUInt(tex, ObjCRuntime.Sel("height")) : Volatile.Read(ref _physicalHeight);
                metalDrawable = ObjCRuntime.Retain(drawable);
            }

            if (actualWidth > 0 && actualHeight > 0)
            {
                physicalWidth = actualWidth;
                physicalHeight = actualHeight;
            }
            Interlocked.Increment(ref _acquiredCount);
            return true;
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    /// <inheritdoc />
    public void ReleaseDrawable(nint metalDrawable)
    {
        if (metalDrawable == 0) return;

        Interlocked.Increment(ref _releasedCount);
        if (_releaseDrawableOverride is not null)
        {
            _releaseDrawableOverride(metalDrawable);
            return;
        }

        if (_acquireDrawableOverride is null && OperatingSystem.IsMacOS())
        {
            if (Interlocked.Exchange(ref _captureNextFrame, 0) != 0)
            {
                CaptureDrawablePixelsCore(metalDrawable);
            }

            ObjCRuntime.Release(metalDrawable);
        }
    }

    private void CaptureDrawablePixelsCore(nint metalDrawable)
    {
        // Allow Impeller's Metal command buffer on its queue to finish retiring the presented drawable.
        Thread.Sleep(50);

        var pool = ObjCRuntime.PushAutoreleasePool();
        nint queue = 0;
        nint stagingBuf = 0;
        try
        {
            var texture = ObjCRuntime.SendIntPtr(metalDrawable, ObjCRuntime.Sel("texture"));
            if (texture == 0) return;

            var device = ObjCRuntime.SendIntPtr(texture, ObjCRuntime.Sel("device"));
            if (device == 0) return;

            var width = (int)ObjCRuntime.SendNUInt(texture, ObjCRuntime.Sel("width"));
            var height = (int)ObjCRuntime.SendNUInt(texture, ObjCRuntime.Sel("height"));
            if (width <= 0 || height <= 0) return;

            var bytesPerRow = (nuint)width * 4u;
            var totalBytes = bytesPerRow * (nuint)height;

            queue = ObjCRuntime.SendIntPtr(device, ObjCRuntime.Sel("newCommandQueue"));
            if (queue == 0) return;

            // MTLResourceStorageModeShared = 0
            stagingBuf = ObjCRuntime.SendIntPtr(device, ObjCRuntime.Sel("newBufferWithLength:options:"), totalBytes, 0u);
            if (stagingBuf == 0) return;

            var cmdBuf = ObjCRuntime.SendIntPtr(queue, ObjCRuntime.Sel("commandBuffer"));
            if (cmdBuf == 0) return;

            var blit = ObjCRuntime.SendIntPtr(cmdBuf, ObjCRuntime.Sel("blitCommandEncoder"));
            if (blit == 0) return;

            ObjCRuntime.SendVoidMetalBlitCopy(
                blit,
                ObjCRuntime.Sel("copyFromTexture:sourceSlice:sourceLevel:sourceOrigin:sourceSize:toBuffer:destinationOffset:destinationBytesPerRow:destinationBytesPerImage:"),
                texture,
                0u,
                0u,
                new MtlOrigin(0u, 0u, 0u),
                new MtlSize((nuint)width, (nuint)height, 1u),
                stagingBuf,
                0u,
                bytesPerRow,
                totalBytes);

            ObjCRuntime.SendVoid(blit, ObjCRuntime.Sel("endEncoding"));
            ObjCRuntime.SendVoid(cmdBuf, ObjCRuntime.Sel("commit"));
            ObjCRuntime.SendVoid(cmdBuf, ObjCRuntime.Sel("waitUntilCompleted"));

            var contentsPtr = ObjCRuntime.SendIntPtr(stagingBuf, ObjCRuntime.Sel("contents"));
            if (contentsPtr == 0) return;

            var pixels = new byte[checked((int)totalBytes)];
            Marshal.Copy(contentsPtr, pixels, 0, pixels.Length);

            lock (_captureLock)
            {
                _capturedBgra = pixels;
                _capturedWidth = width;
                _capturedHeight = height;
            }
        }
        finally
        {
            if (stagingBuf != 0) ObjCRuntime.Release(stagingBuf);
            if (queue != 0) ObjCRuntime.Release(queue);
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    /// <inheritdoc />
    public void OnDrawableResize(int physicalWidth, int physicalHeight, float scaleFactor)
    {
        if (_disposed) return;

        var clampedW = Math.Max(0, physicalWidth);
        var clampedH = Math.Max(0, physicalHeight);
        var clampedScale = MathF.Max(0.5f, scaleFactor);
        var unchanged = clampedW == Volatile.Read(ref _physicalWidth)
            && clampedH == Volatile.Read(ref _physicalHeight)
            && MathF.Abs(clampedScale - Volatile.Read(ref _scaleFactor)) < 0.001f;

        Volatile.Write(ref _physicalWidth, clampedW);
        Volatile.Write(ref _physicalHeight, clampedH);
        Volatile.Write(ref _scaleFactor, clampedScale);
        Interlocked.Increment(ref _resizeCount);

        if (_resizeOverride is not null)
        {
            _resizeOverride(clampedW, clampedH, clampedScale);
            return;
        }

        if (unchanged || !OperatingSystem.IsMacOS() || _metalLayer == 0) return;

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            lock (_captureLock)
            {
                ObjCRuntime.SendVoid(_metalLayer, ObjCRuntime.Sel("setContentsScale:"), clampedScale);
                if (clampedW > 0 && clampedH > 0)
                {
                    ObjCRuntime.SendVoid(_metalLayer, ObjCRuntime.Sel("setDrawableSize:"), new CGSize(clampedW, clampedH));
                }
            }
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_ownsLayerReference && _metalLayer != 0 && OperatingSystem.IsMacOS())
        {
            ObjCRuntime.Release(_metalLayer);
        }
    }
}
