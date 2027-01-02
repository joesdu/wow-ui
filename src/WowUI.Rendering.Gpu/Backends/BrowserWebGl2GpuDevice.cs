using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;
using WowUI.Rendering.Abstractions;

namespace WowUI.Rendering.Gpu;

/// <summary>
/// Browser WebAssembly <c>1x</c> analytical SDF hardware GPU device backend driving live browser WebGL 2.0
/// (<see cref="GpuShaders.GlslEs300VertexSource"/> and <see cref="GpuShaders.GlslEs300FragmentSource"/>)
/// through <see cref="INativeWebGl2GpuBridge"/> with zero <c>SkiaSharp</c> or native C++ dependencies.
/// </summary>
internal sealed class BrowserWebGl2GpuDevice : IGpuDeviceBackend
{
    internal const int BatchStrideBytes = 112;
    internal const int OffscreenPassStrideBytes = 20;
    private const int TrimBatchByteBufferThreshold = 64 * 1024;
    private const int TrimPassByteBufferThreshold = 4 * 1024;

    private readonly Lock _lock = new();
    private readonly HashSet<ulong> _textures = [];

    private INativeWebGl2GpuBridge? _bridge;
    private INativeWebGl2GpuBridge? _detachedBridge;
    private uint _deviceGeneration = 1u;
    private byte[] _batchBytes = [];
    private byte[] _passBytes = [];

    private int _r8Width;
    private int _r8Height;
    private uint _r8Version;
    private bool _r8Uploaded;
    private byte[]? _r8ShadowCopy;

    private int _rgbaWidth;
    private int _rgbaHeight;
    private uint _rgbaVersion;
    private bool _rgbaUploaded;
    private byte[]? _rgbaShadowCopy;

    private int _physicalWidth;
    private int _physicalHeight;
    private float _scaleFactor = 1f;
    private bool _preferUncappedPresent;
    private bool _isAttached;
    private bool _disposed;

    private BrowserWebGl2GpuDevice(bool preferUncappedPresent)
    {
        _preferUncappedPresent = preferUncappedPresent;
    }

    /// <inheritdoc />
    public string ApiName => "WebGL 2.0";

    /// <inheritdoc />
    public string PlatformLabel => "Browser-WASM";

    /// <inheritdoc />
    public bool IsLiveHardware => !_disposed && _isAttached && (_bridge?.IsLiveWebGl2Available ?? false);

    /// <inheritdoc />
    public bool HasLiveDeviceContext => !_disposed && ((_bridge ?? _detachedBridge)?.IsLiveWebGl2Available ?? false);

    /// <inheritdoc />
    public uint DeviceGeneration => Volatile.Read(ref _deviceGeneration);

    /// <inheritdoc />
    public bool SupportsFrameCapture => !_disposed && _isAttached && (_bridge?.SupportsWebGl2Readback ?? false);

    /// <summary>
    /// Attempts to create and initialize a <see cref="BrowserWebGl2GpuDevice"/> when <paramref name="surface"/>
    /// carries a live <see cref="NativeRenderSurfaceKind.WebGl2"/> bridge whose GLSL ES 3.00 pipeline compiles cleanly.
    /// </summary>
    public static bool TryCreate(
        in NativeRenderSurface surface,
        bool preferUncappedPresent,
        [NotNullWhen(true)] out BrowserWebGl2GpuDevice? device)
    {
        device = null;
        if (surface.Kind != NativeRenderSurfaceKind.WebGl2
            || surface.WebGl2Bridge is not { IsLiveWebGl2Available: true })
        {
            return false;
        }

        var instance = new BrowserWebGl2GpuDevice(preferUncappedPresent);
        instance.AttachOrReattachSurface(in surface);
        if (!instance.IsLiveHardware)
        {
            instance.Dispose();
            return false;
        }

        device = instance;
        return true;
    }

    /// <inheritdoc />
    public void OnSurfaceChanged(
        int physicalWidth,
        int physicalHeight,
        float scaleFactor,
        int backingPhysicalWidth = 0,
        int backingPhysicalHeight = 0)
    {
        _ = backingPhysicalWidth;
        _ = backingPhysicalHeight;

        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _physicalWidth = Math.Max(0, physicalWidth);
            _physicalHeight = Math.Max(0, physicalHeight);
            _scaleFactor = scaleFactor > 0f ? scaleFactor : 1f;

            if (_isAttached && _bridge is not null)
            {
                _bridge.ResizeWebGl2Viewport(_physicalWidth, _physicalHeight, _scaleFactor);
                if (_physicalWidth <= 0 || _physicalHeight <= 0)
                {
                    _bridge.TrimWebGl2Resources();
                }
            }
        }
    }

    /// <inheritdoc />
    public void SetPreferUncappedPresent(bool preferUncapped)
    {
        lock (_lock)
        {
            _preferUncappedPresent = preferUncapped;
        }
    }

    /// <inheritdoc />
    public void DetachSurface()
    {
        lock (_lock)
        {
            DetachSurfaceKeepContextLocked();
        }
    }

    /// <inheritdoc />
    public void AttachOrReattachSurface(in NativeRenderSurface surface)
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            var nextW = Math.Max(0, surface.PhysicalWidth);
            var nextH = Math.Max(0, surface.PhysicalHeight);
            var nextScale = surface.ScaleFactor > 0f ? surface.ScaleFactor : 1f;
            _ = _preferUncappedPresent;

            if (surface.Kind != NativeRenderSurfaceKind.WebGl2
                || surface.WebGl2Bridge is not { IsLiveWebGl2Available: true } bridge)
            {
                TeardownBridgeResourcesLocked();
                return;
            }

            var preservedBridge = _bridge ?? _detachedBridge;
            if (preservedBridge is not null && ReferenceEquals(bridge, preservedBridge))
            {
                _physicalWidth = nextW;
                _physicalHeight = nextH;
                _scaleFactor = nextScale;
                _bridge = bridge;
                _detachedBridge = null;
                _isAttached = true;
                if (_physicalWidth > 0 && _physicalHeight > 0)
                {
                    bridge.ResizeWebGl2Viewport(_physicalWidth, _physicalHeight, _scaleFactor);
                }
                return;
            }

            var hadBridge = preservedBridge is not null;
            TeardownBridgeResourcesLocked();
            if (hadBridge)
            {
                Volatile.Write(ref _deviceGeneration, _deviceGeneration + 1u);
            }

            _physicalWidth = nextW;
            _physicalHeight = nextH;
            _scaleFactor = nextScale;

            if (!bridge.InitializeWebGl2Pipeline(
                    GpuShaders.GlslEs300VertexSource,
                    GpuShaders.GlslEs300FragmentSource))
            {
                return;
            }

            _bridge = bridge;
            _isAttached = true;

            if (_physicalWidth > 0 && _physicalHeight > 0)
            {
                bridge.ResizeWebGl2Viewport(_physicalWidth, _physicalHeight, _scaleFactor);
            }

            if (_r8ShadowCopy is not null && _r8Width > 0 && _r8Height > 0)
            {
                bridge.UploadWebGl2Atlas(
                    isColorRgba: false,
                    _r8Width,
                    _r8Height,
                    _r8ShadowCopy,
                    0,
                    0,
                    _r8Width,
                    _r8Height,
                    _r8Version);
                _r8Uploaded = true;
            }

            if (_rgbaShadowCopy is not null && _rgbaWidth > 0 && _rgbaHeight > 0)
            {
                bridge.UploadWebGl2Atlas(
                    isColorRgba: true,
                    _rgbaWidth,
                    _rgbaHeight,
                    _rgbaShadowCopy,
                    0,
                    0,
                    _rgbaWidth,
                    _rgbaHeight,
                    _rgbaVersion);
                _rgbaUploaded = true;
            }
        }
    }

    /// <inheritdoc />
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
        if (width <= 0 || height <= 0 || fullPixels.Length < width * height)
        {
            return;
        }

        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            var byteLen = width * height;
            if (_r8ShadowCopy is null || _r8ShadowCopy.Length != byteLen)
            {
                _r8ShadowCopy = new byte[byteLen];
            }
            fullPixels[..byteLen].CopyTo(_r8ShadowCopy);

            if (!_isAttached || _bridge is not { IsLiveWebGl2Available: true } bridge)
            {
                _r8Width = width;
                _r8Height = height;
                _r8Version = version;
                _r8Uploaded = false;
                return;
            }

            if (_r8Uploaded && _r8Width == width && _r8Height == height && _r8Version == version && dirtyW <= 0)
            {
                return;
            }

            var fullUpload = !_r8Uploaded || _r8Width != width || _r8Height != height;
            var rx = fullUpload ? 0 : dirtyX;
            var ry = fullUpload ? 0 : dirtyY;
            var rw = fullUpload ? width : dirtyW;
            var rh = fullUpload ? height : dirtyH;

            bridge.UploadWebGl2Atlas(
                isColorRgba: false,
                width,
                height,
                fullPixels[..byteLen],
                rx,
                ry,
                rw,
                rh,
                version);

            _r8Width = width;
            _r8Height = height;
            _r8Version = version;
            _r8Uploaded = true;
        }
    }

    /// <inheritdoc />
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
        if (width <= 0 || height <= 0 || fullPixels.Length < width * height * 4)
        {
            return;
        }

        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            var byteLen = width * height * 4;
            if (_rgbaShadowCopy is null || _rgbaShadowCopy.Length != byteLen)
            {
                _rgbaShadowCopy = new byte[byteLen];
            }
            fullPixels[..byteLen].CopyTo(_rgbaShadowCopy);

            if (!_isAttached || _bridge is not { IsLiveWebGl2Available: true } bridge)
            {
                _rgbaWidth = width;
                _rgbaHeight = height;
                _rgbaVersion = version;
                _rgbaUploaded = false;
                return;
            }

            if (_rgbaUploaded && _rgbaWidth == width && _rgbaHeight == height && _rgbaVersion == version && dirtyW <= 0)
            {
                return;
            }

            var fullUpload = !_rgbaUploaded || _rgbaWidth != width || _rgbaHeight != height;
            var rx = fullUpload ? 0 : dirtyX;
            var ry = fullUpload ? 0 : dirtyY;
            var rw = fullUpload ? width : dirtyW;
            var rh = fullUpload ? height : dirtyH;

            bridge.UploadWebGl2Atlas(
                isColorRgba: true,
                width,
                height,
                fullPixels[..byteLen],
                rx,
                ry,
                rw,
                rh,
                version);

            _rgbaWidth = width;
            _rgbaHeight = height;
            _rgbaVersion = version;
            _rgbaUploaded = true;
        }
    }

    /// <inheritdoc />
    public ulong UploadTexture(ulong existingHandle, int width, int height, ReadOnlySpan<byte> premultipliedRgba8888)
    {
        if (width <= 0 || height <= 0 || premultipliedRgba8888.Length < width * height * 4)
        {
            return 0UL;
        }

        lock (_lock)
        {
            if (_disposed || !_isAttached || _bridge is not { IsLiveWebGl2Available: true } bridge)
            {
                return 0UL;
            }

            var byteLen = width * height * 4;
            var handle = bridge.UploadWebGl2Texture(existingHandle, width, height, premultipliedRgba8888[..byteLen]);
            if (handle != 0UL)
            {
                if (existingHandle != 0UL && existingHandle != handle)
                {
                    _ = _textures.Remove(existingHandle);
                }
                _ = _textures.Add(handle);
            }
            return handle;
        }
    }

    /// <inheritdoc />
    public void ReleaseTexture(ulong textureHandle)
    {
        if (textureHandle == 0UL)
        {
            return;
        }

        lock (_lock)
        {
            if (_textures.Remove(textureHandle) && _isAttached && _bridge is not null)
            {
                _bridge.ReleaseWebGl2Texture(textureHandle);
            }
        }
    }

    /// <inheritdoc />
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
        capturedFrame = default;

        lock (_lock)
        {
            if (_disposed || !_isAttached || _bridge is not { IsLiveWebGl2Available: true } bridge)
            {
                if (captureFrame)
                {
                    capturedFrame = FrameCaptureResult.Failure("WebGL 2.0 context is detached or disposed.");
                }
                return false;
            }

            var viewW = viewportPhysicalWidth > 0 ? viewportPhysicalWidth : _physicalWidth;
            var viewH = viewportPhysicalHeight > 0 ? viewportPhysicalHeight : _physicalHeight;
            if (viewW <= 0 || viewH <= 0)
            {
                if (captureFrame)
                {
                    capturedFrame = FrameCaptureResult.Failure("WebGL 2.0 viewport dimensions are zero.");
                }
                return false;
            }

            var batchCount = allBatches.Length;
            var batchesByteLen = batchCount * BatchStrideBytes;
            if (batchesByteLen > _batchBytes.Length)
            {
                var nextCap = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(BatchStrideBytes * 16, batchesByteLen));
                _batchBytes = new byte[nextCap];
            }

            for (var i = 0; i < batchCount; i++)
            {
                ref readonly var batch = ref allBatches[i];
                var dst = _batchBytes.AsSpan(i * BatchStrideBytes, BatchStrideBytes);
                BinaryPrimitives.WriteInt32LittleEndian(dst[..4], batch.InstanceStart);
                BinaryPrimitives.WriteInt32LittleEndian(dst.Slice(4, 4), batch.InstanceCount);
                BinaryPrimitives.WriteInt32LittleEndian(dst.Slice(8, 4), (int)batch.TextureKind);
                BinaryPrimitives.WriteInt32LittleEndian(dst.Slice(12, 4), batch.OffscreenLayerIndex);
                BinaryPrimitives.WriteUInt32LittleEndian(dst.Slice(16, 4), (uint)batch.TextureHandle);
                BinaryPrimitives.WriteUInt32LittleEndian(dst.Slice(20, 4), (uint)(batch.TextureHandle >> 32));
                BinaryPrimitives.WriteInt32LittleEndian(dst.Slice(24, 4), batch.UseNearestSampling ? 1 : 0);
                BinaryPrimitives.WriteInt32LittleEndian(dst.Slice(28, 4), 0);

                var uniforms = batch.Uniforms;
                uniforms.Options.W = batch.TextureKind == GpuBatchTextureKind.OffscreenLayer ? 1f : 0f;
                MemoryMarshal.Write(dst.Slice(32, 80), in uniforms);
            }

            var passCount = offscreenPasses.Length;
            var passesByteLen = passCount * OffscreenPassStrideBytes;
            if (passesByteLen > _passBytes.Length)
            {
                var nextPassCap = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(OffscreenPassStrideBytes * 8, passesByteLen));
                _passBytes = new byte[nextPassCap];
            }

            for (var p = 0; p < passCount; p++)
            {
                ref readonly var pass = ref offscreenPasses[p];
                var pDst = _passBytes.AsSpan(p * OffscreenPassStrideBytes, OffscreenPassStrideBytes);
                BinaryPrimitives.WriteInt32LittleEndian(pDst[..4], pass.LayerIndex);
                BinaryPrimitives.WriteInt32LittleEndian(pDst.Slice(4, 4), pass.PhysicalWidth);
                BinaryPrimitives.WriteInt32LittleEndian(pDst.Slice(8, 4), pass.PhysicalHeight);
                BinaryPrimitives.WriteInt32LittleEndian(pDst.Slice(12, 4), pass.BatchStart);
                BinaryPrimitives.WriteInt32LittleEndian(pDst.Slice(16, 4), pass.BatchCount);
            }

            var rootInstancesBytes = MemoryMarshal.AsBytes(rootInstances);
            var offscreenInstancesBytes = MemoryMarshal.AsBytes(offscreenInstances);

            var ok = bridge.SubmitWebGl2FrameBatches(
                rootInstancesBytes,
                rootInstances.Length,
                _batchBytes.AsSpan(0, batchesByteLen),
                batchCount,
                rootBatchStart,
                rootBatchCount,
                offscreenInstancesBytes,
                offscreenInstances.Length,
                _passBytes.AsSpan(0, passesByteLen),
                passCount,
                clearColorRgba,
                viewW,
                viewH,
                captureFrame,
                out var capturedRgbaPixels);

            if (!ok)
            {
                if (captureFrame)
                {
                    capturedFrame = FrameCaptureResult.Failure("WebGL 2.0 frame batch submission returned false.");
                }
                return false;
            }

            if (captureFrame)
            {
                var expectedBytes = checked(viewW * viewH * 4);
                if (capturedRgbaPixels is not null && capturedRgbaPixels.Length >= expectedBytes)
                {
                    var bgraPixels = ConvertRgbaToBgra(capturedRgbaPixels.AsSpan(0, expectedBytes));
                    capturedFrame = FrameCaptureResult.Success(
                        new CapturedFrame(viewW, viewH, CapturedPixelFormat.Bgra8888, bgraPixels));
                }
                else
                {
                    capturedFrame = FrameCaptureResult.Failure(
                        "WebGL 2.0 framebuffer readback is unavailable or returned insufficient pixel data.");
                }
            }

            return true;
        }
    }

    /// <inheritdoc />
    public void TrimMemory()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _textures.TrimExcess();
            if (_batchBytes.Length > TrimBatchByteBufferThreshold)
            {
                _batchBytes = [];
            }
            if (_passBytes.Length > TrimPassByteBufferThreshold)
            {
                _passBytes = [];
            }
            _bridge?.TrimWebGl2Resources();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            TeardownBridgeResourcesLocked();
            _r8ShadowCopy = null;
            _rgbaShadowCopy = null;
            _batchBytes = [];
            _passBytes = [];
        }
    }

    private void DetachSurfaceKeepContextLocked()
    {
        if (_bridge is { IsLiveWebGl2Available: true } liveBridge)
        {
            liveBridge.TrimWebGl2Resources();
            _detachedBridge = liveBridge;
            _bridge = null;
            _isAttached = false;
            return;
        }

        TeardownBridgeResourcesLocked();
    }

    private void TeardownBridgeResourcesLocked()
    {
        var activeBridge = _bridge ?? _detachedBridge;
        if (activeBridge is not null)
        {
            foreach (var handle in _textures)
            {
                if (handle != 0UL)
                {
                    activeBridge.ReleaseWebGl2Texture(handle);
                }
            }
            activeBridge.TrimWebGl2Resources();
        }

        _textures.Clear();
        _r8Uploaded = false;
        _rgbaUploaded = false;
        _bridge = null;
        _detachedBridge = null;
        _isAttached = false;
    }

    private static byte[] ConvertRgbaToBgra(ReadOnlySpan<byte> rgbaPixels)
    {
        var bgra = new byte[rgbaPixels.Length];
        for (var i = 0; i + 3 < rgbaPixels.Length; i += 4)
        {
            bgra[i] = rgbaPixels[i + 2];     // B
            bgra[i + 1] = rgbaPixels[i + 1]; // G
            bgra[i + 2] = rgbaPixels[i];     // R
            bgra[i + 3] = rgbaPixels[i + 3]; // A
        }
        return bgra;
    }
}
