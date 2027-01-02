using WowUI.Rendering.Abstractions;

namespace WowUI.Rendering.Gpu;

/// <summary>
/// Lightweight zero-GPU backend used for <c>--headless</c> verification, CI environments without graphics hardware,
/// and deterministic unit tests. Retains zero pixel allocations across frames.
/// </summary>
internal sealed class HeadlessGpuDevice : IGpuDeviceBackend
{
    private readonly Lock _lock = new();
    private readonly Dictionary<ulong, (int Width, int Height)> _textures = [];
    private ulong _nextTextureHandle;
    private int _physicalWidth;
    private int _physicalHeight;
    private int _backingWidth;
    private int _backingHeight;
    private float _scaleFactor = 1f;
    private bool _preferUncappedPresent;
    private bool _isAttached;
    private bool _disposed;

    public HeadlessGpuDevice(in NativeRenderSurface surface, bool preferUncappedPresent)
    {
        _preferUncappedPresent = preferUncappedPresent;
        AttachOrReattachSurface(in surface);
    }

    public string ApiName => "Headless";

    public string PlatformLabel => "Headless";

    public bool IsLiveHardware => false;

    public bool HasLiveDeviceContext => false;

    public uint DeviceGeneration => 1u;

    public bool SupportsFrameCapture => false;

    public void OnSurfaceChanged(
        int physicalWidth,
        int physicalHeight,
        float scaleFactor,
        int backingPhysicalWidth = 0,
        int backingPhysicalHeight = 0)
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _physicalWidth = Math.Max(0, physicalWidth);
            _physicalHeight = Math.Max(0, physicalHeight);
            _backingWidth = Math.Max(0, backingPhysicalWidth);
            _backingHeight = Math.Max(0, backingPhysicalHeight);
            _scaleFactor = scaleFactor > 0f ? scaleFactor : 1f;
        }
    }

    public void SetPreferUncappedPresent(bool preferUncapped)
    {
        lock (_lock)
        {
            _preferUncappedPresent = preferUncapped;
        }
    }

    public void DetachSurface()
    {
        lock (_lock)
        {
            _isAttached = false;
        }
    }

    public void AttachOrReattachSurface(in NativeRenderSurface surface)
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _physicalWidth = Math.Max(0, surface.PhysicalWidth);
            _physicalHeight = Math.Max(0, surface.PhysicalHeight);
            _backingWidth = Math.Max(0, surface.BackingPhysicalWidth);
            _backingHeight = Math.Max(0, surface.BackingPhysicalHeight);
            _scaleFactor = surface.ScaleFactor > 0f ? surface.ScaleFactor : 1f;
            _isAttached = true;
        }
    }

    public void SyncR8Atlas(
        int width,
        int height,
        ReadOnlySpan<byte> fullPixels,
        int dirtyX,
        int dirtyY,
        int dirtyW,
        int dirtyH,
        uint version)
    {
        _ = width;
        _ = height;
        _ = fullPixels;
        _ = dirtyX;
        _ = dirtyY;
        _ = dirtyW;
        _ = dirtyH;
        _ = version;
    }

    public void SyncRgbaAtlas(
        int width,
        int height,
        ReadOnlySpan<byte> fullPixels,
        int dirtyX,
        int dirtyY,
        int dirtyW,
        int dirtyH,
        uint version)
    {
        _ = width;
        _ = height;
        _ = fullPixels;
        _ = dirtyX;
        _ = dirtyY;
        _ = dirtyW;
        _ = dirtyH;
        _ = version;
    }

    public ulong UploadTexture(ulong existingHandle, int width, int height, ReadOnlySpan<byte> premultipliedRgba8888)
    {
        _ = premultipliedRgba8888;
        if (width <= 0 || height <= 0)
        {
            return 0UL;
        }

        lock (_lock)
        {
            if (_disposed)
            {
                return 0UL;
            }

            var handle = existingHandle != 0UL && _textures.ContainsKey(existingHandle)
                ? existingHandle
                : ++_nextTextureHandle;
            _textures[handle] = (width, height);
            return handle;
        }
    }

    public void ReleaseTexture(ulong textureHandle)
    {
        if (textureHandle == 0UL)
        {
            return;
        }

        lock (_lock)
        {
            _ = _textures.Remove(textureHandle);
        }
    }

    public bool RenderAndPresent(
        ReadOnlySpan<GpuPrimitiveInstance> rootInstances,
        ReadOnlySpan<GpuDrawBatch> allBatches,
        int rootBatchStart,
        int rootBatchCount,
        ReadOnlySpan<GpuPrimitiveInstance> offscreenInstances,
        ReadOnlySpan<GpuOffscreenLayerPass> offscreenPasses,
        uint clearColorRgba,
        int viewportPhysicalWidth,
        int viewportPhysicalHeight,
        bool captureFrame,
        out FrameCaptureResult capturedFrame)
    {
        _ = rootInstances;
        _ = allBatches;
        _ = rootBatchStart;
        _ = rootBatchCount;
        _ = offscreenInstances;
        _ = offscreenPasses;
        _ = clearColorRgba;
        _ = viewportPhysicalWidth;
        _ = viewportPhysicalHeight;

        lock (_lock)
        {
            _ = _physicalWidth;
            _ = _physicalHeight;
            _ = _backingWidth;
            _ = _backingHeight;
            _ = _scaleFactor;
            _ = _preferUncappedPresent;

            if (_disposed || !_isAttached)
            {
                capturedFrame = captureFrame
                    ? FrameCaptureResult.Failure("Headless GPU device is detached or disposed.")
                    : default;
                return false;
            }

            capturedFrame = captureFrame
                ? FrameCaptureResult.Failure("Direct GPU surface capture is unavailable in headless mode.")
                : default;
            return true;
        }
    }

    public void TrimMemory()
    {
        lock (_lock)
        {
            _textures.TrimExcess();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _isAttached = false;
            _textures.Clear();
        }
    }
}
