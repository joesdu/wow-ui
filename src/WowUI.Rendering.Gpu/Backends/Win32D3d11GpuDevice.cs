using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using WowUI.Rendering.Abstractions;

namespace WowUI.Rendering.Gpu;

/// <summary>
/// Zero-dependency Native AOT Direct3D 11 + DXGI 1.2/1.5 hardware <c>1x</c> GPU device backend for Windows.
/// Uses a process-shared <c>ID3D11Device</c> and precompiled <c>vs_5_0</c>/<c>ps_5_0</c> pipeline states,
/// a 2-buffer <c>DXGI_SWAP_EFFECT_FLIP_DISCARD</c> single-sample swapchain, zero depth/stencil buffers,
/// and zero MSAA offscreen targets to keep empty-window working set well below 35 MB.
/// </summary>
internal sealed unsafe partial class Win32D3d11GpuDevice : IGpuDeviceBackend
{
    // ---- Verified DXGI & Direct3D 11 constants (Windows SDK 10.0.28000.0) ----
    private const uint DXGI_FORMAT_UNKNOWN = 0u;
    private const uint DXGI_FORMAT_R8G8B8A8_UNORM = 28u;
    private const uint DXGI_FORMAT_R8_UNORM = 61u;

    private const uint DXGI_USAGE_RENDER_TARGET_OUTPUT = 0x00000020u;
    private const uint DXGI_SCALING_STRETCH = 0u;
    private const uint DXGI_SCALING_NONE = 1u;
    private const uint DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL = 3u;
    private const uint DXGI_SWAP_EFFECT_FLIP_DISCARD = 4u;
    private const uint DXGI_ALPHA_MODE_UNSPECIFIED = 0u;
    private const uint DXGI_ALPHA_MODE_PREMULTIPLIED = 1u;
    private const uint DXGI_ALPHA_MODE_IGNORE = 3u;
    private const uint DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING = 2048u;
    private const uint DXGI_FEATURE_PRESENT_ALLOW_TEARING = 0u;
    private const uint DXGI_PRESENT_ALLOW_TEARING = 0x00000200u;
    private const uint DXGI_MWA_NO_ALT_ENTER = 2u;

    private const int DXGI_STATUS_OCCLUDED = 0x087A0001;
    private const int DXGI_ERROR_DEVICE_REMOVED = unchecked((int)0x887A0005);
    private const int DXGI_ERROR_DEVICE_HUNG = unchecked((int)0x887A0006);
    private const int DXGI_ERROR_DEVICE_RESET = unchecked((int)0x887A0007);
    private const int DXGI_ERROR_DRIVER_INTERNAL_ERROR = unchecked((int)0x887A0020);

    private const int D3D_DRIVER_TYPE_HARDWARE = 1;
    private const int D3D_DRIVER_TYPE_WARP = 5;
    private const uint D3D_FEATURE_LEVEL_11_1 = 0xb100u;
    private const uint D3D_FEATURE_LEVEL_11_0 = 0xb000u;
    private const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20u;
    private const uint D3D11_SDK_VERSION = 7u;

    private const uint D3D11_USAGE_DEFAULT = 0u;
    private const uint D3D11_USAGE_DYNAMIC = 2u;
    private const uint D3D11_USAGE_STAGING = 3u;

    private const uint D3D11_BIND_CONSTANT_BUFFER = 0x4u;
    private const uint D3D11_BIND_SHADER_RESOURCE = 0x8u;
    private const uint D3D11_BIND_RENDER_TARGET = 0x20u;

    private const uint D3D11_CPU_ACCESS_WRITE = 0x10000u;
    private const uint D3D11_CPU_ACCESS_READ = 0x20000u;
    private const uint D3D11_RESOURCE_MISC_BUFFER_STRUCTURED = 0x40u;

    private const uint D3D11_MAP_READ = 1u;
    private const uint D3D11_MAP_WRITE_DISCARD = 4u;

    private const uint D3D11_SRV_DIMENSION_BUFFER = 1u;
    private const uint D3D11_SRV_DIMENSION_TEXTURE2D = 4u;
    private const uint D3D11_PRIMITIVE_TOPOLOGY_TRIANGLESTRIP = 5u;

    private const uint D3D11_BLEND_ONE = 2u;
    private const uint D3D11_BLEND_INV_SRC_ALPHA = 6u;
    private const uint D3D11_BLEND_OP_ADD = 1u;
    private const byte D3D11_COLOR_WRITE_ENABLE_ALL = 0x0F;

    private const uint D3D11_FILL_SOLID = 3u;
    private const uint D3D11_CULL_NONE = 1u;
    private const uint D3D11_DEPTH_WRITE_MASK_ZERO = 0u;
    private const uint D3D11_COMPARISON_NEVER = 1u;
    private const uint D3D11_COMPARISON_ALWAYS = 8u;
    private const uint D3D11_STENCIL_OP_KEEP = 1u;

    private const uint D3D11_FILTER_MIN_MAG_MIP_POINT = 0x00u;
    private const uint D3D11_FILTER_MIN_MAG_MIP_LINEAR = 0x15u;
    private const uint D3D11_TEXTURE_ADDRESS_CLAMP = 3u;

    private const uint D3DCOMPILE_OPTIMIZATION_LEVEL3 = 1u << 15;

    // D3D11 constant buffer ByteWidth MUST be a multiple of 16 bytes (80-byte GpuBatchUniforms padded to 96 bytes).
    private const uint ConstantBufferByteWidth = 96u;
    private const uint InstanceStructStride = 128u;
    private const int TrimInstanceCapacityThreshold = 512;

    // ---- Verified Windows SDK COM Interface IIDs ----
    private static readonly Guid IidIDXGIDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    private static readonly Guid IidIDXGIDevice3 = new("6007896c-3244-4afd-bf18-a6d3beda5023");
    private static readonly Guid IidIDXGIFactory2 = new("50c83a1c-e072-4c48-87b0-3630fa36a6d0");
    private static readonly Guid IidIDXGIFactory5 = new("7632e1f5-ee65-4dca-87fd-84cd75f8838d");
    private static readonly Guid IidID3D11Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    private static readonly Lock s_deviceLock = new();
    private static SharedD3d11Context? s_sharedContext;
    private static uint s_nextSharedGeneration = 1u;

    private readonly Dictionary<ulong, GpuTextureEntry> _textures = [];
    private readonly List<OffscreenTargetEntry> _offscreenLayers = [];
    private ulong _nextTextureHandle;

    private SharedD3d11Context? _shared;
    private uint _deviceGeneration = 1u;
    private int _simulateDeviceLostOnNextPresent;
    private Win32RenderSurface _win32Surface;
    private nint _swapChain;
    private nint _backbufferRtv;
    private uint _swapChainFlags;
    private int _swapChainWidth;
    private int _swapChainHeight;
    private bool _isCompositionSwapChain;

    private int _physicalWidth;
    private int _physicalHeight;
    private int _backingWidth;
    private int _backingHeight;
    private float _scaleFactor = 1f;
    private bool _preferUncappedPresent;
    private bool _isMinimized;
    private bool _isAttached;
    private bool _disposed;

    private nint _r8Texture;
    private nint _r8Srv;
    private int _r8Width;
    private int _r8Height;
    private uint _r8Version;

    private nint _rgbaTexture;
    private nint _rgbaSrv;
    private int _rgbaWidth;
    private int _rgbaHeight;
    private uint _rgbaVersion;

    private readonly record struct GpuTextureEntry(nint Texture, nint Srv, int Width, int Height);

    private struct OffscreenTargetEntry
    {
        public nint Texture;
        public nint Rtv;
        public nint Srv;
        public int Width;
        public int Height;
    }

    [StructLayout(LayoutKind.Sequential, Size = (int)ConstantBufferByteWidth)]
    private struct PaddedBatchUniforms
    {
        public GpuBatchUniforms Uniforms;
    }

    private sealed class SharedD3d11Context : IDisposable
    {
        public nint Device;
        public nint Context;
        public nint DxgiFactory2;
        public nint VertexShader;
        public nint PixelShader;
        public nint ConstantBuffer;
        public nint BlendState;
        public nint RasterizerState;
        public nint DepthStencilState;
        public nint LinearSampler;
        public nint PointSampler;
        public nint DefaultR8Texture;
        public nint DefaultR8Srv;
        public nint DefaultRgbaTexture;
        public nint DefaultRgbaSrv;

        public nint RootInstanceBuffer;
        public nint RootInstanceSrv;
        public int RootInstanceCapacity;

        public nint OffscreenInstanceBuffer;
        public nint OffscreenInstanceSrv;
        public int OffscreenInstanceCapacity;

        public bool IsWarp;
        public bool TearingSupported;
        public uint Generation;
        public int ActiveWindowRefs;
        public bool IsLost;

        public void AddWindowRefLocked() => ActiveWindowRefs++;

        public void ReleaseWindowRefLocked()
        {
            ActiveWindowRefs--;
            if (IsLost && ActiveWindowRefs <= 0)
            {
                Dispose();
            }
        }

        public void TrimInstanceBuffers()
        {
            if (RootInstanceCapacity > TrimInstanceCapacityThreshold)
            {
                ComRelease(ref RootInstanceSrv);
                ComRelease(ref RootInstanceBuffer);
                RootInstanceCapacity = 0;
            }

            if (OffscreenInstanceCapacity > TrimInstanceCapacityThreshold)
            {
                ComRelease(ref OffscreenInstanceSrv);
                ComRelease(ref OffscreenInstanceBuffer);
                OffscreenInstanceCapacity = 0;
            }
        }

        public void Dispose()
        {
            ComRelease(ref OffscreenInstanceSrv);
            ComRelease(ref OffscreenInstanceBuffer);
            OffscreenInstanceCapacity = 0;

            ComRelease(ref RootInstanceSrv);
            ComRelease(ref RootInstanceBuffer);
            RootInstanceCapacity = 0;

            ComRelease(ref DefaultRgbaSrv);
            ComRelease(ref DefaultRgbaTexture);
            ComRelease(ref DefaultR8Srv);
            ComRelease(ref DefaultR8Texture);

            ComRelease(ref PointSampler);
            ComRelease(ref LinearSampler);
            ComRelease(ref DepthStencilState);
            ComRelease(ref RasterizerState);
            ComRelease(ref BlendState);
            ComRelease(ref ConstantBuffer);
            ComRelease(ref PixelShader);
            ComRelease(ref VertexShader);
            ComRelease(ref DxgiFactory2);
            ComRelease(ref Context);
            ComRelease(ref Device);
        }
    }

    private Win32D3d11GpuDevice(SharedD3d11Context shared, bool preferUncappedPresent)
    {
        shared.AddWindowRefLocked();
        _shared = shared;
        _deviceGeneration = shared.Generation;
        _preferUncappedPresent = preferUncappedPresent;
    }

    public string ApiName => (_shared ?? s_sharedContext) is { IsWarp: true } ? "Direct3D 11 (WARP)" : "Direct3D 11";

    public string PlatformLabel => _isCompositionSwapChain ? "Win32-DirectComposition" : "Win32";

    public bool IsLiveHardware => !_disposed && _isAttached && OperatingSystem.IsWindows();

    public bool HasLiveDeviceContext => !_disposed && OperatingSystem.IsWindows();

    public uint DeviceGeneration => Volatile.Read(ref _deviceGeneration);

    public bool SupportsFrameCapture => !_disposed && _isAttached && !_isMinimized && OperatingSystem.IsWindows();

    internal void SimulateDeviceLostOnNextPresent() => Volatile.Write(ref _simulateDeviceLostOnNextPresent, 1);

    public void PrepareFrameContext()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        lock (s_deviceLock)
        {
            if (!_disposed && _isAttached)
            {
                _ = AcquireValidSharedContextLocked();
            }
        }
    }

    public static bool TryCreate(
        in NativeRenderSurface surface,
        bool preferUncappedPresent,
        [NotNullWhen(true)] out Win32D3d11GpuDevice? device)
    {
        device = null;
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        lock (s_deviceLock)
        {
            var shared = EnsureSharedContextLocked();
            if (shared is null)
            {
                return false;
            }

            var instance = new Win32D3d11GpuDevice(shared, preferUncappedPresent);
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
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        lock (s_deviceLock)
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

            var targetW = _backingWidth > 0 ? _backingWidth : _physicalWidth;
            var targetH = _backingHeight > 0 ? _backingHeight : _physicalHeight;

            if (_physicalWidth <= 0 || _physicalHeight <= 0 || targetW <= 0 || targetH <= 0)
            {
                _isMinimized = true;
                ReleaseBackbufferAndTransientOnMinimizeLocked();
                return;
            }

            _isMinimized = false;
            if (_isAttached && AcquireValidSharedContextLocked() is not null)
            {
                _ = EnsureSwapChainSizedLocked(targetW, targetH);
            }
        }
    }

    public void SetPreferUncappedPresent(bool preferUncapped)
    {
        lock (s_deviceLock)
        {
            _preferUncappedPresent = preferUncapped;
        }
    }

    public void DetachSurface()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        lock (s_deviceLock)
        {
            ReleaseSwapChainLocked();
            ReleaseOffscreenLayersLocked();
            _win32Surface = default;
            _isAttached = false;
        }
    }

    public void AttachOrReattachSurface(in NativeRenderSurface surface)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        lock (s_deviceLock)
        {
            if (_disposed)
            {
                return;
            }

            _ = AcquireValidSharedContextLocked();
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
        if (!OperatingSystem.IsWindows() || width <= 0 || height <= 0 || fullPixels.Length < width * height)
        {
            return;
        }

        lock (s_deviceLock)
        {
            if (_disposed)
            {
                return;
            }

            var shared = AcquireValidSharedContextLocked();
            if (shared is null)
            {
                return;
            }

            if (_r8Texture != 0 && _r8Width == width && _r8Height == height && _r8Version == version && dirtyW <= 0)
            {
                return;
            }

            if (_r8Texture == 0 || _r8Width != width || _r8Height != height)
            {
                ComRelease(ref _r8Srv);
                ComRelease(ref _r8Texture);

                fixed (byte* pData = fullPixels)
                {
                    if (!TryCreateTexture2DWithSrvLocked(
                        shared.Device,
                        width,
                        height,
                        DXGI_FORMAT_R8_UNORM,
                        pData,
                        (uint)width,
                        out _r8Texture,
                        out _r8Srv))
                    {
                        return;
                    }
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
                    var box = new D3D11_BOX
                    {
                        Left = (uint)x0,
                        Top = (uint)y0,
                        Front = 0u,
                        Right = (uint)x1,
                        Bottom = (uint)y1,
                        Back = 1u
                    };
                    fixed (byte* pData = fullPixels)
                    {
                        var srcOffset = (y0 * width) + x0;
                        ContextUpdateSubresource(shared.Context, _r8Texture, 0u, &box, pData + srcOffset, (uint)width, 0u);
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
        if (!OperatingSystem.IsWindows() || width <= 0 || height <= 0 || fullPixels.Length < width * height * 4)
        {
            return;
        }

        lock (s_deviceLock)
        {
            if (_disposed)
            {
                return;
            }

            var shared = AcquireValidSharedContextLocked();
            if (shared is null)
            {
                return;
            }

            if (_rgbaTexture != 0 && _rgbaWidth == width && _rgbaHeight == height && _rgbaVersion == version && dirtyW <= 0)
            {
                return;
            }

            var rowPitch = (uint)(width * 4);
            if (_rgbaTexture == 0 || _rgbaWidth != width || _rgbaHeight != height)
            {
                ComRelease(ref _rgbaSrv);
                ComRelease(ref _rgbaTexture);

                fixed (byte* pData = fullPixels)
                {
                    if (!TryCreateTexture2DWithSrvLocked(
                        shared.Device,
                        width,
                        height,
                        DXGI_FORMAT_R8G8B8A8_UNORM,
                        pData,
                        rowPitch,
                        out _rgbaTexture,
                        out _rgbaSrv))
                    {
                        return;
                    }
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
                    var box = new D3D11_BOX
                    {
                        Left = (uint)x0,
                        Top = (uint)y0,
                        Front = 0u,
                        Right = (uint)x1,
                        Bottom = (uint)y1,
                        Back = 1u
                    };
                    fixed (byte* pData = fullPixels)
                    {
                        var srcOffset = ((y0 * width) + x0) * 4;
                        ContextUpdateSubresource(shared.Context, _rgbaTexture, 0u, &box, pData + srcOffset, rowPitch, 0u);
                    }
                }
            }

            _rgbaVersion = version;
        }
    }

    public ulong UploadTexture(ulong existingHandle, int width, int height, ReadOnlySpan<byte> premultipliedRgba8888)
    {
        if (!OperatingSystem.IsWindows()
            || width <= 0
            || height <= 0
            || premultipliedRgba8888.Length < width * height * 4)
        {
            return 0UL;
        }

        lock (s_deviceLock)
        {
            if (_disposed)
            {
                return 0UL;
            }

            var shared = AcquireValidSharedContextLocked();
            if (shared is null)
            {
                return 0UL;
            }

            var rowPitch = (uint)(width * 4);
            if (existingHandle != 0UL && _textures.TryGetValue(existingHandle, out var existing))
            {
                if (existing.Width == width && existing.Height == height && existing.Texture != 0)
                {
                    fixed (byte* pPixels = premultipliedRgba8888)
                    {
                        ContextUpdateSubresource(shared.Context, existing.Texture, 0u, null, pPixels, rowPitch, 0u);
                    }
                    return existingHandle;
                }

                var oldTex = existing.Texture;
                var oldSrv = existing.Srv;
                ComRelease(ref oldSrv);
                ComRelease(ref oldTex);
                _ = _textures.Remove(existingHandle);
            }

            nint newTex;
            nint newSrv;
            fixed (byte* pPixels = premultipliedRgba8888)
            {
                if (!TryCreateTexture2DWithSrvLocked(
                    shared.Device,
                    width,
                    height,
                    DXGI_FORMAT_R8G8B8A8_UNORM,
                    pPixels,
                    rowPitch,
                    out newTex,
                    out newSrv))
                {
                    return 0UL;
                }
            }

            var handle = existingHandle != 0UL ? existingHandle : ++_nextTextureHandle;
            if (handle > _nextTextureHandle)
            {
                _nextTextureHandle = handle;
            }
            _textures[handle] = new GpuTextureEntry(newTex, newSrv, width, height);
            return handle;
        }
    }

    public void ReleaseTexture(ulong textureHandle)
    {
        if (!OperatingSystem.IsWindows() || textureHandle == 0UL)
        {
            return;
        }

        lock (s_deviceLock)
        {
            if (_textures.Remove(textureHandle, out var entry))
            {
                var srv = entry.Srv;
                var tex = entry.Texture;
                ComRelease(ref srv);
                ComRelease(ref tex);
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
        if (!OperatingSystem.IsWindows())
        {
            if (captureFrame)
            {
                capturedFrame = FrameCaptureResult.Failure("Direct3D 11 is only available on Windows.");
            }
            return false;
        }

        lock (s_deviceLock)
        {
            if (_disposed || !_isAttached || _isMinimized)
            {
                if (captureFrame)
                {
                    capturedFrame = FrameCaptureResult.Failure("Direct3D 11 surface is detached, disposed, or minimized.");
                }
                return false;
            }

            var viewW = viewportPhysicalWidth > 0 ? viewportPhysicalWidth : _physicalWidth;
            var viewH = viewportPhysicalHeight > 0 ? viewportPhysicalHeight : _physicalHeight;
            if (viewW <= 0 || viewH <= 0)
            {
                if (captureFrame)
                {
                    capturedFrame = FrameCaptureResult.Failure("Viewport physical dimensions are zero.");
                }
                return false;
            }

            var shared = AcquireValidSharedContextLocked();
            if (shared is null)
            {
                if (captureFrame)
                {
                    capturedFrame = FrameCaptureResult.Failure("Direct3D 11 shared device initialization failed.");
                }
                return false;
            }

            var swapW = _backingWidth > 0 ? Math.Max(_backingWidth, viewW) : viewW;
            var swapH = _backingHeight > 0 ? Math.Max(_backingHeight, viewH) : viewH;
            if (!EnsureSwapChainSizedLocked(swapW, swapH) || _swapChain == 0 || _backbufferRtv == 0)
            {
                if (captureFrame)
                {
                    capturedFrame = FrameCaptureResult.Failure("Direct3D 11 swapchain is unavailable.");
                }
                return false;
            }

            var ctx = shared.Context;

            // Bind common 1x SDF pipeline state
            ContextIASetInputLayout(ctx, 0);
            ContextIASetPrimitiveTopology(ctx, D3D11_PRIMITIVE_TOPOLOGY_TRIANGLESTRIP);
            ContextVSSetShader(ctx, shared.VertexShader);
            ContextPSSetShader(ctx, shared.PixelShader);

            var cb0 = shared.ConstantBuffer;
            ContextVSSetConstantBuffers(ctx, 0u, 1u, &cb0);
            ContextPSSetConstantBuffers(ctx, 0u, 1u, &cb0);

            var samplers = stackalloc nint[2];
            samplers[0] = shared.LinearSampler;
            samplers[1] = shared.PointSampler;
            ContextPSSetSamplers(ctx, 0u, 2u, samplers);

            ContextOMSetBlendState(ctx, shared.BlendState, 0xFFFF_FFFFu);
            ContextOMSetDepthStencilState(ctx, shared.DepthStencilState, 0u);
            ContextRSSetState(ctx, shared.RasterizerState);

            var r8Srv = _r8Srv != 0 ? _r8Srv : shared.DefaultR8Srv;
            var rgbaSrv = _rgbaSrv != 0 ? _rgbaSrv : shared.DefaultRgbaSrv;
            var clearZero = stackalloc float[4] { 0f, 0f, 0f, 0f };
            var clearBack = stackalloc float[4];
            var nullSrvs = stackalloc nint[4] { 0, 0, 0, 0 };

            // 1. Execute transient 1x RGBA8 offscreen SaveLayer passes
            if (!offscreenPasses.IsEmpty && !offscreenInstances.IsEmpty)
            {
                if (EnsureStructuredInstanceBufferLocked(
                    shared.Device,
                    ctx,
                    offscreenInstances,
                    ref shared.OffscreenInstanceBuffer,
                    ref shared.OffscreenInstanceSrv,
                    ref shared.OffscreenInstanceCapacity))
                {
                    var offSrv = shared.OffscreenInstanceSrv;
                    ContextVSSetShaderResources(ctx, 0u, 1u, &offSrv);
                    ContextPSSetShaderResources(ctx, 0u, 1u, &offSrv);

                    for (var p = 0; p < offscreenPasses.Length; p++)
                    {
                        var pass = offscreenPasses[p];
                        if (pass.LayerIndex < 0 || pass.PhysicalWidth <= 0 || pass.PhysicalHeight <= 0)
                        {
                            continue;
                        }

                        if (!EnsureOffscreenLayerTargetLocked(shared.Device, pass.LayerIndex, pass.PhysicalWidth, pass.PhysicalHeight, out var target))
                        {
                            continue;
                        }

                        // Unbind t3 before binding target RTV to prevent D3D11 SRV/RTV hazard conflicts
                        ContextPSSetShaderResources(ctx, 3u, 1u, &nullSrvs[0]);
                        var rtv = target.Rtv;
                        ContextOMSetRenderTargets(ctx, 1u, &rtv, 0);
                        ContextClearRenderTargetView(ctx, rtv, clearZero);

                        var passViewport = new D3D11_VIEWPORT
                        {
                            TopLeftX = 0f,
                            TopLeftY = 0f,
                            Width = pass.PhysicalWidth,
                            Height = pass.PhysicalHeight,
                            MinDepth = 0f,
                            MaxDepth = 1f
                        };
                        ContextRSSetViewports(ctx, 1u, &passViewport);

                        if (pass.BatchCount > 0
                            && pass.BatchStart >= 0
                            && pass.BatchStart + pass.BatchCount <= allBatches.Length)
                        {
                            ExecuteBatchesLocked(
                                ctx,
                                cb0,
                                r8Srv,
                                rgbaSrv,
                                allBatches.Slice(pass.BatchStart, pass.BatchCount));
                        }
                    }
                }
            }

            // 2. Bind swapchain backbuffer RTV and clear with premultiplied clearColorRgba (0xAARRGGBB)
            ContextPSSetShaderResources(ctx, 3u, 1u, &nullSrvs[0]);
            var backRtv = _backbufferRtv;
            ContextOMSetRenderTargets(ctx, 1u, &backRtv, 0);

            var ca = ((clearColorRgba >> 24) & 0xFFu) / 255f;
            clearBack[0] = (((clearColorRgba >> 16) & 0xFFu) / 255f) * ca;
            clearBack[1] = (((clearColorRgba >> 8) & 0xFFu) / 255f) * ca;
            clearBack[2] = ((clearColorRgba & 0xFFu) / 255f) * ca;
            clearBack[3] = ca;
            ContextClearRenderTargetView(ctx, backRtv, clearBack);

            var rootViewport = new D3D11_VIEWPORT
            {
                TopLeftX = 0f,
                TopLeftY = 0f,
                Width = viewW,
                Height = viewH,
                MinDepth = 0f,
                MaxDepth = 1f
            };
            ContextRSSetViewports(ctx, 1u, &rootViewport);

            if (rootBatchCount > 0
                && !rootInstances.IsEmpty
                && rootBatchStart >= 0
                && rootBatchStart + rootBatchCount <= allBatches.Length
                && EnsureStructuredInstanceBufferLocked(
                    shared.Device,
                    ctx,
                    rootInstances,
                    ref shared.RootInstanceBuffer,
                    ref shared.RootInstanceSrv,
                    ref shared.RootInstanceCapacity))
            {
                var rootSrv = shared.RootInstanceSrv;
                ContextVSSetShaderResources(ctx, 0u, 1u, &rootSrv);
                ContextPSSetShaderResources(ctx, 0u, 1u, &rootSrv);

                ExecuteBatchesLocked(
                    ctx,
                    cb0,
                    r8Srv,
                    rgbaSrv,
                    allBatches.Slice(rootBatchStart, rootBatchCount));
            }

            // Unbind transient SRVs and RTV cleanly after pass
            ContextVSSetShaderResources(ctx, 0u, 1u, &nullSrvs[0]);
            ContextPSSetShaderResources(ctx, 0u, 4u, nullSrvs);
            ContextOMSetRenderTargets(ctx, 0u, null, 0);

            // 3. Optional one-shot GPU framebuffer readback BEFORE Present (FLIP_DISCARD rotates/discards buffer 0 on Present)
            if (captureFrame)
            {
                capturedFrame = CaptureBackbufferRegionLocked(
                    shared.Device,
                    ctx,
                    Math.Clamp(viewW, 1, _swapChainWidth),
                    Math.Clamp(viewH, 1, _swapChainHeight));
            }

            // 4. Present 1x flip swapchain
            uint syncInterval;
            uint presentFlags;
            if (_preferUncappedPresent)
            {
                syncInterval = 0u;
                presentFlags = !_isCompositionSwapChain && (_swapChainFlags & DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING) != 0u
                    ? DXGI_PRESENT_ALLOW_TEARING
                    : 0u;
            }
            else
            {
                syncInterval = 1u;
                presentFlags = 0u;
            }

            var simulatedLoss = Interlocked.Exchange(ref _simulateDeviceLostOnNextPresent, 0) != 0;
            var presentHr = simulatedLoss
                ? DXGI_ERROR_DEVICE_REMOVED
                : SwapChainPresent(_swapChain, syncInterval, presentFlags);
            if (IsDeviceLostHResult(presentHr))
            {
                HandleDeviceLostLocked();
                return false;
            }

            return presentHr is >= 0 or DXGI_STATUS_OCCLUDED;
        }
    }

    public void TrimMemory()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        lock (s_deviceLock)
        {
            if (_disposed)
            {
                return;
            }

            ReleaseOffscreenLayersLocked();
            _textures.TrimExcess();

            if (_isMinimized)
            {
                ReleaseBackbufferAndTransientOnMinimizeLocked();
            }

            var shared = _shared;
            if (shared is null || shared.Device == 0)
            {
                return;
            }

            shared.TrimInstanceBuffers();
            if (shared.Context != 0)
            {
                ContextClearState(shared.Context);
                ContextFlush(shared.Context);
            }

            // Query IDXGIDevice3 ({6007896c-3244-4afd-bf18-a6d3beda5023}) and invoke slot 17: IDXGIDevice3::Trim()
            var iidDxgi3 = IidIDXGIDevice3;
            nint dxgiDevice3 = 0;
            if (ComQueryInterface(shared.Device, &iidDxgi3, &dxgiDevice3) >= 0 && dxgiDevice3 != 0)
            {
                try
                {
                    DxgiDevice3Trim(dxgiDevice3);
                }
                finally
                {
                    ComRelease(ref dxgiDevice3);
                }
            }
        }
    }

    public void Dispose()
    {
        if (!OperatingSystem.IsWindows())
        {
            _disposed = true;
            return;
        }

        lock (s_deviceLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _isAttached = false;

            ReleasePerWindowDeviceResourcesLocked();
            if (_shared is { } shared)
            {
                shared.ReleaseWindowRefLocked();
                _shared = null;
            }
        }
    }

    private void ExecuteBatchesLocked(
        nint ctx,
        nint cb0,
        nint r8Srv,
        nint rgbaSrv,
        ReadOnlySpan<GpuDrawBatch> batches)
    {
        var srvs = stackalloc nint[3];
        nint lastT1 = -1;
        nint lastT2 = -1;
        nint lastT3 = -1;

        for (var i = 0; i < batches.Length; i++)
        {
            ref readonly var batch = ref batches[i];
            if (batch.InstanceCount <= 0 || batch.InstanceStart < 0)
            {
                continue;
            }

            // Update 96-byte padded constant buffer cb0 via D3D11_MAP_WRITE_DISCARD driver ring buffer
            D3D11_MAPPED_SUBRESOURCE mapped = default;
            if (ContextMap(ctx, cb0, 0u, D3D11_MAP_WRITE_DISCARD, 0u, &mapped) >= 0 && mapped.pData != 0)
            {
                var dst = (PaddedBatchUniforms*)mapped.pData;
                var uniforms = batch.Uniforms;
                uniforms.Options.Z = batch.InstanceStart;
                dst->Uniforms = uniforms;
                ContextUnmap(ctx, cb0, 0u);
            }

            nint activeSrv = rgbaSrv;
            if (batch.TextureKind == GpuBatchTextureKind.ExternalImage)
            {
                if (batch.TextureHandle == 0UL
                    || !_textures.TryGetValue(batch.TextureHandle, out var texEntry)
                    || texEntry.Srv == 0)
                {
                    continue;
                }
                activeSrv = texEntry.Srv;
            }
            else if (batch.TextureKind == GpuBatchTextureKind.OffscreenLayer)
            {
                if ((uint)batch.OffscreenLayerIndex >= (uint)_offscreenLayers.Count)
                {
                    continue;
                }
                var layerSrv = _offscreenLayers[batch.OffscreenLayerIndex].Srv;
                if (layerSrv == 0)
                {
                    continue;
                }
                activeSrv = layerSrv;
            }

            if (r8Srv != lastT1 || rgbaSrv != lastT2 || activeSrv != lastT3)
            {
                srvs[0] = r8Srv;
                srvs[1] = rgbaSrv;
                srvs[2] = activeSrv;
                ContextPSSetShaderResources(ctx, 1u, 3u, srvs);
                lastT1 = r8Srv;
                lastT2 = rgbaSrv;
                lastT3 = activeSrv;
            }

            ContextDrawInstanced(ctx, 4u, (uint)batch.InstanceCount, 0u, (uint)batch.InstanceStart);
        }
    }

    private FrameCaptureResult CaptureBackbufferRegionLocked(nint device, nint ctx, int capW, int capH)
    {
        if (_swapChain == 0 || capW <= 0 || capH <= 0)
        {
            return FrameCaptureResult.Failure("Swapchain backbuffer is not available for capture.");
        }

        nint backBufferTex = 0;
        nint stagingTex = 0;
        try
        {
            var iidTex2D = IidID3D11Texture2D;
            var hr = SwapChainGetBuffer(_swapChain, 0u, &iidTex2D, &backBufferTex);
            if (hr < 0 || backBufferTex == 0)
            {
                return FrameCaptureResult.Failure($"IDXGISwapChain::GetBuffer(0) failed with HRESULT 0x{hr:X8}.");
            }

            var desc = new D3D11_TEXTURE2D_DESC
            {
                Width = (uint)capW,
                Height = (uint)capH,
                MipLevels = 1u,
                ArraySize = 1u,
                Format = DXGI_FORMAT_R8G8B8A8_UNORM,
                SampleDesc = new DXGI_SAMPLE_DESC { Count = 1u, Quality = 0u },
                Usage = D3D11_USAGE_STAGING,
                BindFlags = 0u,
                CPUAccessFlags = D3D11_CPU_ACCESS_READ,
                MiscFlags = 0u
            };

            hr = DeviceCreateTexture2D(device, &desc, null, &stagingTex);
            if (hr < 0 || stagingTex == 0)
            {
                return FrameCaptureResult.Failure($"CreateTexture2D(STAGING) failed with HRESULT 0x{hr:X8}.");
            }

            var srcBox = new D3D11_BOX
            {
                Left = 0u,
                Top = 0u,
                Front = 0u,
                Right = (uint)capW,
                Bottom = (uint)capH,
                Back = 1u
            };
            ContextCopySubresourceRegion(ctx, stagingTex, 0u, 0u, 0u, 0u, backBufferTex, 0u, &srcBox);

            D3D11_MAPPED_SUBRESOURCE mapped = default;
            hr = ContextMap(ctx, stagingTex, 0u, D3D11_MAP_READ, 0u, &mapped);
            if (hr < 0 || mapped.pData == 0)
            {
                return FrameCaptureResult.Failure($"ID3D11DeviceContext::Map(READ) failed with HRESULT 0x{hr:X8}.");
            }

            try
            {
                var rowBytes = checked(capW * 4);
                var pixels = new byte[checked(rowBytes * capH)];
                var srcBase = (byte*)mapped.pData;
                var srcPitch = (int)mapped.RowPitch;
                fixed (byte* dstBase = pixels)
                {
                    for (var y = 0; y < capH; y++)
                    {
                        Buffer.MemoryCopy(
                            srcBase + ((long)y * srcPitch),
                            dstBase + ((long)y * rowBytes),
                            rowBytes,
                            rowBytes);
                    }
                }

                return FrameCaptureResult.Success(new CapturedFrame(capW, capH, CapturedPixelFormat.Rgba8888, pixels));
            }
            finally
            {
                ContextUnmap(ctx, stagingTex, 0u);
            }
        }
        finally
        {
            ComRelease(ref stagingTex);
            ComRelease(ref backBufferTex);
        }
    }

    private void AttachOrReattachSurfaceLocked(in NativeRenderSurface surface)
    {
        ReleaseSwapChainLocked();

        _win32Surface = surface.Win32;
        _physicalWidth = Math.Max(0, surface.PhysicalWidth);
        _physicalHeight = Math.Max(0, surface.PhysicalHeight);
        _backingWidth = Math.Max(0, surface.BackingPhysicalWidth);
        _backingHeight = Math.Max(0, surface.BackingPhysicalHeight);
        _scaleFactor = surface.ScaleFactor > 0f ? surface.ScaleFactor : 1f;
        _ = _scaleFactor;

        var hasTarget = (_win32Surface.IsDirectCompositionActive && _win32Surface.BindDirectCompositionSwapChain is not null)
            || _win32Surface.PresentationHwnd != 0
            || _win32Surface.Hwnd != 0;
        if (!hasTarget)
        {
            _isAttached = false;
            return;
        }

        _isAttached = true;
        var targetW = _backingWidth > 0 ? _backingWidth : _physicalWidth;
        var targetH = _backingHeight > 0 ? _backingHeight : _physicalHeight;
        if (_physicalWidth <= 0 || _physicalHeight <= 0 || targetW <= 0 || targetH <= 0)
        {
            _isMinimized = true;
            return;
        }

        _isMinimized = false;
        _ = EnsureSwapChainSizedLocked(targetW, targetH);
    }

    private bool EnsureSwapChainSizedLocked(int targetWidth, int targetHeight)
    {
        var shared = _shared;
        if (shared is null || shared.Device == 0 || shared.DxgiFactory2 == 0)
        {
            return false;
        }

        var w = Math.Max(1, targetWidth);
        var h = Math.Max(1, targetHeight);

        if (_swapChain != 0)
        {
            if (_swapChainWidth == w && _swapChainHeight == h && _backbufferRtv != 0)
            {
                return true;
            }

            if (shared.Context != 0)
            {
                ContextOMSetRenderTargets(shared.Context, 0u, null, 0);
            }
            ComRelease(ref _backbufferRtv);

            var resizeHr = SwapChainResizeBuffers(_swapChain, 2u, (uint)w, (uint)h, DXGI_FORMAT_R8G8B8A8_UNORM, _swapChainFlags);
            if (IsDeviceLostHResult(resizeHr))
            {
                HandleDeviceLostLocked();
                return false;
            }

            if (resizeHr >= 0 && TryCreateSwapChainBackbufferRtvLocked(shared.Device, _swapChain, out _backbufferRtv))
            {
                _swapChainWidth = w;
                _swapChainHeight = h;
                return true;
            }

            ReleaseSwapChainLocked();
        }

        return TryCreateSwapChainLocked(shared, w, h);
    }

    private bool TryCreateSwapChainLocked(SharedD3d11Context shared, int width, int height)
    {
        ReleaseSwapChainLocked();

        // 1. DirectComposition visual swapchain when explicit visual binder callback is supplied
        if (_win32Surface.IsDirectCompositionActive && _win32Surface.BindDirectCompositionSwapChain is not null)
        {
            var compDesc = new DXGI_SWAP_CHAIN_DESC1
            {
                Width = (uint)width,
                Height = (uint)height,
                Format = DXGI_FORMAT_R8G8B8A8_UNORM,
                Stereo = 0,
                SampleDesc = new DXGI_SAMPLE_DESC { Count = 1u, Quality = 0u },
                BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT,
                BufferCount = 2u,
                Scaling = DXGI_SCALING_STRETCH,
                SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD,
                AlphaMode = DXGI_ALPHA_MODE_PREMULTIPLIED,
                Flags = 0u
            };

            nint compSwap = 0;
            var hr = Factory2CreateSwapChainForComposition(shared.DxgiFactory2, shared.Device, &compDesc, 0, &compSwap);
            if (hr < 0 || compSwap == 0)
            {
                compDesc.SwapEffect = DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL;
                hr = Factory2CreateSwapChainForComposition(shared.DxgiFactory2, shared.Device, &compDesc, 0, &compSwap);
            }

            if (hr >= 0 && compSwap != 0)
            {
                if (_win32Surface.BindDirectCompositionSwapChain(compSwap)
                    && TryCreateSwapChainBackbufferRtvLocked(shared.Device, compSwap, out var compRtv))
                {
                    _swapChain = compSwap;
                    _backbufferRtv = compRtv;
                    _swapChainFlags = 0u;
                    _swapChainWidth = width;
                    _swapChainHeight = height;
                    _isCompositionSwapChain = true;
                    return true;
                }

                ComRelease(ref compSwap);
            }
        }

        // 2. HWND 1x flip swapchain on PresentationHwnd (child DirectComposition bucket HWND or top-level HWND)
        var targetHwnd = _win32Surface.PresentationHwnd != 0 ? _win32Surface.PresentationHwnd : _win32Surface.Hwnd;
        if (targetHwnd == 0)
        {
            return false;
        }

        _ = FactoryMakeWindowAssociation(shared.DxgiFactory2, targetHwnd, DXGI_MWA_NO_ALT_ENTER);

        var flags = shared.TearingSupported ? DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING : 0u;
        var hwndDesc = new DXGI_SWAP_CHAIN_DESC1
        {
            Width = (uint)width,
            Height = (uint)height,
            Format = DXGI_FORMAT_R8G8B8A8_UNORM,
            Stereo = 0,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1u, Quality = 0u },
            BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT,
            BufferCount = 2u,
            Scaling = DXGI_SCALING_NONE,
            SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD,
            AlphaMode = DXGI_ALPHA_MODE_IGNORE,
            Flags = flags
        };

        nint hwndSwap = 0;
        var hwndHr = Factory2CreateSwapChainForHwnd(shared.DxgiFactory2, shared.Device, targetHwnd, &hwndDesc, null, 0, &hwndSwap);
        if (hwndHr < 0 || hwndSwap == 0)
        {
            // Fall back to DXGI_SCALING_STRETCH if DXGI_SCALING_NONE is rejected
            hwndDesc.Scaling = DXGI_SCALING_STRETCH;
            hwndHr = Factory2CreateSwapChainForHwnd(shared.DxgiFactory2, shared.Device, targetHwnd, &hwndDesc, null, 0, &hwndSwap);
        }

        if (hwndHr < 0 || hwndSwap == 0)
        {
            // Fall back to FLIP_SEQUENTIAL without tearing flag on older Windows drivers
            flags = 0u;
            hwndDesc.Flags = 0u;
            hwndDesc.SwapEffect = DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL;
            hwndDesc.AlphaMode = DXGI_ALPHA_MODE_UNSPECIFIED;
            hwndHr = Factory2CreateSwapChainForHwnd(shared.DxgiFactory2, shared.Device, targetHwnd, &hwndDesc, null, 0, &hwndSwap);
        }

        if (hwndHr < 0 || hwndSwap == 0)
        {
            return false;
        }

        if (!TryCreateSwapChainBackbufferRtvLocked(shared.Device, hwndSwap, out var rtv))
        {
            ComRelease(ref hwndSwap);
            return false;
        }

        _swapChain = hwndSwap;
        _backbufferRtv = rtv;
        _swapChainFlags = flags;
        _swapChainWidth = width;
        _swapChainHeight = height;
        _isCompositionSwapChain = false;
        return true;
    }

    private static bool TryCreateSwapChainBackbufferRtvLocked(nint device, nint swapChain, out nint rtv)
    {
        rtv = 0;
        nint backBuffer = 0;
        var iidTex2D = IidID3D11Texture2D;
        var hr = SwapChainGetBuffer(swapChain, 0u, &iidTex2D, &backBuffer);
        if (hr < 0 || backBuffer == 0)
        {
            return false;
        }

        try
        {
            nint createdRtv = 0;
            hr = DeviceCreateRenderTargetView(device, backBuffer, null, &createdRtv);
            if (hr < 0 || createdRtv == 0)
            {
                return false;
            }

            rtv = createdRtv;
            return true;
        }
        finally
        {
            ComRelease(ref backBuffer);
        }
    }

    private static bool TryCreateTexture2DWithSrvLocked(
        nint device,
        int width,
        int height,
        uint format,
        void* initialPixels,
        uint rowPitch,
        out nint texture,
        out nint srv)
    {
        texture = 0;
        srv = 0;

        var desc = new D3D11_TEXTURE2D_DESC
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1u,
            ArraySize = 1u,
            Format = format,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1u, Quality = 0u },
            Usage = D3D11_USAGE_DEFAULT,
            BindFlags = D3D11_BIND_SHADER_RESOURCE,
            CPUAccessFlags = 0u,
            MiscFlags = 0u
        };

        var init = new D3D11_SUBRESOURCE_DATA
        {
            pSysMem = (nint)initialPixels,
            SysMemPitch = rowPitch,
            SysMemSlicePitch = 0u
        };

        nint tex = 0;
        var hr = DeviceCreateTexture2D(device, &desc, initialPixels != null ? &init : null, &tex);
        if (hr < 0 || tex == 0)
        {
            return false;
        }

        var srvDesc = new D3D11_SHADER_RESOURCE_VIEW_DESC
        {
            Format = format,
            ViewDimension = D3D11_SRV_DIMENSION_TEXTURE2D,
            Param0 = 0u,
            Param1 = 1u
        };

        nint createdSrv = 0;
        hr = DeviceCreateShaderResourceView(device, tex, &srvDesc, &createdSrv);
        if (hr < 0 || createdSrv == 0)
        {
            ComRelease(ref tex);
            return false;
        }

        texture = tex;
        srv = createdSrv;
        return true;
    }

    private static bool EnsureStructuredInstanceBufferLocked(
        nint device,
        nint ctx,
        ReadOnlySpan<GpuPrimitiveInstance> instances,
        ref nint buffer,
        ref nint srv,
        ref int capacity)
    {
        var count = instances.Length;
        if (count <= 0)
        {
            return false;
        }

        if (buffer == 0 || srv == 0 || capacity < count)
        {
            ComRelease(ref srv);
            ComRelease(ref buffer);
            capacity = 0;

            var nextCap = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(64, count));
            var bufDesc = new D3D11_BUFFER_DESC
            {
                ByteWidth = checked((uint)nextCap * InstanceStructStride),
                Usage = D3D11_USAGE_DYNAMIC,
                BindFlags = D3D11_BIND_SHADER_RESOURCE,
                CPUAccessFlags = D3D11_CPU_ACCESS_WRITE,
                MiscFlags = D3D11_RESOURCE_MISC_BUFFER_STRUCTURED,
                StructureByteStride = InstanceStructStride
            };

            nint newBuf = 0;
            if (DeviceCreateBuffer(device, &bufDesc, null, &newBuf) < 0 || newBuf == 0)
            {
                return false;
            }

            var srvDesc = new D3D11_SHADER_RESOURCE_VIEW_DESC
            {
                Format = DXGI_FORMAT_UNKNOWN,
                ViewDimension = D3D11_SRV_DIMENSION_BUFFER,
                Param0 = 0u,
                Param1 = (uint)nextCap
            };

            nint newSrv = 0;
            if (DeviceCreateShaderResourceView(device, newBuf, &srvDesc, &newSrv) < 0 || newSrv == 0)
            {
                ComRelease(ref newBuf);
                return false;
            }

            buffer = newBuf;
            srv = newSrv;
            capacity = nextCap;
        }

        D3D11_MAPPED_SUBRESOURCE mapped = default;
        if (ContextMap(ctx, buffer, 0u, D3D11_MAP_WRITE_DISCARD, 0u, &mapped) < 0 || mapped.pData == 0)
        {
            return false;
        }

        instances.CopyTo(new Span<GpuPrimitiveInstance>((void*)mapped.pData, count));
        ContextUnmap(ctx, buffer, 0u);
        return true;
    }

    private bool EnsureOffscreenLayerTargetLocked(nint device, int layerIndex, int width, int height, out OffscreenTargetEntry target)
    {
        while (_offscreenLayers.Count <= layerIndex)
        {
            _offscreenLayers.Add(default);
        }

        var current = _offscreenLayers[layerIndex];
        if (current.Texture != 0 && current.Rtv != 0 && current.Srv != 0 && current.Width == width && current.Height == height)
        {
            target = current;
            return true;
        }

        ComRelease(ref current.Srv);
        ComRelease(ref current.Rtv);
        ComRelease(ref current.Texture);

        var desc = new D3D11_TEXTURE2D_DESC
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1u,
            ArraySize = 1u,
            Format = DXGI_FORMAT_R8G8B8A8_UNORM,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1u, Quality = 0u },
            Usage = D3D11_USAGE_DEFAULT,
            BindFlags = D3D11_BIND_RENDER_TARGET | D3D11_BIND_SHADER_RESOURCE,
            CPUAccessFlags = 0u,
            MiscFlags = 0u
        };

        nint tex = 0;
        if (DeviceCreateTexture2D(device, &desc, null, &tex) < 0 || tex == 0)
        {
            _offscreenLayers[layerIndex] = default;
            target = default;
            return false;
        }

        nint rtv = 0;
        if (DeviceCreateRenderTargetView(device, tex, null, &rtv) < 0 || rtv == 0)
        {
            ComRelease(ref tex);
            _offscreenLayers[layerIndex] = default;
            target = default;
            return false;
        }

        var srvDesc = new D3D11_SHADER_RESOURCE_VIEW_DESC
        {
            Format = DXGI_FORMAT_R8G8B8A8_UNORM,
            ViewDimension = D3D11_SRV_DIMENSION_TEXTURE2D,
            Param0 = 0u,
            Param1 = 1u
        };

        nint srv = 0;
        if (DeviceCreateShaderResourceView(device, tex, &srvDesc, &srv) < 0 || srv == 0)
        {
            ComRelease(ref rtv);
            ComRelease(ref tex);
            _offscreenLayers[layerIndex] = default;
            target = default;
            return false;
        }

        target = new OffscreenTargetEntry
        {
            Texture = tex,
            Rtv = rtv,
            Srv = srv,
            Width = width,
            Height = height
        };
        _offscreenLayers[layerIndex] = target;
        return true;
    }

    private void ReleaseBackbufferAndTransientOnMinimizeLocked()
    {
        ReleaseOffscreenLayersLocked();
        if (_shared is { Context: not 0 } shared)
        {
            ContextOMSetRenderTargets(shared.Context, 0u, null, 0);
        }
        ComRelease(ref _backbufferRtv);

        // Shrink swapchain buffers to minimal 1x1 footprint while minimized (0x0 is invalid in DXGI ResizeBuffers)
        if (_swapChain != 0 && (_swapChainWidth > 1 || _swapChainHeight > 1))
        {
            if (SwapChainResizeBuffers(_swapChain, 2u, 1u, 1u, DXGI_FORMAT_R8G8B8A8_UNORM, _swapChainFlags) >= 0)
            {
                _swapChainWidth = 1;
                _swapChainHeight = 1;
            }
        }
    }

    private void ReleaseSwapChainLocked()
    {
        var hadSwapChain = _swapChain != 0 || _backbufferRtv != 0;
        var ctx = _shared is { Context: not 0 } shared ? shared.Context : 0;
        if (ctx != 0)
        {
            ContextOMSetRenderTargets(ctx, 0u, null, 0);
            if (hadSwapChain)
            {
                ContextClearState(ctx);
            }
        }
        ComRelease(ref _backbufferRtv);
        ComRelease(ref _swapChain);
        if (ctx != 0 && hadSwapChain)
        {
            // Flush immediate context so D3D11 processes deferred swapchain destruction and unbinds the HWND immediately.
            ContextFlush(ctx);
        }
        _swapChainWidth = 0;
        _swapChainHeight = 0;
        _swapChainFlags = 0u;
        _isCompositionSwapChain = false;
    }

    private void ReleaseOffscreenLayersLocked()
    {
        for (var i = 0; i < _offscreenLayers.Count; i++)
        {
            var entry = _offscreenLayers[i];
            ComRelease(ref entry.Srv);
            ComRelease(ref entry.Rtv);
            ComRelease(ref entry.Texture);
        }
        _offscreenLayers.Clear();
    }

    private void ReleaseAllTexturesLocked()
    {
        foreach (var kvp in _textures)
        {
            var srv = kvp.Value.Srv;
            var tex = kvp.Value.Texture;
            ComRelease(ref srv);
            ComRelease(ref tex);
        }
        _textures.Clear();
    }

    private static bool IsDeviceLostHResult(int hr)
        => hr is DXGI_ERROR_DEVICE_REMOVED
            or DXGI_ERROR_DEVICE_RESET
            or DXGI_ERROR_DEVICE_HUNG
            or DXGI_ERROR_DRIVER_INTERNAL_ERROR;

    private void ReleasePerWindowDeviceResourcesLocked()
    {
        var ctx = _shared is { Context: not 0 } shared ? shared.Context : 0;
        if (ctx != 0)
        {
            ContextClearState(ctx);
        }

        ReleaseSwapChainLocked();
        ReleaseOffscreenLayersLocked();
        ReleaseAllTexturesLocked();

        ComRelease(ref _r8Srv);
        ComRelease(ref _r8Texture);
        _r8Width = 0;
        _r8Height = 0;
        _r8Version = 0u;

        ComRelease(ref _rgbaSrv);
        ComRelease(ref _rgbaTexture);
        _rgbaWidth = 0;
        _rgbaHeight = 0;
        _rgbaVersion = 0u;

        if (ctx != 0)
        {
            ContextFlush(ctx);
        }
    }

    private SharedD3d11Context? AcquireValidSharedContextLocked()
    {
        if (_shared is { IsLost: false, Device: not 0, Context: not 0 } active && ReferenceEquals(active, s_sharedContext))
        {
            return active;
        }

        if (_shared is { } stale)
        {
            ReleasePerWindowDeviceResourcesLocked();
            stale.ReleaseWindowRefLocked();
            _shared = null;
        }

        var next = EnsureSharedContextLocked();
        if (next is not null)
        {
            next.AddWindowRefLocked();
            _shared = next;
            if (next.Generation != _deviceGeneration)
            {
                Volatile.Write(ref _deviceGeneration, next.Generation);
            }
        }
        return next;
    }

    private void HandleDeviceLostLocked()
    {
        ReleasePerWindowDeviceResourcesLocked();

        if (_shared is { } lost)
        {
            lost.IsLost = true;
            if (ReferenceEquals(s_sharedContext, lost))
            {
                s_sharedContext = null;
            }
            lost.ReleaseWindowRefLocked();
            _shared = null;
        }

        var nextPendingGen = Math.Max(_deviceGeneration + 1u, s_nextSharedGeneration);
        Volatile.Write(ref _deviceGeneration, nextPendingGen);
    }

    private static SharedD3d11Context? EnsureSharedContextLocked()
    {
        if (s_sharedContext is { IsLost: false, Device: not 0, Context: not 0 } existing)
        {
            return existing;
        }

        if (s_sharedContext is { } broken)
        {
            broken.IsLost = true;
            if (broken.ActiveWindowRefs <= 0)
            {
                broken.Dispose();
            }
            s_sharedContext = null;
        }

        var shared = new SharedD3d11Context
        {
            Generation = s_nextSharedGeneration++
        };
        try
        {
            var featureLevels = stackalloc uint[2] { D3D_FEATURE_LEVEL_11_1, D3D_FEATURE_LEVEL_11_0 };
            uint selectedLevel = 0u;
            nint createdDevice = 0;
            nint createdContext = 0;

            var hr = D3D11CreateDevice(
                0,
                D3D_DRIVER_TYPE_HARDWARE,
                0,
                D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                featureLevels,
                2u,
                D3D11_SDK_VERSION,
                &createdDevice,
                &selectedLevel,
                &createdContext);

            if (hr < 0 || createdDevice == 0 || createdContext == 0)
            {
                ComRelease(ref createdContext);
                ComRelease(ref createdDevice);

                hr = D3D11CreateDevice(
                    0,
                    D3D_DRIVER_TYPE_WARP,
                    0,
                    D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                    featureLevels,
                    2u,
                    D3D11_SDK_VERSION,
                    &createdDevice,
                    &selectedLevel,
                    &createdContext);
                if (hr < 0 || createdDevice == 0 || createdContext == 0)
                {
                    ComRelease(ref createdContext);
                    ComRelease(ref createdDevice);
                    shared.Dispose();
                    return null;
                }
                shared.IsWarp = true;
            }
            shared.Device = createdDevice;
            shared.Context = createdContext;

            // Query IDXGIDevice -> IDXGIAdapter -> IDXGIFactory2
            nint dxgiDevice = 0;
            nint dxgiAdapter = 0;
            try
            {
                var iidDxgiDev = IidIDXGIDevice;
                if (ComQueryInterface(shared.Device, &iidDxgiDev, &dxgiDevice) < 0 || dxgiDevice == 0)
                {
                    shared.Dispose();
                    return null;
                }

                if (DxgiDeviceGetAdapter(dxgiDevice, &dxgiAdapter) < 0 || dxgiAdapter == 0)
                {
                    shared.Dispose();
                    return null;
                }

                var iidFactory2 = IidIDXGIFactory2;
                nint dxgiFactory2 = 0;
                if (DxgiObjectGetParent(dxgiAdapter, &iidFactory2, &dxgiFactory2) < 0 || dxgiFactory2 == 0)
                {
                    shared.Dispose();
                    return null;
                }
                shared.DxgiFactory2 = dxgiFactory2;
            }
            finally
            {
                ComRelease(ref dxgiAdapter);
                ComRelease(ref dxgiDevice);
            }

            // Probe IDXGIFactory5::CheckFeatureSupport(DXGI_FEATURE_PRESENT_ALLOW_TEARING)
            nint factory5 = 0;
            var iidFactory5 = IidIDXGIFactory5;
            if (ComQueryInterface(shared.DxgiFactory2, &iidFactory5, &factory5) >= 0 && factory5 != 0)
            {
                try
                {
                    var allowTearing = 0;
                    if (Factory5CheckFeatureSupport(factory5, DXGI_FEATURE_PRESENT_ALLOW_TEARING, &allowTearing, sizeof(int)) >= 0)
                    {
                        shared.TearingSupported = allowTearing != 0;
                    }
                }
                finally
                {
                    ComRelease(ref factory5);
                }
            }

            // Compile vs_5_0 and ps_5_0 once per process
            if (!TryCompileShadersLocked(shared.Device, out shared.VertexShader, out shared.PixelShader))
            {
                shared.Dispose();
                return null;
            }

            // Create 96-byte dynamic constant buffer cb0
            var cbDesc = new D3D11_BUFFER_DESC
            {
                ByteWidth = ConstantBufferByteWidth,
                Usage = D3D11_USAGE_DYNAMIC,
                BindFlags = D3D11_BIND_CONSTANT_BUFFER,
                CPUAccessFlags = D3D11_CPU_ACCESS_WRITE,
                MiscFlags = 0u,
                StructureByteStride = 0u
            };
            nint constantBuffer = 0;
            if (DeviceCreateBuffer(shared.Device, &cbDesc, null, &constantBuffer) < 0 || constantBuffer == 0)
            {
                shared.Dispose();
                return null;
            }
            shared.ConstantBuffer = constantBuffer;

            // Premultiplied SourceOver blend state
            var blendDesc = new D3D11_BLEND_DESC
            {
                AlphaToCoverageEnable = 0,
                IndependentBlendEnable = 0,
                RenderTarget0 = new D3D11_RENDER_TARGET_BLEND_DESC
                {
                    BlendEnable = 1,
                    SrcBlend = D3D11_BLEND_ONE,
                    DestBlend = D3D11_BLEND_INV_SRC_ALPHA,
                    BlendOp = D3D11_BLEND_OP_ADD,
                    SrcBlendAlpha = D3D11_BLEND_ONE,
                    DestBlendAlpha = D3D11_BLEND_INV_SRC_ALPHA,
                    BlendOpAlpha = D3D11_BLEND_OP_ADD,
                    RenderTargetWriteMask = D3D11_COLOR_WRITE_ENABLE_ALL
                }
            };
            nint blendState = 0;
            if (DeviceCreateBlendState(shared.Device, &blendDesc, &blendState) < 0 || blendState == 0)
            {
                shared.Dispose();
                return null;
            }
            shared.BlendState = blendState;

            // CullNone, 1x non-MSAA, analytical shader clip (ScissorEnable = FALSE)
            var rasterDesc = new D3D11_RASTERIZER_DESC
            {
                FillMode = D3D11_FILL_SOLID,
                CullMode = D3D11_CULL_NONE,
                FrontCounterClockwise = 0,
                DepthBias = 0,
                DepthBiasClamp = 0f,
                SlopeScaledDepthBias = 0f,
                DepthClipEnable = 1,
                ScissorEnable = 0,
                MultisampleEnable = 0,
                AntialiasedLineEnable = 0
            };
            nint rasterState = 0;
            if (DeviceCreateRasterizerState(shared.Device, &rasterDesc, &rasterState) < 0 || rasterState == 0)
            {
                shared.Dispose();
                return null;
            }
            shared.RasterizerState = rasterState;

            // 0 MB depth/stencil state (both depth and stencil disabled)
            var keepAlways = new D3D11_DEPTH_STENCILOP_DESC
            {
                StencilFailOp = D3D11_STENCIL_OP_KEEP,
                StencilDepthFailOp = D3D11_STENCIL_OP_KEEP,
                StencilPassOp = D3D11_STENCIL_OP_KEEP,
                StencilFunc = D3D11_COMPARISON_ALWAYS
            };
            var dsDesc = new D3D11_DEPTH_STENCIL_DESC
            {
                DepthEnable = 0,
                DepthWriteMask = D3D11_DEPTH_WRITE_MASK_ZERO,
                DepthFunc = D3D11_COMPARISON_ALWAYS,
                StencilEnable = 0,
                StencilReadMask = 0xFF,
                StencilWriteMask = 0xFF,
                FrontFace = keepAlways,
                BackFace = keepAlways
            };
            nint dsState = 0;
            if (DeviceCreateDepthStencilState(shared.Device, &dsDesc, &dsState) < 0 || dsState == 0)
            {
                shared.Dispose();
                return null;
            }
            shared.DepthStencilState = dsState;

            // s0 = LinearClamp, s1 = PointClamp
            var linearSamplerDesc = new D3D11_SAMPLER_DESC
            {
                Filter = D3D11_FILTER_MIN_MAG_MIP_LINEAR,
                AddressU = D3D11_TEXTURE_ADDRESS_CLAMP,
                AddressV = D3D11_TEXTURE_ADDRESS_CLAMP,
                AddressW = D3D11_TEXTURE_ADDRESS_CLAMP,
                MipLODBias = 0f,
                MaxAnisotropy = 1u,
                ComparisonFunc = D3D11_COMPARISON_NEVER,
                MinLOD = 0f,
                MaxLOD = float.MaxValue
            };
            nint linearSampler = 0;
            if (DeviceCreateSamplerState(shared.Device, &linearSamplerDesc, &linearSampler) < 0 || linearSampler == 0)
            {
                shared.Dispose();
                return null;
            }
            shared.LinearSampler = linearSampler;

            var pointSamplerDesc = linearSamplerDesc;
            pointSamplerDesc.Filter = D3D11_FILTER_MIN_MAG_MIP_POINT;
            nint pointSampler = 0;
            if (DeviceCreateSamplerState(shared.Device, &pointSamplerDesc, &pointSampler) < 0 || pointSampler == 0)
            {
                shared.Dispose();
                return null;
            }
            shared.PointSampler = pointSampler;

            // 1x1 fallback white R8 and RGBA8 textures (8 bytes total) so t1/t2/t3 are never unbound
            byte whiteR8 = 0xFF;
            if (!TryCreateTexture2DWithSrvLocked(
                shared.Device,
                1,
                1,
                DXGI_FORMAT_R8_UNORM,
                &whiteR8,
                1u,
                out shared.DefaultR8Texture,
                out shared.DefaultR8Srv))
            {
                shared.Dispose();
                return null;
            }

            uint whiteRgba = 0xFFFF_FFFFu;
            if (!TryCreateTexture2DWithSrvLocked(
                shared.Device,
                1,
                1,
                DXGI_FORMAT_R8G8B8A8_UNORM,
                &whiteRgba,
                4u,
                out shared.DefaultRgbaTexture,
                out shared.DefaultRgbaSrv))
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

    private static bool TryCompileShadersLocked(nint device, out nint vertexShader, out nint pixelShader)
    {
        vertexShader = 0;
        pixelShader = 0;

        var precompiledVs = GpuShaders.PrecompiledVsDxbc;
        var precompiledPs = GpuShaders.PrecompiledPsDxbc;
        if (!precompiledVs.IsEmpty && !precompiledPs.IsEmpty)
        {
            fixed (byte* pVsCode = precompiledVs)
            fixed (byte* pPsCode = precompiledPs)
            {
                nint preVs = 0;
                if (DeviceCreateVertexShader(device, pVsCode, (nuint)precompiledVs.Length, 0, &preVs) >= 0 && preVs != 0)
                {
                    nint prePs = 0;
                    if (DeviceCreatePixelShader(device, pPsCode, (nuint)precompiledPs.Length, 0, &prePs) >= 0 && prePs != 0)
                    {
                        vertexShader = preVs;
                        pixelShader = prePs;
                        return true;
                    }

                    ComRelease(ref preVs);
                }
            }
        }

        var hlslBytes = Encoding.UTF8.GetBytes(GpuShaders.HlslSource);
        if (hlslBytes.Length == 0)
        {
            return false;
        }

        ReadOnlySpan<byte> srcName = "WowUIGpuShaders.hlsl\0"u8;
        ReadOnlySpan<byte> vsEntry = "VSMain\0"u8;
        ReadOnlySpan<byte> vsTarget = "vs_5_0\0"u8;
        ReadOnlySpan<byte> psEntry = "PSMain\0"u8;
        ReadOnlySpan<byte> psTarget = "ps_5_0\0"u8;

        nint vsBlob = 0;
        nint psBlob = 0;
        nint errBlob = 0;

        try
        {
            fixed (byte* pSrc = hlslBytes)
            fixed (byte* pName = srcName)
            fixed (byte* pVsEntry = vsEntry)
            fixed (byte* pVsTarget = vsTarget)
            fixed (byte* pPsEntry = psEntry)
            fixed (byte* pPsTarget = psTarget)
            {
                var hr = D3DCompile(
                    pSrc,
                    (nuint)hlslBytes.Length,
                    pName,
                    null,
                    0,
                    pVsEntry,
                    pVsTarget,
                    D3DCOMPILE_OPTIMIZATION_LEVEL3,
                    0u,
                    &vsBlob,
                    &errBlob);
                ComRelease(ref errBlob);
                if (hr < 0 || vsBlob == 0)
                {
                    return false;
                }

                hr = D3DCompile(
                    pSrc,
                    (nuint)hlslBytes.Length,
                    pName,
                    null,
                    0,
                    pPsEntry,
                    pPsTarget,
                    D3DCOMPILE_OPTIMIZATION_LEVEL3,
                    0u,
                    &psBlob,
                    &errBlob);
                ComRelease(ref errBlob);
                if (hr < 0 || psBlob == 0)
                {
                    return false;
                }
            }

            nint vs = 0;
            var vsCode = BlobGetBufferPointer(vsBlob);
            var vsSize = BlobGetBufferSize(vsBlob);
            if (DeviceCreateVertexShader(device, vsCode, vsSize, 0, &vs) < 0 || vs == 0)
            {
                return false;
            }

            nint ps = 0;
            var psCode = BlobGetBufferPointer(psBlob);
            var psSize = BlobGetBufferSize(psBlob);
            if (DeviceCreatePixelShader(device, psCode, psSize, 0, &ps) < 0 || ps == 0)
            {
                ComRelease(ref vs);
                return false;
            }

            vertexShader = vs;
            pixelShader = ps;
            return true;
        }
        finally
        {
            ComRelease(ref errBlob);
            ComRelease(ref psBlob);
            ComRelease(ref vsBlob);
        }
    }

    // ---- Manual zero-reflection COM VTable helpers (verified against Windows SDK 10.0.28000.0) ----

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ComQueryInterface(nint obj, Guid* riid, nint* ppvObject)
    {
        var vtbl = *(nint**)obj;
        var fn = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)vtbl[0];
        return fn(obj, riid, ppvObject);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ComRelease(ref nint obj)
    {
        if (obj == 0)
        {
            return;
        }

        var ptr = obj;
        obj = 0;
        var vtbl = *(nint**)ptr;
        var fn = (delegate* unmanaged[Stdcall]<nint, uint>)vtbl[2];
        _ = fn(ptr);
    }

    // ID3D10Blob::GetBufferPointer (slot 3), GetBufferSize (slot 4)
    private static void* BlobGetBufferPointer(nint blob)
        => ((delegate* unmanaged[Stdcall]<nint, void*>)(*(nint**)blob)[3])(blob);

    private static nuint BlobGetBufferSize(nint blob)
        => ((delegate* unmanaged[Stdcall]<nint, nuint>)(*(nint**)blob)[4])(blob);

    // IDXGIObject::GetParent (slot 6)
    private static int DxgiObjectGetParent(nint obj, Guid* riid, nint* parent)
        => ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)(*(nint**)obj)[6])(obj, riid, parent);

    // IDXGIDevice::GetAdapter (slot 7)
    private static int DxgiDeviceGetAdapter(nint dxgiDevice, nint* adapter)
        => ((delegate* unmanaged[Stdcall]<nint, nint*, int>)(*(nint**)dxgiDevice)[7])(dxgiDevice, adapter);

    // IDXGIDevice3::Trim (slot 17 = IUnknown[3] + IDXGIObject[4] + IDXGIDevice[5] + IDXGIDevice1[2] + IDXGIDevice2[3])
    private static void DxgiDevice3Trim(nint dxgiDevice3)
        => ((delegate* unmanaged[Stdcall]<nint, void>)(*(nint**)dxgiDevice3)[17])(dxgiDevice3);

    // IDXGIFactory::MakeWindowAssociation (slot 8)
    private static int FactoryMakeWindowAssociation(nint factory, nint hwnd, uint flags)
        => ((delegate* unmanaged[Stdcall]<nint, nint, uint, int>)(*(nint**)factory)[8])(factory, hwnd, flags);

    // IDXGIFactory2::CreateSwapChainForHwnd (slot 15)
    private static int Factory2CreateSwapChainForHwnd(
        nint factory2,
        nint device,
        nint hwnd,
        DXGI_SWAP_CHAIN_DESC1* desc,
        void* fullscreenDesc,
        nint restrictToOutput,
        nint* swapChain)
        => ((delegate* unmanaged[Stdcall]<nint, nint, nint, DXGI_SWAP_CHAIN_DESC1*, void*, nint, nint*, int>)(*(nint**)factory2)[15])(
            factory2, device, hwnd, desc, fullscreenDesc, restrictToOutput, swapChain);

    // IDXGIFactory2::CreateSwapChainForComposition (slot 24)
    private static int Factory2CreateSwapChainForComposition(
        nint factory2,
        nint device,
        DXGI_SWAP_CHAIN_DESC1* desc,
        nint restrictToOutput,
        nint* swapChain)
        => ((delegate* unmanaged[Stdcall]<nint, nint, DXGI_SWAP_CHAIN_DESC1*, nint, nint*, int>)(*(nint**)factory2)[24])(
            factory2, device, desc, restrictToOutput, swapChain);

    // IDXGIFactory5::CheckFeatureSupport (slot 28)
    private static int Factory5CheckFeatureSupport(nint factory5, uint feature, void* supportData, uint supportDataSize)
        => ((delegate* unmanaged[Stdcall]<nint, uint, void*, uint, int>)(*(nint**)factory5)[28])(
            factory5, feature, supportData, supportDataSize);

    // IDXGISwapChain::Present (slot 8), GetBuffer (slot 9), ResizeBuffers (slot 13)
    private static int SwapChainPresent(nint swapChain, uint syncInterval, uint flags)
        => ((delegate* unmanaged[Stdcall]<nint, uint, uint, int>)(*(nint**)swapChain)[8])(swapChain, syncInterval, flags);

    private static int SwapChainGetBuffer(nint swapChain, uint buffer, Guid* riid, nint* surface)
        => ((delegate* unmanaged[Stdcall]<nint, uint, Guid*, nint*, int>)(*(nint**)swapChain)[9])(swapChain, buffer, riid, surface);

    private static int SwapChainResizeBuffers(nint swapChain, uint bufferCount, uint width, uint height, uint newFormat, uint swapChainFlags)
        => ((delegate* unmanaged[Stdcall]<nint, uint, uint, uint, uint, uint, int>)(*(nint**)swapChain)[13])(
            swapChain, bufferCount, width, height, newFormat, swapChainFlags);

    // ID3D11Device: CreateBuffer (3), CreateTexture2D (5), CreateShaderResourceView (7), CreateRenderTargetView (9),
    //               CreateVertexShader (12), CreatePixelShader (15), CreateBlendState (20),
    //               CreateDepthStencilState (21), CreateRasterizerState (22), CreateSamplerState (23)
    private static int DeviceCreateBuffer(nint device, D3D11_BUFFER_DESC* desc, D3D11_SUBRESOURCE_DATA* initData, nint* buffer)
        => ((delegate* unmanaged[Stdcall]<nint, D3D11_BUFFER_DESC*, D3D11_SUBRESOURCE_DATA*, nint*, int>)(*(nint**)device)[3])(
            device, desc, initData, buffer);

    private static int DeviceCreateTexture2D(nint device, D3D11_TEXTURE2D_DESC* desc, D3D11_SUBRESOURCE_DATA* initData, nint* tex2D)
        => ((delegate* unmanaged[Stdcall]<nint, D3D11_TEXTURE2D_DESC*, D3D11_SUBRESOURCE_DATA*, nint*, int>)(*(nint**)device)[5])(
            device, desc, initData, tex2D);

    private static int DeviceCreateShaderResourceView(nint device, nint resource, D3D11_SHADER_RESOURCE_VIEW_DESC* desc, nint* srv)
        => ((delegate* unmanaged[Stdcall]<nint, nint, D3D11_SHADER_RESOURCE_VIEW_DESC*, nint*, int>)(*(nint**)device)[7])(
            device, resource, desc, srv);

    private static int DeviceCreateRenderTargetView(nint device, nint resource, void* desc, nint* rtv)
        => ((delegate* unmanaged[Stdcall]<nint, nint, void*, nint*, int>)(*(nint**)device)[9])(
            device, resource, desc, rtv);

    private static int DeviceCreateVertexShader(nint device, void* bytecode, nuint bytecodeLength, nint classLinkage, nint* vs)
        => ((delegate* unmanaged[Stdcall]<nint, void*, nuint, nint, nint*, int>)(*(nint**)device)[12])(
            device, bytecode, bytecodeLength, classLinkage, vs);

    private static int DeviceCreatePixelShader(nint device, void* bytecode, nuint bytecodeLength, nint classLinkage, nint* ps)
        => ((delegate* unmanaged[Stdcall]<nint, void*, nuint, nint, nint*, int>)(*(nint**)device)[15])(
            device, bytecode, bytecodeLength, classLinkage, ps);

    private static int DeviceCreateBlendState(nint device, D3D11_BLEND_DESC* desc, nint* state)
        => ((delegate* unmanaged[Stdcall]<nint, D3D11_BLEND_DESC*, nint*, int>)(*(nint**)device)[20])(device, desc, state);

    private static int DeviceCreateDepthStencilState(nint device, D3D11_DEPTH_STENCIL_DESC* desc, nint* state)
        => ((delegate* unmanaged[Stdcall]<nint, D3D11_DEPTH_STENCIL_DESC*, nint*, int>)(*(nint**)device)[21])(device, desc, state);

    private static int DeviceCreateRasterizerState(nint device, D3D11_RASTERIZER_DESC* desc, nint* state)
        => ((delegate* unmanaged[Stdcall]<nint, D3D11_RASTERIZER_DESC*, nint*, int>)(*(nint**)device)[22])(device, desc, state);

    private static int DeviceCreateSamplerState(nint device, D3D11_SAMPLER_DESC* desc, nint* state)
        => ((delegate* unmanaged[Stdcall]<nint, D3D11_SAMPLER_DESC*, nint*, int>)(*(nint**)device)[23])(device, desc, state);

    // ID3D11DeviceContext vtable helpers (exact indices from Windows SDK d3d11.h ID3D11DeviceContextVtbl)
    private static void ContextVSSetConstantBuffers(nint ctx, uint startSlot, uint numBuffers, nint* buffers)
        => ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)(*(nint**)ctx)[7])(ctx, startSlot, numBuffers, buffers);

    private static void ContextPSSetShaderResources(nint ctx, uint startSlot, uint numViews, nint* srvs)
        => ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)(*(nint**)ctx)[8])(ctx, startSlot, numViews, srvs);

    private static void ContextPSSetShader(nint ctx, nint ps)
        => ((delegate* unmanaged[Stdcall]<nint, nint, nint*, uint, void>)(*(nint**)ctx)[9])(ctx, ps, null, 0u);

    private static void ContextPSSetSamplers(nint ctx, uint startSlot, uint numSamplers, nint* samplers)
        => ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)(*(nint**)ctx)[10])(ctx, startSlot, numSamplers, samplers);

    private static void ContextVSSetShader(nint ctx, nint vs)
        => ((delegate* unmanaged[Stdcall]<nint, nint, nint*, uint, void>)(*(nint**)ctx)[11])(ctx, vs, null, 0u);

    private static int ContextMap(nint ctx, nint resource, uint subresource, uint mapType, uint mapFlags, D3D11_MAPPED_SUBRESOURCE* mapped)
        => ((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, uint, D3D11_MAPPED_SUBRESOURCE*, int>)(*(nint**)ctx)[14])(
            ctx, resource, subresource, mapType, mapFlags, mapped);

    private static void ContextUnmap(nint ctx, nint resource, uint subresource)
        => ((delegate* unmanaged[Stdcall]<nint, nint, uint, void>)(*(nint**)ctx)[15])(ctx, resource, subresource);

    private static void ContextPSSetConstantBuffers(nint ctx, uint startSlot, uint numBuffers, nint* buffers)
        => ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)(*(nint**)ctx)[16])(ctx, startSlot, numBuffers, buffers);

    private static void ContextIASetInputLayout(nint ctx, nint inputLayout)
        => ((delegate* unmanaged[Stdcall]<nint, nint, void>)(*(nint**)ctx)[17])(ctx, inputLayout);

    private static void ContextDrawInstanced(nint ctx, uint vertexCountPerInstance, uint instanceCount, uint startVertex, uint startInstance)
        => ((delegate* unmanaged[Stdcall]<nint, uint, uint, uint, uint, void>)(*(nint**)ctx)[21])(
            ctx, vertexCountPerInstance, instanceCount, startVertex, startInstance);

    private static void ContextIASetPrimitiveTopology(nint ctx, uint topology)
        => ((delegate* unmanaged[Stdcall]<nint, uint, void>)(*(nint**)ctx)[24])(ctx, topology);

    private static void ContextVSSetShaderResources(nint ctx, uint startSlot, uint numViews, nint* srvs)
        => ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)(*(nint**)ctx)[25])(ctx, startSlot, numViews, srvs);

    private static void ContextOMSetRenderTargets(nint ctx, uint numViews, nint* rtvs, nint dsv)
        => ((delegate* unmanaged[Stdcall]<nint, uint, nint*, nint, void>)(*(nint**)ctx)[33])(ctx, numViews, rtvs, dsv);

    private static void ContextOMSetBlendState(nint ctx, nint blendState, uint sampleMask)
        => ((delegate* unmanaged[Stdcall]<nint, nint, float*, uint, void>)(*(nint**)ctx)[35])(ctx, blendState, null, sampleMask);

    private static void ContextOMSetDepthStencilState(nint ctx, nint dsState, uint stencilRef)
        => ((delegate* unmanaged[Stdcall]<nint, nint, uint, void>)(*(nint**)ctx)[36])(ctx, dsState, stencilRef);

    private static void ContextRSSetState(nint ctx, nint rasterizerState)
        => ((delegate* unmanaged[Stdcall]<nint, nint, void>)(*(nint**)ctx)[43])(ctx, rasterizerState);

    private static void ContextRSSetViewports(nint ctx, uint numViewports, D3D11_VIEWPORT* viewports)
        => ((delegate* unmanaged[Stdcall]<nint, uint, D3D11_VIEWPORT*, void>)(*(nint**)ctx)[44])(ctx, numViewports, viewports);

    private static void ContextCopySubresourceRegion(
        nint ctx,
        nint dstResource,
        uint dstSubresource,
        uint dstX,
        uint dstY,
        uint dstZ,
        nint srcResource,
        uint srcSubresource,
        D3D11_BOX* srcBox)
        => ((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, uint, uint, nint, uint, D3D11_BOX*, void>)(*(nint**)ctx)[46])(
            ctx, dstResource, dstSubresource, dstX, dstY, dstZ, srcResource, srcSubresource, srcBox);

    private static void ContextUpdateSubresource(
        nint ctx,
        nint dstResource,
        uint dstSubresource,
        D3D11_BOX* dstBox,
        void* srcData,
        uint srcRowPitch,
        uint srcDepthPitch)
        => ((delegate* unmanaged[Stdcall]<nint, nint, uint, D3D11_BOX*, void*, uint, uint, void>)(*(nint**)ctx)[48])(
            ctx, dstResource, dstSubresource, dstBox, srcData, srcRowPitch, srcDepthPitch);

    private static void ContextClearRenderTargetView(nint ctx, nint rtv, float* colorRgba)
        => ((delegate* unmanaged[Stdcall]<nint, nint, float*, void>)(*(nint**)ctx)[50])(ctx, rtv, colorRgba);

    private static void ContextClearState(nint ctx)
        => ((delegate* unmanaged[Stdcall]<nint, void>)(*(nint**)ctx)[110])(ctx);

    private static void ContextFlush(nint ctx)
        => ((delegate* unmanaged[Stdcall]<nint, void>)(*(nint**)ctx)[111])(ctx);

    // ---- Native DXGI / D3D11 ABI Structs (sizes verified via MSVC static_assert) ----

    [StructLayout(LayoutKind.Sequential)]
    private struct DXGI_SAMPLE_DESC
    {
        public uint Count;
        public uint Quality;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DXGI_SWAP_CHAIN_DESC1
    {
        public uint Width;
        public uint Height;
        public uint Format;
        public int Stereo;
        public DXGI_SAMPLE_DESC SampleDesc;
        public uint BufferUsage;
        public uint BufferCount;
        public uint Scaling;
        public uint SwapEffect;
        public uint AlphaMode;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_BUFFER_DESC
    {
        public uint ByteWidth;
        public uint Usage;
        public uint BindFlags;
        public uint CPUAccessFlags;
        public uint MiscFlags;
        public uint StructureByteStride;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_TEXTURE2D_DESC
    {
        public uint Width;
        public uint Height;
        public uint MipLevels;
        public uint ArraySize;
        public uint Format;
        public DXGI_SAMPLE_DESC SampleDesc;
        public uint Usage;
        public uint BindFlags;
        public uint CPUAccessFlags;
        public uint MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_SUBRESOURCE_DATA
    {
        public nint pSysMem;
        public uint SysMemPitch;
        public uint SysMemSlicePitch;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_MAPPED_SUBRESOURCE
    {
        public nint pData;
        public uint RowPitch;
        public uint DepthPitch;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_SHADER_RESOURCE_VIEW_DESC
    {
        public uint Format;
        public uint ViewDimension;
        public uint Param0;
        public uint Param1;
        public uint Padding0;
        public uint Padding1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_RENDER_TARGET_BLEND_DESC
    {
        public int BlendEnable;
        public uint SrcBlend;
        public uint DestBlend;
        public uint BlendOp;
        public uint SrcBlendAlpha;
        public uint DestBlendAlpha;
        public uint BlendOpAlpha;
        public byte RenderTargetWriteMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_BLEND_DESC
    {
        public int AlphaToCoverageEnable;
        public int IndependentBlendEnable;
        public D3D11_RENDER_TARGET_BLEND_DESC RenderTarget0;
        public D3D11_RENDER_TARGET_BLEND_DESC RenderTarget1;
        public D3D11_RENDER_TARGET_BLEND_DESC RenderTarget2;
        public D3D11_RENDER_TARGET_BLEND_DESC RenderTarget3;
        public D3D11_RENDER_TARGET_BLEND_DESC RenderTarget4;
        public D3D11_RENDER_TARGET_BLEND_DESC RenderTarget5;
        public D3D11_RENDER_TARGET_BLEND_DESC RenderTarget6;
        public D3D11_RENDER_TARGET_BLEND_DESC RenderTarget7;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_DEPTH_STENCILOP_DESC
    {
        public uint StencilFailOp;
        public uint StencilDepthFailOp;
        public uint StencilPassOp;
        public uint StencilFunc;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_DEPTH_STENCIL_DESC
    {
        public int DepthEnable;
        public uint DepthWriteMask;
        public uint DepthFunc;
        public int StencilEnable;
        public byte StencilReadMask;
        public byte StencilWriteMask;
        public D3D11_DEPTH_STENCILOP_DESC FrontFace;
        public D3D11_DEPTH_STENCILOP_DESC BackFace;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_RASTERIZER_DESC
    {
        public uint FillMode;
        public uint CullMode;
        public int FrontCounterClockwise;
        public int DepthBias;
        public float DepthBiasClamp;
        public float SlopeScaledDepthBias;
        public int DepthClipEnable;
        public int ScissorEnable;
        public int MultisampleEnable;
        public int AntialiasedLineEnable;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_SAMPLER_DESC
    {
        public uint Filter;
        public uint AddressU;
        public uint AddressV;
        public uint AddressW;
        public float MipLODBias;
        public uint MaxAnisotropy;
        public uint ComparisonFunc;
        public float BorderColor0;
        public float BorderColor1;
        public float BorderColor2;
        public float BorderColor3;
        public float MinLOD;
        public float MaxLOD;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_VIEWPORT
    {
        public float TopLeftX;
        public float TopLeftY;
        public float Width;
        public float Height;
        public float MinDepth;
        public float MaxDepth;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_BOX
    {
        public uint Left;
        public uint Top;
        public uint Front;
        public uint Right;
        public uint Bottom;
        public uint Back;
    }

    // ---- Native AOT [LibraryImport] Entry Points ----

    [LibraryImport("d3d11.dll")]
    private static partial int D3D11CreateDevice(
        nint pAdapter,
        int driverType,
        nint software,
        uint flags,
        uint* pFeatureLevels,
        uint featureLevels,
        uint sdkVersion,
        nint* ppDevice,
        uint* pFeatureLevel,
        nint* ppImmediateContext);

    [LibraryImport("d3dcompiler_47.dll")]
    private static partial int D3DCompile(
        byte* pSrcData,
        nuint srcDataSize,
        byte* pSourceName,
        void* pDefines,
        nint pInclude,
        byte* pEntrypoint,
        byte* pTarget,
        uint flags1,
        uint flags2,
        nint* ppCode,
        nint* ppErrorMsgs);
}
