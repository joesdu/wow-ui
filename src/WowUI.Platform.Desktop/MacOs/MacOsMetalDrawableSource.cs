using System.Runtime.InteropServices;
using WowUI.Rendering.Abstractions;

namespace WowUI.Platform.Desktop.MacOs;

/// <summary>
/// Native <c>CAMetalLayer</c> drawable source implementing <see cref="INativeMetalDrawableSource"/> for macOS (and reusable on iOS).
/// Calls <c>[CAMetalLayer nextDrawable]</c>, <c>setContentsScale:</c>, and <c>setDrawableSize:</c> via <see cref="ObjCRuntime"/>
/// with zero external native libraries, and supports Metal <c>MTLBlitCommandEncoder</c> framebuffer readback for screenshots.
/// </summary>
public sealed class MacOsMetalDrawableSource : INativeMetalDrawableSource
{
    private readonly bool _ownsLayerReference;
    private readonly Func<nint>? _acquireDrawableOverride;
    private readonly Action<nint>? _releaseDrawableOverride;
    private readonly Action<int, int, float>? _resizeOverride;
    private readonly Action<bool>? _setFramebufferOnlyOverride;
    private readonly Func<nint, (bool Succeeded, byte[] Pixels, int Width, int Height, string? FailureReason)>? _captureDrawableOverride;
    private readonly Lock _captureLock = new();
    private int _physicalWidth;
    private int _physicalHeight;
    private float _scaleFactor = 1f;
    private int _acquiredCount;
    private int _releasedCount;
    private int _nullDrawableCount;
    private int _resizeCount;
    private int _captureNextFrame;
    private nint _captureDrawable;
    private nint _captureTexture;
    private bool _framebufferReadbackPinned;
    private bool _autoRelaxedFramebufferOnly;
    private byte[]? _capturedBgra;
    private int _capturedWidth;
    private int _capturedHeight;

    /// <summary>Creates a drawable source bound to a live native <c>CAMetalLayer</c> pointer.</summary>
    public MacOsMetalDrawableSource(
        nint metalLayer,
        int initialPhysicalWidth,
        int initialPhysicalHeight,
        float initialScaleFactor = 1f,
        bool retainLayer = false)
    {
        if (metalLayer == 0) throw new ArgumentException("CAMetalLayer handle cannot be zero.", nameof(metalLayer));

        MetalLayerHandle = retainLayer && OperatingSystem.IsMacOS() ? ObjCRuntime.Retain(metalLayer) : metalLayer;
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
        float initialScaleFactor = 2f,
        Action<bool>? setFramebufferOnly = null,
        Func<nint, (bool Succeeded, byte[] Pixels, int Width, int Height, string? FailureReason)>? captureDrawable = null)
    {
        ArgumentNullException.ThrowIfNull(acquireDrawable);
        _acquireDrawableOverride = acquireDrawable;
        _releaseDrawableOverride = releaseDrawable;
        _resizeOverride = onResize;
        _setFramebufferOnlyOverride = setFramebufferOnly;
        _captureDrawableOverride = captureDrawable;
        _physicalWidth = Math.Max(0, initialPhysicalWidth);
        _physicalHeight = Math.Max(0, initialPhysicalHeight);
        _scaleFactor = MathF.Max(0.5f, initialScaleFactor);
    }

    /// <summary>Underlying native <c>CAMetalLayer</c> handle (<c>0</c> in simulated test mode).</summary>
    public nint MetalLayerHandle { get; }

    public int PhysicalWidth => Volatile.Read(ref _physicalWidth);
    public int PhysicalHeight => Volatile.Read(ref _physicalHeight);
    public float ScaleFactor => Volatile.Read(ref _scaleFactor);
    public int AcquiredDrawableCount => Volatile.Read(ref _acquiredCount);
    public int ReleasedDrawableCount => Volatile.Read(ref _releasedCount);
    public int NullDrawableCount => Volatile.Read(ref _nullDrawableCount);
    public int ResizeCount => Volatile.Read(ref _resizeCount);
    public bool IsDisposed { get; private set; }
    public bool SupportsFrameCapture => !IsDisposed && (_captureDrawableOverride is not null || (OperatingSystem.IsMacOS() && MetalLayerHandle != 0));
    public bool IsFrameCapturePending => Volatile.Read(ref _captureNextFrame) != 0;
    public bool IsFramebufferReadbackPinned { get { lock (_captureLock) return _framebufferReadbackPinned; } }
    public string? LastCaptureFailureReason { get { lock (_captureLock) return field; }

        private set;
    }

    /// <summary>
    /// Pins <c>CAMetalLayer.framebufferOnly</c> (<c>NO</c> when <paramref name="enabled"/> is true) so consecutive
    /// frame captures do not toggle layer readback mode per frame.
    /// </summary>
    public void SetFramebufferReadbackPinned(bool enabled)
    {
        if (IsDisposed) return;

        lock (_captureLock)
        {
            _framebufferReadbackPinned = enabled;
            if (enabled)
            {
                _autoRelaxedFramebufferOnly = false;
                ApplyLayerFramebufferOnlyLocked(framebufferOnly: false);
            }
            else if (Volatile.Read(ref _captureNextFrame) == 0)
            {
                _autoRelaxedFramebufferOnly = false;
                ApplyLayerFramebufferOnlyLocked(framebufferOnly: true);
            }
        }
    }

    /// <summary>
    /// Arms a one-shot Metal GPU texture readback on the next presented frame's <see cref="ReleaseDrawable"/> call.
    /// Automatically relaxes <c>CAMetalLayer.framebufferOnly</c> to <c>NO</c> for the next acquired drawable and
    /// restores <c>YES</c> afterward unless <see cref="SetFramebufferReadbackPinned"/> is enabled.
    /// </summary>
    public void RequestNextFrameCapture()
    {
        if (IsDisposed) return;

        lock (_captureLock)
        {
            _capturedBgra = null;
            _capturedWidth = 0;
            _capturedHeight = 0;
            LastCaptureFailureReason = null;

            if (!_framebufferReadbackPinned && !_autoRelaxedFramebufferOnly)
            {
                ApplyLayerFramebufferOnlyLocked(framebufferOnly: false);
                _autoRelaxedFramebufferOnly = true;
            }
            Volatile.Write(ref _captureNextFrame, 1);
        }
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

        if (IsDisposed || physicalWidth <= 0 || physicalHeight <= 0)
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
            lock (_captureLock)
            {
                BindCaptureLocked(next, 0);
            }
            Interlocked.Increment(ref _acquiredCount);
            return true;
        }

        if (!OperatingSystem.IsMacOS() || MetalLayerHandle == 0)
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
                drawable = ObjCRuntime.SendIntPtr(MetalLayerHandle, ObjCRuntime.Sel("nextDrawable"));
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
                BindCaptureLocked(metalDrawable, tex);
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

    private void BindCaptureLocked(nint drawable, nint texture)
    {
        if (_captureNextFrame == 0 || _captureDrawable != 0) return;
        // CAMetalDrawable.texture must be obtained before presentation.
        _captureDrawable = drawable;
        _captureTexture = texture != 0 ? ObjCRuntime.Retain(texture) : 0;
        if (_captureTexture != 0) MetalPresentation.Observe(drawable);
    }

    /// <inheritdoc />
    public void ReleaseDrawable(nint metalDrawable) => ReleaseDrawable(metalDrawable, false);

    /// <inheritdoc />
    public void ReleaseDrawable(nint metalDrawable, bool capturedByRenderer)
    {
        if (metalDrawable == 0) return;

        Interlocked.Increment(ref _releasedCount);
        try
        {
            if (!IsFrameCapturePending) return;
            nint texture;
            lock (_captureLock)
            {
                if (_captureDrawable != metalDrawable) return;
                texture = _captureTexture;
                _captureDrawable = _captureTexture = 0;
                Volatile.Write(ref _captureNextFrame, 0);
            }

            try
            {
                if (capturedByRenderer || IsDisposed) return;
                if (_captureDrawableOverride is not null)
                {
                    var outcome = _captureDrawableOverride(metalDrawable);
                    lock (_captureLock)
                    {
                        if (outcome.Succeeded && outcome.Pixels is not null && outcome.Width > 0 && outcome.Height > 0)
                        {
                            _capturedBgra = outcome.Pixels;
                            _capturedWidth = outcome.Width;
                            _capturedHeight = outcome.Height;
                            LastCaptureFailureReason = null;
                        }
                        else
                        {
                            _capturedBgra = null;
                            _capturedWidth = 0;
                            _capturedHeight = 0;
                            LastCaptureFailureReason = outcome.FailureReason ?? "Metal drawable readback failed.";
                        }
                    }
                }
                else if (_acquireDrawableOverride is null)
                {
                    CaptureDrawablePixelsCore(metalDrawable, texture);
                }
            }
            finally
            {
                if (texture != 0)
                {
                    MetalPresentation.Forget(metalDrawable);
                    ObjCRuntime.Release(texture);
                }
                RestoreAutoRelaxedFramebufferOnly();
            }
        }
        finally
        {
            if (_releaseDrawableOverride is not null) _releaseDrawableOverride(metalDrawable);
            else if (_acquireDrawableOverride is null && OperatingSystem.IsMacOS()) ObjCRuntime.Release(metalDrawable);
        }
    }

    private void ApplyLayerFramebufferOnlyLocked(bool framebufferOnly)
    {
        if (_setFramebufferOnlyOverride is not null)
        {
            _setFramebufferOnlyOverride(framebufferOnly);
            return;
        }

        if (!OperatingSystem.IsMacOS() || MetalLayerHandle == 0) return;

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            ObjCRuntime.SendVoid(MetalLayerHandle, ObjCRuntime.Sel("setFramebufferOnly:"), framebufferOnly ? (byte)1 : (byte)0);
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    private void RestoreAutoRelaxedFramebufferOnly()
    {
        lock (_captureLock)
        {
            if (_autoRelaxedFramebufferOnly && !_framebufferReadbackPinned && Volatile.Read(ref _captureNextFrame) == 0)
            {
                ApplyLayerFramebufferOnlyLocked(framebufferOnly: true);
                _autoRelaxedFramebufferOnly = false;
            }
        }
    }

    private void CaptureDrawablePixelsCore(nint metalDrawable, nint texture)
    {
        var pool = ObjCRuntime.PushAutoreleasePool();
        nint queue = 0;
        nint stagingBuf = 0;
        try
        {
            if (texture == 0)
            {
                SetCaptureFailure("CAMetalDrawable.texture returned nil.");
                return;
            }

            if (ObjCRuntime.SendBool(texture, ObjCRuntime.Sel("isFramebufferOnly")) != 0)
            {
                SetCaptureFailure("CAMetalDrawable texture is framebufferOnly; retry capture on the next frame or call SetFramebufferReadbackEnabled(true).");
                return;
            }

            // Impeller owns a separate command queue. Wait for this frame, not an arbitrary delay.
            if (!MetalPresentation.Wait(metalDrawable))
            {
                SetCaptureFailure("Metal drawable was not presented before the capture deadline.");
                return;
            }

            var device = ObjCRuntime.SendIntPtr(texture, ObjCRuntime.Sel("device"));
            if (device == 0)
            {
                SetCaptureFailure("MTLTexture.device returned nil.");
                return;
            }

            var width = (int)ObjCRuntime.SendNUInt(texture, ObjCRuntime.Sel("width"));
            var height = (int)ObjCRuntime.SendNUInt(texture, ObjCRuntime.Sel("height"));
            if (width <= 0 || height <= 0)
            {
                SetCaptureFailure("MTLTexture reported zero width or height.");
                return;
            }

            var bytesPerRow = (nuint)width * 4u;
            var totalBytes = bytesPerRow * (nuint)height;

            queue = ObjCRuntime.SendIntPtr(device, ObjCRuntime.Sel("newCommandQueue"));
            if (queue == 0)
            {
                SetCaptureFailure("MTLDevice.newCommandQueue returned nil.");
                return;
            }

            // MTLResourceStorageModeShared = 0
            stagingBuf = ObjCRuntime.SendIntPtr(device, ObjCRuntime.Sel("newBufferWithLength:options:"), totalBytes, 0u);
            if (stagingBuf == 0)
            {
                SetCaptureFailure("MTLDevice.newBufferWithLength:options: returned nil.");
                return;
            }

            var cmdBuf = ObjCRuntime.SendIntPtr(queue, ObjCRuntime.Sel("commandBuffer"));
            if (cmdBuf == 0)
            {
                SetCaptureFailure("MTLCommandQueue.commandBuffer returned nil.");
                return;
            }

            var blit = ObjCRuntime.SendIntPtr(cmdBuf, ObjCRuntime.Sel("blitCommandEncoder"));
            if (blit == 0)
            {
                SetCaptureFailure("MTLCommandBuffer.blitCommandEncoder returned nil.");
                return;
            }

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
            if (contentsPtr == 0)
            {
                SetCaptureFailure("MTLBuffer.contents returned nil.");
                return;
            }

            var pixels = new byte[checked((int)totalBytes)];
            Marshal.Copy(contentsPtr, pixels, 0, pixels.Length);

            lock (_captureLock)
            {
                _capturedBgra = pixels;
                _capturedWidth = width;
                _capturedHeight = height;
                LastCaptureFailureReason = null;
            }
        }
        catch (Exception ex)
        {
            SetCaptureFailure($"Metal GPU framebuffer readback failed: {ex.Message}");
        }
        finally
        {
            if (stagingBuf != 0) ObjCRuntime.Release(stagingBuf);
            if (queue != 0) ObjCRuntime.Release(queue);
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    private void SetCaptureFailure(string reason)
    {
        lock (_captureLock)
        {
            _capturedBgra = null;
            _capturedWidth = 0;
            _capturedHeight = 0;
            LastCaptureFailureReason = reason;
        }
    }

    /// <inheritdoc />
    public void OnDrawableResize(int physicalWidth, int physicalHeight, float scaleFactor)
    {
        if (IsDisposed) return;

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

        if (unchanged || !OperatingSystem.IsMacOS() || MetalLayerHandle == 0) return;

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            lock (_captureLock)
            {
                ObjCRuntime.SendVoid(MetalLayerHandle, ObjCRuntime.Sel("setContentsScale:"), clampedScale);
                if (clampedW > 0 && clampedH > 0)
                {
                    ObjCRuntime.SendVoid(MetalLayerHandle, ObjCRuntime.Sel("setDrawableSize:"), new CGSize(clampedW, clampedH));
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
        lock (_captureLock)
        {
            if (IsDisposed) return;
            IsDisposed = true;
            Volatile.Write(ref _captureNextFrame, 0);
            if (_captureTexture != 0)
            {
                MetalPresentation.Forget(_captureDrawable);
                ObjCRuntime.Release(_captureTexture);
            }
            _captureDrawable = _captureTexture = 0;
        }
        if (_ownsLayerReference && MetalLayerHandle != 0 && OperatingSystem.IsMacOS())
        {
            ObjCRuntime.Release(MetalLayerHandle);
        }
    }
}
