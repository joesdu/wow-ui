using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using WowUI.Rendering.Abstractions;

namespace WowUI.Rendering.Gpu;

/// <summary>
/// Zero-dependency Native AOT Apple Metal <c>1x</c> hardware GPU device backend for macOS and iOS.
/// Binds Objective-C runtime (<c>/usr/lib/libobjc.A.dylib</c>) and <c>Metal.framework</c> directly via
/// <see cref="LibraryImportAttribute"/>, sharing a single compiled MSL pipeline across windows with zero MSAA
/// and zero depth/stencil attachments.
/// </summary>
internal sealed unsafe partial class AppleMetalGpuDevice : IGpuDeviceBackend
{
    private const string LibObjC = "/usr/lib/libobjc.A.dylib";
    private const string MetalFramework = "/System/Library/Frameworks/Metal.framework/Metal";
    private const string FoundationFramework = "/System/Library/Frameworks/Foundation.framework/Foundation";
    private const string QuartzCoreFramework = "/System/Library/Frameworks/QuartzCore.framework/QuartzCore";

    // Metal constants (Apple Metal SDK headers)
    private const nuint MTLPixelFormatR8Unorm = 10u;
    private const nuint MTLPixelFormatRGBA8Unorm = 70u;
    private const nuint MTLPixelFormatBGRA8Unorm = 80u;

    private const nuint MTLResourceStorageModeShared = 0u;
    private const nuint MTLTextureUsageShaderRead = 1u;
    private const nuint MTLTextureUsageRenderTarget = 4u;

    private const nuint MTLLoadActionClear = 2u;
    private const nuint MTLStoreActionStore = 1u;

    private const nuint MTLBlendOperationAdd = 0u;
    private const nuint MTLBlendFactorOne = 1u;
    private const nuint MTLBlendFactorOneMinusSourceAlpha = 5u;

    private const nuint MTLPrimitiveTypeTriangleStrip = 4u;

    private const nuint MTLSamplerMinMagFilterNearest = 0u;
    private const nuint MTLSamplerMinMagFilterLinear = 1u;
    private const nuint MTLSamplerAddressModeClampToEdge = 0u;

    private const nuint MTLPipelineOptionArgumentInfo = 1u;
    private const nuint MTLArgumentTypeBuffer = 0u;
    private const nuint MTLArgumentTypeTexture = 2u;
    private const nuint MTLArgumentTypeSampler = 3u;

    private const int InstanceStructStride = 128;
    private const int UniformStructSize = 80;
    private const int TrimInstanceCapacityThreshold = 512;

    private static readonly ConcurrentDictionary<string, nint> s_selectorCache = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, nint> s_classCache = new(StringComparer.Ordinal);
    private static readonly Lock s_metalLock = new();
    private static SharedMetalContext? s_sharedContext;
    private static int s_frameworksLoaded;

    private readonly Dictionary<ulong, MetalTextureEntry> _textures = [];
    private readonly List<MetalOffscreenEntry> _offscreenLayers = [];
    private ulong _nextTextureHandle;

    private SharedMetalContext? _shared;
    private INativeMetalDrawableSource? _metalSource;
    private int _physicalWidth;
    private int _physicalHeight;
    private float _scaleFactor = 1f;
    private bool _preferUncappedPresent;
    private bool _isAttached;
    private bool _disposed;

    private nint _r8Texture;
    private int _r8Width;
    private int _r8Height;
    private uint _r8Version;

    private nint _rgbaTexture;
    private int _rgbaWidth;
    private int _rgbaHeight;
    private uint _rgbaVersion;

    private readonly record struct MetalTextureEntry(nint Texture, int Width, int Height);

    private struct MetalOffscreenEntry
    {
        public nint Texture;
        public int Width;
        public int Height;
    }

    private readonly ref struct AutoreleasePoolScope
    {
        private readonly nint _pool;

        private AutoreleasePoolScope(nint pool) => _pool = pool;

        public static AutoreleasePoolScope Enter()
            => IsApplePlatform() ? new AutoreleasePoolScope(objc_autoreleasePoolPush()) : default;

        public void Dispose()
        {
            if (_pool != 0 && IsApplePlatform())
            {
                objc_autoreleasePoolPop(_pool);
            }
        }
    }

    private sealed class SharedMetalContext : IDisposable
    {
        public nint Device;
        public nint CommandQueue;
        public nint Library;
        public nint VertexFunction;
        public nint FragmentFunction;
        public readonly Dictionary<nuint, nint> PipelinesByFormat = [];
        public nint LinearSampler;
        public nint PointSampler;
        public nint DefaultR8Texture;
        public nint DefaultRgbaTexture;

        public nint RootInstanceBuffer;
        public int RootInstanceCapacity;
        public nint OffscreenInstanceBuffer;
        public int OffscreenInstanceCapacity;

        // Introspected MSL binding slots (defaults match standard WowUI MSL convention)
        public nuint UniformBufferIndex = 0u;
        public nuint InstanceBufferIndex = 1u;
        public nuint R8TextureIndex = 0u;
        public nuint RgbaTextureIndex = 1u;
        public nuint ActiveTextureIndex = 2u;
        public nuint LinearSamplerIndex = 0u;
        public nuint PointSamplerIndex = 1u;
        public bool ReflectionResolved;

        public void TrimInstanceBuffers()
        {
            if (RootInstanceCapacity > TrimInstanceCapacityThreshold)
            {
                ObjCRelease(ref RootInstanceBuffer);
                RootInstanceCapacity = 0;
            }

            if (OffscreenInstanceCapacity > TrimInstanceCapacityThreshold)
            {
                ObjCRelease(ref OffscreenInstanceBuffer);
                OffscreenInstanceCapacity = 0;
            }
        }

        public void Dispose()
        {
            ObjCRelease(ref OffscreenInstanceBuffer);
            OffscreenInstanceCapacity = 0;
            ObjCRelease(ref RootInstanceBuffer);
            RootInstanceCapacity = 0;

            ObjCRelease(ref DefaultRgbaTexture);
            ObjCRelease(ref DefaultR8Texture);
            ObjCRelease(ref PointSampler);
            ObjCRelease(ref LinearSampler);

            foreach (var kvp in PipelinesByFormat)
            {
                var pso = kvp.Value;
                ObjCRelease(ref pso);
            }
            PipelinesByFormat.Clear();

            ObjCRelease(ref FragmentFunction);
            ObjCRelease(ref VertexFunction);
            ObjCRelease(ref Library);
            ObjCRelease(ref CommandQueue);
            ObjCRelease(ref Device);
        }
    }

    private AppleMetalGpuDevice(SharedMetalContext shared, bool preferUncappedPresent)
    {
        _shared = shared;
        _preferUncappedPresent = preferUncappedPresent;
    }

    public string ApiName => "Metal";

    public string PlatformLabel => OperatingSystem.IsIOS() ? "iOS-Metal" : "macOS-Metal";

    public bool IsLiveHardware => !_disposed && _isAttached && _shared is not null && _metalSource is not null;

    public bool HasLiveDeviceContext => !_disposed && _shared is not null && IsApplePlatform();

    public uint DeviceGeneration => 1u;

    public bool SupportsFrameCapture => !_disposed && _isAttached && _metalSource is not null;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsApplePlatform() => OperatingSystem.IsMacOS() || OperatingSystem.IsIOS();

    public static bool TryCreate(
        in NativeRenderSurface surface,
        bool preferUncappedPresent,
        [NotNullWhen(true)] out AppleMetalGpuDevice? device)
    {
        device = null;
        if (!IsApplePlatform() || surface.MetalSource is null)
        {
            return false;
        }

        using var pool = AutoreleasePoolScope.Enter();
        lock (s_metalLock)
        {
            var shared = EnsureSharedContextLocked();
            if (shared is null)
            {
                return false;
            }

            var instance = new AppleMetalGpuDevice(shared, preferUncappedPresent);
            instance.AttachOrReattachSurfaceLocked(in surface);
            if (!instance._isAttached)
            {
                instance.Dispose();
                return false;
            }

            device = instance;
            return true;
        }
    }

    public void OnSurfaceChanged(
        int physicalWidth,
        int physicalHeight,
        float scaleFactor,
        int backingPhysicalWidth = 0,
        int backingPhysicalHeight = 0)
    {
        _ = backingPhysicalWidth;
        _ = backingPhysicalHeight;
        if (!IsApplePlatform())
        {
            return;
        }

        using var pool = AutoreleasePoolScope.Enter();
        lock (s_metalLock)
        {
            if (_disposed)
            {
                return;
            }

            _physicalWidth = Math.Max(0, physicalWidth);
            _physicalHeight = Math.Max(0, physicalHeight);
            _scaleFactor = scaleFactor > 0f ? scaleFactor : 1f;

            if (_physicalWidth <= 0 || _physicalHeight <= 0)
            {
                ReleaseOffscreenLayersLocked();
            }

            _metalSource?.OnDrawableResize(_physicalWidth, _physicalHeight, _scaleFactor);
        }
    }

    public void SetPreferUncappedPresent(bool preferUncapped)
    {
        if (!IsApplePlatform())
        {
            return;
        }

        using var pool = AutoreleasePoolScope.Enter();
        lock (s_metalLock)
        {
            _preferUncappedPresent = preferUncapped;
            ConfigureMetalLayerLocked();
        }
    }

    public void DetachSurface()
    {
        if (!IsApplePlatform())
        {
            return;
        }

        using var pool = AutoreleasePoolScope.Enter();
        lock (s_metalLock)
        {
            ReleaseOffscreenLayersLocked();
            _metalSource = null;
            _isAttached = false;
        }
    }

    public void AttachOrReattachSurface(in NativeRenderSurface surface)
    {
        if (!IsApplePlatform())
        {
            return;
        }

        using var pool = AutoreleasePoolScope.Enter();
        lock (s_metalLock)
        {
            if (_disposed)
            {
                return;
            }

            _shared ??= EnsureSharedContextLocked();
            AttachOrReattachSurfaceLocked(in surface);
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
        if (!IsApplePlatform() || width <= 0 || height <= 0 || fullPixels.Length < width * height)
        {
            return;
        }

        using var pool = AutoreleasePoolScope.Enter();
        lock (s_metalLock)
        {
            if (_disposed || _shared is null)
            {
                return;
            }

            if (_r8Texture != 0 && _r8Width == width && _r8Height == height && _r8Version == version && dirtyW <= 0)
            {
                return;
            }

            if (_r8Texture == 0 || _r8Width != width || _r8Height != height)
            {
                ObjCRelease(ref _r8Texture);
                _r8Texture = CreateMetalTextureLocked(_shared.Device, MTLPixelFormatR8Unorm, width, height, MTLTextureUsageShaderRead);
                if (_r8Texture == 0)
                {
                    return;
                }

                fixed (byte* pPixels = fullPixels)
                {
                    UploadMetalTextureRegion(_r8Texture, 0, 0, width, height, pPixels, (nuint)width);
                }

                _r8Width = width;
                _r8Height = height;
                _r8Version = version;
                return;
            }

            if (dirtyW > 0 && dirtyH > 0)
            {
                var x0 = Math.Clamp(dirtyX, 0, width);
                var y0 = Math.Clamp(dirtyY, 0, height);
                var x1 = Math.Clamp(dirtyX + dirtyW, x0, width);
                var y1 = Math.Clamp(dirtyY + dirtyH, y0, height);
                if (x1 > x0 && y1 > y0)
                {
                    fixed (byte* pPixels = fullPixels)
                    {
                        UploadMetalTextureRegion(_r8Texture, x0, y0, x1 - x0, y1 - y0, pPixels + ((y0 * width) + x0), (nuint)width);
                    }
                }
            }

            _r8Version = version;
        }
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
        if (!IsApplePlatform() || width <= 0 || height <= 0 || fullPixels.Length < width * height * 4)
        {
            return;
        }

        using var pool = AutoreleasePoolScope.Enter();
        lock (s_metalLock)
        {
            if (_disposed || _shared is null)
            {
                return;
            }

            if (_rgbaTexture != 0 && _rgbaWidth == width && _rgbaHeight == height && _rgbaVersion == version && dirtyW <= 0)
            {
                return;
            }

            var rowPitch = (nuint)(width * 4);
            if (_rgbaTexture == 0 || _rgbaWidth != width || _rgbaHeight != height)
            {
                ObjCRelease(ref _rgbaTexture);
                _rgbaTexture = CreateMetalTextureLocked(_shared.Device, MTLPixelFormatRGBA8Unorm, width, height, MTLTextureUsageShaderRead);
                if (_rgbaTexture == 0)
                {
                    return;
                }

                fixed (byte* pPixels = fullPixels)
                {
                    UploadMetalTextureRegion(_rgbaTexture, 0, 0, width, height, pPixels, rowPitch);
                }

                _rgbaWidth = width;
                _rgbaHeight = height;
                _rgbaVersion = version;
                return;
            }

            if (dirtyW > 0 && dirtyH > 0)
            {
                var x0 = Math.Clamp(dirtyX, 0, width);
                var y0 = Math.Clamp(dirtyY, 0, height);
                var x1 = Math.Clamp(dirtyX + dirtyW, x0, width);
                var y1 = Math.Clamp(dirtyY + dirtyH, y0, height);
                if (x1 > x0 && y1 > y0)
                {
                    fixed (byte* pPixels = fullPixels)
                    {
                        UploadMetalTextureRegion(
                            _rgbaTexture,
                            x0,
                            y0,
                            x1 - x0,
                            y1 - y0,
                            pPixels + (((y0 * width) + x0) * 4),
                            rowPitch);
                    }
                }
            }

            _rgbaVersion = version;
        }
    }

    public ulong UploadTexture(ulong existingHandle, int width, int height, ReadOnlySpan<byte> premultipliedRgba8888)
    {
        if (!IsApplePlatform()
            || width <= 0
            || height <= 0
            || premultipliedRgba8888.Length < width * height * 4)
        {
            return 0UL;
        }

        using var pool = AutoreleasePoolScope.Enter();
        lock (s_metalLock)
        {
            if (_disposed || _shared is null)
            {
                return 0UL;
            }

            var rowPitch = (nuint)(width * 4);
            if (existingHandle != 0UL && _textures.TryGetValue(existingHandle, out var existing))
            {
                if (existing.Width == width && existing.Height == height && existing.Texture != 0)
                {
                    fixed (byte* pPixels = premultipliedRgba8888)
                    {
                        UploadMetalTextureRegion(existing.Texture, 0, 0, width, height, pPixels, rowPitch);
                    }
                    return existingHandle;
                }

                var oldTex = existing.Texture;
                ObjCRelease(ref oldTex);
                _ = _textures.Remove(existingHandle);
            }

            var newTex = CreateMetalTextureLocked(_shared.Device, MTLPixelFormatRGBA8Unorm, width, height, MTLTextureUsageShaderRead);
            if (newTex == 0)
            {
                return 0UL;
            }

            fixed (byte* pPixels = premultipliedRgba8888)
            {
                UploadMetalTextureRegion(newTex, 0, 0, width, height, pPixels, rowPitch);
            }

            var handle = existingHandle != 0UL ? existingHandle : ++_nextTextureHandle;
            if (handle > _nextTextureHandle)
            {
                _nextTextureHandle = handle;
            }
            _textures[handle] = new MetalTextureEntry(newTex, width, height);
            return handle;
        }
    }

    public void ReleaseTexture(ulong textureHandle)
    {
        if (!IsApplePlatform() || textureHandle == 0UL)
        {
            return;
        }

        using var pool = AutoreleasePoolScope.Enter();
        lock (s_metalLock)
        {
            if (_textures.Remove(textureHandle, out var entry))
            {
                var tex = entry.Texture;
                ObjCRelease(ref tex);
            }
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
        capturedFrame = default;
        if (!IsApplePlatform())
        {
            if (captureFrame)
            {
                capturedFrame = FrameCaptureResult.Failure("Apple Metal is only available on macOS and iOS.");
            }
            return false;
        }

        using var pool = AutoreleasePoolScope.Enter();
        lock (s_metalLock)
        {
            if (_disposed || !_isAttached || _shared is null || _metalSource is null)
            {
                if (captureFrame)
                {
                    capturedFrame = FrameCaptureResult.Failure("Metal device or drawable source is unavailable.");
                }
                return false;
            }

            var source = _metalSource;
            if (captureFrame && source.SupportsFrameCapture)
            {
                source.RequestNextFrameCapture();
            }

            if (!source.TryAcquireNextDrawable(out var drawable, out var drawW, out var drawH) || drawable == 0)
            {
                if (captureFrame)
                {
                    capturedFrame = FrameCaptureResult.Failure("CAMetalLayer.nextDrawable returned nil.");
                }
                return false;
            }

            try
            {
                var drawableTex = SendIntPtr(drawable, Sel("texture"));
                if (drawableTex == 0)
                {
                    if (captureFrame)
                    {
                        capturedFrame = FrameCaptureResult.Failure("CAMetalDrawable.texture returned nil.");
                    }
                    return false;
                }

                var viewW = viewportPhysicalWidth > 0 ? viewportPhysicalWidth : (drawW > 0 ? drawW : _physicalWidth);
                var viewH = viewportPhysicalHeight > 0 ? viewportPhysicalHeight : (drawH > 0 ? drawH : _physicalHeight);
                if (viewW <= 0 || viewH <= 0)
                {
                    if (captureFrame)
                    {
                        capturedFrame = FrameCaptureResult.Failure("Metal viewport dimensions are zero.");
                    }
                    return false;
                }

                var cmdBuf = SendIntPtr(_shared.CommandQueue, Sel("commandBuffer"));
                if (cmdBuf == 0)
                {
                    if (captureFrame)
                    {
                        capturedFrame = FrameCaptureResult.Failure("MTLCommandQueue.commandBuffer returned nil.");
                    }
                    return false;
                }

                var r8Tex = _r8Texture != 0 ? _r8Texture : _shared.DefaultR8Texture;
                var rgbaTex = _rgbaTexture != 0 ? _rgbaTexture : _shared.DefaultRgbaTexture;

                // 1. Offscreen 1x RGBA8 SaveLayer passes
                if (!offscreenPasses.IsEmpty
                    && !offscreenInstances.IsEmpty
                    && EnsureInstanceBufferLocked(_shared.Device, offscreenInstances, ref _shared.OffscreenInstanceBuffer, ref _shared.OffscreenInstanceCapacity))
                {
                    var offPso = GetOrCreatePipelineLocked(_shared, MTLPixelFormatRGBA8Unorm);
                    if (offPso != 0)
                    {
                        for (var p = 0; p < offscreenPasses.Length; p++)
                        {
                            var pass = offscreenPasses[p];
                            if (pass.LayerIndex < 0 || pass.PhysicalWidth <= 0 || pass.PhysicalHeight <= 0)
                            {
                                continue;
                            }

                            if (!EnsureOffscreenTargetLocked(_shared.Device, pass.LayerIndex, pass.PhysicalWidth, pass.PhysicalHeight, out var target))
                            {
                                continue;
                            }

                            var encoder = BeginRenderPassEncoder(cmdBuf, target.Texture, new MTLClearColor(0.0, 0.0, 0.0, 0.0));
                            if (encoder == 0)
                            {
                                continue;
                            }

                            SetCommonEncoderState(encoder, _shared, offPso, _shared.OffscreenInstanceBuffer, pass.PhysicalWidth, pass.PhysicalHeight);
                            if (pass.BatchCount > 0
                                && pass.BatchStart >= 0
                                && pass.BatchStart + pass.BatchCount <= allBatches.Length)
                            {
                                EncodeBatchesLocked(
                                    encoder,
                                    _shared,
                                    r8Tex,
                                    rgbaTex,
                                    allBatches.Slice(pass.BatchStart, pass.BatchCount));
                            }
                            SendVoid(encoder, Sel("endEncoding"));
                        }
                    }
                }

                // 2. Main drawable pass
                var drawableFormat = SendNUInt(drawableTex, Sel("pixelFormat"));
                if (drawableFormat == 0u)
                {
                    drawableFormat = MTLPixelFormatBGRA8Unorm;
                }

                var rootPso = GetOrCreatePipelineLocked(_shared, drawableFormat);
                if (rootPso == 0)
                {
                    if (captureFrame)
                    {
                        capturedFrame = FrameCaptureResult.Failure("Failed to create Metal render pipeline state.");
                    }
                    return false;
                }

                var ca = ((clearColorRgba >> 24) & 0xFFu) / 255.0;
                var cr = (((clearColorRgba >> 16) & 0xFFu) / 255.0) * ca;
                var cg = (((clearColorRgba >> 8) & 0xFFu) / 255.0) * ca;
                var cb = ((clearColorRgba & 0xFFu) / 255.0) * ca;

                var rootEncoder = BeginRenderPassEncoder(cmdBuf, drawableTex, new MTLClearColor(cr, cg, cb, ca));
                if (rootEncoder == 0)
                {
                    if (captureFrame)
                    {
                        capturedFrame = FrameCaptureResult.Failure("Failed to create Metal render command encoder.");
                    }
                    return false;
                }

                var hasRootInstances = rootBatchCount > 0
                    && !rootInstances.IsEmpty
                    && rootBatchStart >= 0
                    && rootBatchStart + rootBatchCount <= allBatches.Length
                    && EnsureInstanceBufferLocked(_shared.Device, rootInstances, ref _shared.RootInstanceBuffer, ref _shared.RootInstanceCapacity);

                SetCommonEncoderState(
                    rootEncoder,
                    _shared,
                    rootPso,
                    hasRootInstances ? _shared.RootInstanceBuffer : 0,
                    viewW,
                    viewH);

                if (hasRootInstances)
                {
                    EncodeBatchesLocked(
                        rootEncoder,
                        _shared,
                        r8Tex,
                        rgbaTex,
                        allBatches.Slice(rootBatchStart, rootBatchCount));
                }

                SendVoid(rootEncoder, Sel("endEncoding"));

                // Direct GPU blit readback before present when texture is non-framebufferOnly
                nint readbackBuffer = 0;
                var capW = Math.Clamp(viewW, 1, Math.Max(1, drawW));
                var capH = Math.Clamp(viewH, 1, Math.Max(1, drawH));
                var canDirectReadback = captureFrame && SendBool(drawableTex, Sel("isFramebufferOnly")) == 0;
                if (canDirectReadback)
                {
                    var totalBytes = (nuint)(capW * capH * 4);
                    readbackBuffer = SendIntPtr_NUInt_NUInt(_shared.Device, Sel("newBufferWithLength:options:"), totalBytes, MTLResourceStorageModeShared);
                    if (readbackBuffer != 0)
                    {
                        var blit = SendIntPtr(cmdBuf, Sel("blitCommandEncoder"));
                        if (blit != 0)
                        {
                            SendVoidBlitTextureToBuffer(
                                blit,
                                Sel("copyFromTexture:sourceSlice:sourceLevel:sourceOrigin:sourceSize:toBuffer:destinationOffset:destinationBytesPerRow:destinationBytesPerImage:"),
                                drawableTex,
                                0u,
                                0u,
                                new MTLOrigin(0u, 0u, 0u),
                                new MTLSize((nuint)capW, (nuint)capH, 1u),
                                readbackBuffer,
                                0u,
                                (nuint)(capW * 4),
                                totalBytes);
                            SendVoid(blit, Sel("endEncoding"));
                        }
                    }
                }

                SendVoid_IntPtr(cmdBuf, Sel("presentDrawable:"), drawable);
                SendVoid(cmdBuf, Sel("commit"));

                if (readbackBuffer != 0)
                {
                    try
                    {
                        SendVoid(cmdBuf, Sel("waitUntilCompleted"));
                        var contents = SendIntPtr(readbackBuffer, Sel("contents"));
                        if (contents != 0)
                        {
                            var pixels = new byte[checked(capW * capH * 4)];
                            Marshal.Copy(contents, pixels, 0, pixels.Length);
                            var fmt = drawableFormat == MTLPixelFormatRGBA8Unorm
                                ? CapturedPixelFormat.Rgba8888
                                : CapturedPixelFormat.Bgra8888;
                            capturedFrame = FrameCaptureResult.Success(new CapturedFrame(capW, capH, fmt, pixels));
                        }
                    }
                    finally
                    {
                        ObjCRelease(ref readbackBuffer);
                    }
                }
            }
            finally
            {
                source.ReleaseDrawable(drawable, capturedFrame.Succeeded);
            }

            if (captureFrame && !capturedFrame.Succeeded)
            {
                if (source.TryConsumeCapturedFrame(out var bgra, out var cw, out var ch) && cw > 0 && ch > 0)
                {
                    capturedFrame = FrameCaptureResult.Success(new CapturedFrame(cw, ch, CapturedPixelFormat.Bgra8888, bgra));
                }
                else
                {
                    capturedFrame = FrameCaptureResult.Failure(
                        source.LastCaptureFailureReason ?? "Metal drawable readback unavailable (framebufferOnly enabled).");
                }
            }

            return true;
        }
    }

    public void TrimMemory()
    {
        if (!IsApplePlatform())
        {
            return;
        }

        using var pool = AutoreleasePoolScope.Enter();
        lock (s_metalLock)
        {
            if (_disposed)
            {
                return;
            }

            ReleaseOffscreenLayersLocked();
            _textures.TrimExcess();
            _shared?.TrimInstanceBuffers();
        }
    }

    public void Dispose()
    {
        if (!IsApplePlatform())
        {
            _disposed = true;
            return;
        }

        using var pool = AutoreleasePoolScope.Enter();
        lock (s_metalLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _isAttached = false;
            _metalSource = null;

            ReleaseOffscreenLayersLocked();
            foreach (var kvp in _textures)
            {
                var tex = kvp.Value.Texture;
                ObjCRelease(ref tex);
            }
            _textures.Clear();

            ObjCRelease(ref _r8Texture);
            ObjCRelease(ref _rgbaTexture);
            _shared = null;
        }
    }

    private void AttachOrReattachSurfaceLocked(in NativeRenderSurface surface)
    {
        ReleaseOffscreenLayersLocked();
        _metalSource = surface.MetalSource;
        _physicalWidth = Math.Max(0, surface.PhysicalWidth);
        _physicalHeight = Math.Max(0, surface.PhysicalHeight);
        _scaleFactor = surface.ScaleFactor > 0f ? surface.ScaleFactor : 1f;
        _isAttached = _metalSource is not null;
        if (_isAttached)
        {
            ConfigureMetalLayerLocked();
            _metalSource!.OnDrawableResize(_physicalWidth, _physicalHeight, _scaleFactor);
        }
    }

    private void ConfigureMetalLayerLocked()
    {
        if (_shared is null || _metalSource is null)
        {
            return;
        }

        var layer = _metalSource.MetalLayerHandle;
        if (layer == 0)
        {
            return;
        }

        SendVoid_IntPtr(layer, Sel("setDevice:"), _shared.Device);
        var selDisplaySync = Sel("setDisplaySyncEnabled:");
        if (SendBool_IntPtr(layer, Sel("respondsToSelector:"), selDisplaySync) != 0)
        {
            SendVoid_Byte(layer, selDisplaySync, _preferUncappedPresent ? (byte)0 : (byte)1);
        }
    }

    private static nint BeginRenderPassEncoder(nint cmdBuf, nint targetTexture, MTLClearColor clearColor)
    {
        var passDesc = SendIntPtr(GetClass("MTLRenderPassDescriptor"), Sel("renderPassDescriptor"));
        if (passDesc == 0)
        {
            return 0;
        }

        var colorAttachments = SendIntPtr(passDesc, Sel("colorAttachments"));
        var att0 = SendIntPtr_NUInt(colorAttachments, Sel("objectAtIndexedSubscript:"), 0u);
        if (att0 == 0)
        {
            return 0;
        }

        SendVoid_IntPtr(att0, Sel("setTexture:"), targetTexture);
        SendVoid_NUInt(att0, Sel("setLoadAction:"), MTLLoadActionClear);
        SendVoid_NUInt(att0, Sel("setStoreAction:"), MTLStoreActionStore);
        SendVoid_ClearColor(att0, Sel("setClearColor:"), clearColor);

        return SendIntPtr_IntPtr(cmdBuf, Sel("renderCommandEncoderWithDescriptor:"), passDesc);
    }

    private static void SetCommonEncoderState(
        nint encoder,
        SharedMetalContext shared,
        nint pipelineState,
        nint instanceBuffer,
        int viewportW,
        int viewportH)
    {
        SendVoid_IntPtr(encoder, Sel("setRenderPipelineState:"), pipelineState);
        SendVoid_Viewport(
            encoder,
            Sel("setViewport:"),
            new MTLViewport(0.0, 0.0, viewportW, viewportH, 0.0, 1.0));

        if (instanceBuffer != 0)
        {
            SendVoid_IntPtr_NUInt_NUInt(
                encoder,
                Sel("setVertexBuffer:offset:atIndex:"),
                instanceBuffer,
                0u,
                shared.InstanceBufferIndex);
            SendVoid_IntPtr_NUInt_NUInt(
                encoder,
                Sel("setFragmentBuffer:offset:atIndex:"),
                instanceBuffer,
                0u,
                shared.InstanceBufferIndex);
        }

        SendVoid_IntPtr_NUInt(encoder, Sel("setFragmentSamplerState:atIndex:"), shared.LinearSampler, shared.LinearSamplerIndex);
        SendVoid_IntPtr_NUInt(encoder, Sel("setFragmentSamplerState:atIndex:"), shared.PointSampler, shared.PointSamplerIndex);
    }

    private void EncodeBatchesLocked(
        nint encoder,
        SharedMetalContext shared,
        nint r8Tex,
        nint rgbaTex,
        ReadOnlySpan<GpuDrawBatch> batches)
    {
        var selSetVBytes = Sel("setVertexBytes:length:atIndex:");
        var selSetFBytes = Sel("setFragmentBytes:length:atIndex:");
        var selSetFTex = Sel("setFragmentTexture:atIndex:");
        var selDraw = Sel("drawPrimitives:vertexStart:vertexCount:instanceCount:baseInstance:");

        SendVoid_IntPtr_NUInt(encoder, selSetFTex, r8Tex, shared.R8TextureIndex);
        SendVoid_IntPtr_NUInt(encoder, selSetFTex, rgbaTex, shared.RgbaTextureIndex);
        nint lastActiveTex = -1;

        for (var i = 0; i < batches.Length; i++)
        {
            ref readonly var batch = ref batches[i];
            if (batch.InstanceCount <= 0 || batch.InstanceStart < 0)
            {
                continue;
            }

            var uniforms = batch.Uniforms;
            SendVoid_IntPtr_NUInt_NUInt(encoder, selSetVBytes, (nint)(&uniforms), (nuint)UniformStructSize, shared.UniformBufferIndex);
            SendVoid_IntPtr_NUInt_NUInt(encoder, selSetFBytes, (nint)(&uniforms), (nuint)UniformStructSize, shared.UniformBufferIndex);

            nint activeTex = rgbaTex;
            if (batch.TextureKind == GpuBatchTextureKind.ExternalImage)
            {
                if (batch.TextureHandle == 0UL
                    || !_textures.TryGetValue(batch.TextureHandle, out var texEntry)
                    || texEntry.Texture == 0)
                {
                    continue;
                }
                activeTex = texEntry.Texture;
            }
            else if (batch.TextureKind == GpuBatchTextureKind.OffscreenLayer)
            {
                if ((uint)batch.OffscreenLayerIndex >= (uint)_offscreenLayers.Count)
                {
                    continue;
                }
                var layerTex = _offscreenLayers[batch.OffscreenLayerIndex].Texture;
                if (layerTex == 0)
                {
                    continue;
                }
                activeTex = layerTex;
            }

            if (activeTex != lastActiveTex)
            {
                SendVoid_IntPtr_NUInt(encoder, selSetFTex, activeTex, shared.ActiveTextureIndex);
                lastActiveTex = activeTex;
            }

            SendVoidDrawPrimitives(
                encoder,
                selDraw,
                MTLPrimitiveTypeTriangleStrip,
                0u,
                4u,
                (nuint)batch.InstanceCount,
                (nuint)batch.InstanceStart);
        }
    }

    private static bool EnsureInstanceBufferLocked(
        nint device,
        ReadOnlySpan<GpuPrimitiveInstance> instances,
        ref nint buffer,
        ref int capacity)
    {
        var count = instances.Length;
        if (count <= 0)
        {
            return false;
        }

        if (buffer == 0 || capacity < count)
        {
            ObjCRelease(ref buffer);
            capacity = 0;

            var nextCap = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(64, count));
            var byteLength = (nuint)(nextCap * InstanceStructStride);
            var newBuf = SendIntPtr_NUInt_NUInt(device, Sel("newBufferWithLength:options:"), byteLength, MTLResourceStorageModeShared);
            if (newBuf == 0)
            {
                return false;
            }

            buffer = newBuf;
            capacity = nextCap;
        }

        var contents = SendIntPtr(buffer, Sel("contents"));
        if (contents == 0)
        {
            return false;
        }

        instances.CopyTo(new Span<GpuPrimitiveInstance>((void*)contents, count));
        return true;
    }

    private bool EnsureOffscreenTargetLocked(nint device, int layerIndex, int width, int height, out MetalOffscreenEntry target)
    {
        while (_offscreenLayers.Count <= layerIndex)
        {
            _offscreenLayers.Add(default);
        }

        var existing = _offscreenLayers[layerIndex];
        if (existing.Texture != 0 && existing.Width == width && existing.Height == height)
        {
            target = existing;
            return true;
        }

        ObjCRelease(ref existing.Texture);
        var tex = CreateMetalTextureLocked(
            device,
            MTLPixelFormatRGBA8Unorm,
            width,
            height,
            MTLTextureUsageShaderRead | MTLTextureUsageRenderTarget);
        if (tex == 0)
        {
            _offscreenLayers[layerIndex] = default;
            target = default;
            return false;
        }

        target = new MetalOffscreenEntry { Texture = tex, Width = width, Height = height };
        _offscreenLayers[layerIndex] = target;
        return true;
    }

    private void ReleaseOffscreenLayersLocked()
    {
        for (var i = 0; i < _offscreenLayers.Count; i++)
        {
            var entry = _offscreenLayers[i];
            ObjCRelease(ref entry.Texture);
        }
        _offscreenLayers.Clear();
    }

    private static nint CreateMetalTextureLocked(nint device, nuint pixelFormat, int width, int height, nuint usage)
    {
        var desc = SendIntPtr_NUInt_NUInt_NUInt_Byte(
            GetClass("MTLTextureDescriptor"),
            Sel("texture2DDescriptorWithPixelFormat:width:height:mipmapped:"),
            pixelFormat,
            (nuint)width,
            (nuint)height,
            0);
        if (desc == 0)
        {
            return 0;
        }

        SendVoid_NUInt(desc, Sel("setStorageMode:"), MTLResourceStorageModeShared);
        SendVoid_NUInt(desc, Sel("setUsage:"), usage);
        return SendIntPtr_IntPtr(device, Sel("newTextureWithDescriptor:"), desc);
    }

    private static void UploadMetalTextureRegion(
        nint texture,
        int x,
        int y,
        int width,
        int height,
        void* bytes,
        nuint bytesPerRow)
    {
        var region = new MTLRegion(
            new MTLOrigin((nuint)x, (nuint)y, 0u),
            new MTLSize((nuint)width, (nuint)height, 1u));
        SendVoidReplaceRegion(
            texture,
            Sel("replaceRegion:mipmapLevel:withBytes:bytesPerRow:"),
            region,
            0u,
            (nint)bytes,
            bytesPerRow);
    }

    private static SharedMetalContext? EnsureSharedContextLocked()
    {
        if (s_sharedContext is { Device: not 0, CommandQueue: not 0 } existing)
        {
            return existing;
        }

        s_sharedContext?.Dispose();
        s_sharedContext = null;

        EnsureFrameworksLoaded();
        var shared = new SharedMetalContext();
        try
        {
            shared.Device = MTLCreateSystemDefaultDevice();
            if (shared.Device == 0)
            {
                shared.Dispose();
                return null;
            }

            shared.CommandQueue = SendIntPtr(shared.Device, Sel("newCommandQueue"));
            if (shared.CommandQueue == 0)
            {
                shared.Dispose();
                return null;
            }

            var nsSource = CreateNSString(GpuShaders.MslSource);
            if (nsSource == 0)
            {
                shared.Dispose();
                return null;
            }

            nint compileErr = 0;
            shared.Library = SendIntPtr_IntPtr_IntPtr_OutIntPtr(
                shared.Device,
                Sel("newLibraryWithSource:options:error:"),
                nsSource,
                0,
                &compileErr);
            if (shared.Library == 0)
            {
                shared.Dispose();
                return null;
            }

            shared.VertexFunction = SendIntPtr_IntPtr(shared.Library, Sel("newFunctionWithName:"), CreateNSString("vertex_main"));
            shared.FragmentFunction = SendIntPtr_IntPtr(shared.Library, Sel("newFunctionWithName:"), CreateNSString("fragment_main"));
            if (shared.VertexFunction == 0 || shared.FragmentFunction == 0)
            {
                shared.Dispose();
                return null;
            }

            shared.LinearSampler = CreateSamplerStateLocked(shared.Device, MTLSamplerMinMagFilterLinear);
            shared.PointSampler = CreateSamplerStateLocked(shared.Device, MTLSamplerMinMagFilterNearest);
            if (shared.LinearSampler == 0 || shared.PointSampler == 0)
            {
                shared.Dispose();
                return null;
            }

            shared.DefaultR8Texture = CreateMetalTextureLocked(shared.Device, MTLPixelFormatR8Unorm, 1, 1, MTLTextureUsageShaderRead);
            shared.DefaultRgbaTexture = CreateMetalTextureLocked(shared.Device, MTLPixelFormatRGBA8Unorm, 1, 1, MTLTextureUsageShaderRead);
            if (shared.DefaultR8Texture == 0 || shared.DefaultRgbaTexture == 0)
            {
                shared.Dispose();
                return null;
            }

            byte whiteR8 = 0xFF;
            UploadMetalTextureRegion(shared.DefaultR8Texture, 0, 0, 1, 1, &whiteR8, 1u);
            uint whiteRgba = 0xFFFF_FFFFu;
            UploadMetalTextureRegion(shared.DefaultRgbaTexture, 0, 0, 1, 1, &whiteRgba, 4u);

            // Warm both BGRA8Unorm (default CAMetalLayer) and RGBA8Unorm (offscreen SaveLayer) pipelines
            if (GetOrCreatePipelineLocked(shared, MTLPixelFormatBGRA8Unorm) == 0
                || GetOrCreatePipelineLocked(shared, MTLPixelFormatRGBA8Unorm) == 0)
            {
                shared.Dispose();
                return null;
            }

            s_sharedContext = shared;
            return shared;
        }
        catch
        {
            shared.Dispose();
            return null;
        }
    }

    private static nint CreateSamplerStateLocked(nint device, nuint filter)
    {
        var desc = SendIntPtr(SendIntPtr(GetClass("MTLSamplerDescriptor"), Sel("alloc")), Sel("init"));
        if (desc == 0)
        {
            return 0;
        }

        try
        {
            SendVoid_NUInt(desc, Sel("setMinFilter:"), filter);
            SendVoid_NUInt(desc, Sel("setMagFilter:"), filter);
            SendVoid_NUInt(desc, Sel("setSAddressMode:"), MTLSamplerAddressModeClampToEdge);
            SendVoid_NUInt(desc, Sel("setTAddressMode:"), MTLSamplerAddressModeClampToEdge);
            return SendIntPtr_IntPtr(device, Sel("newSamplerStateWithDescriptor:"), desc);
        }
        finally
        {
            ObjCRelease(ref desc);
        }
    }

    private static nint GetOrCreatePipelineLocked(SharedMetalContext shared, nuint pixelFormat)
    {
        if (shared.PipelinesByFormat.TryGetValue(pixelFormat, out var cached) && cached != 0)
        {
            return cached;
        }

        var desc = SendIntPtr(SendIntPtr(GetClass("MTLRenderPipelineDescriptor"), Sel("alloc")), Sel("init"));
        if (desc == 0)
        {
            return 0;
        }

        try
        {
            SendVoid_IntPtr(desc, Sel("setVertexFunction:"), shared.VertexFunction);
            SendVoid_IntPtr(desc, Sel("setFragmentFunction:"), shared.FragmentFunction);
            SendVoid_NUInt(desc, Sel("setRasterSampleCount:"), 1u);

            var colorAttachments = SendIntPtr(desc, Sel("colorAttachments"));
            var att0 = SendIntPtr_NUInt(colorAttachments, Sel("objectAtIndexedSubscript:"), 0u);
            if (att0 == 0)
            {
                return 0;
            }

            SendVoid_NUInt(att0, Sel("setPixelFormat:"), pixelFormat);
            SendVoid_Byte(att0, Sel("setBlendingEnabled:"), 1);
            SendVoid_NUInt(att0, Sel("setRgbBlendOperation:"), MTLBlendOperationAdd);
            SendVoid_NUInt(att0, Sel("setAlphaBlendOperation:"), MTLBlendOperationAdd);
            SendVoid_NUInt(att0, Sel("setSourceRGBBlendFactor:"), MTLBlendFactorOne);
            SendVoid_NUInt(att0, Sel("setDestinationRGBBlendFactor:"), MTLBlendFactorOneMinusSourceAlpha);
            SendVoid_NUInt(att0, Sel("setSourceAlphaBlendFactor:"), MTLBlendFactorOne);
            SendVoid_NUInt(att0, Sel("setDestinationAlphaBlendFactor:"), MTLBlendFactorOneMinusSourceAlpha);

            nint err = 0;
            nint pso;
            if (!shared.ReflectionResolved)
            {
                nint reflection = 0;
                pso = SendIntPtrCreatePipelineWithReflection(
                    shared.Device,
                    Sel("newRenderPipelineStateWithDescriptor:options:reflection:error:"),
                    desc,
                    MTLPipelineOptionArgumentInfo,
                    &reflection,
                    &err);
                if (pso != 0 && reflection != 0)
                {
                    ResolvePipelineReflectionBindings(shared, reflection);
                    shared.ReflectionResolved = true;
                }
            }
            else
            {
                pso = SendIntPtr_IntPtr_OutIntPtr(
                    shared.Device,
                    Sel("newRenderPipelineStateWithDescriptor:error:"),
                    desc,
                    &err);
            }

            if (pso != 0)
            {
                shared.PipelinesByFormat[pixelFormat] = pso;
            }

            return pso;
        }
        finally
        {
            ObjCRelease(ref desc);
        }
    }

    private static void ResolvePipelineReflectionBindings(SharedMetalContext shared, nint reflection)
    {
        InspectArgumentArray(shared, SendIntPtr(reflection, Sel("vertexArguments")));
        InspectArgumentArray(shared, SendIntPtr(reflection, Sel("fragmentArguments")));
    }

    private static void InspectArgumentArray(SharedMetalContext shared, nint nsArray)
    {
        if (nsArray == 0)
        {
            return;
        }

        var count = SendNUInt(nsArray, Sel("count"));
        var selObjAt = Sel("objectAtIndexedSubscript:");
        var selName = Sel("name");
        var selType = Sel("type");
        var selIndex = Sel("index");
        var selBufSize = Sel("bufferDataSize");

        for (nuint i = 0u; i < count; i++)
        {
            var arg = SendIntPtr_NUInt(nsArray, selObjAt, i);
            if (arg == 0)
            {
                continue;
            }

            var argType = SendNUInt(arg, selType);
            var argIndex = SendNUInt(arg, selIndex);
            var argName = ReadNSString(SendIntPtr(arg, selName)) ?? string.Empty;

            if (argType == MTLArgumentTypeBuffer)
            {
                var dataSize = SendNUInt(arg, selBufSize);
                if (dataSize == (nuint)UniformStructSize
                    || argName.Contains("uniform", StringComparison.OrdinalIgnoreCase)
                    || argName.Contains("batch", StringComparison.OrdinalIgnoreCase)
                    || argName.Equals("cb0", StringComparison.OrdinalIgnoreCase))
                {
                    shared.UniformBufferIndex = argIndex;
                }
                else if (dataSize == (nuint)InstanceStructStride
                    || argName.Contains("instance", StringComparison.OrdinalIgnoreCase)
                    || argName.Contains("prim", StringComparison.OrdinalIgnoreCase))
                {
                    shared.InstanceBufferIndex = argIndex;
                }
            }
            else if (argType == MTLArgumentTypeTexture)
            {
                if (argName.Contains("r8", StringComparison.OrdinalIgnoreCase)
                    || argName.Contains("alpha", StringComparison.OrdinalIgnoreCase)
                    || argName.Contains("glyph", StringComparison.OrdinalIgnoreCase))
                {
                    shared.R8TextureIndex = argIndex;
                }
                else if (argName.Contains("rgba", StringComparison.OrdinalIgnoreCase)
                    || argName.Contains("atlas", StringComparison.OrdinalIgnoreCase)
                    || argName.Contains("color", StringComparison.OrdinalIgnoreCase))
                {
                    shared.RgbaTextureIndex = argIndex;
                }
                else if (argName.Contains("ext", StringComparison.OrdinalIgnoreCase)
                    || argName.Contains("active", StringComparison.OrdinalIgnoreCase)
                    || argName.Contains("image", StringComparison.OrdinalIgnoreCase)
                    || argName.Contains("layer", StringComparison.OrdinalIgnoreCase)
                    || argName.Contains("tex", StringComparison.OrdinalIgnoreCase))
                {
                    shared.ActiveTextureIndex = argIndex;
                }
            }
            else if (argType == MTLArgumentTypeSampler)
            {
                if (argName.Contains("point", StringComparison.OrdinalIgnoreCase)
                    || argName.Contains("nearest", StringComparison.OrdinalIgnoreCase))
                {
                    shared.PointSamplerIndex = argIndex;
                }
                else if (argName.Contains("linear", StringComparison.OrdinalIgnoreCase))
                {
                    shared.LinearSamplerIndex = argIndex;
                }
            }
        }
    }

    private static void EnsureFrameworksLoaded()
    {
        if (!IsApplePlatform())
        {
            return;
        }

        if (Interlocked.Exchange(ref s_frameworksLoaded, 1) != 0)
        {
            return;
        }

        _ = NativeLibrary.TryLoad(FoundationFramework, out _);
        _ = NativeLibrary.TryLoad(QuartzCoreFramework, out _);
        _ = NativeLibrary.TryLoad(MetalFramework, out _);
    }

    private static nint GetClass(string className)
    {
        return s_classCache.GetOrAdd(className, static name =>
        {
            var maxBytes = Encoding.UTF8.GetByteCount(name) + 1;
            Span<byte> buf = maxBytes <= 128 ? stackalloc byte[128] : new byte[maxBytes];
            var written = Encoding.UTF8.GetBytes(name.AsSpan(), buf);
            buf[written] = 0;
            fixed (byte* p = buf)
            {
                return objc_getClass(p);
            }
        });
    }

    private static nint Sel(string selectorName)
    {
        return s_selectorCache.GetOrAdd(selectorName, static name =>
        {
            var maxBytes = Encoding.UTF8.GetByteCount(name) + 1;
            Span<byte> buf = maxBytes <= 128 ? stackalloc byte[128] : new byte[maxBytes];
            var written = Encoding.UTF8.GetBytes(name.AsSpan(), buf);
            buf[written] = 0;
            fixed (byte* p = buf)
            {
                return sel_registerName(p);
            }
        });
    }

    private static nint CreateNSString(string text)
    {
        var cls = GetClass("NSString");
        var sel = Sel("stringWithUTF8String:");
        var utf8 = Encoding.UTF8.GetBytes(text);
        var nulTerminated = new byte[utf8.Length + 1];
        Buffer.BlockCopy(utf8, 0, nulTerminated, 0, utf8.Length);
        fixed (byte* p = nulTerminated)
        {
            return SendIntPtr_IntPtr(cls, sel, (nint)p);
        }
    }

    private static string? ReadNSString(nint nsString)
    {
        if (nsString == 0)
        {
            return null;
        }

        var utf8Ptr = SendIntPtr(nsString, Sel("UTF8String"));
        return utf8Ptr == 0 ? null : Marshal.PtrToStringUTF8(utf8Ptr);
    }

    private static void ObjCRelease(ref nint obj)
    {
        if (obj == 0)
        {
            return;
        }

        var ptr = obj;
        obj = 0;
        if (IsApplePlatform())
        {
            SendVoid(ptr, Sel("release"));
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct MTLOrigin(nuint x, nuint y, nuint z)
    {
        public readonly nuint X = x;
        public readonly nuint Y = y;
        public readonly nuint Z = z;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct MTLSize(nuint width, nuint height, nuint depth)
    {
        public readonly nuint Width = width;
        public readonly nuint Height = height;
        public readonly nuint Depth = depth;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct MTLRegion(MTLOrigin origin, MTLSize size)
    {
        public readonly MTLOrigin Origin = origin;
        public readonly MTLSize Size = size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct MTLClearColor(double red, double green, double blue, double alpha)
    {
        public readonly double Red = red;
        public readonly double Green = green;
        public readonly double Blue = blue;
        public readonly double Alpha = alpha;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct MTLViewport(
        double originX,
        double originY,
        double width,
        double height,
        double znear,
        double zfar)
    {
        public readonly double OriginX = originX;
        public readonly double OriginY = originY;
        public readonly double Width = width;
        public readonly double Height = height;
        public readonly double ZNear = znear;
        public readonly double ZFar = zfar;
    }

    [LibraryImport(LibObjC)]
    private static partial nint objc_getClass(byte* name);

    [LibraryImport(LibObjC)]
    private static partial nint sel_registerName(byte* name);

    [LibraryImport(LibObjC)]
    private static partial nint objc_autoreleasePoolPush();

    [LibraryImport(LibObjC)]
    private static partial void objc_autoreleasePoolPop(nint pool);

    [LibraryImport(MetalFramework)]
    private static partial nint MTLCreateSystemDefaultDevice();

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial nint SendIntPtr(nint receiver, nint selector);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial nint SendIntPtr_IntPtr(nint receiver, nint selector, nint arg1);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial nint SendIntPtr_NUInt(nint receiver, nint selector, nuint arg1);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial nint SendIntPtr_NUInt_NUInt(nint receiver, nint selector, nuint arg1, nuint arg2);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial nint SendIntPtr_NUInt_NUInt_NUInt_Byte(
        nint receiver,
        nint selector,
        nuint arg1,
        nuint arg2,
        nuint arg3,
        byte arg4);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial nint SendIntPtr_IntPtr_OutIntPtr(
        nint receiver,
        nint selector,
        nint arg1,
        nint* arg2);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial nint SendIntPtr_IntPtr_IntPtr_OutIntPtr(
        nint receiver,
        nint selector,
        nint arg1,
        nint arg2,
        nint* arg3);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial nint SendIntPtrCreatePipelineWithReflection(
        nint receiver,
        nint selector,
        nint descriptor,
        nuint options,
        nint* reflection,
        nint* error);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial nuint SendNUInt(nint receiver, nint selector);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial byte SendBool(nint receiver, nint selector);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial byte SendBool_IntPtr(nint receiver, nint selector, nint arg1);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial void SendVoid(nint receiver, nint selector);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial void SendVoid_Byte(nint receiver, nint selector, byte arg1);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial void SendVoid_IntPtr(nint receiver, nint selector, nint arg1);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial void SendVoid_NUInt(nint receiver, nint selector, nuint arg1);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial void SendVoid_IntPtr_NUInt(nint receiver, nint selector, nint arg1, nuint arg2);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial void SendVoid_IntPtr_NUInt_NUInt(nint receiver, nint selector, nint arg1, nuint arg2, nuint arg3);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial void SendVoid_ClearColor(nint receiver, nint selector, MTLClearColor clearColor);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial void SendVoid_Viewport(nint receiver, nint selector, MTLViewport viewport);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial void SendVoidReplaceRegion(
        nint receiver,
        nint selector,
        MTLRegion region,
        nuint mipmapLevel,
        nint bytes,
        nuint bytesPerRow);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial void SendVoidDrawPrimitives(
        nint receiver,
        nint selector,
        nuint primitiveType,
        nuint vertexStart,
        nuint vertexCount,
        nuint instanceCount,
        nuint baseInstance);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial void SendVoidBlitTextureToBuffer(
        nint receiver,
        nint selector,
        nint sourceTexture,
        nuint sourceSlice,
        nuint sourceLevel,
        MTLOrigin sourceOrigin,
        MTLSize sourceSize,
        nint destinationBuffer,
        nuint destinationOffset,
        nuint destinationBytesPerRow,
        nuint destinationBytesPerImage);
}
